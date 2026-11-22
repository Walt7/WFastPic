using System.Collections.Concurrent;
using WFastPic.Core.Decoding;
using WFastPic.Core.Library;
using WFastPic.Core.Persistence;
using WFastPic.Core.Persone;
using WFastPic.Core.Processing;
using WFastPic.Core.Selection;

namespace WFastPic.App;

/// <summary>
/// Le analisi seguono lo sguardo: la foto che stai guardando (aperta nel viewer o selezionata in griglia) ha una
/// <b>corsia espressa</b>, un lavoro dedicato che non aspetta i cicli in background e fa subito impronta, volti (o
/// persone) e qualità/voto automatico di quella sola foto; se cambi foto, la nuova passa davanti e il lavoro sulla
/// vecchia si ferma. I cicli (volti, qualità, impronte) prendono poi le foto visibili in griglia (dopo 300 ms
/// che lo scroll si è fermato) e infine il resto. Il registro di <see cref="PrioritaAnalisi"/> evita che corsia
/// espressa e cicli facciano due volte la stessa cosa. Il confronto tra tutte le foto dei doppioni resta globale.
/// </summary>
public partial class MainWindow
{
    private readonly PrioritaAnalisi _priorita = new();
    private readonly ConcurrentDictionary<long, (ulong Impronta, double Rapporto)> _improntaEspresse = new();
    private readonly SemaphoreSlim _semaforoEspresso = new(1, 1);
    private CancellationTokenSource? _ctsEspressa;
    private AnalizzatorePersone? _analizzatoreEspresso;
    private PhotoGridItem? _fotoAttenzione;
    private bool _ricalcoloVotiProgrammato;
    private bool _pannelloPersoneProgrammato;

    /// <summary>Una cella è comparsa o è stata riciclata: serve a sapere cosa c'è sullo schermo.</summary>
    private void SegnaCellaVisibile(PhotoGridItem item, bool visibile) => _priorita.SegnaVisibile(item.Id, visibile);

    /// <summary>La foto che l'utente guarda è cambiata (viewer, selezione in griglia): corsia espressa su quella.</summary>
    private void ImpostaFotoAttenzione(PhotoGridItem? foto)
    {
        _fotoAttenzione = foto;
        _priorita.ImpostaCorrente(foto?.Id);
        AvviaCorsiaEspressa();
    }

    private void FermaCorsiaEspressa()
    {
        _ctsEspressa?.Cancel();
        _ctsEspressa = null;
    }

    private void AvviaCorsiaEspressa()
    {
        FermaCorsiaEspressa();
        var foto = _fotoAttenzione;
        var manager = _selectionManager;
        var db = _db;
        // Prima della scelta sul riconoscimento persone non si sa che tipo di volti salvare: ci pensa AvviaRicercaVolti.
        if (foto is null || manager is null || db is null || _riconoscimentoPersone is null) return;

        var cts = new CancellationTokenSource();
        _ctsEspressa = cts;
        var persone = _riconoscimentoPersone == true;
        _ = Task.Run(() => CorsiaEspressaAsync(foto, manager, db, persone, cts.Token));
    }

    private async Task CorsiaEspressaAsync(PhotoGridItem foto, SelectionManager manager, LibrarySidecarDatabase db, bool persone, CancellationToken token)
    {
        var acquisito = false;
        try
        {
            // Si aspetta che la foto sia ferma: con ←/→ veloci non si analizza ogni foto che passa.
            await Task.Delay(PrioritaAnalisi.AttesaCorrente, token);
            await _semaforoEspresso.WaitAsync(token);
            acquisito = true;

            await EspressaImprontaAsync(foto, manager, token);
            var voltiPronti = await EspressaVoltiAsync(foto, manager, persone, token);
            if (voltiPronti) await EspressaQualitaAsync(foto, manager, db, token);
        }
        catch (Exception)
        {
            // Annullata (altra foto, cartella cambiata) o file illeggibile: i cicli in background riprendono il resto.
        }
        finally
        {
            if (acquisito) _semaforoEspresso.Release();
        }
    }

