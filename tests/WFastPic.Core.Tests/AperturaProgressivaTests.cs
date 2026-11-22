using WFastPic.Core.Library;
using WFastPic.Core.Persistence;
using Xunit;

namespace WFastPic.Core.Tests;

/// <summary>Apertura «un poco alla volta» delle cartelle molto grandi: scansione a blocchi, annullamento, lotti di query.</summary>
public class AperturaProgressivaTests : IDisposable
{
    private readonly string _cartella = Directory.CreateTempSubdirectory("wfastpic-progressiva-").FullName;

    public void Dispose() => Directory.Delete(_cartella, recursive: true);

    private void CreaFile(int quanti, string sotto = "")
    {
        var cartella = Path.Combine(_cartella, sotto);
        Directory.CreateDirectory(cartella);
        for (var i = 0; i < quanti; i++) File.WriteAllBytes(Path.Combine(cartella, $"IMG_{i:D5}.jpg"), [1, 2, 3]);
    }

    private static ScannedPhoto Foto(string nome, DateTime? scatto = null, long size = 100) =>
        new(new PhotoIdentity(nome, size, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)), scatto);

    // ---------------------------------------------------------------- scansione a blocchi

    [Fact]
    public void ScanInBlocchi_divide_in_blocchi_e_rende_le_stesse_foto_della_scansione_completa()
    {
        CreaFile(23);
        CreaFile(9, "Giorno 2");

        var blocchi = FolderScanner.ScanInBlocchi(_cartella, dimensioneBlocco: 10).ToList();

        Assert.Equal([10, 10, 10, 2], blocchi.Select(b => b.Count));
        var inBlocchi = blocchi.SelectMany(b => b).Select(f => f.Identity.PathRelativo).ToList();
        var completa = FolderScanner.Scan(_cartella).Select(f => f.Identity.PathRelativo).ToList();
        Assert.Equal(completa, inBlocchi); // stesso ordine, stesso contenuto
        Assert.Equal(32, inBlocchi.Distinct().Count());
    }

    [Fact]
    public void ScanInBlocchi_e_pigra_non_legge_i_blocchi_che_nessuno_chiede()
    {
        CreaFile(50);
        var lette = 0;
        ScannedPhoto? Noto(PhotoIdentity i) { lette++; return new ScannedPhoto(i, null); }

        using var enumeratore = FolderScanner.ScanInBlocchi(_cartella, 10, Noto).GetEnumerator();
        Assert.True(enumeratore.MoveNext());

        Assert.Equal(10, lette); // un blocco, non 50 file
    }

    [Fact]
    public void ScanInBlocchi_senza_foto_non_da_blocchi_vuoti()
    {
        Assert.Empty(FolderScanner.ScanInBlocchi(_cartella));
    }

    [Fact]
    public async Task ScanInBlocchiAsync_si_ferma_quando_viene_annullata()
    {
        CreaFile(100);
        using var cts = new CancellationTokenSource();
        var ricevuti = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var blocco in FolderScanner.ScanInBlocchiAsync(_cartella, 10, token: cts.Token))
            {
                ricevuti += blocco.Count;
                cts.Cancel(); // «apro un'altra cartella» dopo il primo blocco
            }
        });

        Assert.Equal(10, ricevuti);
    }

    [Fact]
    public async Task ScanInBlocchiAsync_con_token_gia_annullato_non_legge_niente()
    {
        CreaFile(10);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in FolderScanner.ScanInBlocchiAsync(_cartella, 5, token: cts.Token)) { }
        });
    }

    [Fact]
    public void ScanInBlocchi_riporta_le_cartelle_non_lette_solo_a_fine_enumerazione()
    {
        CreaFile(3);
        var nonLette = new List<string>();
        var blocchi = FolderScanner.ScanInBlocchi(_cartella, 2, cartelleNonLette: nonLette).ToList();
        Assert.Equal(2, blocchi.Count);
        Assert.Empty(nonLette); // tutte leggibili
    }

    [Fact]
    public void ScanInBlocchi_usa_i_metadati_noti_e_salta_la_lettura_dei_file()
    {
        CreaFile(5);
        var data = new DateTime(2020, 5, 6, 7, 8, 9);
        var blocchi = FolderScanner.ScanInBlocchi(_cartella, 100, giaNote: i => new ScannedPhoto(i, data)).ToList();
        Assert.All(blocchi.SelectMany(b => b), f => Assert.Equal(data, f.CaptureDate));
    }

    // ---------------------------------------------------------------- catalogo a blocchi

    [Fact]
    public void SyncBlocco_inserisce_aggiorna_e_non_toglie_mai()
    {
        using var db = LibrarySidecarDatabase.OpenOrCreate(_cartella);

        var primo = db.SyncBlocco([Foto("a.jpg"), Foto("b.jpg")]);
        Assert.Equal(new SyncResult(2, 0, 0), primo);

        // Secondo blocco: una nuova, una invariata, una cambiata di dimensione.
        var secondo = db.SyncBlocco([Foto("b.jpg"), Foto("c.jpg"), Foto("a.jpg", size: 999)], out var toccati);
        Assert.Equal(new SyncResult(1, 1, 1), secondo);
        Assert.Equal(["c.jpg", "a.jpg"], toccati);

        // Un blocco che non cita a.jpg non la toglie: le mancanti si tolgono solo a fine scansione.
        db.SyncBlocco([Foto("d.jpg")]);
        Assert.Equal(["a.jpg", "b.jpg", "c.jpg", "d.jpg"], db.GetAllPhotos().Select(p => p.PathRelativo).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SyncBlocco_non_cambia_selezione_e_voto_delle_foto_gia_note()
    {
        using var db = LibrarySidecarDatabase.OpenOrCreate(_cartella);
        db.SyncBlocco([Foto("a.jpg")]);
        var id = db.GetAllPhotos().Single().Id;
        db.UpdateStato(id, "Selected");
        db.UpdateRating(id, 4);

        db.SyncBlocco([Foto("a.jpg")]);

        var foto = db.GetAllPhotos().Single();
        Assert.Equal((id, "Selected", 4), (foto.Id, foto.Stato, foto.Rating));
    }

    [Fact]
    public void SyncBlocco_con_blocchi_oltre_il_lotto_di_query_funziona_come_SyncScan()
    {
        // Più del lotto di query (400 percorsi) per blocco: la ricerca delle righe note va a pezzi.
        var scansionate = Enumerable.Range(0, LibrarySidecarDatabase.DimensioneLottoQuery * 2 + 37)
            .Select(i => Foto($"Giorno {i % 5}\\IMG_{i:D5}.jpg", new DateTime(2026, 1, 1).AddMinutes(i)))
            .ToList();

        using var a = LibrarySidecarDatabase.OpenOrCreate(_cartella);
        Assert.Equal(new SyncResult(scansionate.Count, 0, 0), a.SyncBlocco(scansionate));
        Assert.Equal(new SyncResult(0, 0, scansionate.Count), a.SyncBlocco(scansionate));
        Assert.Equal(scansionate.Count, a.GetAllPhotos().Count);
    }

    [Fact]
    public void RimuoviMancanti_toglie_solo_quelle_non_presenti_e_rispetta_le_cartelle_non_lette()
    {
        using var db = LibrarySidecarDatabase.OpenOrCreate(_cartella);
        db.SyncBlocco([Foto("a.jpg"), Foto("b.jpg"), Foto("Rete\\c.jpg"), Foto("Rete\\d.jpg")]);
        var ids = db.GetAllPhotos().ToDictionary(p => p.PathRelativo, p => p.Id);

        var tolti = db.RimuoviMancanti(new HashSet<string>(["a.jpg"], StringComparer.OrdinalIgnoreCase), ["Rete"]);

        Assert.Equal([ids["b.jpg"]], tolti); // c e d stanno in una cartella che non si è potuta leggere: restano
        Assert.Equal(["Rete\\c.jpg", "Rete\\d.jpg", "a.jpg"], db.GetAllPhotos().Select(p => p.PathRelativo).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void GetPhotosByPath_legge_a_lotti_e_ignora_i_percorsi_sconosciuti()
    {
        using var db = LibrarySidecarDatabase.OpenOrCreate(_cartella);
        var tutte = Enumerable.Range(0, 1000).Select(i => Foto($"IMG_{i:D4}.jpg", new DateTime(2026, 1, 1).AddSeconds(i))).ToList();
        db.SyncBlocco(tutte);

        var richieste = tutte.Select(f => f.Identity.PathRelativo).Where((_, i) => i % 3 == 0).Append("non-esiste.jpg").ToList();
        var lette = db.GetPhotosByPath(richieste);

        Assert.Equal(334, lette.Count);
        Assert.DoesNotContain(lette, p => p.PathRelativo == "non-esiste.jpg");
        Assert.Empty(db.GetPhotosByPath([]));
    }

    [Fact]
    public async Task Scansione_a_blocchi_poi_rimozione_da_lo_stesso_catalogo_di_SyncScan()
    {
        CreaFile(45);
        CreaFile(5, "Sotto");
        using var progressivo = LibrarySidecarDatabase.OpenOrCreate(_cartella);

        var presenti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var blocco in FolderScanner.ScanInBlocchiAsync(_cartella, 12))
        {
            foreach (var f in blocco) presenti.Add(f.Identity.PathRelativo);
            progressivo.SyncBlocco(blocco);
        }
        progressivo.RimuoviMancanti(presenti);

        var altra = Directory.CreateTempSubdirectory("wfastpic-progressiva2-").FullName;
        try
        {
            using var classico = LibrarySidecarDatabase.OpenOrCreate(altra);
            classico.SyncScan(FolderScanner.Scan(_cartella));
            Assert.Equal(
                classico.GetAllPhotos().Select(p => (p.PathRelativo, p.Size)),
                progressivo.GetAllPhotos().Select(p => (p.PathRelativo, p.Size)));
        }
        finally
        {
            Directory.Delete(altra, recursive: true);
        }
    }

    // ---------------------------------------------------------------- doppioni: stesso risultato, senza il confronto di tutte con tutte

    [Fact]
    public void Raggruppa_con_confronto_a_fette_da_gli_stessi_gruppi_del_confronto_completo()
    {
        var casuale = new Random(42);
        var foto = new List<FotoPerDoppioni>();
        for (var i = 0; i < 1500; i++)
        {
            var impronta = (ulong)casuale.NextInt64();
            var data = new DateTime(2026, 1, 1).AddMinutes(i);
            foto.Add(new FotoPerDoppioni(i + 1, 1000, data, impronta, 1.5));
            // Un terzo ha una copia con qualche bit diverso (entro e oltre la soglia).
            if (i % 3 != 0) continue;
            var bitDiversi = casuale.Next(0, RicercaDoppioni.DistanzaMassima + 3);
            var copia = impronta;
            foreach (var bit in Enumerable.Range(0, 64).OrderBy(_ => casuale.Next()).Take(bitDiversi)) copia ^= 1UL << bit;
            foto.Add(new FotoPerDoppioni(10_000 + i, 1000, data, copia, 1.5));
        }

        var attesi = Naive(foto);
        var gruppi = RicercaDoppioni.Raggruppa(foto, [])
            .Select(g => string.Join(",", g.Foto.Order()))
            .Order()
            .ToList();

        Assert.NotEmpty(gruppi);
        Assert.Equal(attesi, gruppi);
    }

    // Il confronto di tutte con tutte, come prima: il riferimento da eguagliare.
    private static List<string> Naive(List<FotoPerDoppioni> foto)
    {
        var padre = Enumerable.Range(0, foto.Count).ToArray();
        int Radice(int i) { while (padre[i] != i) i = padre[i] = padre[padre[i]]; return i; }
        for (var a = 0; a < foto.Count; a++)
            for (var b = a + 1; b < foto.Count; b++)
                if (RicercaDoppioni.QuasiUguali(foto[a], foto[b])) padre[Radice(a)] = Radice(b);

        return Enumerable.Range(0, foto.Count).GroupBy(Radice).Where(g => g.Count() > 1)
            .Select(g => string.Join(",", g.Select(i => foto[i].Id).Order()))
            .Order()
            .ToList();
    }
}
