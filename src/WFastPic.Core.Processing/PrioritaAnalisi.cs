namespace WFastPic.Core.Processing;

/// <summary>Le analisi per-foto che si possono fare in anticipo su ciò che l'utente sta guardando.</summary>
public enum TipoAnalisi
{
    Impronta,
    Volti,
    Qualita,
}

/// <summary>
/// "Priorità di attenzione": cosa sta guardando l'utente. Tre livelli, dal più urgente:
/// <list type="number">
/// <item>la foto <b>corrente</b> (aperta nel viewer o selezionata in griglia): ha una corsia espressa, cioè un lavoro
/// dedicato che parte appena la foto è ferma da <see cref="AttesaCorrente"/> e non aspetta i cicli in corso;</item>
/// <item>le foto <b>visibili</b> in griglia (assestate con debounce di <see cref="AttesaVisibili"/> durante lo scroll);</item>
/// <item>il resto, nell'ordine di sempre (<see cref="CodaConPriorita{T}"/>).</item>
/// </list>
/// Tiene anche il registro delle analisi già prese in carico o fatte, così corsia espressa e cicli in background non
/// duplicano lavoro. Sicura da usare da più thread. L'orologio è iniettabile per i test.
/// </summary>
public sealed class PrioritaAnalisi
{
    public static readonly TimeSpan AttesaVisibili = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan AttesaCorrente = TimeSpan.FromMilliseconds(250);

    private enum Stato : byte { InCorso, Fatta }

    private readonly object _lock = new();
    private readonly TimeProvider _orologio;
    private readonly HashSet<long> _visibiliGrezze = [];
    private readonly Dictionary<(TipoAnalisi, long), Stato> _registro = new();
    private long[] _visibiliPubblicate = [];
    private long _ultimaModificaVisibili;
    private bool _visibiliSporche;
    private long? _corrente;
    private long _correnteDal;
    private int _generazioneCorrente;
    private long[] _vicine = [];

    public PrioritaAnalisi(TimeProvider? orologio = null) => _orologio = orologio ?? TimeProvider.System;

    /// <summary>Cambia ogni volta che cambia la foto corrente (serve a scartare lavori ormai vecchi).</summary>
    public int GenerazioneCorrente
    {
        get { lock (_lock) return _generazioneCorrente; }
    }

    public long? Corrente
    {
        get { lock (_lock) return _corrente; }
    }

    /// <summary>La foto corrente è cambiata (viewer, selezione in griglia). Null: nessuna.</summary>
    public void ImpostaCorrente(long? id, IEnumerable<long>? vicine = null)
    {
        lock (_lock)
        {
            if (_corrente == id)
            {
                if (vicine is not null) _vicine = vicine.ToArray();
                return;
            }

            _corrente = id;
            _correnteDal = _orologio.GetTimestamp();
            _generazioneCorrente++;
            _vicine = vicine?.ToArray() ?? [];
        }
    }

    /// <summary>La corrente è ferma da abbastanza tempo da meritare il lavoro dedicato (niente analisi durante ←/→ veloci).</summary>
    public bool CorrenteStabile(out long id, TimeSpan? attesa = null)
    {
        lock (_lock)
        {
            id = _corrente ?? 0;
            return _corrente is not null
                && _orologio.GetElapsedTime(_correnteDal) >= (attesa ?? AttesaCorrente);
        }
    }

    /// <summary>Una cella è comparsa (o sparita) in griglia: l'elenco dei visibili si assesta dopo <see cref="AttesaVisibili"/>.</summary>
    public void SegnaVisibile(long id, bool visibile)
    {
        lock (_lock)
        {
            if (!(visibile ? _visibiliGrezze.Add(id) : _visibiliGrezze.Remove(id))) return;
            _ultimaModificaVisibili = _orologio.GetTimestamp();
            _visibiliSporche = true;
        }
    }

    /// <summary>Ricomincia da zero (cartella cambiata): niente visibili, niente corrente, niente registro.</summary>
    public void Azzera()
    {
        lock (_lock)
        {
            _visibiliGrezze.Clear();
            _visibiliPubblicate = [];
            _visibiliSporche = false;
            _registro.Clear();
            _corrente = null;
            _vicine = [];
            _generazioneCorrente++;
        }
    }

    /// <summary>Svuota solo il registro (analisi fermate o rifatte da capo), tenendo corrente e visibili.</summary>
    public void AzzeraRegistro()
    {
        lock (_lock) _registro.Clear();
    }

    /// <summary>
    /// Ordine delle foto da analizzare "prima": corrente, vicine (±N nel filmstrip) e visibili. I visibili sono quelli
    /// assestati (fermi da <see cref="AttesaVisibili"/>); finché la griglia scorre restano gli ultimi noti.
    /// </summary>
    public IReadOnlyList<long> Urgenti()
    {
        lock (_lock)
        {
            if (_visibiliSporche && _orologio.GetElapsedTime(_ultimaModificaVisibili) >= AttesaVisibili)
            {
                _visibiliPubblicate = [.. _visibiliGrezze];
                _visibiliSporche = false;
            }

            var risultato = new List<long>(_visibiliPubblicate.Length + _vicine.Length + 1);
            if (_corrente is { } c) risultato.Add(c);
            risultato.AddRange(_vicine);
            risultato.AddRange(_visibiliPubblicate);
            return risultato;
        }
    }

