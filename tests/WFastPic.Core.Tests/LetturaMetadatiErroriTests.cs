using WFastPic.Core.Metadata;
using Xunit;

namespace WFastPic.Core.Tests;

public class LetturaMetadatiErroriTests
{
    [Fact]
    public void Un_errore_di_lettura_non_passa_per_foto_senza_posizione()
    {
        var mancante = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".jpg");

        Assert.Null(PhotoMetadataReader.Read(mancante).Gps);
        Assert.ThrowsAny<IOException>(() => PhotoMetadataReader.ReadORilancia(mancante));
    }
}
