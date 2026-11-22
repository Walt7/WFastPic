using WFastPic.Core.Processing;
using Xunit;

namespace WFastPic.Core.Tests;

public class LimiteImmagineAppuntiTests
{
    [Fact]
    public void Foto_piccola_resta_com_e()
    {
        Assert.Equal((3000, 2000, false), LimiteImmagineAppunti.Calcola(3000, 2000));
    }

    [Fact]
    public void Foto_esattamente_al_limite_non_si_riduce()
    {
        Assert.Equal((4096, 3072, false), LimiteImmagineAppunti.Calcola(4096, 3072));
    }

    [Fact]
    public void Foto_orizzontale_grande_si_riduce_mantenendo_le_proporzioni()
    {
        Assert.Equal((4096, 3072, true), LimiteImmagineAppunti.Calcola(8192, 6144));
    }

    [Fact]
    public void Foto_verticale_grande_si_riduce_sul_lato_lungo()
    {
        Assert.Equal((2304, 4096, true), LimiteImmagineAppunti.Calcola(4608, 8192));
    }

    [Fact]
    public void Striscia_estrema_non_scende_sotto_un_pixel()
    {
        var (w, h, ridotta) = LimiteImmagineAppunti.Calcola(100000, 2);
        Assert.True(ridotta);
        Assert.Equal(4096, w);
        Assert.Equal(1, h);
    }

    [Fact]
    public void Limite_non_valido_non_riduce()
    {
        Assert.Equal((9000, 6000, false), LimiteImmagineAppunti.Calcola(9000, 6000, 0));
    }
}
