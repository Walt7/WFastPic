using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using WFastPic.Core.Decoding;

namespace WFastPic.App;

/// <summary>
/// Genera le thumbnail L1 in background senza mai bloccare il thread UI. Cache su disco
/// (.wfastpic/thumbcache/{id}-{size}-{ticks}.jpg) così le riaperture successive della cartella non
/// ripagano il costo di estrazione. Concorrenza limitata per non saturare I/O su cartelle da centinaia di file.
///
/// Due lavori distinti, perché con decine di migliaia di foto non si può tenere tutto in memoria:
/// <list type="bullet">
/// <item><b>Riempimento della cache su disco</b> (coda in background, per tutte le foto): serve alle analisi che
/// seguono (doppioni, volti) e alla mappa; per le foto già in cache costa solo un controllo di esistenza del file.</item>
/// <item><b>Immagine in memoria</b> (<see cref="Priorita"/>): solo per le foto richieste dalla griglia (celle realizzate)
/// e dal viewer, e passano davanti alla coda. Le richieste sono tenute in ordine di uso recente (LRU) e, oltre
/// <see cref="MassimoInMemoria"/>, le più vecchie tornano al segnaposto: restano su disco e si ricaricano
/// quando la cella ricompare, quindi la memoria non cresce con la dimensione della cartella.</item>
/// </list>
/// Nelle cartelle piccole (non oltre <see cref="MassimoInMemoria"/> foto) il comportamento è quello di sempre:
/// tutte le miniature si caricano in background.
/// </summary>
public sealed class ThumbnailCacheLoader
{
    private const int MaxParallelismo = 4;

    /// <summary>Quante miniature restano decodificate in memoria (a 160 px circa 80 KB l'una: qualche centinaio di MB al massimo).</summary>
    public const int MassimoInMemoria = 2500;

    private static readonly TimeSpan EtaMinimaTemporaneiOrfani = TimeSpan.FromMinutes(5);

    private readonly string _cartellaCache;
    private readonly DispatcherQueue _dispatcher;
    private readonly ConcurrentQueue<PhotoGridItem> _coda = new();
    // LIFO: con uno scroll veloce le ultime celle comparse sono quelle che l'utente sta guardando.
    private readonly ConcurrentStack<PhotoGridItem> _prioritarie = new();
    // Foto con la cache su disco già garantita (pronta o generata): contano una volta sola nell'avanzamento.
    private readonly ConcurrentDictionary<long, byte> _cacheFatta = new();
    // Foto di cui la griglia o il viewer vogliono l'immagine, e richieste già in attesa (per non accodarle due volte).
    private readonly ConcurrentDictionary<long, byte> _volute = new();
    private readonly ConcurrentDictionary<long, byte> _inAttesa = new();
    private CancellationTokenSource _cts = new();
    private int _totale;
    private int _completate;
    private int _lavoratori;

    // Ordine di uso recente delle immagini in memoria: solo thread UI.
    private readonly LinkedList<PhotoGridItem> _lru = new();
    private readonly Dictionary<long, LinkedListNode<PhotoGridItem>> _nodiLru = new();

    /// <summary>Notifica (completate, totale) ad ogni thumbnail caricata/generata, per mostrare una percentuale in UI.</summary>
    public event Action<int, int>? ProgressoCambiato;

    public ThumbnailCacheLoader(string cartellaFoto, DispatcherQueue dispatcher)
    {
        _cartellaCache = Path.Combine(cartellaFoto, ".wfastpic", "thumbcache");
        Directory.CreateDirectory(_cartellaCache);
        _dispatcher = dispatcher;
    }

    /// <summary>Ferma il caricamento precedente (es. cambio cartella) e avvia la nuova coda.</summary>
    public void AvviaCaricamento(IReadOnlyList<PhotoGridItem> foto)
    {
        _cts.Cancel();
        _cts = new CancellationTokenSource();

        _coda.Clear();
        _prioritarie.Clear();
        _cacheFatta.Clear();
        _volute.Clear();
        _inAttesa.Clear();
        _totale = 0;
        _completate = 0;
        Aggiungi(foto);
    }

    /// <summary>Aggiunge foto alla coda in background (scoperte mentre la cartella è ancora in lettura).</summary>
    public void Aggiungi(IReadOnlyList<PhotoGridItem> foto)
    {
        if (foto.Count == 0) return;
        Interlocked.Add(ref _totale, foto.Count);
        foreach (var item in foto) _coda.Enqueue(item);
        AvviaLavoratori();
    }