    // ---------------------------------------------------------------- registro del lavoro

    /// <summary>Prende in carico l'analisi: false se è già in corso o fatta (da un altro lavoratore).</summary>
    public bool TryRiserva(TipoAnalisi tipo, long id)
    {
        lock (_lock) return _registro.TryAdd((tipo, id), Stato.InCorso);
    }

    /// <summary>Finita con successo: non va più rifatta.</summary>
    public void Completa(TipoAnalisi tipo, long id)
    {
        lock (_lock) _registro[(tipo, id)] = Stato.Fatta;
    }

    /// <summary>Interrotta o fallita: torna disponibile per i cicli in background.</summary>
    public void Rilascia(TipoAnalisi tipo, long id)
    {
        lock (_lock)
        {
            if (_registro.TryGetValue((tipo, id), out var s) && s == Stato.InCorso) _registro.Remove((tipo, id));
        }
    }

    public bool InCarico(TipoAnalisi tipo, long id)
    {
        lock (_lock) return _registro.ContainsKey((tipo, id));
    }

    /// <summary>Presa in carico da qualcuno e non ancora finita.</summary>
    public bool InCorso(TipoAnalisi tipo, long id)
    {
        lock (_lock) return _registro.TryGetValue((tipo, id), out var s) && s == Stato.InCorso;
    }
}

public enum EsitoCoda
{
    /// <summary>C'è una foto da analizzare.</summary>
    Foto,

    /// <summary>Niente da fare ora (viewer aperto, o la corsia espressa sta finendo una foto): riprovare tra poco.</summary>
    Attendi,

    /// <summary>Tutto fatto.</summary>
    Finita,
}

/// <summary>
/// Elenco di foto da analizzare, nell'ordine di catalogo, con le urgenti (<see cref="PrioritaAnalisi.Urgenti"/>) che
/// passano davanti. Ogni foto esce una volta sola e solo se nessun altro (la corsia espressa) l'ha già presa. Pensata
/// per un solo consumatore (il ciclo dell'analisi).
/// </summary>
public sealed class CodaConPriorita<T>
{
    private enum Voce : byte { DaFare, Presa, Altrove }

    private readonly IReadOnlyList<T> _elementi;
    private readonly long[] _ids;
    private readonly Dictionary<long, int> _indice = new();
    private readonly Voce[] _voci;
    private readonly PrioritaAnalisi _priorita;
    private readonly TipoAnalisi _tipo;
    private int _cursore;

    public CodaConPriorita(IReadOnlyList<T> elementi, Func<T, long> id, PrioritaAnalisi priorita, TipoAnalisi tipo)
    {
        _elementi = elementi;
        _priorita = priorita;
        _tipo = tipo;
        _voci = new Voce[elementi.Count];
        _ids = new long[elementi.Count];
        for (var i = 0; i < elementi.Count; i++)
        {
            _ids[i] = id(elementi[i]);
            _indice.TryAdd(_ids[i], i);
        }
    }

    public int Totale => _elementi.Count;

    /// <summary>Foto uscite da questa coda (non quelle fatte altrove): per l'avanzamento.</summary>
    public int Uscite { get; private set; }

    /// <summary>
    /// La prossima foto. Con <paramref name="inPausa"/> (viewer aperto) non esce niente: la foto aperta la fa la
    /// corsia espressa e il ciclo non deve rubare CPU a ←/→.
    /// </summary>
    public EsitoCoda Prossima(bool inPausa, out T? foto)
    {
        foto = default;
        if (inPausa) return EsitoCoda.Attendi;

        foreach (var id in _priorita.Urgenti())
        {
            if (_indice.TryGetValue(id, out var i) && _voci[i] == Voce.DaFare && Prendi(i, out foto)) return EsitoCoda.Foto;
        }

        while (_cursore < _elementi.Count)
        {
            var i = _cursore++;
            if (_voci[i] == Voce.DaFare && Prendi(i, out foto)) return EsitoCoda.Foto;
        }

        // In fondo: quelle che la corsia espressa aveva in mano e ha poi lasciato (cambio di foto) tornano disponibili.
        var attesa = false;
        for (var i = 0; i < _voci.Length; i++)
        {
            if (_voci[i] != Voce.Altrove) continue;
            if (_priorita.InCorso(_tipo, _ids[i])) { attesa = true; continue; }
            if (_priorita.TryRiserva(_tipo, _ids[i]))
            {
                _voci[i] = Voce.Presa;
                Uscite++;
                foto = _elementi[i];
                return EsitoCoda.Foto;
            }
        }

        return attesa ? EsitoCoda.Attendi : EsitoCoda.Finita;
    }

    private bool Prendi(int i, out T? foto)
    {
        foto = default;
        if (!_priorita.TryRiserva(_tipo, _ids[i]))
        {
            _voci[i] = Voce.Altrove; // fatta o in corso dalla corsia espressa
            return false;
        }

        _voci[i] = Voce.Presa;
        Uscite++;
        foto = _elementi[i];
        return true;
    }
}
