using Microsoft.Data.Sqlite;
using WFastPic.Core.Metadata;

namespace WFastPic.Mcp;

/// <summary>
/// Indice unico di dove è stata scattata ogni foto (posizioni.db nella cartella dati), per cercare un posto in tutto
/// l'archivio senza rileggere i file. Le foto non vengono mai scritte; le invariate non si rileggono, quindi
/// interrompere e rilanciare riprende da dove era arrivato.
/// </summary>
public static class Posizioni
{
    private static readonly string[] Estensioni = [".jpg", ".jpeg", ".heic", ".heif"];

    private static SqliteConnection Apri()
    {
        var dati = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WFastPic");
        Directory.CreateDirectory(dati);
        var db = new SqliteConnection($"Data Source={Path.Combine(dati, "posizioni.db")}");
        db.Open();
        Esegui(db, "PRAGMA journal_mode=WAL");
        Esegui(db, "CREATE TABLE IF NOT EXISTS foto (percorso TEXT PRIMARY KEY COLLATE NOCASE, modificata INTEGER NOT NULL, " +
                   "dimensione INTEGER NOT NULL, data TEXT NULL, lat REAL NULL, lon REAL NULL)");
        Esegui(db, "CREATE INDEX IF NOT EXISTS foto_luogo ON foto(lat, lon)");
        return db;
    }

    private static void Esegui(SqliteConnection db, string sql)
    {
        using var comando = db.CreateCommand();
        comando.CommandText = sql;
        comando.ExecuteNonQuery();
    }

    /// <summary>«WFastPic.Mcp posizioni &lt;cartella&gt;»</summary>
    public static int Indicizza(string cartella)
    {
        if (!Directory.Exists(cartella)) { Console.Error.WriteLine($"Cartella non trovata: {cartella}"); return 1; }
        using var db = Apri();
        Esegui(db, @"DELETE FROM foto WHERE percorso LIKE '%\.wfastpic\%'");

        var note = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
        using (var leggi = db.CreateCommand())
        {
            leggi.CommandText = "SELECT percorso, modificata, dimensione FROM foto";
            using var r = leggi.ExecuteReader();
            while (r.Read()) note[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2));
        }

        var opzioni = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        int viste = 0, lette = 0, conGps = 0, errori = 0;
        var transazione = db.BeginTransaction();
        foreach (var file in new DirectoryInfo(Path.GetFullPath(cartella)).EnumerateFiles("*", opzioni))
        {
            if (!Estensioni.Contains(file.Extension, StringComparer.OrdinalIgnoreCase)) continue;
            // Le miniature nei sidecar non sono foto.
            if (file.FullName.Contains(@"\.wfastpic\", StringComparison.OrdinalIgnoreCase)) continue;
            viste++;
            var (modificata, dimensione) = (file.LastWriteTimeUtc.Ticks, file.Length);
            if (note.TryGetValue(file.FullName, out var n) && n == (modificata, dimensione)) continue;

            PhotoExifMetadata meta;
            try { meta = PhotoMetadataReader.ReadORilancia(file.FullName); }
            catch (Exception) { errori++; continue; }

            using var scrivi = db.CreateCommand();
            scrivi.Transaction = transazione;
            scrivi.CommandText = "INSERT OR REPLACE INTO foto VALUES ($p, $m, $d, $q, $la, $lo)";
            scrivi.Parameters.AddWithValue("$p", file.FullName);
            scrivi.Parameters.AddWithValue("$m", modificata);
            scrivi.Parameters.AddWithValue("$d", dimensione);
            scrivi.Parameters.AddWithValue("$q", (object?)meta.CaptureDate?.ToString("yyyy-MM-dd HH:mm:ss") ?? DBNull.Value);
            scrivi.Parameters.AddWithValue("$la", (object?)meta.Gps?.Latitude ?? DBNull.Value);
            scrivi.Parameters.AddWithValue("$lo", (object?)meta.Gps?.Longitude ?? DBNull.Value);
            scrivi.ExecuteNonQuery();
            if (meta.Gps is not null) conGps++;

            if (++lette % 500 == 0)
            {
                transazione.Commit();
                transazione.Dispose();
                transazione = db.BeginTransaction();
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {viste} viste, {lette} lette, {conGps} con posizione · {file.DirectoryName}");
            }
        }
        transazione.Commit();
        transazione.Dispose();
        Console.WriteLine($"Finito: {viste} foto, {lette} lette ora, {conGps} con posizione, {errori} non lette.");
        return 0;
    }

    /// <summary>«WFastPic.Mcp vicino &lt;lat&gt; &lt;lon&gt; [metri]»: i giorni e le cartelle con foto scattate lì attorno.</summary>
    public static int Vicino(double lat, double lon, double metri)
    {
        using var db = Apri();
        var dLat = metri / 111_000;
        var dLon = dLat / Math.Cos(lat * Math.PI / 180);
        using var comando = db.CreateCommand();
        comando.CommandText = "SELECT percorso, data, lat, lon FROM foto WHERE lat BETWEEN $a AND $b AND lon BETWEEN $c AND $d";
        comando.Parameters.AddWithValue("$a", lat - dLat);
        comando.Parameters.AddWithValue("$b", lat + dLat);
        comando.Parameters.AddWithValue("$c", lon - dLon);
        comando.Parameters.AddWithValue("$d", lon + dLon);

        var trovate = new List<(string Percorso, string Giorno, double Distanza)>();
        using (var r = comando.ExecuteReader())
            while (r.Read())
            {
                var distanza = LuoghiFrequenti.DistanzaMetri(lat, lon, r.GetDouble(2), r.GetDouble(3));
                if (distanza <= metri)
                    trovate.Add((r.GetString(0), r.IsDBNull(1) ? "senza data" : r.GetString(1)[..10], distanza));
            }

        foreach (var g in trovate.GroupBy(f => (f.Giorno, Cartella: Path.GetDirectoryName(f.Percorso))).OrderBy(g => g.Key.Giorno))
            Console.WriteLine($"{g.Key.Giorno}  {g.Count(),4} foto  {g.Min(f => f.Distanza),4:0} m  {g.Key.Cartella}  (es. {Path.GetFileName(g.First().Percorso)})");
        Console.WriteLine($"Totale: {trovate.Count} foto entro {metri:0} m.");
        return 0;
    }
}
