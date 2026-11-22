namespace WFastPic.Core.Processing;

/// <summary>
/// Dimensione massima dell'immagine copiata negli appunti: le foto da 48 MP in bitmap occupano
/// centinaia di MB e molte app (chat, browser) non le digeriscono. Oltre il limite si riduce il lato
/// lungo mantenendo le proporzioni; sotto il limite non si tocca nulla.
/// </summary>
public static class LimiteImmagineAppunti
{
    /// <summary>Lato lungo massimo di default (pixel).</summary>
    public const int LatoLungoMassimo = 4096;

    /// <summary>Dimensioni da copiare e se sono state ridotte. Mai ingrandisce, mai meno di 1 pixel.</summary>
    public static (int Larghezza, int Altezza, bool Ridotta) Calcola(int larghezza, int altezza, int latoLungoMassimo = LatoLungoMassimo)
    {
        if (larghezza < 1 || altezza < 1) return (Math.Max(1, larghezza), Math.Max(1, altezza), false);
        var lato = Math.Max(larghezza, altezza);
        if (latoLungoMassimo < 1 || lato <= latoLungoMassimo) return (larghezza, altezza, false);

        var scala = (double)latoLungoMassimo / lato;
        return (Math.Max(1, (int)Math.Round(larghezza * scala)), Math.Max(1, (int)Math.Round(altezza * scala)), true);
    }
}
