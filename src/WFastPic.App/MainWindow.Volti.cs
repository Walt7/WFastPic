using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WFastPic.Core.Decoding;
using WFastPic.Core.Library;
using WFastPic.Core.Persistence;
using WFastPic.Core.Persone;
using WFastPic.Core.Processing;
using WFastPic.Core.Selection;
using static WFastPic.Core.Localizzazione.Testi;

namespace WFastPic.App;

/// <summary>
/// Ricerca dei volti in background, come la scansione volti di Picasa: parte solo quando le miniature
/// della griglia sono finite, analizza una foto alla volta e salva il risultato nel sidecar, così alla
/// riapertura non si ripete. Con il viewer aperto si mette in pausa: il ciclo ←/→ non deve mai
/// aspettare un decode in più.
/// Due livelli: con il riconoscimento persone attivo (opzione, chiesta al primo uso) YuNet + SFace
/// danno anche l'impronta per riconoscere chi è; altrimenti solo il rilevatore di Windows, leggero,
/// che basta ai ritagli suggeriti e al filtro "Con volti".
/// </summary>
public partial class MainWindow
{
    private static readonly HttpClient HttpModelli = CreaClientModelli();

    private CancellationTokenSource? _ctsVolti;
    private bool _ricercaVoltiAvviata;
    private bool? _riconoscimentoPersone;

