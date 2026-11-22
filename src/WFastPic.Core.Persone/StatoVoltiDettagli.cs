namespace WFastPic.Core.Persone;

/// <summary>Che cosa dice la sezione Volti dei dettagli del viewer.</summary>
public enum MessaggioVolti
{
    /// <summary>Foto non ancora analizzata, riconoscimento acceso: l'analisi arriverà.</summary>
    NonAnalizzata,
    /// <summary>Riconoscimento spento e nessun volto già in catalogo: va acceso per cercare e nominare.</summary>
    RiconoscimentoSpento,
    /// <summary>Analizzata, nessun volto.</summary>
    Nessuno,
    /// <summary>Ci sono volti: clic per dire chi è.</summary>
    ClicPerNominare,
    /// <summary>Volti già in catalogo, in sola lettura perché il riconoscimento è spento.</summary>
    SolaLettura,
}

public static class StatoVoltiDettagli
{
    /// <param name="volti">Numero di volti da mostrare; null se la foto non ha volti catalogati né analisi.</param>
    public static MessaggioVolti Scegli(int? volti, bool riconoscimentoAttivo) => (volti, riconoscimentoAttivo) switch
    {
        (null, true) => MessaggioVolti.NonAnalizzata,
        (null, false) => MessaggioVolti.RiconoscimentoSpento,
        (0, _) => MessaggioVolti.Nessuno,
        (_, true) => MessaggioVolti.ClicPerNominare,
        _ => MessaggioVolti.SolaLettura,
    };
}
