using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace WFastPic.App;

/// <summary>
/// Elenco delle foto mostrate in griglia con la sostituzione «in blocco»: <c>Clear()</c> seguito da 20.000
/// <c>Add()</c> manda 20.000 notifiche alla griglia (ognuna con il suo giro di layout, decine di secondi);
/// <see cref="Sostituisci"/> cambia tutto il contenuto e avvisa una volta sola.
/// </summary>
public sealed class ElencoFoto : ObservableCollection<PhotoGridItem>
{
    /// <summary>Sostituisce l'intero contenuto con <paramref name="nuove"/> con una sola notifica di azzeramento.</summary>
    public void Sostituisci(IEnumerable<PhotoGridItem> nuove)
    {
        var elenco = nuove as IList<PhotoGridItem> ?? nuove.ToList();
        CheckReentrancy();
        Items.Clear();
        foreach (var item in elenco) Items.Add(item);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
