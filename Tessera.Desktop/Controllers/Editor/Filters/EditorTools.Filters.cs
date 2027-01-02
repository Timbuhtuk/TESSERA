using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using Microsoft.Win32;
using Tessera.Core.Imaging;
using Bitmap = System.Drawing.Bitmap;
using DrawingColor = System.Drawing.Color;

namespace Tessera.Desktop;

internal sealed partial class EditorTools
{
    private bool _updatingAsciiRamp;

    private int _asciiForegroundArgb = DrawingColor.White.ToArgb();

    private int _asciiBackgroundArgb = DrawingColor.Black.ToArgb();

    internal void InitializeFilters()
    {
        _editor.monochromeButton.Click += (_, _) => ApplyMonochrome();
        _editor.sharpenButton.Click += (_, _) => ApplySharpen();
        _editor.sharpenDescription.Text = Localization.Text("StrengthensEdgesAfterDownscalingWithoutChanging");
        _editor.sharpenStrengthLabel.Text = Localization.Text("Strength");
        _editor.sharpenThresholdLabel.Text = Localization.Text("Threshold064");
        _editor.sharpenButton.Content = Localization.Text("SharpenImage");
        _editor.sharpenThresholdInput.ToolTip = Localization.Text("ColorChangesBelowThresholdAreLeft");
        AutomationProperties.SetName(_editor.sharpenStrengthInput, _editor.sharpenStrengthLabel.Text);
        AutomationProperties.SetName(_editor.sharpenThresholdInput, _editor.sharpenThresholdLabel.Text);
        _editor.sharpenStrengthInput.ValueChanged += (_, _) => { RefreshFilterState(); _editor.Preview.ScheduleLiveToolPreviews(); };
        _editor.sharpenThresholdInput.ValueChanged += (_, _) => _editor.Preview.ScheduleLiveToolPreviews();
        _editor.asciiActions.SizeChanged += (_, e) => _editor.asciiActions.Columns = e.NewSize.Width < 350 ? 1 : 2;
        _editor.asciiSaveTextButton.Click += (_, _) => SaveAsciiText();
        _editor.asciiRenderButton.Click += (_, _) => RenderAsciiImage();
        _editor.asciiRampPresetInput.SelectionChanged += (_, _) => ApplyAsciiRampPreset();
        _editor.asciiCharactersInput.TextChanged += (_, _) =>
        {
            MarkAsciiRampCustom();
            _editor.asciiRamp.SetCharacters(_editor.asciiCharactersInput.Text);
            RefreshAsciiState();
        };
        _editor.asciiRamp.ChooseColor += ChooseCharacterColor;
        _editor.asciiRamp.ColorsChanged += _editor.Preview.ScheduleLiveToolPreviews;
        _editor.asciiRamp.ThresholdChanged += _editor.Preview.ScheduleLiveToolPreviews;
        _editor.asciiManualInput.Checked += (_, _) => _editor.asciiManualControls.Visibility = Visibility.Visible;
        _editor.asciiManualInput.Unchecked += (_, _) => _editor.asciiManualControls.Visibility = Visibility.Collapsed;
        _editor.asciiResetRamp.Click += (_, _) => _editor.asciiRamp.ResetLevels();
        _editor.asciiColumnsInput.ValueChanged += (_, _) => RefreshAsciiState();
        _editor.asciiColumnsLabel.Text = Localization.Text("Width0Auto");
        _editor.asciiColumnsInput.ToolTip = Localization.Text("CharactersPerLine");
        _editor.asciiColorModeLabel.Text = Localization.Text("CharacterColor");
        ((System.Windows.Controls.ComboBoxItem)_editor.asciiColorModeInput.Items[0]).Content = Localization.Text("Monochrome");
        ((System.Windows.Controls.ComboBoxItem)_editor.asciiColorModeInput.Items[1]).Content = Localization.Text("FromSource");
        ((System.Windows.Controls.ComboBoxItem)_editor.asciiColorModeInput.Items[2]).Content = Localization.Text("CustomColor");
        _editor.asciiColorModeInput.SelectionChanged += (_, _) => UpdateAsciiColorControls();
        _editor.asciiForegroundButton.Click += (_, _) => ChooseAsciiColor(foreground: true);
        _editor.asciiBackgroundButton.Click += (_, _) => ChooseAsciiColor(foreground: false);
        UpdateAsciiColorControls();
        _editor.asciiRamp.SetCharacters(_editor.asciiCharactersInput.Text);
        _editor.asciiDitherInput.Content = Localization.Text("OrderedDithering");
        _editor.asciiDitherInput.ToolTip = Localization.Text("MixesNeighboringGlyphDensitiesForSmoother");
        ApplyAsciiRampPreset();
        RefreshFilterState();
    }

