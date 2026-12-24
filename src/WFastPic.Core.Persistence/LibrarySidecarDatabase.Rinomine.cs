using Microsoft.Data.Sqlite;

namespace WFastPic.Core.Persistence;

public sealed partial class LibrarySidecarDatabase
{
    /// <summary>
    /// Una foto rinominata o spostata (dentro la cartella) da fuori compare come una riga sparita più una nuova.
    /// Prima di cancellare quella sparita si cerca la nuova con stessa dimensione e data del file: se è una sola e
    /// l'utente non le ha ancora dato niente, la riga vecchia (con voto, ricetta, volti, posizione) prende il suo
    /// percorso e la nuova si toglie. Toglie da <paramref name="mancanti"/> le riagganciate e restituisce gli id delle
    /// righe nuove eliminate.
    /// </summary>
    private List<long> RiagganciaRinominate(List<long> mancanti, HashSet<string> presenti, SqliteTransaction transaction)
    {
        var eliminate = new List<long>();
        if (mancanti.Count == 0) return eliminate;

        var daCercare = mancanti.ToHashSet();
        var sparite = new List<(long Id, string Percorso, (long, string) Chiave)>();
        var candidate = new Dictionary<(long, string), List<(long Id, string Percorso)>>();
        using (var leggi = _connection.CreateCommand())
        {
            leggi.Transaction = transaction;
            // «Vergine»: nessun lavoro dell'utente che andrebbe perso togliendo la riga.
            leggi.CommandText = """
                SELECT p.id, p.path_relativo, p.size, p.last_write_utc,
                       p.gps_manuale = 0
                       AND NOT EXISTS (SELECT 1 FROM selection_state s WHERE s.photo_id = p.id AND (s.stato <> 'None' OR s.rating <> 0))
                       AND NOT EXISTS (SELECT 1 FROM edits e WHERE e.photo_id = p.id)
                       AND NOT EXISTS (SELECT 1 FROM volti v WHERE v.photo_id = p.id AND v.persona_id IS NOT NULL)
                FROM photos p;
                """;
            using var r = leggi.ExecuteReader();
            while (r.Read())
            {
                var (id, percorso, chiave) = (r.GetInt64(0), r.GetString(1), (r.GetInt64(2), r.GetString(3)));
                if (daCercare.Contains(id)) sparite.Add((id, percorso, chiave));
                else if (presenti.Contains(percorso) && r.GetInt64(4) != 0)
                {
                    if (!candidate.TryGetValue(chiave, out var elenco)) candidate[chiave] = elenco = [];
                    elenco.Add((id, percorso));
                }
            }
        }

        // Prima chi ha conservato il nome (spostata), poi le rinominate: solo abbinamenti senza ambiguità.
        foreach (var stessoNome in new[] { true, false })
        {
            foreach (var sparita in sparite.ToList())
            {
                if (!candidate.TryGetValue(sparita.Chiave, out var elenco)) continue;
                bool Adatta(string percorso) => stessoNome
                    ? string.Equals(Path.GetFileName(percorso), Path.GetFileName(sparita.Percorso), StringComparison.OrdinalIgnoreCase)
                    : string.Equals(Path.GetExtension(percorso), Path.GetExtension(sparita.Percorso), StringComparison.OrdinalIgnoreCase);
                // La riga di un file rinominato è per forza nata dopo quella che sparisce.
                var nuove = elenco.Where(c => c.Id > sparita.Id && Adatta(c.Percorso)).ToList();
                var concorrenti = sparite.Count(s => s.Chiave == sparita.Chiave && Adatta(s.Percorso));
                if (nuove.Count != 1 || concorrenti != 1) continue;

                using var sposta = _connection.CreateCommand();
                sposta.Transaction = transaction;
                sposta.CommandText = "DELETE FROM photos WHERE id = $nuova; UPDATE photos SET path_relativo = $percorso WHERE id = $vecchia;";
                sposta.Parameters.AddWithValue("$nuova", nuove[0].Id);
                sposta.Parameters.AddWithValue("$percorso", nuove[0].Percorso);
                sposta.Parameters.AddWithValue("$vecchia", sparita.Id);
                sposta.ExecuteNonQuery();

                elenco.Remove(nuove[0]);
                sparite.Remove(sparita);
                mancanti.Remove(sparita.Id);
                eliminate.Add(nuove[0].Id);
            }
        }
        return eliminate;
    }
}