    private static HttpClient CreaClientModelli()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("WFastPic/1.0");
        return http;
    }

    private void FermaRicercaVolti()
    {
        _ctsVolti?.Cancel();
        _ctsVolti = null;
        _ricercaVoltiAvviata = false;
        FermaCorsiaEspressa();
        _priorita.AzzeraRegistro();
    }

    private async void AvviaRicercaVolti()
    {
        if (_ricercaVoltiAvviata) return;
        var manager = _selectionManager;
        if (manager is null) return; // senza cartella aperta il flag resterebbe alzato e non ripartirebbe più
        _ricercaVoltiAvviata = true;

        var cts = new CancellationTokenSource();
        _ctsVolti = cts;
        var token = cts.Token;
        AvviaCorsiaEspressa(); // la foto che si sta guardando non aspetta i cicli

        // Per primi i doppioni: bastano le miniature appena pronte e finiscono in pochi secondi.
        try
        {
            await AnalizzaDoppioniAsync(manager, token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException || token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // Un errore dei doppioni (sidecar di un'altra cartella illeggibile…) non ferma volti e voto.
            StatusText.Text = T("Ricerca dei doppioni interrotta: {0}", ex.Message);
        }

        if (_riconoscimentoPersone is null)
        {
            await ChiediRiconoscimentoPersoneAsync();
            AvviaCorsiaEspressa(); // ora si sa che volti salvare
        }
        if (token.IsCancellationRequested) return;

        try
        {
            if (_riconoscimentoPersone == true && await AssicuraModelliPersoneAsync(token))
            {
                await AvviaAnalisiPersone(manager, token);
            }
            else
            {
                if (token.IsCancellationRequested) return;
                if (_riconoscimentoPersone == true) StatusText.Text = T("Riconoscimento persone non disponibile (modelli non scaricati): solo rilevamento dei volti.");
                await AvviaRilevamentoVoltiWindows(manager, token);
            }

            // Dopo i volti (servono per la nitidezza dei visi): misure per il voto automatico.
            if (!token.IsCancellationRequested) await AnalizzaQualitaAsync(manager, token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException || token.IsCancellationRequested)
        {
            // Cartella cambiata o app chiusa: la ricerca riparte alla prossima apertura.
        }
        catch (Exception ex)
        {
            // async void: un'eccezione qui chiuderebbe l'app. L'analisi riparte alla prossima apertura.
            StatusText.Text = T("Analisi di volti e qualità interrotta: {0}", ex.Message);
        }
    }

    // ---------------------------------------------------------------- domanda al primo uso

    private async Task ChiediRiconoscimentoPersoneAsync()
    {
        var dialogo = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = T("Riconoscere le persone?"),
            PrimaryButtonText = T("Attiva"),
            CloseButtonText = T("Non ora"),
            DefaultButton = ContentDialogButton.Primary,
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
                Text = T(
                    "WFastPic può riconoscere le persone nelle foto, come Picasa: raggruppa i volti simili, " +
                    "tu dai un nome e la ritrova da solo anche nelle altre cartelle.\n\n" +
                    "• Funziona tutto sul PC: nessuna foto esce.\n" +
                    "• Al primo uso scarica due modelli (38 MB) da Hugging Face (OpenCV).\n" +
                    "• Analizza le foto in background, dopo le miniature: con tante foto può richiedere " +
                    "qualche minuto e usare il processore. Si ferma mentre guardi le foto nel viewer.\n\n" +
                    "Puoi cambiare idea quando vuoi dall'interruttore nella sezione Persone a sinistra."),
            },
        };

        try
        {
            _riconoscimentoPersone = await dialogo.ShowAsync() == ContentDialogResult.Primary;
            SalvaImpostazioni();
            RiconoscimentoPersoneSwitch.IsOn = _riconoscimentoPersone == true;
        }
        catch (Exception)
        {
            // Un altro dialogo è già aperto (es. export): si chiederà alla prossima cartella.
        }
    }

    // ---------------------------------------------------------------- modelli

    private async Task<bool> AssicuraModelliPersoneAsync(CancellationToken token)
    {
        var cartella = ModelliPersone.CartellaPredefinita;
        if (ModelliPersone.Presenti(cartella)) return true;

        var progresso = new Progress<(long Scaricati, long Totale)>(p =>
        {
            if (token.IsCancellationRequested || p.Totale == 0) return;
            MiniaturePanel.Visibility = Visibility.Visible;
            MiniatureProgressBar.Maximum = p.Totale;
            MiniatureProgressBar.Value = p.Scaricati;
            MiniatureText.Text = T("Scarico i modelli per le persone · {0} di {1} MB", p.Scaricati / 1_048_576, p.Totale / 1_048_576);
        });

        try
        {
            await Task.Run(() => ModelliPersone.AssicuraAsync(HttpModelli, cartella, progresso, token), token);
            return ModelliPersone.Presenti(cartella);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return false; // offline o download non riuscito: si riproverà alla prossima apertura
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            if (!token.IsCancellationRequested) MiniaturePanel.Visibility = Visibility.Collapsed;
        }
    }

    // ---------------------------------------------------------------- riconoscimento persone

    private Task AvviaAnalisiPersone(SelectionManager manager, CancellationToken token)
    {
        var daAnalizzare = _tutte.Where(f => !f.PersoneAnalizzate).ToList();
        var persone = PersoneNote();
        var dbAnalisi = _db;
        AggiornaPannelloPersone();
        if (daAnalizzare.Count == 0)
        {
            // Tutto già analizzato: i volti ancora senza nome vengono comunque confrontati con le persone note.
            if (dbAnalisi is null) return Task.CompletedTask;
            return Task.Run(() => GestionePersone.Riproponi(dbAnalisi, persone)).ContinueWith(
                _ => DispatcherQueue.TryEnqueue(AggiornaPannelloPersone), TaskScheduler.Default);
        }

        var cronometro = Stopwatch.StartNew();
        return Task.Run(async () =>
        {
            try
            {
                using var analizzatore = new AnalizzatorePersone(ModelliPersone.CartellaPredefinita);
                var coda = new CodaConPriorita<PhotoGridItem>(daAnalizzare, f => f.Id, _priorita, TipoAnalisi.Volti);
                var fatte = 0;
                while (!token.IsCancellationRequested)
                {
                    // Prima la foto corrente e quelle visibili in griglia; con il viewer aperto la corsia espressa fa la corrente.
                    var esito = coda.Prossima(Viewer.IsAperto, out var foto);
                    if (esito == EsitoCoda.Attendi) { await Task.Delay(200); continue; }
                    if (esito == EsitoCoda.Finita || foto is null) break;

                    try
                    {
                        // Nomi dati mentre l'analisi è in corso valgono subito anche per le foto che restano.
                        if (fatte % 5 == 0) persone = PersoneNote();
                        var (bgra, w, h) = await PreviewDecoder.DecodePreviewBgraAsync(foto.PercorsoCompleto, AnalizzatorePersone.LatoAnalisi);
                        var volti = analizzatore.Analizza(bgra, w, h);
                        var daSalvare = await GestionePersone.DaSalvareAsync(volti, persone, (b, lw, lh) => JpegBgra.CodificaAsync(b, lw, lh));

                        if (token.IsCancellationRequested) break;
                        manager.SalvaVoltiPersone(foto.Id, daSalvare);

                        _priorita.Completa(TipoAnalisi.Volti, foto.Id);
                        var completate = ++fatte;
                        DispatcherQueue.TryEnqueue(() =>
                        {
                            if (token.IsCancellationRequested) return;
                            foto.NumeroVolti = daSalvare.Count;
                            foto.PersoneAnalizzate = true;
                            if (Viewer.IsAperto && ReferenceEquals(foto, Viewer.FotoCorrente)) Viewer.AggiornaVoltiFotoCorrente();
                            MostraAvanzamentoVolti(completate, daAnalizzare.Count, cronometro.Elapsed, T("Persone") + " ");
                            // Il pannello si riempie mentre l'analisi va avanti, non solo alla fine.
                            // Con migliaia di foto il pannello si ricostruisce più di rado (ogni giro rilegge tutti i volti dal sidecar).
                            if (completate % Math.Max(25, daAnalizzare.Count / 40) == 0) AggiornaPannelloPersone();
                        });
                    }
                    catch (Exception) when (!token.IsCancellationRequested)
                    {
                        // File illeggibile: si salta, l'analisi continua con la foto dopo.
                        _priorita.Completa(TipoAnalisi.Volti, foto.Id);
                    }
                }
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                // Modelli non caricabili (file danneggiato, runtime mancante): resta il rilevamento di base.
                DispatcherQueue.TryEnqueue(() => StatusText.Text = T("Riconoscimento persone non disponibile su questo PC."));
            }

            // Ultimo giro: volti analizzati prima che un nome fosse dato o prima dell'ultimo aggiornamento.
            if (!token.IsCancellationRequested && dbAnalisi is not null)
            {
                try { await Task.Run(() => GestionePersone.Riproponi(dbAnalisi, PersoneNote())); }
                catch (Exception) when (!token.IsCancellationRequested) { }
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested) return;
                MiniaturePanel.Visibility = Visibility.Collapsed;
                AggiornaPannelloPersone();
            });
        }, token);
    }

    // ---------------------------------------------------------------- solo rilevamento (Windows)

    private Task AvviaRilevamentoVoltiWindows(SelectionManager manager, CancellationToken token)
    {
        if (!RilevatoreVolti.Disponibile) return Task.CompletedTask;
        var daAnalizzare = _tutte.Where(f => f.NumeroVolti is null).ToList();
        if (daAnalizzare.Count == 0) return Task.CompletedTask;

        var cronometro = Stopwatch.StartNew();
        return Task.Run(async () =>
        {
            var coda = new CodaConPriorita<PhotoGridItem>(daAnalizzare, f => f.Id, _priorita, TipoAnalisi.Volti);
            var fatte = 0;
            while (!token.IsCancellationRequested)
            {
                var esito = coda.Prossima(Viewer.IsAperto, out var foto);
                if (esito == EsitoCoda.Attendi) { await Task.Delay(200); continue; }
                if (esito == EsitoCoda.Finita || foto is null) break;

                try
                {
                    var (bgra, w, h) = await PreviewDecoder.DecodePreviewBgraAsync(foto.PercorsoCompleto, RilevatoreVolti.LatoAnalisi);
                    var volti = await RilevatoreVolti.RilevaAsync(bgra, w, h, token);
                    if (token.IsCancellationRequested) break;

                    manager.SalvaVolti(foto.Id, volti);
                    _priorita.Completa(TipoAnalisi.Volti, foto.Id);
                    var completate = ++fatte;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        foto.NumeroVolti = volti.Count;
                        MostraAvanzamentoVolti(completate, daAnalizzare.Count, cronometro.Elapsed, T("Volti") + " ");
                    });
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    // File illeggibile: si salta, la ricerca continua con la foto dopo.
                    _priorita.Completa(TipoAnalisi.Volti, foto.Id);
                }
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested) MiniaturePanel.Visibility = Visibility.Collapsed;
            });
        }, token);
    }

    /// <summary>Stessa barra in basso delle miniature: "Persone 120 di 1300 · circa 2 min rimanenti".</summary>
    private void MostraAvanzamentoVolti(int completate, int totale, TimeSpan trascorso, string etichetta)
    {
        // Le miniature hanno la precedenza sulla barra (es. riapertura veloce della stessa cartella).
        if (_miniatureCompletate < _miniatureTotali) return;

        if (completate >= totale)
        {
            MiniaturePanel.Visibility = Visibility.Collapsed;
            return;
        }

        MiniaturePanel.Visibility = Visibility.Visible;
        MiniatureProgressBar.IsIndeterminate = false;
        MiniatureProgressBar.Maximum = totale;
        MiniatureProgressBar.Value = completate;
        MiniatureText.Text = etichetta + StimaAvanzamento.Descrivi(completate, totale, trascorso);
    }
}