    private void UpdateAsciiColorControls()
    {
        if (_editor.asciiColorModeInput is null) return;
        var mode = (AsciiColorMode)_editor.asciiColorModeInput.SelectedIndex;
        _editor.asciiForegroundButton.Visibility = mode == AsciiColorMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        _editor.asciiBackgroundButton.Visibility = mode == AsciiColorMode.Monochrome ? Visibility.Collapsed : Visibility.Visible;
        _editor.asciiRamp.SetDefaultColor(mode == AsciiColorMode.Source ? Localization.Text("AsciiAutoColor") :
            PaletteColorEntry.FormatHex(mode == AsciiColorMode.Custom ? DrawingColor.FromArgb(_asciiForegroundArgb) : DrawingColor.White));
        _editor.asciiForegroundButton.Content = Localization.Text("CharacterColor") + ": " +
            PaletteColorEntry.FormatHex(DrawingColor.FromArgb(_asciiForegroundArgb));
        var background = DrawingColor.FromArgb(_asciiBackgroundArgb);
        _editor.asciiBackgroundSwatch.Background = new SolidColorBrush(Color.FromArgb(background.A, background.R, background.G, background.B));
    }

    private void ChooseAsciiColor(bool foreground)
    {
        int current = foreground ? _asciiForegroundArgb : _asciiBackgroundArgb;
        var picker = new ColorReplaceWindow(DrawingColor.FromArgb(current), Localization.Text(foreground ? "CharacterColor" : "BackgroundColor"))
        { Owner = Window.GetWindow(_editor.asciiToolGroup) ?? Host };
        picker.ShowDialog();
        if (picker.SelectedColor is not DrawingColor chosen) return;
        if (foreground) _asciiForegroundArgb = chosen.ToArgb(); else _asciiBackgroundArgb = chosen.ToArgb();
        UpdateAsciiColorControls();
        _editor.Preview.ScheduleLiveToolPreviews();
    }

    private void ApplyAsciiRampPreset()
    {
        int index = _editor.asciiRampPresetInput.SelectedIndex;
        if (_updatingAsciiRamp || index < 0 || index >= ImageFilters.AsciiRampPresets.Count) return;
        _updatingAsciiRamp = true;
        _editor.asciiCharactersInput.Text = ImageFilters.AsciiRampPresets[index].Characters;
        _updatingAsciiRamp = false;
    }

    private void MarkAsciiRampCustom()
    {
        if (_updatingAsciiRamp || _editor.asciiRampPresetInput.SelectedIndex == ImageFilters.AsciiRampPresets.Count) return;
        _updatingAsciiRamp = true;
        _editor.asciiRampPresetInput.SelectedIndex = ImageFilters.AsciiRampPresets.Count;
        _updatingAsciiRamp = false;
    }

    private Bitmap? GetFilterBasis()
        => _editor.ProcessingBasis == 1 && _editor._downscaledResult is not null ? _editor._downscaledResult : _editor._sourceImage;

    internal void RefreshFilterState()
    {
        Bitmap? basis = GetFilterBasis();
        bool enabled = !_editor._processing && basis is not null;
        _editor.monochromeButton.IsEnabled = enabled;
        _editor.sharpenButton.IsEnabled = enabled && _editor.sharpenStrengthInput.Value > 0;
        RefreshAsciiState();
        RefreshChannelAdjustmentState();
        RefreshPresetBlendState();
    }

