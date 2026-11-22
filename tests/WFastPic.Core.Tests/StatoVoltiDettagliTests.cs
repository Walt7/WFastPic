using Xunit;
using WFastPic.Core.Persone;

namespace WFastPic.Core.Tests;

public class StatoVoltiDettagliTests
{
    [Theory]
    [InlineData(null, true, MessaggioVolti.NonAnalizzata)]
    [InlineData(null, false, MessaggioVolti.RiconoscimentoSpento)]
    [InlineData(0, true, MessaggioVolti.Nessuno)]
    [InlineData(0, false, MessaggioVolti.Nessuno)]
    [InlineData(2, true, MessaggioVolti.ClicPerNominare)]
    [InlineData(1, false, MessaggioVolti.SolaLettura)]
    public void Scegli_Messaggio(int? volti, bool attivo, MessaggioVolti atteso) =>
        Assert.Equal(atteso, StatoVoltiDettagli.Scegli(volti, attivo));
}
