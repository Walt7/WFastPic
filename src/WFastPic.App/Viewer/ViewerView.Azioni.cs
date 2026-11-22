using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WFastPic.Core.Decoding;
using WFastPic.Core.Export;
using WFastPic.Core.Processing;
using WinRT.Interop;
using static WFastPic.Core.Localizzazione.Testi;

namespace WFastPic.App;

/// <summary>
/// Azioni sulla foto aperta: copiarla negli appunti (con le modifiche applicate, anche Ctrl+C), copiarne il
/// percorso, mostrarla in Esplora file, aprirla con il programma predefinito, salvarne una copia con le
/// modifiche. Il file originale non viene mai toccato: le copie nascono da una nuova decodifica con la
/// stessa pipeline dell'export (<see cref="RecipeApplier"/>), mai dalla miniatura.
/// </summary>
public sealed partial class ViewerView
{
    private const int QualitaJpegCopia = 92;

    private bool _copiaInCorso;
    private DispatcherTimer? _timerAvviso;

    // ---------------------------------------------------------------- pulsanti e menu

    private void ViewerCopia_Click(object sender, RoutedEventArgs e) => _ = CopiaImmagineAsync();

    private void ViewerCopiaPercorso_Click(object sender, RoutedEventArgs e)
    {
        if (_fotoViewerCorrente is not { } foto) return;
        try
        {
            var pacchetto = new DataPackage();
            pacchetto.SetText(foto.PercorsoCompleto);
            Clipboard.SetContent(pacchetto);
            MostraAvviso(T("Percorso copiato negli appunti"));
        }
        catch (Exception ex)
        {
            ErroreAzione(ex, T("Non riesco a copiare il percorso"));
        }
    }

