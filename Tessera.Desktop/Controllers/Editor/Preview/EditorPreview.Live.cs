using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Tessera.Core.Imaging;
using Bitmap = System.Drawing.Bitmap;

namespace Tessera.Desktop;

internal sealed partial class EditorPreview
{
    internal const long LivePreviewPixelLimit = 256L * 256;

    private readonly DispatcherTimer _livePreviewTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    private int _livePreviewRevision;

    private bool _livePreviewBusy;

    private Bitmap? _livePreviewBitmap;

    private Bitmap? _approvedLargeColorBasis, _approvedLargeSmoothingBasis, _approvedLargeSharpenBasis, _approvedLargeAsciiBasis;

    private bool _largePreviewDecisionPending;

    private string? _activeLivePreviewTool;

    internal void ClearLargeImageApprovals()
        => _approvedLargeColorBasis = _approvedLargeSmoothingBasis = _approvedLargeSharpenBasis = _approvedLargeAsciiBasis = null;

    internal string? ActiveLivePreviewTool => _activeLivePreviewTool;

    internal void InitializeLiveToolPreviews()
    {
        _editor.trimTransparentButton.Content = Localization.Text("TrimTransparentEdges");
        _editor.trimTransparentButton.ToolTip = Localization.Text("TrimOutermostPixelsAlphaAboveZero");
        _editor.livePreviewBadgeText.Text = Localization.Text("Preview");
        foreach (var check in new[] { _editor.colorLivePreviewInput, _editor.smoothingLivePreviewInput, _editor.sharpenLivePreviewInput, _editor.asciiLivePreviewInput })
        {
            check.Content = Localization.Text("LivePreview");
            check.ToolTip = Localization.Text("ShowChangesWithoutSavingResultHistory");
        }
        _livePreviewTimer.Tick += async (_, _) =>
        {
            _livePreviewTimer.Stop();
            await RenderLiveToolPreviews();
        };
        foreach (var check in new[] { _editor.colorLivePreviewInput, _editor.smoothingLivePreviewInput, _editor.sharpenLivePreviewInput, _editor.asciiLivePreviewInput })
        {
            check.Checked += (_, _) => ChangeLivePreview(check);
            check.Unchecked += (_, _) => ChangeLivePreview(check);
        }
        foreach (var slider in new[] { _editor.localBrightnessInput, _editor.localContrastInput, _editor.localEdgeInput })
            slider.ValueChanged += (_, _) => ScheduleLiveToolPreviews();
        foreach (var input in new[] { _editor.quantizationColorsInput, _editor.paletteStepInput, _editor.localColorPassesInput })
            input.ValueChanged += (_, _) => ScheduleLiveToolPreviews();
        _editor.asciiColumnsInput.ValueChanged += (_, _) => ScheduleLiveToolPreviews();
        _editor.asciiCharactersInput.TextChanged += (_, _) => ScheduleLiveToolPreviews();
        _editor.asciiRampPresetInput.SelectionChanged += (_, _) => ScheduleLiveToolPreviews();
        _editor.asciiColorModeInput.SelectionChanged += (_, _) => ScheduleLiveToolPreviews();
        foreach (var combo in new[] { _editor.quantizationInput, _editor.paletteInput })
            combo.SelectionChanged += (_, _) => ScheduleLiveToolPreviews();
        foreach (var toggle in new ToggleButton[] { _editor.quantizationColorModeInput, _editor.paletteColorModeInput, _editor.colorWeightsInput,
                     _editor.ditheringInput, _editor.localDetailGuardInput, _editor.asciiInvertSourceInput,
                     _editor.asciiInvertRenderInput, _editor.asciiDitherInput, _editor.asciiManualInput, _editor.asciiAutoContrastInput })
        {
            toggle.Checked += (_, _) => ScheduleLiveToolPreviews();
            toggle.Unchecked += (_, _) => ScheduleLiveToolPreviews();
        }
        _editor.sourcePreview.ImageChanged += (_, _) => ScheduleLiveToolPreviews();
        Host.Closed += (_, _) =>
        {
            _livePreviewRevision++;
            _livePreviewTimer.Stop();
            ClearDisplayedLivePreview();
        };
    }

    internal Bitmap? LivePreviewBasis => _editor.ProcessingBasis == 1 && _editor._downscaledResult is not null
        ? _editor._downscaledResult : _editor._sourceImage;

    internal void SetActiveLivePreviewTool(string? key)
    {
        string? next = key is "color" or "smoothing" or "sharpen" or "ascii" or "contours" or EditorTools.PresetBlendToolKey ? key : null;
        if (_activeLivePreviewTool == next) { ScheduleLiveToolPreviews(); return; }
        ClearDisplayedLivePreview();
        _activeLivePreviewTool = next;
        ScheduleLiveToolPreviews();
    }

