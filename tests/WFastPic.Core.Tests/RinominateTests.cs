using WFastPic.Core.Library;
using WFastPic.Core.Persistence;
using WFastPic.Core.Selection;
using Xunit;

namespace WFastPic.Core.Tests;

public sealed class RinominateTests : IDisposable
{
    private readonly string _cartella = Directory.CreateTempSubdirectory("wfp-rinomine").FullName;

    public void Dispose() => Directory.Delete(_cartella, recursive: true);

    private string Foto(string relativo, int byteNumero)
    {
        var percorso = Path.Combine(_cartella, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);
        File.WriteAllBytes(percorso, new byte[byteNumero]);
        return percorso;
    }

    [Fact]
    public void Rinominata_o_spostata_conserva_voto_e_selezione()
    {
        var a = Foto("a.jpg", 10);
        var b = Foto("b.jpg", 20);
        using var db = LibrarySidecarDatabase.OpenOrCreate(_cartella);
        db.SyncScan(FolderScanner.Scan(_cartella));
        foreach (var foto in db.GetAllPhotos())
        {
            db.UpdateStato(foto.Id, StatoSelezione.Selected);
            db.UpdateRating(foto.Id, foto.PathRelativo == "a.jpg" ? 3 : 5);
        }

        File.Move(a, Path.Combine(_cartella, "mare.jpg"));
        Directory.CreateDirectory(Path.Combine(_cartella, "sub"));
        File.Move(b, Path.Combine(_cartella, "sub", "b.jpg"));
        db.SyncScan(FolderScanner.Scan(_cartella));

        var dopo = db.GetAllPhotos().ToDictionary(f => Path.GetFileName(f.PathRelativo));
        Assert.Equal(2, dopo.Count);
        Assert.Equal(3, dopo["mare.jpg"].Rating);
        Assert.Equal(5, dopo["b.jpg"].Rating);
        Assert.All(dopo.Values, f => Assert.Equal(StatoSelezione.Selected, f.Stato));
    }
}
