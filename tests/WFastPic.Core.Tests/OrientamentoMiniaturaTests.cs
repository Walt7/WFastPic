using WFastPic.Core.Decoding;
using Xunit;

namespace WFastPic.Core.Tests;

public class OrientamentoMiniaturaTests
{
    // Foto 4000x3000 con orientamento 6 (da girare di 90°): orientata 3000x4000.
    [Fact]
    public void Miniatura_non_girata_orizzontale_va_girata()
        => Assert.Equal((ushort)6, ThumbnailExtractor.DecidiTrasformazione(6, true, 4000, 3000, 3000, 4000, 160, 120));

    [Fact]
    public void Miniatura_gia_girata_verticale_resta_com_e()
        => Assert.Equal((ushort)1, ThumbnailExtractor.DecidiTrasformazione(6, false, 4000, 3000, 3000, 4000, 120, 160));

    [Fact]
    public void Formato_non_jpeg_senza_rotazione_di_90_non_si_tocca()
        => Assert.Equal((ushort)1, ThumbnailExtractor.DecidiTrasformazione(3, false, 4000, 3000, 4000, 3000, 160, 120));

    [Fact]
    public void Jpeg_con_180_gradi_si_gira()
        => Assert.Equal((ushort)3, ThumbnailExtractor.DecidiTrasformazione(3, true, 4000, 3000, 4000, 3000, 160, 120));

    [Fact]
    public void Proprieta_illeggibile_ma_lati_scambiati_usa_90_orari()
        => Assert.Equal((ushort)6, ThumbnailExtractor.DecidiTrasformazione(1, true, 4000, 3000, 3000, 4000, 160, 120));

    [Fact]
    public void Orientamento_8_con_miniatura_non_girata_resta_8()
        => Assert.Equal((ushort)8, ThumbnailExtractor.DecidiTrasformazione(8, true, 4000, 3000, 3000, 4000, 160, 120));

    // Foto verticale 960x1280 senza EXIF di rotazione, miniatura incorporata orizzontale 160x120 (Dcp_0168.jpg).
    [Fact]
    public void Miniatura_orizzontale_di_foto_verticale_senza_exif_non_e_coerente()
        => Assert.False(ThumbnailExtractor.MiniaturaCoerente(1, 160, 120, 960, 1280));

    [Fact]
    public void Miniatura_gia_girata_e_coerente()
        => Assert.True(ThumbnailExtractor.MiniaturaCoerente(1, 120, 160, 960, 1280));

    [Fact]
    public void Miniatura_orizzontale_con_90_gradi_diventa_verticale_e_coerente()
        => Assert.True(ThumbnailExtractor.MiniaturaCoerente(6, 160, 120, 3000, 4000));

    [Fact]
    public void Foto_quasi_quadrata_e_sempre_coerente()
        => Assert.True(ThumbnailExtractor.MiniaturaCoerente(1, 160, 120, 1000, 990));
}
