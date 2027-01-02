namespace Tessera.Core.Imaging;

public sealed record PresetBlendSettings
{
    public const int MaxOutputColors = 256;

    public int HardEdgePercent { get; init; } = 42;
    public int OutputColors { get; init; } = 48;
    public int ReductionFactor { get; init; } = FinalistReducer.DefaultFactor;
    public int MedianCutPercent { get; init; } = 100;

    public void Validate()
    {
        if (HardEdgePercent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(HardEdgePercent));
        if (OutputColors is < 1 or > MaxOutputColors) throw new ArgumentOutOfRangeException(nameof(OutputColors));
        if (ReductionFactor is < FinalistReducer.MinFactor or > FinalistReducer.MaxFactor)
            throw new ArgumentOutOfRangeException(nameof(ReductionFactor));
        if (MedianCutPercent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(MedianCutPercent));
    }

    public Size OutputSize(Size source) => new(1 + (source.Width - 1) / ReductionFactor,
        1 + (source.Height - 1) / ReductionFactor);
}

public static class PresetBlendProcessor
{
    private const int PresetColors = 48;

    public static Bitmap Apply(Bitmap source, PresetBlendSettings settings, CancellationToken cancellationToken = default,
        IProgress<double>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        var tracking = new ProcessingProgress(progress);
        using var reduced = FinalistReducer.Reduce(source, FinalistMode.HalfAndHalf, settings.ReductionFactor, tracking.Slice(0, 5));
        cancellationToken.ThrowIfCancellationRequested();
        using var hard = settings.HardEdgePercent > 0 ? BuildHardEdge(reduced, cancellationToken, tracking.Slice(1, 5)) : null;
        using var soft = settings.HardEdgePercent < 100 ? Quantize(reduced, PresetColors, tracking.Slice(2, 5)) : null;
        cancellationToken.ThrowIfCancellationRequested();
        using var blended = Mix(hard ?? soft!, soft ?? hard!, settings.HardEdgePercent, cancellationToken, tracking.Slice(3, 5));
        return BuildOutputPalette(blended, settings, cancellationToken, tracking.Slice(4, 5));
    }

    private static Bitmap BuildHardEdge(Bitmap reduced, CancellationToken ct, ProcessingProgress progress)
    {
        using var clean = IndependentImageProcessor.ApplyNeighborColors(reduced, new DownscaleOptions
        {
            LocalColorPasses = 1,
            Cleanup = new ColorCleanupOptions { ColorTolerance = 12, Strength = .55, DetailProtection = .9, EdgeProtection = .9 }
        }, progress.Range(0, .35));
        using var sharpened = ImageFilters.Sharpen(clean, 140, 2, ct, progress.Range(.35, .25));
        using var shifted = ChannelAdjustment.Apply(sharpened, new ChannelAdjustmentOptions
        {
            Channel = ERgbaChannel.A, Mode = EChannelAdjustmentMode.Value, Amount = 95, Subtract = true
        }, ct, progress.Range(.60, .1));
        // The smallest remaining alpha is 1. Scaling by 255 makes every retained pixel opaque.
        using var binary = ChannelAdjustment.Apply(shifted, new ChannelAdjustmentOptions
        {
            Channel = ERgbaChannel.A, Mode = EChannelAdjustmentMode.Percent, Amount = 25400
        }, ct, progress.Range(.70, .1));
        ct.ThrowIfCancellationRequested();
        return Quantize(binary, PresetColors, progress.Range(.80, .2));
    }

    private static Bitmap Quantize(Bitmap source, int colors, IProgress<double> progress)
        => IndependentImageProcessor.ApplyColors(source, new DownscaleOptions
        {
            IndependentColorMode = EIndependentColorMode.Quantization,
            Quantization = EQuantizationMethod.MedianCut,
            QuantizationColors = colors,
            UseColorWeights = true
        }, progress);

    private static Bitmap BuildOutputPalette(Bitmap source, PresetBlendSettings settings, CancellationToken ct, ProcessingProgress progress)
    {
        ct.ThrowIfCancellationRequested();
        int colors = settings.OutputColors;
        int medianPercent = settings.MedianCutPercent;
        if (medianPercent == 100) return Quantize(source, colors, progress);
        if (medianPercent == 0) return SelectConnectedColors(source, colors, progress);

        using var connected = SelectConnectedColors(source, colors, progress.Range(0, .45));
        ct.ThrowIfCancellationRequested();
        using var median = Quantize(source, colors, progress.Range(.45, .25));
        using var mixed = Mix(median, connected, medianPercent, ct, progress.Range(.70, .10));
        ct.ThrowIfCancellationRequested();
        return Quantize(mixed, colors, progress.Range(.80, .20));
    }

    private static Bitmap SelectConnectedColors(Bitmap source, int colors, IProgress<double> progress)
        => PaletteProcessor.Apply(source, new DownscaleOptions
        {
            IndependentColorMode = EIndependentColorMode.Quantization,
            Quantization = EQuantizationMethod.KMeansLab,
            QuantizationColors = colors
        }, new ConnectivityPaletteOptions
        {
            TargetColors = colors,
            TileSize = 0,
            ConnectivityWeight = .75,
            DetailWeight = .66,
            ContextWeight = .30,
            DistanceSpace = EPaletteDistanceSpace.Oklab
        }, progress);

    private static Bitmap Mix(Bitmap first, Bitmap second, int firstPercent, CancellationToken ct, IProgress<double> progress)
    {
        var result = new Bitmap(first.Width, first.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using var firstPixels = BitmapBuffer.FromBitmap(first);
            using var secondPixels = ReferenceEquals(first, second) ? null : BitmapBuffer.FromBitmap(second);
            var other = secondPixels ?? firstPixels;
            using var output = BitmapBuffer.FromWritableBitmap(result);
            for (int y = 0; y < result.Height; y++)
            {
                ct.ThrowIfCancellationRequested();
                for (int x = 0; x < result.Width; x++)
                {
                    int firstAlpha = firstPercent * firstPixels.GetAlpha(x, y);
                    int secondAlpha = (100 - firstPercent) * other.GetAlpha(x, y);
                    int total = firstAlpha + secondAlpha;
                    byte alpha = (byte)((total + 50) / 100);
                    if (alpha == 0) continue;

                    int firstColor = firstPixels.GetPackedColor(x, y);
                    int secondColor = other.GetPackedColor(x, y);
                    byte red = MixChannel(ColorSpace.GetR(firstColor), ColorSpace.GetR(secondColor));
                    byte green = MixChannel(ColorSpace.GetG(firstColor), ColorSpace.GetG(secondColor));
                    byte blue = MixChannel(ColorSpace.GetB(firstColor), ColorSpace.GetB(secondColor));
                    output.SetPackedColor(x, y, ColorSpace.Pack(red, green, blue));
                    output.SetAlpha(x, y, alpha);

                    byte MixChannel(byte a, byte b) => (byte)((a * firstAlpha + b * secondAlpha + total / 2) / total);
                }
                progress.Report((y + 1.0) / result.Height);
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
