using Xunit;
using WFastPic.Core.Processing;

namespace WFastPic.Core.Tests;

public class PrioritaAnalisiTests
{
    private sealed class OrologioFinto : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _ticks;
        public void Avanza(int ms) => _ticks += ms;
    }

    private static List<long> Svuota(CodaConPriorita<long> coda, Action<long>? dopoOgni = null)
    {
        var uscite = new List<long>();
        while (coda.Prossima(false, out var f) == EsitoCoda.Foto)
        {
            uscite.Add(f);
            dopoOgni?.Invoke(f);
        }
        return uscite;
    }

    [Fact]
    public void SenzaPriorita_ordine_di_catalogo()
    {
        var coda = new CodaConPriorita<long>([1, 2, 3, 4], f => f, new PrioritaAnalisi(), TipoAnalisi.Volti);
        Assert.Equal([1L, 2, 3, 4], Svuota(coda));
    }

    [Fact]
    public void Corrente_poi_visibili_poi_resto_senza_perdere_ne_duplicare()
    {
        var clock = new OrologioFinto();
        var p = new PrioritaAnalisi(clock);
        var coda = new CodaConPriorita<long>(Enumerable.Range(1, 10).Select(i => (long)i).ToList(), f => f, p, TipoAnalisi.Qualita);
        p.ImpostaCorrente(8);
        p.SegnaVisibile(5, true);
        p.SegnaVisibile(6, true);
        clock.Avanza(400);

        var uscite = Svuota(coda);
        Assert.Equal(8, uscite[0]);
        Assert.Equal([5L, 6], uscite.Skip(1).Take(2).OrderBy(x => x));
        Assert.Equal(Enumerable.Range(1, 10).Select(i => (long)i).OrderBy(x => x), uscite.OrderBy(x => x));
    }

    [Fact]
    public void Visibili_con_debounce_si_assestano_dopo_300ms()
    {
        var clock = new OrologioFinto();
        var p = new PrioritaAnalisi(clock);
        p.SegnaVisibile(7, true);
        clock.Avanza(100);
        Assert.DoesNotContain(7L, p.Urgenti());
        p.SegnaVisibile(8, true); // lo scroll continua: il timer riparte
        clock.Avanza(250);
        Assert.DoesNotContain(7L, p.Urgenti());
        clock.Avanza(100);
        Assert.Contains(7L, p.Urgenti());
        Assert.Contains(8L, p.Urgenti());
        p.SegnaVisibile(7, false);
        clock.Avanza(400);
        Assert.DoesNotContain(7L, p.Urgenti());
    }

    [Fact]
    public void Una_nuova_corrente_passa_davanti_a_quella_vecchia()
    {
        var p = new PrioritaAnalisi(new OrologioFinto());
        var coda = new CodaConPriorita<long>([1, 2, 3, 4, 5], f => f, p, TipoAnalisi.Volti);
        p.ImpostaCorrente(4);
        Assert.Equal(EsitoCoda.Foto, coda.Prossima(false, out var a));
        Assert.Equal(4, a);
        p.ImpostaCorrente(2);
        Assert.Equal(EsitoCoda.Foto, coda.Prossima(false, out var b));
        Assert.Equal(2, b);
    }

    [Fact]
    public void Corrente_stabile_solo_dopo_l_attesa_e_la_generazione_cambia()
    {
        var clock = new OrologioFinto();
        var p = new PrioritaAnalisi(clock);
        p.ImpostaCorrente(3);
        var g = p.GenerazioneCorrente;
        Assert.False(p.CorrenteStabile(out _));
        clock.Avanza(300);
        Assert.True(p.CorrenteStabile(out var id));
        Assert.Equal(3, id);
        p.ImpostaCorrente(4);
        Assert.NotEqual(g, p.GenerazioneCorrente);
        Assert.False(p.CorrenteStabile(out _));
    }

    [Fact]
    public void Corsia_espressa_e_coda_non_duplicano()
    {
        var p = new PrioritaAnalisi(new OrologioFinto());
        var coda = new CodaConPriorita<long>([1, 2, 3], f => f, p, TipoAnalisi.Volti);
        Assert.True(p.TryRiserva(TipoAnalisi.Volti, 1)); // la corsia espressa prende la 1
        p.Completa(TipoAnalisi.Volti, 1);
        Assert.Equal([2L, 3], Svuota(coda));
        Assert.False(p.TryRiserva(TipoAnalisi.Volti, 2));
        Assert.True(p.TryRiserva(TipoAnalisi.Qualita, 2)); // altra analisi, altro registro
    }

    [Fact]
    public void Lavoro_espresso_interrotto_viene_ripreso_dalla_coda_in_fondo()
    {
        var p = new PrioritaAnalisi(new OrologioFinto());
        var coda = new CodaConPriorita<long>([1, 2], f => f, p, TipoAnalisi.Volti);
        Assert.True(p.TryRiserva(TipoAnalisi.Volti, 1));
        Assert.Equal(EsitoCoda.Foto, coda.Prossima(false, out var due));
        Assert.Equal(2, due);
        Assert.Equal(EsitoCoda.Attendi, coda.Prossima(false, out _)); // la 1 è ancora in mano alla corsia espressa
        p.Rilascia(TipoAnalisi.Volti, 1); // l'utente ha cambiato foto
        Assert.Equal(EsitoCoda.Foto, coda.Prossima(false, out var uno));
        Assert.Equal(1, uno);
        Assert.Equal(EsitoCoda.Finita, coda.Prossima(false, out _));
    }

    [Fact]
    public void Viewer_aperto_il_ciclo_aspetta()
    {
        var coda = new CodaConPriorita<long>([1, 2], f => f, new PrioritaAnalisi(), TipoAnalisi.Qualita);
        Assert.Equal(EsitoCoda.Attendi, coda.Prossima(true, out _));
        Assert.Equal(EsitoCoda.Foto, coda.Prossima(false, out var f));
        Assert.Equal(1, f);
    }

    [Fact]
    public void Azzera_riparte_da_zero()
    {
        var p = new PrioritaAnalisi(new OrologioFinto());
        p.ImpostaCorrente(1);
        p.TryRiserva(TipoAnalisi.Volti, 1);
        p.Azzera();
        Assert.Empty(p.Urgenti());
        Assert.True(p.TryRiserva(TipoAnalisi.Volti, 1));
    }
}