    private async void ApplyMonochrome()
    {
        Bitmap? basis = GetFilterBasis();
        if (_editor._processing || basis is null || _editor._activeSource is null) return;
        bool useResult = ReferenceEquals(basis, _editor._downscaledResult);
        var document = _editor._activeSource;
        Guid? parentId = useResult ? document.SelectedGeneration?.Id : null;
        var settings = CaptureSettings();
        using var input = (Bitmap)basis.Clone();
        _editor.SetProcessingState(true);
        Host.statusLabel.Text = Localization.Text("ApplyingMonochromeAction");
        try
        {
            var generation = await Task.Run(() =>
            {
                using var output = ImageFilters.Monochrome(input, Host.CurrentProcessingProgress);
                return Host._library.SaveGeneration(document, output, null, new GenerationEntry
                {
                    Settings = settings,
                    Operation = Localization.Text("Monochrome"),
                    OperationId = ProcessingOperations.Monochrome,
                    AppliedRecipe = HistoryRecipes.Single(new ProcessingStep { OperationId = ProcessingOperations.Monochrome }),
                    ParentGenerationId = parentId,
                    PreservesTransparency = true,
                    Caption = Localization.Format("MonochromeFormat", output.Width, output.Height),
                    Log = Localization.Text("ColorsConvertedToGrayscale")
                });
            });
            if (!_editor.History.CommitGeneration(document, generation)) return;
            Host.Notify(Localization.Text("MonochromeSavedToHistory"), NotificationKind.Success);
        }
        catch (Exception ex)
        {
            Host._mainProgress?.Dispose();
            Host.Notify(Localization.Format("CouldNotApplyMonochromeFormat", ex.Message), NotificationKind.Error);
        }
        finally { _editor.SetProcessingState(false); }
    }

    private async void ApplySharpen()
    {
        Bitmap? basis = GetFilterBasis();
        if (_editor._processing || basis is null || _editor._activeSource is null || _editor.sharpenStrengthInput.Value == 0) return;
        int strength = _editor.sharpenStrengthInput.Value, threshold = _editor.sharpenThresholdInput.Value;
        bool useResult = ReferenceEquals(basis, _editor._downscaledResult);
        var document = _editor._activeSource;
        Guid? parentId = useResult ? document.SelectedGeneration?.Id : null;
        var settings = CaptureSettings();
        using var input = (Bitmap)basis.Clone();
        _editor.sharpenLivePreviewInput.IsChecked = false;
        _editor.SetProcessingState(true);
        Host.statusLabel.Text = Localization.Text("SharpeningAction");
        try
        {
            var generation = await Task.Run(() =>
            {
                using var output = ImageFilters.Sharpen(input, strength, threshold, progress: Host.CurrentProcessingProgress);
                return Host._library.SaveGeneration(document, output, null, new GenerationEntry
                {
                    Settings = settings,
                    Operation = Localization.Text("Sharpen"),
                    OperationId = ProcessingOperations.Sharpen,
                    AppliedRecipe = HistoryRecipes.Single(new ProcessingStep
                    {
                        OperationId = ProcessingOperations.Sharpen,
                        Sharpen = new SharpenSettings { Strength = strength, Threshold = threshold }
                    }),
                    ParentGenerationId = parentId,
                    PreservesTransparency = true,
                    Caption = Localization.Format("SharpenFormat", strength, output.Width, output.Height),
                    Log = Localization.Format("LocalSharpeningThresholdFormat", strength, threshold)
                });
            });
            if (!_editor.History.CommitGeneration(document, generation)) return;
            Host.Notify(Localization.Text("SharpenedResultSavedToHistory"), NotificationKind.Success);
        }
        catch (Exception ex)
        {
            Host._mainProgress?.Dispose();
            Host.Notify(Localization.Format("CouldNotSharpenTheImageFormat", ex.Message), NotificationKind.Error);
        }
        finally { _editor.SetProcessingState(false); }
    }

