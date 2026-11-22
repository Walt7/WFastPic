using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace WFastPic.Core.Decoding;

/// <summary>
/// Estrae la thumbnail L1 per la griglia. Verdetto Fase 0: WIC scala male su HEIC (~200-500ms anche
/// per una thumbnail 256px). La thumbnail incorporata nel container (GetThumbnailAsync) costa ~7-14ms
/// per file: è questa la fonte usata qui, ricodificata in JPEG per una cache disco leggibile senza
/// tornare a decodificare l'HEIC originale.
/// </summary>
public static class ThumbnailExtractor
{
    public static async Task<byte[]?> ExtractAsJpegAsync(string percorsoFoto)
    {
        using var fs = File.OpenRead(percorsoFoto);
        using var winrtStream = fs.AsRandomAccessStream();

        var decoder = await BitmapDecoder.CreateAsync(winrtStream);

        IRandomAccessStreamWithContentType embeddedThumb;
        try
        {
            embeddedThumb = await decoder.GetThumbnailAsync();
        }
        catch
        {
            // Nessuna thumbnail incorporata: fallback a decode scalato WIC (lento, ma solo per
            // questo caso raro — non deve mai succedere per la maggioranza dei file reali).
            return await DecodeScaledFallbackAsync(decoder);
        }

        var orientamento = await LeggiOrientamentoAsync(decoder);
        var eJpeg = EstensioniJpeg.Contains(Path.GetExtension(percorsoFoto), StringComparer.OrdinalIgnoreCase);

        using (embeddedThumb)
        {
            var thumbDecoder = await BitmapDecoder.CreateAsync(embeddedThumb);

            // La miniatura incorporata può essere salvata come i pixel della foto (non girata) oppure già girata,
            // a seconda di formato e fotocamera. Per le rotazioni di 90° si decide dalla forma: se la miniatura
            // ha lo stesso verso (verticale/orizzontale) della foto NON orientata, va girata; se ha quello
            // della foto orientata, è già a posto. Vale per ogni formato.
            var trasformazione = DecidiTrasformazione(
                orientamento, eJpeg,
                decoder.PixelWidth, decoder.PixelHeight,
                decoder.OrientedPixelWidth, decoder.OrientedPixelHeight,
                thumbDecoder.PixelWidth, thumbDecoder.PixelHeight);
            // Alcune fotocamere lasciano nel file una miniatura sempre orizzontale (come il sensore) anche per foto
            // scattate in verticale e senza EXIF di rotazione: dopo la trasformazione la forma non coincide con
            // quella della foto. Senza un'indicazione sicura di quanto girarla, si scarta e si decodifica la foto.
            if (!MiniaturaCoerente(trasformazione, thumbDecoder.PixelWidth, thumbDecoder.PixelHeight,
                    decoder.OrientedPixelWidth, decoder.OrientedPixelHeight))
                return await DecodeScaledFallbackAsync(decoder);

            var transform = TrasformazioneOrientamento(trasformazione);

            using var bitmap = await thumbDecoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);

            return await EncodeJpegAsync(bitmap);
        }
    }

    private static readonly string[] EstensioniJpeg = [".jpg", ".jpeg"];

    /// <summary>
    /// True se la miniatura, dopo la trasformazione, ha lo stesso verso (orizzontale/verticale) della foto orientata.
    /// Le forme quasi quadrate (scarto sotto il 5%) vanno sempre bene.
    /// </summary>
    public static bool MiniaturaCoerente(ushort trasformazione, uint miniaturaL, uint miniaturaA, uint fotoOrientataL, uint fotoOrientataA)
    {
        if (miniaturaL == 0 || miniaturaA == 0 || fotoOrientataL == 0 || fotoOrientataA == 0) return true;
        var (l, a) = trasformazione is >= 5 and <= 8 ? (miniaturaA, miniaturaL) : (miniaturaL, miniaturaA);
        if (Quadrata(l, a) || Quadrata(fotoOrientataL, fotoOrientataA)) return true;
        return (l > a) == (fotoOrientataL > fotoOrientataA);
    }

    private static bool Quadrata(uint l, uint a) => Math.Abs((double)l - a) / Math.Max(l, a) < 0.05;

    /// <summary>
    /// Orientamento EXIF (1-8) da applicare alla miniatura incorporata (1 = niente).
    /// Rotazioni di 90° (5-8, o foto con lati scambiati anche se la proprietà non si legge: allora 6, la più
    /// comune): si gira solo se la miniatura ha lo stesso verso della foto non orientata. Le altre (2-4) si
    /// applicano ai soli JPEG, come prima.
    /// </summary>
    public static ushort DecidiTrasformazione(
        ushort orientamento, bool eJpeg,
        uint fotoL, uint fotoA, uint fotoOrientataL, uint fotoOrientataA,
        uint miniaturaL, uint miniaturaA)
    {
        var lati = fotoOrientataL != fotoL || fotoOrientataA != fotoA || orientamento is >= 5 and <= 8;
        if (lati)
        {
            if (fotoL == fotoA || miniaturaL == miniaturaA) return orientamento is >= 5 and <= 8 ? orientamento : (ushort)6;
            var miniaturaOrizzontale = miniaturaL > miniaturaA;
            var fotoOrizzontale = fotoL > fotoA;
            if (miniaturaOrizzontale != fotoOrizzontale) return 1; // già girata
            return orientamento is >= 5 and <= 8 ? orientamento : (ushort)6;
        }

        return eJpeg ? orientamento : (ushort)1;
    }

    private static async Task<ushort> LeggiOrientamentoAsync(BitmapDecoder decoder)
    {
        try
        {
            var valori = await decoder.BitmapProperties.GetPropertiesAsync(["System.Photo.Orientation"]);
            return valori.TryGetValue("System.Photo.Orientation", out var v) && v.Value is ushort o ? o : (ushort)1;
        }
        catch (Exception)
        {
            return 1; // proprietà assente o non leggibile: miniatura com'è
        }
    }

    /// <summary>
    /// Orientamento EXIF (1-8) come trasformazione WIC, che specchia prima e gira dopo:
    /// 5 = trasposta (specchio + 270°), 7 = trasversa (specchio + 90°).
    /// </summary>
    public static BitmapTransform TrasformazioneOrientamento(ushort orientamento) => orientamento switch
    {
        2 => new BitmapTransform { Flip = BitmapFlip.Horizontal },
        3 => new BitmapTransform { Rotation = BitmapRotation.Clockwise180Degrees },
        4 => new BitmapTransform { Flip = BitmapFlip.Vertical },
        5 => new BitmapTransform { Flip = BitmapFlip.Horizontal, Rotation = BitmapRotation.Clockwise270Degrees },
        6 => new BitmapTransform { Rotation = BitmapRotation.Clockwise90Degrees },
        7 => new BitmapTransform { Flip = BitmapFlip.Horizontal, Rotation = BitmapRotation.Clockwise90Degrees },
        8 => new BitmapTransform { Rotation = BitmapRotation.Clockwise270Degrees },
        _ => new BitmapTransform(),
    };

    private static async Task<byte[]> DecodeScaledFallbackAsync(BitmapDecoder decoder)
    {
        const int latoLungo = 512;
        var ow = (double)decoder.OrientedPixelWidth;
        var oh = (double)decoder.OrientedPixelHeight;
        var scale = latoLungo / Math.Max(ow, oh);

        var transform = new BitmapTransform
        {
            InterpolationMode = BitmapInterpolationMode.Fant,
            // La scala WIC si applica prima della rotazione EXIF: misure sul file non ruotato.
            ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale)),
            ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale)),
        };

        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);

        return await EncodeJpegAsync(bitmap);
    }

    private static async Task<byte[]> EncodeJpegAsync(SoftwareBitmap bitmap)
    {
        using var outStream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, outStream);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();

        var bytes = new byte[outStream.Size];
        using var reader = new DataReader(outStream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)outStream.Size);
        reader.ReadBytes(bytes);
        return bytes;
    }
}