    private async Task EspressaImprontaAsync(PhotoGridItem foto, SelectionManager manager, CancellationToken token)
    {
        if (foto.Impronta is not null || _db is not { } db) return;
        var miniatura = Path.Combine(db.CartellaFoto, ".wfastpic", "thumbcache", ThumbnailCacheLoader.NomeFileCache(foto));
        if (!File.Exists(miniatura) || !_priorita.TryRiserva(TipoAnalisi.Impronta, foto.Id)) return;

        var riuscita = false;
        try
        {
            var (bgra, w, h) = await PreviewDecoder.DecodePreviewBgraAsync(miniatura, ImprontaPercettiva.LatoAnalisi);
            token.ThrowIfCancellationRequested();
            var impronta = ImprontaPercettiva.Calcola(bgra, w, h);
            var rapporto = (double)w / h;
            manager.SalvaImpronta(foto.Id, ImprontaPercettiva.Versione, impronta, rapporto);
            _improntaEspresse[foto.Id] = (impronta, rapporto);
            riuscita = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!ReferenceEquals(manager, _selectionManager)) return;
                foto.Impronta = impronta;
                foto.RapportoMiniatura = rapporto;
            });
        }
        finally
        {
            if (riuscita) _priorita.Completa(TipoAnalisi.Impronta, foto.Id);
            else _priorita.Rilascia(TipoAnalisi.Impronta, foto.Id);
        }
    }

    /// <summary>Volti (o persone) della sola foto corrente. True se per questa foto i volti ci sono, quindi si può misurare la qualità.</summary>
    private async Task<bool> EspressaVoltiAsync(PhotoGridItem foto, SelectionManager manager, bool persone, CancellationToken token)
    {
        var cartellaModelli = ModelliPersone.CartellaPredefinita;
        var conPersone = persone && ModelliPersone.Presenti(cartellaModelli);
        if (persone && !conPersone) return false; // modelli ancora da scaricare: ci pensa il ciclo

        if (conPersone ? foto.PersoneAnalizzate : foto.NumeroVolti is not null) return true;
        if (!conPersone && !RilevatoreVolti.Disponibile) return true; // niente rilevatore: la qualità si misura senza volti
        if (!_priorita.TryRiserva(TipoAnalisi.Volti, foto.Id)) return _priorita.InCarico(TipoAnalisi.Volti, foto.Id) && !_priorita.InCorso(TipoAnalisi.Volti, foto.Id);

        var riuscita = false;
        try
        {
            int numero;
            if (conPersone)
            {
                _analizzatoreEspresso ??= new AnalizzatorePersone(cartellaModelli);
                var (bgra, w, h) = await PreviewDecoder.DecodePreviewBgraAsync(foto.PercorsoCompleto, AnalizzatorePersone.LatoAnalisi);
                token.ThrowIfCancellationRequested();
                var volti = _analizzatoreEspresso.Analizza(bgra, w, h);
                var daSalvare = await GestionePersone.DaSalvareAsync(volti, PersoneNote(), (b, lw, lh) => JpegBgra.CodificaAsync(b, lw, lh));
                token.ThrowIfCancellationRequested();
                manager.SalvaVoltiPersone(foto.Id, daSalvare);
                numero = daSalvare.Count;
            }
            else
            {
                var (bgra, w, h) = await PreviewDecoder.DecodePreviewBgraAsync(foto.PercorsoCompleto, RilevatoreVolti.LatoAnalisi);
                var volti = await RilevatoreVolti.RilevaAsync(bgra, w, h, token);
                token.ThrowIfCancellationRequested();
                manager.SalvaVolti(foto.Id, volti);
                numero = volti.Count;
            }

            riuscita = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!ReferenceEquals(manager, _selectionManager)) return;
                foto.NumeroVolti = numero;
                if (conPersone)
                {
                    foto.PersoneAnalizzate = true;
                    ProgrammaPannelloPersone();
                }
                if (Viewer.IsAperto && ReferenceEquals(foto, Viewer.FotoCorrente)) Viewer.AggiornaVoltiFotoCorrente();
            });
            return true;
        }
        finally
        {
            if (riuscita) _priorita.Completa(TipoAnalisi.Volti, foto.Id);
            else _priorita.Rilascia(TipoAnalisi.Volti, foto.Id);
        }
    }

    private async Task EspressaQualitaAsync(PhotoGridItem foto, SelectionManager manager, LibrarySidecarDatabase db, CancellationToken token)
    {
        if (foto.Qualita is not null || !_priorita.TryRiserva(TipoAnalisi.Qualita, foto.Id)) return;

        var riuscita = false;
        try
        {
            // I volti appena trovati sono ancora in coda di scrittura: servono per la nitidezza dei volti.
            await manager.SvuotaAsync();
            token.ThrowIfCancellationRequested();
            var (bgra, w, h) = await PreviewDecoder.DecodePreviewBgraAsync(foto.PercorsoCompleto, MisuraQualita.LatoAnalisi);
            token.ThrowIfCancellationRequested();
            var misure = MisuraQualita.Misura(bgra, w, h, db.GetVolti(foto.Id));
            manager.SalvaQualita(foto.Id, MisuraQualita.Versione, new QualitaSalvata(
                misure.Nitidezza, misure.NitidezzaVolti, misure.Bruciati, misure.Chiusi, misure.Luminosita));
            riuscita = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!ReferenceEquals(manager, _selectionManager)) return;
                foto.Qualita = misure;
                ProgrammaRicalcoloVoti();
            });
        }
        finally
        {
            if (riuscita) _priorita.Completa(TipoAnalisi.Qualita, foto.Id);
            else _priorita.Rilascia(TipoAnalisi.Qualita, foto.Id);
        }
    }

    // ---------------------------------------------------------------- aggiornamenti diradati

    /// <summary>Più foto espresse di seguito (←/→ in griglia) fanno un solo ricalcolo dei voti: dipende da tutta la cartella.</summary>
    private async void ProgrammaRicalcoloVoti()
    {
        if (_ricalcoloVotiProgrammato) return;
        _ricalcoloVotiProgrammato = true;
        await Task.Delay(1500); // più foto espresse di seguito (salti veloci) fanno un solo ricalcolo
        _ricalcoloVotiProgrammato = false;
        if (_selectionManager is null) return;
        await RicalcolaVotiAutomaticiInBackgroundAsync();
    }

    /// <summary>Il pannello Persone rilegge tutti i volti dal sidecar: al più una volta ogni due secondi.</summary>
    private async void ProgrammaPannelloPersone()
    {
        if (_pannelloPersoneProgrammato) return;
        _pannelloPersoneProgrammato = true;
        await Task.Delay(2000);
        _pannelloPersoneProgrammato = false;
        if (_selectionManager is null) return;
        AggiornaPannelloPersone();
    }
}