    private async void SaveAsciiText()
    {
        if (_editor._processing || GetAsciiInput() is null) return;
        var dialog = new SaveFileDialog
        {
            Title = Localization.Text("SaveAsciiAsText"),
            Filter = Localization.Text("TextFileFileFilter"),
            DefaultExt = ".txt",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"{Path.GetFileNameWithoutExtension(_editor._activeSource?.Label ?? _editor._selectedFilePath) ?? "image"}_ascii.txt"
        };
        if (dialog.ShowDialog(Window.GetWindow(_editor.asciiSaveTextButton) ?? Host) != true) return;

        try { await SaveAsciiTextAsync(dialog.FileName); }
        catch (Exception ex) { Host.Notify(Localization.Format("CouldNotSaveAsciiTextFormat", ex.Message), NotificationKind.Error); }
    }

    private async Task SaveAsciiTextAsync(string path)
    {
        if (_editor._processing || GetAsciiInput() is not { } basis) return;
        string output = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(output), ".txt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Localization.Text("SaveAsciiTextInATXT"));
        Host.EnsureExportPathAllowed(output);
        var ascii = CaptureAsciiSettings();
        var cached = _editor.ProcessingBasis == 1 && _renderedGrid is { } grid &&
            ReferenceEquals(grid.Result, _editor._downscaledResult) && grid.Settings == System.Text.Json.JsonSerializer.Serialize(ascii)
            ? grid.Text : null;
        _editor.SetProcessingState(true);
        Host.statusLabel.Text = Localization.Text("SavingAsciiTextAction");
        try
        {
            using var input = cached is null ? basis.Open() : null;
            string text = cached ?? await Task.Run(() => ImageFilters.ToAscii(input!, ascii, Host.CurrentProcessingProgress));
            string temporary = Path.Combine(Path.GetDirectoryName(output)!, $".{Path.GetFileName(output)}.{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllTextAsync(temporary, text, new UTF8Encoding(false));
                File.Move(temporary, output, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            Host.CompleteProcessingProgress();
            Host.Notify(Localization.Format("AsciiTextSavedFormat", output), NotificationKind.Success);
        }
        finally { _editor.SetProcessingState(false); }
    }

    private async void RenderAsciiImage()
    {
        if (_editor._processing || GetAsciiInput() is not { } basis || _editor._activeSource is not { } document) return;
        var ascii = CaptureAsciiSettings();
        var settings = CaptureSettings();
        _editor.asciiLivePreviewInput.IsChecked = false;
        _editor.SetProcessingState(true);
        Host.statusLabel.Text = Localization.Text("RenderingAsciiImageAction");
        _editor.Preview.SetPreviewActivity("RenderingAsciiImageAction");
        try
        {
            using var input = basis.Open();
            var created = await Task.Run(() =>
            {
                var layout = ImageFilters.GetAsciiLayout(input.Size, ascii);
                using var output = ImageFilters.RenderAscii(input, ascii, out string text, Host.CurrentProcessingProgress);
                var generation = Host._library.SaveGeneration(document, output, null, new GenerationEntry
                {
                    Settings = settings,
                    Operation = "ASCII",
                    OperationId = ProcessingOperations.Ascii,
                    AppliedRecipe = HistoryRecipes.Single(new ProcessingStep
                    {
                        OperationId = ProcessingOperations.Ascii,
                        Ascii = ascii
                    }),
                    ParentGenerationId = basis.Stage?.Id,
                    PreservesTransparency = false,
                    Caption = $"ASCII · {output.Width} × {output.Height}",
                    Log = Localization.Format("AsciiPxColorWidthInvertSourceFormat",
                        output.Width, output.Height, ascii.ColorMode, layout.Columns, ascii.InvertSource, ascii.InvertColors)
                });
                return (Generation: generation, Text: text);
            });
            if (!_editor.History.CommitGeneration(document, created.Generation)) return;
            if (_editor._downscaledResult is { } result && document.SelectedGeneration == created.Generation && _editor._activeSource == document)
                _renderedGrid = (result, System.Text.Json.JsonSerializer.Serialize(ascii), created.Text);
            Host.Notify(Localization.Text("AsciiImageSavedToHistory"), NotificationKind.Success);
        }
        catch (Exception ex)
        {
            Host._mainProgress?.Dispose();
            Host.Notify(Localization.Format("CouldNotRenderAsciiFormat", ex.Message), NotificationKind.Error);
        }
        finally
        {
            _editor.Preview.SetPreviewActivity(null);
            _editor.SetProcessingState(false);
        }
    }
}
