using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Tessera.Core.Imaging;
using Tessera.Core.Workflows;
using Tessera.Desktop;
using Color = System.Drawing.Color;
using Size = System.Drawing.Size;

namespace Tessera.RegressionTests;

internal static class PresetBlendChecks
{
    internal static void Run()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.InvokeAsync(async () =>
            {
                try { await VerifyAsync(); }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(45))) throw new TimeoutException("Preset blend WPF check timed out.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static async Task VerifyAsync()
    {
        string folder = Path.GetFullPath(Path.Combine("artifacts", "preset-blend-native", "editor", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        string libraryPath = Path.Combine(folder, "library");
        string sourcePath = Path.Combine(folder, "source.png");
        using var bitmap = new Bitmap(83, 61);
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            int alpha = x < 12 ? 0 : x < 29 ? 72 : x < 44 ? 160 : 255;
            bitmap.SetPixel(x, y, Color.FromArgb(alpha, x * 3, 250 - y * 4, (x * 19 + y * 23) % 256));
        }
        bitmap.Save(sourcePath, System.Drawing.Imaging.ImageFormat.Png);

        var settings = new PresetBlendSettings { HardEdgePercent = 65, OutputColors = 7, ReductionFactor = 5, MedianCutPercent = 35 };
        using var expected = PresetBlendProcessor.Apply(bitmap, settings);
        VerifyBlend(bitmap, settings, expected);
        using var median = PresetBlendProcessor.Apply(bitmap, settings with { MedianCutPercent = 100 });
        using var connected = PresetBlendProcessor.Apply(bitmap, settings with { MedianCutPercent = 0 });
        Require(!SamePixels(expected, median) && !SamePixels(expected, connected),
            "The intermediate palette did not differ from both endpoints");
        for (int y = 0; y < expected.Height; y++)
        for (int x = 0; x < expected.Width; x++)
            Require(median.GetPixel(x, y).A == expected.GetPixel(x, y).A &&
                connected.GetPixel(x, y).A == expected.GetPixel(x, y).A, "The palette ratio changed alpha");

        var library = new ImageLibrary(libraryPath);
        var source = library.Import(sourcePath, []);
        var catalog = new WorkspaceCatalog(libraryPath);
        catalog.SyncImages([source]);
        var main = new MainWindow(libraryPath) { Width = 1220, Height = 880, ShowActivated = false };
        try
        {
            main.EnableWorkspacePrototype();
            main.Show();
            await main.OpenWorkspaceAssetAsync(catalog.State.Assets.Single(a => a.Id == source.Id));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var editor = main.Editor;
            var command = (MenuItem)main.FindControl("presetBlendMenuItem")!;
            var menu = (MenuItem)main.FindControl("experimentalToolsMenu")!;
            Require(menu.Items.Contains(command) && command.IsEnabled, "Experimental preset blend command is missing.");
            NavigationTest.Click(main, "presetBlendMenuItem");
            var ratio = (Slider)editor.FindName("presetBlendRatioInput");
            var paletteRatio = (Slider)editor.FindName("presetBlendPaletteRatioInput");
            var colors = (IntegerInput)editor.FindName("presetBlendColorsInput");
            var factor = (IntegerInput)editor.FindName("presetBlendFactorInput");
            var apply = (Button)editor.FindName("presetBlendApplyButton");
            await WaitForAsync(() => editor.resultPreview.Image?.Size == new Size(11, 8), "Default preview did not render.");
            Require(ratio.IsVisible && apply.IsEnabled && ratio.Value == 42 && colors.Value == 48 && factor.Value == 8,
                "The tool did not open with the expected defaults.");
            Require(paletteRatio.IsVisible && paletteRatio.Value == 100 && editor.FindName("paletteBlendModeInput") is null,
                "The palette ratio should be in Make it pretty and start at its previous Median Cut output.");
            Require(editor._activeSource!.Generations.Count == 0, "Preview created a history entry.");

            ratio.Value = settings.HardEdgePercent;
            colors.Value = settings.OutputColors;
            factor.Value = settings.ReductionFactor;
            await WaitForAsync(() => editor.resultPreview.Image?.Size == expected.Size, "Changing the reduction factor did not update the preview.");
            Equal(median, editor.resultPreview.Image!);
            paletteRatio.Value = settings.MedianCutPercent;
            await WaitForAsync(() => editor.resultPreview.Image is { } preview && SamePixels(expected, preview),
                "Changing the palette ratio did not update the preview.");
            Equal(expected, editor.resultPreview.Image!);
            main.statusLabel.Text = "";
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            string panelPath = Path.Combine(folder, "preset-blend.png");
            Capture(main, panelPath);

            main.AlternativePreview = true;
            var comparison = (PixelPreview)editor.FindName("comparisonPreview");
            Require(ReferenceEquals(comparison.Image, editor.resultPreview.Image), "Comparison did not pick up the live blend.");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForAsync(() => !editor._processing && editor._activeSource!.Generations.Count == 1, "The blend was not saved.");
            var saved = editor._activeSource!.SelectedGeneration!;
            Require(saved.OperationId == ProcessingOperations.PresetBlend && saved.ParentGenerationId is null &&
                saved.RecipeSnapshot?.Steps.Single().PresetBlend == settings && saved.Settings.PresetBlend == settings,
                "The settings, including the palette ratio, were not saved in history.");
            Equal(expected, editor._downscaledResult!);
            Require(ReferenceEquals(editor.resultPreview.Image, editor._downscaledResult),
                "Apply left a live blend over the committed image.");
            var macros = new MacroStore(libraryPath);
            var macro = macros.Save(new MacroDefinition { Name = "Preset blend", Steps = saved.RecipeSnapshot!.Steps });
            var reopened = MacroStore.Read(macros.PathFor(macro.Id));
            using var replay = new WorkflowExecutor().Execute(bitmap, new ProcessingRecipe { Steps = reopened.Steps });
            Equal(expected, replay);
            Console.WriteLine("  WPF render: " + panelPath);
        }
        finally { main.Close(); }
    }

    private static void VerifyBlend(Bitmap source, PresetBlendSettings settings, Bitmap mixed)
    {
        Require(mixed.Size == new Size(17, 13), "Reduction did not round up dimensions independently.");
        using var hard = PresetBlendProcessor.Apply(source, settings with { HardEdgePercent = 100 });
        using var soft = PresetBlendProcessor.Apply(source, settings with { HardEdgePercent = 0 });
        var visibleColors = new HashSet<int>();
        bool foundTranslucency = false;
        for (int y = 0; y < mixed.Height; y++)
        for (int x = 0; x < mixed.Width; x++)
        {
            var pixel = mixed.GetPixel(x, y);
            int hardAlpha = hard.GetPixel(x, y).A, softAlpha = soft.GetPixel(x, y).A;
            Require(hardAlpha is 0 or 255, "Hard edge retained a translucent pixel.");
            Require(pixel.A == (65 * hardAlpha + 35 * softAlpha + 50) / 100, "Blend alpha does not follow the ratio.");
            if (pixel.A > 0) visibleColors.Add(pixel.ToArgb() & 0xFFFFFF);
            foundTranslucency |= pixel.A is > 0 and < 255;
        }
        Require(foundTranslucency && visibleColors.Count is > 1 and <= 7, "Mixed alpha or final RGB limit was lost.");
    }

    private static async Task WaitForAsync(Func<bool> ready, string error)
    {
        for (int attempt = 0; attempt < 400 && !ready(); attempt++) await Task.Delay(25);
        Require(ready(), error);
    }

    private static void Capture(MainWindow main, string path)
    {
        var visual = (FrameworkElement)main.Content;
        var image = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void Equal(Bitmap expected, Bitmap actual)
    {
        Require(expected.Size == actual.Size, "Output sizes differ.");
        for (int y = 0; y < expected.Height; y++)
        for (int x = 0; x < expected.Width; x++)
            Require(expected.GetPixel(x, y).ToArgb() == actual.GetPixel(x, y).ToArgb(), $"RGBA differs at {x},{y}.");
    }

    private static bool SamePixels(Bitmap expected, Bitmap actual)
    {
        if (expected.Size != actual.Size) return false;
        for (int y = 0; y < expected.Height; y++)
        for (int x = 0; x < expected.Width; x++)
            if (expected.GetPixel(x, y).ToArgb() != actual.GetPixel(x, y).ToArgb()) return false;
        return true;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