    /// <summary>
    /// La foto è comparsa in una cella (o nel filmstrip): se manca la sua immagine passa in testa alla coda; se c'è già
    /// si segna come usata da poco. Da chiamare dal thread UI.
    /// </summary>
    public void Priorita(PhotoGridItem item)
    {
        _volute[item.Id] = 0;
        if (item.Thumbnail is not null)
        {
            ToccaLru(item);
            return;
        }

        if (!_inAttesa.TryAdd(item.Id, 0)) return;
        _prioritarie.Push(item);
        AvviaLavoratori();
    }

    /// <summary>Annulla il lavoro ancora in coda quando la cartella non è più attiva.</summary>
    public void Annulla() => _cts.Cancel();

    private void AvviaLavoratori()
    {
        var token = _cts.Token;
        while (true)
        {
            var attuali = Volatile.Read(ref _lavoratori);
            if (attuali >= MaxParallelismo) return;
            if (Interlocked.CompareExchange(ref _lavoratori, attuali + 1, attuali) != attuali) continue;
            _ = Task.Run(() => WorkerAsync(token));
        }
    }

    private bool ProssimaFoto([NotNullWhen(true)] out PhotoGridItem? item, out bool richiesta)
    {
        if (_prioritarie.TryPop(out item))
        {
            richiesta = true;
            return true;
        }

        while (_coda.TryDequeue(out item))
        {
            // Già fatta dalla via prioritaria: non si ripete.
            if (!_cacheFatta.ContainsKey(item.Id))
            {
                richiesta = false;
                return true;
            }
        }

        richiesta = false;
        return false;
    }

