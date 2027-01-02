using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Tessera.Desktop;
using Tessera.Core.Imaging;
using Tessera.Core.Workflows;
using Bitmap = System.Drawing.Bitmap;
using Color = System.Drawing.Color;

namespace Tessera.RegressionTests;

internal static class AsciiPreviewChecks
{
    public static void Run()
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { Verify(); } catch (Exception ex) { failure = ex; } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60))) throw new Exception("ASCII preview check timed out");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void Verify()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string folder = Path.GetFullPath(Path.Combine("artifacts", "wpf", "ascii-preview", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "source.png");
        using var source = new Bitmap(48, 32);
        using (var graphics = System.Drawing.Graphics.FromImage(source))
        {
            graphics.Clear(Color.White);
            graphics.FillRectangle(System.Drawing.Brushes.Black, 6, 4, 28, 20);
            graphics.FillRectangle(System.Drawing.Brushes.Gray, 29, 10, 12, 16);
        }
        source.Save(path);
        var window = new MainWindow(Path.Combine(folder, "library")) { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            window.Show(); Pump();
            WindowTestAccess.Invoke(window, "LoadImage", BindingFlags.Instance | BindingFlags.NonPublic, [path]);
            NavigationTest.Click(window, "asciiMenuItem"); Pump();
            var toggle = (CheckBox)window.FindControl("asciiLivePreviewInput");
            var preview = (PixelPreview)window.FindControl("resultPreview");
            var badge = (Border)window.FindControl("livePreviewFrame");
            toggle.IsChecked = true;
            Until(() => badge.Visibility == Visibility.Visible && preview.Image is not null);
            var editor = window.Editor;
            Require(editor.asciiColorModeInput.SelectedIndex == (int)AsciiColorMode.Source &&
                editor.asciiAutoContrastInput.IsChecked == true, "Source ink and auto contrast should be on by default");
            Require(editor.asciiBackgroundSwatch.Background is SolidColorBrush { Color: var background } && background == Colors.Black,
                "ASCII background swatch is not black by default");
            Require(editor.asciiManualInput.IsVisible && editor.asciiManualInput.IsChecked == false &&
                editor.asciiManualControls.Visibility == Visibility.Collapsed && !editor.asciiRamp.IsVisible &&
                editor.asciiRamp.Children.OfType<Canvas>().Single().Children.Count == 0,
                "Automatic ASCII showed or built the manual ramp");
            Require(editor.FindName("asciiKeepSourceSizeInput") is null, "ASCII still has a source-size switch");
            using var expected = ImageFilters.RenderAscii(source, new AsciiSettings
                { ColorMode = AsciiColorMode.Source, AutoContrast = true, KeepSourceSize = false, FitAutomaticColumns = true }, out _);
            Equal(expected, preview.Image!);

            var first = preview.Image;
            ((TextBox)window.FindControl("asciiCharactersInput")).Text = "@ ";
            Until(() => badge.Visibility == Visibility.Visible && preview.Image is not null && !ReferenceEquals(preview.Image, first));
            using var changed = ImageFilters.RenderAscii(source, new AsciiSettings
                { ColorMode = AsciiColorMode.Source, AutoContrast = true, Characters = "@ ", KeepSourceSize = false, FitAutomaticColumns = true }, out _);
            Equal(changed, preview.Image!);
            toggle.IsChecked = false; Pump();
            Require(badge.Visibility == Visibility.Collapsed && preview.Image is null, "ASCII preview remained after switching it off");
            ((Button)window.FindControl("asciiRenderButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => ActiveSource().Generations.Count == 1 && !Processing());
            var saved = ActiveSource().Generations.Single();
            Require(saved.AppliedRecipe?.Steps.Single().Ascii is { KeepSourceSize: false, FitAutomaticColumns: true } ascii &&
                ascii.FontSize == ImageFilters.DefaultAsciiFontSize && toggle.IsChecked == false,
                "Saved ASCII history lost the native glyph size or kept live preview enabled");

            var card = (Grid)((DataTemplate)window.Editor.FindResource("GenerationCardTemplate")).LoadContent();
            card.Resources.MergedDictionaries.Add(window.Resources);
            card.DataContext = saved;
            card.Measure(new System.Windows.Size(112, 58)); card.Arrange(new Rect(0, 0, 112, 58)); card.UpdateLayout();
            var remove = card.Children.OfType<Button>().Single();
            Require(card.Children.OfType<ResultIcon>().Single().Width == 32 &&
                card.Children.OfType<TextBlock>().Count() == 0 &&
                AutomationProperties.GetName(remove) == saved.RemoveDescription &&
                remove.HorizontalAlignment == HorizontalAlignment.Right && remove.VerticalAlignment == VerticalAlignment.Top,
                "Result card lost its large icon, text-free layout or upper-right remove button");
            Require(card.ToolTip is ToolTip { ContentTemplate: not null } &&
                saved.ResultTreeDescription.Contains($"Размер: {changed.Width} × {changed.Height} px") &&
                saved.ResultTreeDescription.Contains("Создан:"), "Result card lost its standardized hint");
            var render = new RenderTargetBitmap(112, 58, 96, 96, PixelFormats.Pbgra32);
            render.Render(card);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(render));
            using var file = File.Create(Path.Combine(folder, "result-card.png")); encoder.Save(file);
            var tooltip = (ToolTip)card.ToolTip;
            var hintContent = (FrameworkElement)tooltip.ContentTemplate!.LoadContent();
            hintContent.Resources.MergedDictionaries.Add(window.Resources);
            hintContent.DataContext = saved;
            hintContent.Measure(new System.Windows.Size(360, 300));
            hintContent.Arrange(new Rect(0, 0, hintContent.DesiredSize.Width, hintContent.DesiredSize.Height));
            hintContent.UpdateLayout();
            var hintRender = new RenderTargetBitmap((int)Math.Ceiling(hintContent.ActualWidth), (int)Math.Ceiling(hintContent.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            hintRender.Render(hintContent);
            var hintEncoder = new PngBitmapEncoder(); hintEncoder.Frames.Add(BitmapFrame.Create(hintRender));
            using var hintFile = File.Create(Path.Combine(folder, "result-hint.png")); hintEncoder.Save(hintFile);

            string output = Path.Combine(folder, "ascii-export.png");
            var save = (Task)WindowTestAccess.Invoke(window, "SaveResultWithProgressAsync", BindingFlags.Instance | BindingFlags.NonPublic, [output])!;
            Until(() => save.IsCompleted); save.GetAwaiter().GetResult();
            using (var exported = new Bitmap(output)) Equal(changed, exported);
            using (var librarySource = ImageLibrary.ReadBitmap(new ImageLibrary(Path.Combine(folder, "library")).SourcePath(ActiveSource())))
                Equal(source, librarySource);
            using (var original = new Bitmap(path)) Equal(source, original);
            WindowTestAccess.Invoke(window, "SaveResult", BindingFlags.Instance | BindingFlags.NonPublic, [output]);
            using (var exported = new Bitmap(output)) Equal(changed, exported);
            string internalPath = new ImageLibrary(Path.Combine(folder, "library")).SourcePath(ActiveSource());
            try
            {
                WindowTestAccess.Invoke(window, "SaveResult", BindingFlags.Instance | BindingFlags.NonPublic, [internalPath]);
                throw new Exception("Internal Tessera source was unexpectedly writable through export");
            }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException) { }

            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Require(ActiveSource().Generations.Count == 0, "The result card cross did not remove its generation");
            ((Button)window.FindControl("asciiRenderButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => ActiveSource().Generations.Count == 1 && !Processing());
            var second = ActiveSource().Generations.Single();
            var strip = (ListBox)window.FindControl("generationStrip");
            strip.SelectedItem = second; Pump();
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Delete)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            strip.RaiseEvent(key); Pump();
            Require(key.Handled && ActiveSource().Generations.Count == 0, "Delete did not perform the cross's removal action");
            VerifyQuantizedInput(window, folder);
        }
        finally { window.Close(); Pump(); }

        SourceEntry ActiveSource() => (SourceEntry)WindowTestAccess.GetField(window, "_activeSource", BindingFlags.Instance | BindingFlags.NonPublic)!;
        bool Processing() => (bool)WindowTestAccess.GetField(window, "_processing", BindingFlags.Instance | BindingFlags.NonPublic)!;
    }

    private static void VerifyQuantizedInput(MainWindow window, string folder)
    {
        var editor = window.Editor;
        string path = Path.Combine(folder, "gradient.png");
        using var source = new Bitmap(128, 192);
        for (int y = 0; y < 192; y++)
            for (int x = 0; x < 128; x++)
                source.SetPixel(x, y, Color.FromArgb(x * 2, x * 2, x * 2));
        source.Save(path);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        WindowTestAccess.Invoke(window, "LoadImage", flags, [path]);
        var document = editor.ActiveSource!;
        editor.quantizationColorModeInput.IsChecked = true;
        editor.quantizationColorsInput.Value = 8;
        editor.Tools.ApplyColorsOnly(null, EventArgs.Empty);
        Until(() => !editor._processing && document.Generations.Count == 1);
        var quantized = document.SelectedGeneration!;
        using var input = (Bitmap)editor._downscaledResult!.Clone();
        Require(quantized.OperationId == ProcessingOperations.Colors && input.Size == source.Size, "Missing quantization stage");
        var automatic = ImageFilters.GetAsciiLayout(source.Size, editor.Tools.CaptureAsciiSettings());
        Pump();
        Capture(editor.asciiToolGroup, "ascii-auto.png");
        Require(editor.asciiWarning.IsVisible && automatic.Sparse && editor.asciiLayoutLabel.Text.Contains($"{automatic.Columns} × {automatic.Rows}"),
            "Auto width did not explain the sparse grid");
        Require(automatic.Width == automatic.Columns * automatic.CellWidth && automatic.Height == automatic.Rows * automatic.CellHeight &&
            Math.Abs(automatic.Width - source.Width) <= automatic.CellWidth / 2,
            "Auto width did not fit the source with native glyphs");
        editor.Tools.RestoreAsciiSettings(new AsciiSettings
            { Columns = 80, KeepSourceSize = true, ColorMode = AsciiColorMode.Source, AutoContrast = true });
        var expanded = ImageFilters.GetAsciiLayout(source.Size, editor.Tools.CaptureAsciiSettings());
        Require(expanded.Columns == 80 && expanded.Width == 80 * expanded.CellWidth && expanded.Height == expanded.Rows * expanded.CellHeight &&
            !editor.asciiWarning.IsVisible && editor.asciiLayoutLabel.Text.Contains($"{expanded.Width} × {expanded.Height}"),
            "Legacy settings reintroduced squeezed glyphs or an incorrect layout");

        editor.asciiColumnsInput.Value = 40;
        editor.asciiCharactersInput.Text = "@.";
        editor.asciiDitherInput.IsChecked = true;
        editor.asciiLivePreviewInput.IsChecked = true;
        Require(editor.previewActivity.IsVisible, "Missing local progress while waiting for ASCII preview");
        editor.previewArea.UpdateLayout();
        Capture(editor.previewArea, "ascii-updating.png");
        Until(() => editor.livePreviewFrame.IsVisible && !editor.previewActivity.IsVisible);
        using var expected = ImageFilters.RenderAscii(input, editor.Tools.CaptureAsciiSettings(), out string text);
        Require(text.Contains('@') && text.Contains('.') && text.Split(Environment.NewLine).All(row => row.Length == 40),
            "Dithered 40-column grid lost characters");
        Equal(expected, editor.resultPreview.Image!);
        editor.comparisonStage.SelectedIndex = 1;
        Require(editor.AlternativePreview && ReferenceEquals(editor.Preview.ComparisonSurface.Image, editor.resultPreview.Image),
            "Alternative view did not display the live ASCII result");
        CompareWithInput();
        editor.asciiRenderButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Until(() => !editor._processing && document.Generations.Count == 2);
        var rendered = document.SelectedGeneration!;
        Require(rendered.ParentGenerationId == quantized.Id && editor.asciiInputLabel.Text.Contains(quantized.Label),
            "Rendered raster replaced the ASCII input");
        Equal(expected, editor._downscaledResult!);
        Require(Export("after") == text, "TXT reprocessed the rendered image");
        editor.asciiInvertSourceInput.IsChecked = true;
        string edited = Export("inverted");
        Require(edited != text && edited == ImageFilters.ToAscii(input, editor.Tools.CaptureAsciiSettings()), "Edited grid reused stale TXT");
        editor.asciiInvertSourceInput.IsChecked = false;
        editor.comparisonStage.SelectedIndex = 1;
        CompareWithInput();
        Require(document.SelectedGeneration == rendered && editor.ProcessingBasis == 1, "Comparison changed the processing stage");
        editor.SelectGeneration(quantized);
        Require(Export("before") == text, "TXT differs before and after rendering");
        editor.SelectGeneration(rendered);
        editor.asciiManualInput.IsChecked = true;
        Pump();
        Require(editor.asciiRamp.IsVisible, "Enabling manual thresholds did not show the ramp");
        editor.asciiRamp.MoveThreshold(1, 173);
        var rows = editor.asciiRamp.Children.OfType<StackPanel>().Single();
        var firstRow = rows.Children.OfType<DockPanel>().First();
        var choose = firstRow.Children.OfType<Button>().Last();
        PickColor(choose, "#FF4500");
        Require(editor.asciiRamp.CharacterColors?['@'] == Color.OrangeRed.ToArgb(), "The built-in picker did not apply the character color");
        Require(editor.Tools.CaptureAsciiSettings().Thresholds is [0, 173], "Moving a marker did not update manual thresholds");
        PickColor(editor.asciiBackgroundButton, "#2E8B57");
        Require(editor.asciiBackgroundSwatch.Background is SolidColorBrush { Color: var chosen } && chosen == Colors.SeaGreen,
            "The background swatch did not follow the picker");
        editor.asciiManualInput.IsChecked = false;
        Pump();
        Require(editor.asciiManualControls.Visibility == Visibility.Collapsed && !editor.asciiRamp.IsVisible &&
            editor.Tools.CaptureAsciiSettings().Thresholds is null, "Disabling manual thresholds did not hide the ramp");
        editor.asciiManualInput.IsChecked = true;
        Pump();
        Require(editor.asciiRamp.IsVisible && editor.Tools.CaptureAsciiSettings().Thresholds is [0, 173],
            "Turning manual thresholds back on did not restore the ramp");
        editor.comparisonStage.SelectedIndex = 1;
        Pump();
        Capture(editor.asciiToolGroup, "ascii-tool.png");
        Capture(editor.previewArea, "ascii-comparison.png");
        editor.asciiRenderButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Until(() => !editor._processing && document.Generations.Count == 3);
        var manual = document.SelectedGeneration!;
        Capture(editor.previewArea, "ascii-colored.png");
        WindowTestAccess.Invoke(window, "DockFloatingTool", flags, ["ascii"]);
        Pump();
        Require(editor.Dock.IsShownInDock("ascii") && editor.asciiRamp.IsVisible, "Ramp disappeared when docked");
        Capture(editor.asciiToolGroup, "ascii-docked.png");
        Require(manual.ParentGenerationId == quantized.Id, "Repeated render created a nested ASCII stage");
        editor.Tools.RestoreAsciiSettings(new AsciiSettings { Characters = "abc", ColorMode = AsciiColorMode.Source });
        editor.SelectGeneration(manual);
        var settings = editor.Tools.CaptureAsciiSettings();
        Require(editor.asciiRamp.IsVisible && settings.Characters == "@." && settings.Thresholds is [0, 173] &&
            settings.CharacterColors?['@'] == Color.OrangeRed.ToArgb(), "History lost manual thresholds or colors");
        Require(settings.BackgroundArgb == Color.SeaGreen.ToArgb() &&
            editor.asciiBackgroundSwatch.Background is SolidColorBrush { Color: var restored } && restored == Colors.SeaGreen,
            "The background swatch did not follow the saved ASCII settings");
        Require(Export("manual") == ImageFilters.ToAscii(input, settings), "Manual TXT did not follow the saved settings");
        using var output = new WorkflowExecutor().Execute(input, manual.AppliedRecipe!);
        Equal(output, editor._downscaledResult!);
        editor.asciiRamp.SetColor('@', null);
        Require(editor.Tools.CaptureAsciiSettings().CharacterColors is null, "Per-character reset retained a color");
        editor.asciiRampPresetInput.SelectedIndex = 0;
        Pump();
        Capture(editor.asciiToolGroup, "ascii-standard.png");
        document.Generations.Remove(quantized);
        Require(!editor.asciiRenderButton.IsEnabled && !editor.asciiSaveTextButton.IsEnabled && editor.asciiWarning.IsVisible,
            "Missing parent silently fell back to a raster");
        Console.WriteLine($"  ASCII {automatic.Columns} x {automatic.Rows} auto, 80 columns {expanded.Width} x {expanded.Height} px, before/after TXT, palette and comparison verified in {folder}");

        void PickColor(Button button, string hex)
        {
            var owner = Window.GetWindow(button)!;
            owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                var dialog = owner.OwnedWindows.OfType<ColorReplaceWindow>().Single();
                try
                {
                    ((TextBox)dialog.FindName("newHexInput")).Text = hex;
                    ((Button)dialog.FindName("replaceButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }

        void CompareWithInput()
        {
            editor.Preview.ComparisonSurface.Focus();
            KeyEventArgs KeyEvent(bool up) => new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Space)
                { RoutedEvent = up ? Keyboard.PreviewKeyUpEvent : Keyboard.PreviewKeyDownEvent };
            WindowTestAccess.Invoke(window, "ComparisonKeyDown", flags, [window, KeyEvent(false)]);
            Equal(input, editor.Preview.ComparisonSurface.Image!);
            WindowTestAccess.Invoke(window, "ComparisonKeyUp", flags, [window, KeyEvent(true)]);
            Equal(expected, editor.Preview.ComparisonSurface.Image!);
        }

        string Export(string name)
        {
            string target = Path.Combine(folder, name + ".txt");
            var task = (Task)WindowTestAccess.Invoke(window, "SaveAsciiTextAsync", flags, [target])!;
            Until(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
            return File.ReadAllText(target);
        }

        void Capture(FrameworkElement element, string fileName)
        {
            var target = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            target.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var stream = File.Create(Path.Combine(folder, fileName));
            encoder.Save(stream);
        }
    }

    private static void Equal(Bitmap expected, Bitmap actual)
    {
        Require(expected.Size == actual.Size, "ASCII preview dimensions differ");
        for (int y = 0; y < expected.Height; y++)
        for (int x = 0; x < expected.Width; x++)
            Require(expected.GetPixel(x, y).ToArgb() == actual.GetPixel(x, y).ToArgb(), $"ASCII preview pixel differs at {x},{y}");
    }

    private static void Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (!condition() && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(5); }
        Require(condition(), "ASCII preview update timed out"); Pump();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
