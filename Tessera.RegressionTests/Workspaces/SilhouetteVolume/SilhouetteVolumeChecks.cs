using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Tessera.Core.Imaging;
using Tessera.Desktop;
using Brushes = System.Drawing.Brushes;
using Color = System.Drawing.Color;
using Localization = Tessera.Desktop.Localization;

namespace Tessera.RegressionTests;

internal static class SilhouetteVolumeChecks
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
                catch (Exception error) { failure = error; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60))) throw new TimeoutException("The silhouette editor check timed out.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static async Task VerifyAsync()
    {
        VerifyInputMasks();
        string folder = Path.GetFullPath(Path.Combine("artifacts", "silhouette-volume", "editor-verification", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        string libraryPath = Path.Combine(folder, "library");
        string sourcePath = Path.Combine(folder, "rectangle.png");
        string blankPath = Path.Combine(folder, "white.png");
        string grayscalePath = Path.Combine(folder, "grayscale.png");
        string invalidPath = Path.Combine(folder, "colored.png");
        using (var mask = new Bitmap(72, 48))
        {
            using var draw = Graphics.FromImage(mask);
            draw.Clear(Color.White);
            draw.FillRectangle(Brushes.Black, 12, 8, 48, 32);
            mask.Save(sourcePath, System.Drawing.Imaging.ImageFormat.Png);
            draw.Clear(Color.White);
            mask.Save(blankPath, System.Drawing.Imaging.ImageFormat.Png);
            draw.Clear(Color.White);
            using var dark = new SolidBrush(Color.FromArgb(64, 64, 64));
            using var light = new SolidBrush(Color.FromArgb(192, 192, 192));
            draw.FillRectangle(dark, 12, 8, 48, 16);
            draw.FillRectangle(light, 12, 24, 48, 16);
            mask.Save(grayscalePath, System.Drawing.Imaging.ImageFormat.Png);
            draw.Clear(Color.Bisque);
            draw.FillRectangle(Brushes.Black, 12, 8, 48, 32);
            mask.Save(invalidPath, System.Drawing.Imaging.ImageFormat.Png);
        }

        var library = new ImageLibrary(libraryPath);
        var source = library.Import(sourcePath, []);
        var blank = library.Import(blankPath, [source]);
        var grayscale = library.Import(grayscalePath, [source, blank]);
        var invalid = library.Import(invalidPath, [source, blank, grayscale]);
        using (var resultImage = new Bitmap(48, 72))
        {
            using var draw = Graphics.FromImage(resultImage);
            draw.Clear(Color.White);
            draw.FillRectangle(Brushes.Black, 16, 8, 16, 56);
            source.Generations.Add(library.SaveGeneration(source, resultImage, null, new GenerationEntry()));
        }
        var catalog = new WorkspaceCatalog(libraryPath);
        catalog.SyncImages([source, blank, grayscale, invalid]);
        var asset = catalog.State.Assets.Single(a => a.Id == source.Id);
        var blankAsset = catalog.State.Assets.Single(a => a.Id == blank.Id);
        var grayscaleAsset = catalog.State.Assets.Single(a => a.Id == grayscale.Id);
        var invalidAsset = catalog.State.Assets.Single(a => a.Id == invalid.Id);
        asset.SelectedResult = source.Generations.Single().Id;
        catalog.Save();

        const int wideWidth = 1440;
        var main = new MainWindow(libraryPath) { Width = wideWidth, Height = 880, ShowActivated = false };
        double minimumWidth = main.MinWidth;
        main.MinWidth = wideWidth;
        try
        {
            main.EnableWorkspacePrototype();
            main.Show();
            Require(main.FindName("librarySilhouetteVolumeMenuItem") is null, "The library still has a separate silhouette entry point.");
            await main.OpenWorkspaceAssetAsync(asset);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var menu = (Menu)main.FindControl("mainMenu")!;
            var experimental = (MenuItem)main.FindControl("experimentalToolsMenu")!;
            var command = (MenuItem)main.FindControl("silhouetteVolumeMenuItem")!;
            Require(menu.Items.Contains(experimental) && experimental.Items.Contains(command) && command.IsEnabled, "The editor command is missing.");

            var tool = main.Editor.Silhouette;
            var preview = Get<System.Windows.Controls.Image>("previewImage");
            var stage = Get<Border>("previewStage");
            var create = Get<Button>("createButton");
            var caption = Get<TextBlock>("sourceLabel");
            var status = Get<TextBlock>("statusText");
            var surface = Get<ComboBox>("surfaceInput");
            var active = main.Editor._activeSource!;
            var parent = active.Generations.Single();
            main.Editor.generationStrip.SelectedItem = parent;
            Require(main.Editor.ProcessingBasis == 1, "The test did not select the editor result.");
            NavigationTest.Click(main, "silhouetteVolumeMenuItem");
            await WaitForAsync(() => stage.IsVisible && preview.Source is BitmapSource && create.IsEnabled, "The selected result preview did not open.");
            Require(main.OwnedWindows.Count == 0 && main.Editor.Dock.IsShownInDock(SilhouetteVolumeTool.ToolKey) &&
                ReferenceEquals(stage.Parent, main.Editor.resultPreviewHost), "The tool did not use the editor dock and preview.");
            main.PreviewBackground = 3;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Require(ReferenceEquals(stage.Background, main.Editor.resultPreview.Background), "The tool did not follow the editor preview background.");
            Click(Get<Button>("frontButton"));
            await WaitForAsync(() => preview.Source is BitmapSource { PixelWidth: 48, PixelHeight: 72 } image &&
                Measure(image).Height > Measure(image).Width, "The preview did not use the selected result.");
            Require(caption.Text == $"{active.Label} · {parent.Label}", "The tool did not identify the selected history result.");

            var resultPreview = preview.Source;
            main.Editor.ProcessingBasis = 0;
            await WaitForAsync(() => preview.Source is BitmapSource { PixelWidth: 72, PixelHeight: 48 } && create.IsEnabled, "Changing the editor selection did not load the source.");
            Require(!ReferenceEquals(resultPreview, preview.Source) && caption.Text == active.Label, "The source preview is stale.");

            var sourceFront = preview.Source;
            Click(Get<Button>("sideButton"));
            await WaitForAsync(() => preview.Source is BitmapSource && !ReferenceEquals(preview.Source, sourceFront), "The side view did not render.");
            var binarySide = (BitmapSource)preview.Source;
            await main.OpenWorkspaceAssetAsync(grayscaleAsset);
            NavigationTest.Click(main, "silhouetteVolumeMenuItem");
            Click(Get<Button>("sideButton"));
            await WaitForAsync(() => preview.Source is BitmapSource side && create.IsEnabled && SamePixels(binarySide, side),
                "The grayscale mask did not render the same side view as its binary silhouette.");

            await main.OpenWorkspaceAssetAsync(invalidAsset);
            NavigationTest.Click(main, "silhouetteVolumeMenuItem");
            await WaitForAsync(() => status.Text == Localization.Text("SilhouetteVolumeInvalidMask"), "A colored image was accepted as a grayscale mask.");
            Require(preview.Source is null && !surface.IsEnabled && !create.IsEnabled, "An invalid mask enabled the tool or reused a previous frame.");
            Capture(main, Path.Combine(folder, "rejected-mask.png"));
            Click(create);
            Require(main.Editor._activeSource!.Generations.Count == 0, "An invalid mask created a history entry.");

            await main.OpenWorkspaceAssetAsync(blankAsset);
            NavigationTest.Click(main, "silhouetteVolumeMenuItem");
            await WaitForAsync(() => status.Text == Localization.Text("SilhouetteVolumeEmptyMask"), "A white mask did not show the empty-mask message.");
            Require(preview.Source is null && !create.IsEnabled, "An empty mask showed a fallback figure or enabled history creation.");
            await main.OpenWorkspaceAssetAsync(asset);
            active = main.Editor._activeSource!;
            parent = active.Generations.Single();
            main.Editor.generationStrip.SelectedItem = parent;
            main.MinWidth = minimumWidth;
            main.Width = 560;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var more = (MenuItem)main.FindControl("moreMenu")!;
            Require(menu.Items.Contains(more) && more.Items.Contains(experimental), "The editor command is missing from overflow.");
            NavigationTest.Click(main, "silhouetteVolumeMenuItem");
            await WaitForAsync(() => preview.Source is BitmapSource && create.IsEnabled, "The selected parent could not be rendered.");
            surface.SelectedIndex = 1;
            tool.ApplyColor(System.Windows.Media.Color.FromRgb(0x35, 0x6f, 0xe0));
            Click(Get<Button>("frontButton"));
            await WaitForAsync(() => preview.Source is BitmapSource && create.IsEnabled, "The changed render settings did not complete.");
            main.MinWidth = wideWidth;
            main.Width = wideWidth;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture(main, Path.Combine(folder, "editor-preview.png"));
            Click(create);
            await WaitForAsync(() => active.Generations.Count == 2 && !main.Editor._processing && !stage.IsVisible, "The render was not added to the normal result history.");
            var result = active.SelectedGeneration!;
            Require(result.OperationId == SilhouetteVolumeTool.OperationId && result.ParentGenerationId == parent.Id &&
                result.PreservesTransparency && result.Width == 48 && result.Height == 72 && main.CanSaveImage,
                "The saved render did not inherit the selected history parent or normal export.");
            string path = main._library.ResultPath(active, result);
            using var resultPng = File.OpenRead(path);
            using var bitmap = new Bitmap(resultPng);
            var middle = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            Require(bitmap.GetPixel(0, 0).A == 0 && middle.A == 255 && middle.B > middle.R,
                "The saved PNG did not preserve the rendered color and transparency.");

            NavigationTest.Click(main, "silhouetteVolumeMenuItem");
            await WaitForAsync(() => status.Text == Localization.Text("SilhouetteVolumeInvalidMask"), "A colored transparent history result was accepted as a mask.");
            Require(!create.IsEnabled && preview.Source is null, "Reopening on a non-mask displayed stale geometry.");
            main.Editor.generationStrip.SelectedItem = parent;
            await WaitForAsync(() => create.IsEnabled && preview.Source is BitmapSource, "The tool did not recover when a valid mask was selected.");

            T Get<T>(string name) where T : FrameworkElement => (T)tool.FindName(name);
        }
        finally { main.Close(); }
    }

    private static void VerifyInputMasks()
    {
        Require(SilhouetteMask.TryFromGrayscaleBgra32([255, 255, 255, 255], 1, 1, out var white) && white.IsEmpty,
            "An all-white mask was not recognized as empty.");
        Require(SilhouetteMask.TryFromGrayscaleBgra32([0, 0, 0, 255], 1, 1, out var black) && !black.IsEmpty,
            "An opaque black pixel did not become foreground.");
        Require(SilhouetteMask.TryFromGrayscaleBgra32([0, 0, 0, 255, 255, 255, 255, 255], 2, 1, out var mixed) && !mixed.IsEmpty,
            "A black-and-white mask could not be loaded.");
        Require(SilhouetteMask.TryFromGrayscaleBgra32([254, 254, 254, 255], 1, 1, out var light) && !light.IsEmpty,
            "A light gray foreground pixel was discarded.");
        Require(!SilhouetteMask.TryFromGrayscaleBgra32([255, 0, 0, 255], 1, 1, out _),
            "A colored pixel was accepted.");
        Require(!SilhouetteMask.TryFromGrayscaleBgra32([0, 0, 0, 0], 1, 1, out _) &&
            !SilhouetteMask.TryFromGrayscaleBgra32([255, 255, 255, 254], 1, 1, out _),
            "Transparent or partial-alpha pixels were accepted.");

        int width = SilhouetteMask.MaximumSize * 2;
        var whiteStrip = new byte[width * 4];
        Array.Fill(whiteStrip, (byte)255);
        whiteStrip[0] = 254;
        Require(!SilhouetteMask.TryFromGrayscaleBgra32(whiteStrip, width, 1, out _),
            "An invalid pixel at a coordinate skipped by resampling was accepted.");

        const int size = 16;
        var pixels = new byte[size * size * 4];
        var binaryPixels = new byte[pixels.Length];
        Array.Fill(pixels, (byte)255);
        Array.Fill(binaryPixels, (byte)255);
        for (int y = 2; y < 14; y++)
        for (int x = 2; x < 14; x++)
        {
            int offset = (y * size + x) * 4;
            byte gray = y < 8 ? (byte)64 : (byte)192;
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = gray;
            binaryPixels[offset] = binaryPixels[offset + 1] = binaryPixels[offset + 2] = 0;
        }
        if (!SilhouetteMask.TryFromGrayscaleBgra32(pixels, size, size, out var grayMask) ||
            !SilhouetteMask.TryFromGrayscaleBgra32(binaryPixels, size, size, out var binaryMask))
            throw new InvalidOperationException("The silhouette fixtures were rejected.");
        foreach (var mode in Enum.GetValues<ESilhouetteSurface>())
        {
            var grayPart = SilhouetteModel.Build(grayMask, mode).Parts.Single();
            var binaryPart = SilhouetteModel.Build(binaryMask, mode).Parts.Single();
            Require(grayPart.Method == binaryPart.Method && grayPart.Vertices.SequenceEqual(binaryPart.Vertices) &&
                grayPart.Normals.SequenceEqual(binaryPart.Normals) && grayPart.Triangles.SequenceEqual(binaryPart.Triangles),
                "The foreground shades changed the mesh for the same contour.");
        }
    }

    private static bool SamePixels(BitmapSource first, BitmapSource second)
    {
        if (first.PixelWidth != second.PixelWidth || first.PixelHeight != second.PixelHeight || first.Format != second.Format)
            return false;
        int stride = first.PixelWidth * 4;
        var left = new byte[stride * first.PixelHeight];
        var right = new byte[left.Length];
        first.CopyPixels(left, stride, 0);
        second.CopyPixels(right, stride, 0);
        return left.AsSpan().SequenceEqual(right);
    }

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static async Task WaitForAsync(Func<bool> ready, string error)
    {
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (!ready() && DateTime.UtcNow < deadline) await Task.Delay(25);
        Require(ready(), error);
    }

    private static (int Width, int Height) Measure(BitmapSource source)
    {
        int stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        int left = source.PixelWidth, right = -1, top = source.PixelHeight, bottom = -1;
        for (int y = 0; y < source.PixelHeight; y++)
        for (int x = 0; x < source.PixelWidth; x++)
        {
            if (pixels[y * stride + x * 4 + 3] == 0) continue;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        return (right - left + 1, bottom - top + 1);
    }

    private static void Capture(Window window, string path)
    {
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