    private async Task WorkerAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && ProssimaFoto(out var item, out var richiesta))
            {
                try
                {
                    // Cartelle piccole: tutte le immagini si caricano come sempre. Grandi: solo quelle richieste.
                    var voglioImmagine = richiesta || _volute.ContainsKey(item.Id) || Volatile.Read(ref _totale) <= MassimoInMemoria;
                    var bytes = await CaricaOGeneraAsync(item, voglioImmagine, token);

                    // La richiesta può essere arrivata mentre si generava: la cache c'è, le immagini si rileggono al volo.
                    if (bytes is null && !token.IsCancellationRequested && _volute.ContainsKey(item.Id) && item.Thumbnail is null)
                        bytes = await CaricaOGeneraAsync(item, true, token);

                    if (bytes is not null && !token.IsCancellationRequested) MostraInGriglia(item, bytes, token);
                }
                catch
                {
                    // Un file HEIC corrotto/non leggibile non deve fermare la coda: si salta e basta.
                }
                finally
                {
                    _inAttesa.TryRemove(item.Id, out _);
                    if (_cacheFatta.TryAdd(item.Id, 0)) SegnaCompletata(token);
                }
            }
        }
        finally
        {
            Interlocked.Decrement(ref _lavoratori);
            // Una richiesta arrivata mentre l'ultimo lavoratore usciva non deve restare senza nessuno che la serva.
            // Il token da guardare è quello attuale: dopo un cambio cartella i vecchi lavoratori escono e lasciano il posto ai nuovi.
            if (!_cts.IsCancellationRequested && (!_prioritarie.IsEmpty || !_coda.IsEmpty)) AvviaLavoratori();
        }
    }

    private void SegnaCompletata(CancellationToken token)
    {
        var completate = Interlocked.Increment(ref _completate);
        var totale = Volatile.Read(ref _totale);
        // Un evento ogni tanto, non uno per foto: con 20.000 foto il dispatcher non deve fare altro.
        if (token.IsCancellationRequested || (completate % 25 != 0 && completate < totale)) return;
        _dispatcher.TryEnqueue(() =>
        {
            if (!token.IsCancellationRequested) ProgressoCambiato?.Invoke(completate, Volatile.Read(ref _totale));
        });
    }

    private void MostraInGriglia(PhotoGridItem item, byte[] bytes, CancellationToken token)
    {
        _dispatcher.TryEnqueue(async () =>
        {
            if (token.IsCancellationRequested) return;
            try
            {
                var bitmap = new BitmapImage();
                using var stream = new MemoryStream(bytes).AsRandomAccessStream();
                await bitmap.SetSourceAsync(stream);
                if (token.IsCancellationRequested) return;
                item.Thumbnail = bitmap;
                ToccaLru(item);
            }
            catch
            {
                // Bytes non decodificabili: la cella resta col placeholder, la griglia non si ferma.
            }
        });
    }

    /// <summary>Segna l'immagine come usata adesso e libera le più vecchie oltre il limite.</summary>
    private void ToccaLru(PhotoGridItem item)
    {
        if (_nodiLru.TryGetValue(item.Id, out var nodo))
        {
            _lru.Remove(nodo);
            _lru.AddFirst(nodo);
        }
        else
        {
            _nodiLru[item.Id] = _lru.AddFirst(item);
        }

        while (_lru.Count > MassimoInMemoria && _lru.Last is { } ultimo)
        {
            _lru.RemoveLast();
            _nodiLru.Remove(ultimo.Value.Id);
            _volute.TryRemove(ultimo.Value.Id, out _);
            ultimo.Value.Thumbnail = null; // su disco resta: tornerà quando la cella ricompare
        }
    }

    /// <summary>Usato anche dalla mappa, che mostra le miniature già in cache dentro i segnaposto.</summary>
    // "-o" per i JPEG: la miniatura ora segue l'orientamento EXIF, quelle fatte prima (storte) si rifanno.
    internal static string NomeFileCache(PhotoGridItem item) =>
        $"{item.Id}-{item.FileSize}-{item.LastWriteUtc.Ticks}{(EJpeg(item.PathRelativo) ? "-o" : "")}.jpg";

    private static bool EJpeg(string percorso) =>
        Path.GetExtension(percorso).ToLowerInvariant() is ".jpg" or ".jpeg";

    /// <summary>
    /// Restituisce i byte della miniatura solo se <paramref name="serveImmagine"/>; altrimenti si limita a garantire che
    /// la cache su disco esista (per le foto già in cache non legge nemmeno il file) e restituisce null.
    /// </summary>
    private async Task<byte[]?> CaricaOGeneraAsync(PhotoGridItem item, bool serveImmagine, CancellationToken token)
    {
        var percorsoCache = Path.Combine(_cartellaCache, NomeFileCache(item));
        if (File.Exists(percorsoCache))
        {
            if (!serveImmagine) return null;
            var dallaCache = await File.ReadAllBytesAsync(percorsoCache, token);
            if (IsJpegCompleto(dallaCache)) return dallaCache;
            // File troncato (es. crash a metà scrittura in versioni precedenti): si rigenera.
        }

        var bytes = await ThumbnailExtractor.ExtractAsJpegAsync(item.PercorsoCompleto);
        if (bytes is not null)
        {
            // Scrittura atomica: un crash a metà lascia solo un .tmp, mai un .jpg troncato.
            var temporaneo = $"{percorsoCache}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllBytesAsync(temporaneo, bytes, token);
            try
            {
                File.Move(temporaneo, percorsoCache, overwrite: true);
            }
            catch (IOException)
            {
                // Un altro lavoratore stava scrivendo o leggendo la stessa miniatura: il file buono c'è già.
                try { File.Delete(temporaneo); } catch (IOException) { }
            }
        }

        return serveImmagine ? bytes : null;
    }

    private static bool IsJpegCompleto(byte[] bytes) =>
        bytes.Length >= 4
        && bytes[0] == 0xFF && bytes[1] == 0xD8
        && bytes[^2] == 0xFF && bytes[^1] == 0xD9;

    /// <summary>
    /// Elimina le thumbnail di foto modificate/rimosse (la chiave include size e data modifica, quindi
    /// ogni modifica lascerebbe un file orfano) e i .tmp rimasti da scritture interrotte. Da chiamare a
    /// elenco completo (a fine lettura della cartella), mai a metà: le foto non ancora scoperte sembrerebbero orfane.
    /// </summary>
    public void PulisciCacheObsoleta(IEnumerable<PhotoGridItem> foto)
    {
        var nomiValidi = foto.Select(NomeFileCache).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _ = Task.Run(() => PulisciCacheObsoleta(nomiValidi));
    }

    private void PulisciCacheObsoleta(HashSet<string> nomiValidi)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_cartellaCache))
            {
                var nome = Path.GetFileName(file);
                var obsoleto = nome.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                    ? DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > EtaMinimaTemporaneiOrfani
                    : !nomiValidi.Contains(nome);

                if (!obsoleto) continue;
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