    private void ViewerMostraInEsplora_Click(object sender, RoutedEventArgs e)
    {
        if (_fotoViewerCorrente is not { } foto) return;
        if (!File.Exists(foto.PercorsoCompleto)) { MostraAvviso(T("File non trovato (disco scollegato o foto spostata)"), errore: true); return; }
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{foto.PercorsoCompleto}\"") { UseShellExecute = true }); }
        catch (Exception ex) { ErroreAzione(ex, T("Non riesco ad aprire Esplora file")); }
    }

    private void ViewerApriConPredefinito_Click(object sender, RoutedEventArgs e)
    {
        if (_fotoViewerCorrente is not { } foto) return;
        if (!File.Exists(foto.PercorsoCompleto)) { MostraAvviso(T("File non trovato (disco scollegato o foto spostata)"), errore: true); return; }
        try { Process.Start(new ProcessStartInfo(foto.PercorsoCompleto) { UseShellExecute = true }); }
        catch (Exception ex) { ErroreAzione(ex, T("Non riesco ad aprire la foto con il programma predefinito")); }
    }

    private async void ViewerSalvaCopia_Click(object sender, RoutedEventArgs e)
    {
        if (_fotoViewerCorrente is not { } foto) return;
        if (!File.Exists(foto.PercorsoCompleto)) { MostraAvviso(T("File non trovato (disco scollegato o foto spostata)"), errore: true); return; }
        if (_copiaInCorso) return;

        _copiaInCorso = true;
        ErrorReporter.Traccia("Viewer: Salva una copia");
        try
        {
            var ricetta = RicettaPer(foto);
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                SuggestedFileName = Path.GetFileNameWithoutExtension(foto.PathRelativo)
                    + (ricetta == EditRecipe.Default ? "_copia" : "_modificata"),
            };
            picker.FileTypeChoices.Add(T("Foto JPEG"), [".jpg"]);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(Host.Finestra));

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            MostraAvviso(T("Salvataggio della copia…"), durata: TimeSpan.FromSeconds(60));
            // Dimensioni originali, come l'export: il file scelto dall'utente non va limitato come gli appunti.
            var (bgra, w, h) = await PreparaPixelAsync(foto, ricetta, latoDecodifica: 100_000);
            var posizione = foto is { Latitude: double lat, Longitude: double lon }
                ? new PosizioneExport(lat, lon, foto.Altitude)
                : null;
            await JpegEncoder.SalvaAsync(file.Path, bgra, w, h, 92, foto.CaptureDate, posizione);
            MostraAvviso(T("Copia salvata: {0}", file.Name));
        }
        catch (Exception ex)
        {
            ErroreAzione(ex, T("Non riesco a salvare la copia"));
        }
        finally
        {
            _copiaInCorso = false;
        }
    }

    // ---------------------------------------------------------------- menu del tasto destro

    /// <summary>
    /// Tasto destro (o tasto Menu) sulla foto: le stesse azioni del menu Azioni, più gira/specchia e
    /// "Annulla modifiche". Non fa nulla durante ritaglio/raddrizzamento (il riquadro ha i suoi gesti, con il
    /// tasto sinistro) e non tocca pan e zoom, che usano solo il sinistro e la rotella.
    /// </summary>
    private void ViewerArea_ContextRequested(UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs e)
    {
        if (_fotoViewerCorrente is null) return;
        e.Handled = true;
        if (_geometriaAttiva) return;

        var menu = new MenuFlyout();
        void Voce(string testo, string glifo, Action azione, string? scorciatoia = null, bool attiva = true)
        {
            var voce = new MenuFlyoutItem
            {
                Text = testo,
                Icon = new FontIcon { Glyph = glifo },
                KeyboardAcceleratorTextOverride = scorciatoia ?? "",
                IsEnabled = attiva,
            };
            voce.Click += (_, _) => azione();
            menu.Items.Add(voce);
        }

        var modifica = EditingPronto;
        Voce(T("Copia immagine"), "", () => _ = CopiaImmagineAsync(), "Ctrl+C");
        Voce(T("Copia percorso"), "", () => ViewerCopiaPercorso_Click(this, new RoutedEventArgs()));
        menu.Items.Add(new MenuFlyoutSeparator());
        Voce(T("Gira a sinistra"), "", () => Orienta(Orientamento.RuotaAntiorario), "Shift+R", modifica);
        Voce(T("Gira a destra"), "", () => Orienta(Orientamento.RuotaOrario), "R", modifica);
        Voce(T("Specchia"), "", () => Orienta(Orientamento.Specchia), attiva: modifica);
        Voce(T("Annulla modifiche"), "", () => ViewerReset_Click(this, new RoutedEventArgs()),
            attiva: modifica && _ricettaCorrente != EditRecipe.Default);
        menu.Items.Add(new MenuFlyoutSeparator());
        Voce(T("Salva una copia con le modifiche…"), "", () => ViewerSalvaCopia_Click(this, new RoutedEventArgs()));
        Voce(T("Mostra in Esplora file"), "", () => ViewerMostraInEsplora_Click(this, new RoutedEventArgs()));
        Voce(T("Apri con il programma predefinito"), "", () => ViewerApriConPredefinito_Click(this, new RoutedEventArgs()));

        // La tastiera resta al viewer (frecce, Ctrl+C, Esc) anche dopo aver scelto una voce.
        menu.Closed += (_, _) => ViewerOverlay.Focus(FocusState.Programmatic);

        if (e.TryGetPosition(ViewerArea, out var posizione)) menu.ShowAt(ViewerArea, posizione);
        else menu.ShowAt(ViewerArea, new Windows.Foundation.Point(ViewerArea.ActualWidth / 2, ViewerArea.ActualHeight / 2));
    }

    // ---------------------------------------------------------------- copia negli appunti

    /// <summary>
    /// Mette negli appunti l'immagine della foto aperta con la ricetta attuale (ritaglio, raddrizzamento,
    /// gira/specchia, regolazioni) e, insieme, il file (così si incolla anche in Esplora file o in una chat).
    /// Oltre <see cref="LimiteImmagineAppunti.LatoLungoMassimo"/> pixel sul lato lungo l'immagine viene ridotta.
    /// </summary>
    internal async Task CopiaImmagineAsync()
    {
        if (_fotoViewerCorrente is not { } foto || _copiaInCorso) return;
        if (!File.Exists(foto.PercorsoCompleto)) { MostraAvviso(T("File non trovato (disco scollegato o foto spostata)"), errore: true); return; }

        _copiaInCorso = true;
        ErrorReporter.Traccia("Viewer: Copia immagine negli appunti");
        try
        {
            MostraAvviso(T("Copia negli appunti…"), durata: TimeSpan.FromSeconds(30));
            var ricetta = RicettaPer(foto);
            var modificata = ricetta != EditRecipe.Default;
            var latoDecodifica = LatoDecodificaPerAppunti(ricetta);

            var (bgra, w, h) = await PreparaPixelAsync(foto, ricetta, latoDecodifica);
            var (cw, ch, ridotta) = LimiteImmagineAppunti.Calcola(w, h);

            // Codifiche fuori dal thread della UI: PNG per l'immagine (senza perdita), JPEG per il file da
            // incollare nelle cartelle e nelle chat (solo se non basta l'originale).
            var usaOriginale = !modificata && !ridotta;
            var cartellaTemp = Path.Combine(Path.GetTempPath(), "WFastPic", "appunti");
            var fileTemp = usaOriginale ? null
                : Path.Combine(cartellaTemp, Path.GetFileNameWithoutExtension(foto.PathRelativo) + (modificata ? "-modificata" : "") + ".jpg");

            // Tutto su file: i dati non vengono mai resi da uno stream in memoria dell'app (il rendering ritardato,
            // quando un'altra app incolla, leggeva codice dell'app in momenti imprevedibili). I file restano in
            // %TEMP% fino alla copia successiva.
            PulisciCartellaAppunti(cartellaTemp);
            Directory.CreateDirectory(cartellaTemp);
            var nomeBase = Path.GetFileNameWithoutExtension(foto.PathRelativo) + (modificata ? "-modificata" : "");
            var filePng = Path.Combine(cartellaTemp, nomeBase + ".png");

            await Task.Run(async () =>
            {
                var pngTask = CodificaAsync(BitmapEncoder.PngEncoderId, bgra, w, h, cw, ch, qualita: null);
                var jpegTask = usaOriginale
                    ? Task.FromResult<byte[]?>(null)
                    : CodificaAsync(BitmapEncoder.JpegEncoderId, bgra, w, h, cw, ch, QualitaJpegCopia / 100f);
                await Task.WhenAll(pngTask, jpegTask);
                await File.WriteAllBytesAsync(filePng, pngTask.Result!);
                if (fileTemp is not null) await File.WriteAllBytesAsync(fileTemp, jpegTask.Result!);
            });

            var fileDaIncollare = await StorageFile.GetFileFromPathAsync(usaOriginale ? foto.PercorsoCompleto : fileTemp!);
            var filePngStorage = await StorageFile.GetFileFromPathAsync(filePng);

            // Siamo sul thread della UI (dopo gli await di una chiamata partita da lì): SetContent lo richiede.
            var pacchetto = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            pacchetto.SetBitmap(RandomAccessStreamReference.CreateFromFile(filePngStorage));
            pacchetto.SetStorageItems([fileDaIncollare], readOnly: true);
            Clipboard.SetContent(pacchetto);
            // Niente Clipboard.Flush(): con dati su file basta il rendering ritardato, e il Flush è il sospettato
            // di un crash nativo (0xc000027b in Microsoft.UI.Xaml) visto con la copia da stream in memoria.

            MostraAvviso(ridotta
                ? T("Copiata negli appunti (ridotta a {0}×{1} px)", cw, ch)
                : T("Copiata negli appunti"));
        }
        catch (Exception ex)
        {
            ErroreAzione(ex, T("Non riesco a copiare la foto negli appunti"));
        }
        finally
        {
            _copiaInCorso = false;
            if (_viewerAperto) ViewerCopiaButton.IsEnabled = true;
        }
    }

    /// <summary>Con un ritaglio stretto si decodifica più grande, così dopo il ritaglio restano pixel a sufficienza.</summary>
    private static int LatoDecodificaPerAppunti(EditRecipe ricetta)
    {
        var frazione = Math.Max(ricetta.CropWidth, ricetta.CropHeight);
        if (frazione is <= 0 or >= 1) return LimiteImmagineAppunti.LatoLungoMassimo;
        return (int)Math.Min(12_000, Math.Max(LimiteImmagineAppunti.LatoLungoMassimo, LimiteImmagineAppunti.LatoLungoMassimo / frazione));
    }

    /// <summary>
    /// Ricetta da applicare a <paramref name="foto"/>: quella in corso nel viewer, altrimenti quella salvata.
    /// Mai la miniatura né i pixel della preview: si parte sempre dal file.
    /// </summary>
    private EditRecipe RicettaPer(PhotoGridItem foto)
    {
        if (_fotoRicetta == foto) return _ricettaCorrente;
        var json = Host.SelectionManager?.GetRecipeJson(foto.Id) ?? Host.Database?.GetRecipeJson(foto.Id);
        return json is not null ? EditRecipeSerializer.FromJson(json) : EditRecipe.Default;
    }

    /// <summary>Decodifica il file (sRGB, orientamento EXIF rispettato) e applica la ricetta; l'originale resta intatto.</summary>
    private static async Task<(byte[] Bgra, int Larghezza, int Altezza)> PreparaPixelAsync(
        PhotoGridItem foto, EditRecipe ricetta, int latoDecodifica)
    {
        return await Task.Run(async () =>
        {
            (byte[] Bgra, int Width, int Height) decodificata;
            try
            {
                decodificata = await PreviewDecoder.DecodePreviewBgraAsync(
                    foto.PercorsoCompleto, latoDecodifica, ColorManagementMode.ColorManageToSRgb);
            }
            catch (Exception) when (File.Exists(foto.PercorsoCompleto))
            {
                // Profilo colore non convertibile: valori così come sono (come fa l'export).
                decodificata = await PreviewDecoder.DecodePreviewBgraAsync(foto.PercorsoCompleto, latoDecodifica);
            }

            return ricetta == EditRecipe.Default
                ? (decodificata.Bgra, decodificata.Width, decodificata.Height)
                : RecipeApplier.Applica(decodificata.Bgra, decodificata.Width, decodificata.Height, ricetta);
        });
    }

    /// <summary>Codifica il buffer BGRA in PNG o JPEG, scalandolo (Fant) alle dimensioni indicate se diverse.</summary>
    private static async Task<byte[]?> CodificaAsync(Guid encoderId, byte[] bgra, int w, int h, int outW, int outH, float? qualita)
    {
        using var flusso = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(encoderId, flusso);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)w, (uint)h, 96, 96, bgra);
        if (outW != w || outH != h)
        {
            encoder.BitmapTransform.ScaledWidth = (uint)outW;
            encoder.BitmapTransform.ScaledHeight = (uint)outH;
            encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
        }
        if (qualita is float q)
        {
            await encoder.BitmapProperties.SetPropertiesAsync(new BitmapPropertySet
            {
                ["ImageQuality"] = new BitmapTypedValue(q, Windows.Foundation.PropertyType.Single),
            });
        }
        await encoder.FlushAsync();

        var dati = new byte[flusso.Size];
        flusso.Seek(0);
        await flusso.ReadAsync(dati.AsBuffer(), (uint)dati.Length, InputStreamOptions.None);
        return dati;
    }

    private static void PulisciCartellaAppunti(string cartella)
    {
        try
        {
            if (!Directory.Exists(cartella)) return;
            foreach (var file in Directory.EnumerateFiles(cartella))
            {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception) { /* la pulizia è solo igiene: non deve impedire la copia */ }
    }

    // ---------------------------------------------------------------- tastiera e avvisi

    /// <summary>Vero se il focus è dentro un campo di testo: lì Ctrl+C copia il testo, non la foto.</summary>
    private static bool InCampoDiTesto(object? origine)
    {
        for (var o = origine as DependencyObject; o is not null; o = VisualTreeHelper.GetParent(o))
        {
            if (o is TextBox or RichEditBox or PasswordBox or AutoSuggestBox or NumberBox) return true;
        }
        return false;
    }

    private void ErroreAzione(Exception ex, string messaggio)
    {
        // Errori attesi (file sparito, appunti occupati da un'altra app): messaggio chiaro; il resto va anche al report.
        MostraAvviso($"{messaggio}: {ex.Message}", errore: true);
        if (ex is not (IOException or UnauthorizedAccessException or COMException or InvalidOperationException))
            ErrorReporter.Segnala(ex, "Viewer: " + messaggio);
    }

    private void MostraAvviso(string testo, bool errore = false, TimeSpan? durata = null)
    {
        ViewerAvvisoText.Text = testo;
        ViewerAvvisoBorder.Background = new SolidColorBrush(errore
            ? Windows.UI.Color.FromArgb(0xE6, 0x8B, 0x1A, 0x1A)
            : Windows.UI.Color.FromArgb(0xE6, 0x20, 0x20, 0x20));
        ViewerAvvisoBorder.Visibility = Visibility.Visible;

        _timerAvviso ??= new DispatcherTimer();
        _timerAvviso.Stop();
        _timerAvviso.Interval = durata ?? TimeSpan.FromSeconds(errore ? 6 : 2.5);
        _timerAvviso.Tick -= TimerAvviso_Tick;
        _timerAvviso.Tick += TimerAvviso_Tick;
        _timerAvviso.Start();
    }

    private void TimerAvviso_Tick(object? sender, object e)
    {
        _timerAvviso?.Stop();
        ViewerAvvisoBorder.Visibility = Visibility.Collapsed;
    }
}