    internal void AutoEnableLivePreview(string key)
    {
        var basis = LivePreviewBasis;
        if (basis is null || (long)basis.Width * basis.Height > LivePreviewPixelLimit) return;
        var check = key == "color" ? _editor.colorLivePreviewInput : _editor.smoothingLivePreviewInput;
        if (check.IsChecked != true) check.IsChecked = true;
        else ScheduleLiveToolPreviews();
    }

    private void ChangeLivePreview(CheckBox check)
    {
        var basis = LivePreviewBasis;
        var size = check == _editor.asciiLivePreviewInput ? _editor.Tools.GetAsciiInput()?.Size : basis?.Size;
        if (check.IsChecked == true && size is { } input && (long)input.Width * input.Height > LivePreviewPixelLimit)
        {
            var owner = Window.GetWindow(check) ?? Host;
            _largePreviewDecisionPending = true;
            MessageBoxResult answer;
            try
            {
                answer = TesseraDialogs.Show(owner,
                    Localization.Format("ImageExceeds65536Pixels256Format", input.Width, input.Height),
                    Localization.Text("LargeImage"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
            }
            finally { _largePreviewDecisionPending = false; }
            if (answer != MessageBoxResult.Yes) { check.IsChecked = false; return; }
            if (ReferenceEquals(check, _editor.colorLivePreviewInput)) _approvedLargeColorBasis = basis;
            else if (ReferenceEquals(check, _editor.smoothingLivePreviewInput)) _approvedLargeSmoothingBasis = basis;
            else if (ReferenceEquals(check, _editor.sharpenLivePreviewInput)) _approvedLargeSharpenBasis = basis;
            else _approvedLargeAsciiBasis = basis;
        }
        if (check.IsChecked != true)
        {
            if (ReferenceEquals(check, _editor.colorLivePreviewInput)) _approvedLargeColorBasis = null;
            else if (ReferenceEquals(check, _editor.smoothingLivePreviewInput)) _approvedLargeSmoothingBasis = null;
            else if (ReferenceEquals(check, _editor.sharpenLivePreviewInput)) _approvedLargeSharpenBasis = null;
            else _approvedLargeAsciiBasis = null;
            string key = ReferenceEquals(check, _editor.colorLivePreviewInput) ? "color" :
                ReferenceEquals(check, _editor.smoothingLivePreviewInput) ? "smoothing" :
                ReferenceEquals(check, _editor.sharpenLivePreviewInput) ? "sharpen" : "ascii";
            if (_activeLivePreviewTool == key) ClearDisplayedLivePreview();
        }
        ScheduleLiveToolPreviews();
    }

    internal void SetPreviewActivity(string? key)
    {
        _editor.previewActivityText.Text = key is null ? "" : Localization.Text(key);
        _editor.previewActivity.Visibility = key is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ClearDisplayedLivePreview()
    {
        ClearContourPreview();
        if (ReferenceEquals(_editor.resultPreview.Image, _livePreviewBitmap) && _livePreviewBitmap is not null)
            _editor.resultPreview.Image = _editor._downscaledResult;
        _editor.livePreviewFrame.Visibility = _editor.livePreviewBadge.Visibility = Visibility.Collapsed;
        if (!_editor._processing) SetPreviewActivity(null);
        if (_livePreviewBitmap is null) return;
        bool comparison = HasLiveComparison;
        var previous = _livePreviewBitmap;
        _livePreviewBitmap = null;
        if (ReferenceEquals(_comparisonPreview.Image, previous)) _comparisonPreview.Image = _editor._downscaledResult;
        previous.Dispose();
        if (comparison)
        {
            RefreshComparisonStages();
            UpdateComparisonPreview();
        }
    }

    internal void ScheduleLiveToolPreviews()
    {
        _livePreviewRevision++;
        _livePreviewTimer.Stop();
        if (_activeLivePreviewTool == "contours") { ScheduleContourPreview(); return; }
        if (_largePreviewDecisionPending) { ClearDisplayedLivePreview(); return; }
        var basis = LivePreviewBasis;
        if (basis is not null && (long)basis.Width * basis.Height > LivePreviewPixelLimit)
        {
            if (_editor.colorLivePreviewInput.IsChecked == true && !ReferenceEquals(basis, _approvedLargeColorBasis))
                _editor.colorLivePreviewInput.IsChecked = false;
            if (_editor.smoothingLivePreviewInput.IsChecked == true && !ReferenceEquals(basis, _approvedLargeSmoothingBasis))
                _editor.smoothingLivePreviewInput.IsChecked = false;
            if (_editor.sharpenLivePreviewInput.IsChecked == true && !ReferenceEquals(basis, _approvedLargeSharpenBasis))
                _editor.sharpenLivePreviewInput.IsChecked = false;
        }
        if (_editor.asciiLivePreviewInput.IsChecked == true && !ReferenceEquals(basis, _approvedLargeAsciiBasis) &&
            _editor.Tools.GetAsciiInput()?.Size is { } size && (long)size.Width * size.Height > LivePreviewPixelLimit)
            _editor.asciiLivePreviewInput.IsChecked = false;
        bool enabled = _activeLivePreviewTool switch
        {
            "color" => _editor.colorLivePreviewInput.IsChecked == true,
            "smoothing" => _editor.smoothingLivePreviewInput.IsChecked == true,
            "sharpen" => _editor.sharpenLivePreviewInput.IsChecked == true,
            "ascii" => _editor.asciiLivePreviewInput.IsChecked == true && _editor.asciiCharactersInput.Text.Length > 0 &&
                _editor.Tools.GetAsciiInput() is not null,
            EditorTools.PresetBlendToolKey => _editor.Tools.PresetBlendLivePreview.IsChecked == true,
            _ => false
        };
        if (!_editor.IsLoaded || _editor._processing || basis is null || !enabled)
        {
            ClearDisplayedLivePreview();
            return;
        }
        SetPreviewActivity("ComparisonUpdating");
        _livePreviewTimer.Start();
    }

    private async Task RenderLiveToolPreviews()
    {
        if (_livePreviewBusy || _editor._processing || LivePreviewBasis is not { } basis) return;
        bool color = _activeLivePreviewTool == "color" && _editor.colorLivePreviewInput.IsChecked == true && _editor.colorToolGroup.IsVisible;
        bool smooth = _activeLivePreviewTool == "smoothing" && _editor.smoothingLivePreviewInput.IsChecked == true && _editor.smoothingToolGroup.IsVisible;
        bool sharpen = _activeLivePreviewTool == "sharpen" && _editor.sharpenLivePreviewInput.IsChecked == true && _editor.sharpenToolGroup.IsVisible;
        bool ascii = _activeLivePreviewTool == "ascii" && _editor.asciiLivePreviewInput.IsChecked == true && _editor.asciiToolGroup.IsVisible;
        bool blend = _activeLivePreviewTool == EditorTools.PresetBlendToolKey &&
            _editor.Tools.PresetBlendLivePreview.IsChecked == true && _editor.Tools.PresetBlendGroup.IsVisible;
        if (!color && !smooth && !sharpen && !ascii && !blend) { ClearDisplayedLivePreview(); return; }

        int revision = _livePreviewRevision;
        var options = color || smooth ? _editor.Tools.BuildOptionsFromUi() : null;
        var connected = color ? _editor.Tools.BuildConnectedPaletteOptions() : null;
        int strength = _editor.sharpenStrengthInput.Value, threshold = _editor.sharpenThresholdInput.Value;
        var settings = ascii ? _editor.Tools.CaptureAsciiSettings() : null;
        var blendSettings = blend ? _editor.Tools.CapturePresetBlendSettings() : null;
        var input = ascii ? _editor.Tools.GetAsciiInput() : null;
        if (ascii && input is null) { ClearDisplayedLivePreview(); return; }
        _livePreviewBusy = true;
        using var operation = Host.BeginOperationProgress(Host, preview: true);
        Bitmap? result = null;
        try
        {
            using var source = ascii ? input!.Open() : (Bitmap)basis.Clone();
            result = await Task.Run(() =>
            {
                if (blend) return PresetBlendProcessor.Apply(source, blendSettings!, progress: operation.Work);
                if (ascii) return ImageFilters.RenderAscii(source, settings!, out _, operation.Work);
                if (sharpen) return ImageFilters.Sharpen(source, strength, threshold, progress: operation.Work);
                if (color) return PaletteProcessor.Apply(source, options!, connected, operation.Work);
                return IndependentImageProcessor.ApplyNeighborColors(source, options!, operation.Work);
            });
            if (revision != _livePreviewRevision || _editor._processing) return;
            var previous = _livePreviewBitmap;
            _livePreviewBitmap = result;
            _editor.resultPreview.Image = result;
            _editor.livePreviewFrame.Visibility = _editor.livePreviewBadge.Visibility = Visibility.Visible;
            result = null;
            if (ascii || blend)
            {
                if (previous is null) RefreshComparisonStages();
                UpdateComparisonPreview();
            }
            previous?.Dispose();
            operation.Complete();
        }
        catch (Exception ex)
        {
            if (revision == _livePreviewRevision)
            {
                ClearDisplayedLivePreview();
                Host.Notify(Localization.Format("PreviewUnavailableFormat", ex.Message), NotificationKind.Warning);
            }
        }
        finally
        {
            result?.Dispose();
            _livePreviewBusy = false;
            if (revision != _livePreviewRevision) ScheduleLiveToolPreviews();
            else if (!_editor._processing) SetPreviewActivity(null);
        }
    }
}
