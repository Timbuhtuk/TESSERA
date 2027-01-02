using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Tessera.Core.Imaging;
using Tessera.Core.Workflows;
using Bitmap = System.Drawing.Bitmap;

namespace Tessera.Desktop;

internal sealed partial class EditorTools
{
    internal const string PresetBlendToolKey = "presetBlend";

    internal GroupBox PresetBlendGroup { get; } = new();
    internal CheckBox PresetBlendLivePreview { get; } = new() { IsChecked = true };

    private readonly Slider _blendRatio = new()
    {
        Minimum = 0, Maximum = 100, IsSnapToTickEnabled = true, TickFrequency = 1,
        SmallChange = 1, LargeChange = 10
    };

    private readonly Slider _blendPaletteRatio = new()
    {
        Minimum = 0, Maximum = 100, IsSnapToTickEnabled = true, TickFrequency = 1,
        SmallChange = 1, LargeChange = 10
    };

    private readonly IntegerInput _blendColors = new() { Minimum = 1, Maximum = PresetBlendSettings.MaxOutputColors };
    private readonly IntegerInput _blendFactor = new() { Minimum = FinalistReducer.MinFactor, Maximum = FinalistReducer.MaxFactor };
    private readonly TextBlock _blendPercent = new(), _blendSize = new();
    private readonly TextBlock _connectedPercent = new(), _medianCutPercent = new();
    private readonly Button _blendApply = new();

    internal void InitializePresetBlendTool()
    {
        PresetBlendGroup.Header = Localization.Text("PresetBlendTitle");
        RestorePresetBlendSettings(new PresetBlendSettings());
        var content = new StackPanel();
        var settings = new Grid();
        settings.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        settings.ColumnDefinitions.Add(new ColumnDefinition());
        content.Children.Add(settings);

        var sharpness = new DockPanel();
        _blendPercent.MinWidth = 34;
        _blendPercent.TextAlignment = TextAlignment.Right;
        _blendPercent.VerticalAlignment = VerticalAlignment.Center;
        _blendPercent.SetResourceReference(TextBlock.ForegroundProperty, "Ts.TextSecondary");
        DockPanel.SetDock(_blendPercent, Dock.Right);
        sharpness.Children.Add(_blendPercent);
        _blendRatio.VerticalAlignment = VerticalAlignment.Center;
        sharpness.Children.Add(_blendRatio);
        AddSetting("PresetBlendRatio", _blendRatio, "presetBlendRatioInput", sharpness);
        AddSetting("PresetBlendOutputColors", _blendColors, "presetBlendColorsInput");
        AddSetting("PresetBlendCompression", _blendFactor, "presetBlendFactorInput");

        var paletteLabels = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        DockPanel.SetDock(_medianCutPercent, Dock.Right);
        paletteLabels.Children.Add(_medianCutPercent);
        paletteLabels.Children.Add(_connectedPercent);
        content.Children.Add(paletteLabels);
        _blendPaletteRatio.Margin = new Thickness(0, 0, 0, 8);
        AutomationProperties.SetName(_blendPaletteRatio, Localization.Text("PresetBlendPaletteRatio"));
        _editor.RegisterName("presetBlendPaletteRatioInput", _blendPaletteRatio);
        content.Children.Add(_blendPaletteRatio);

        _blendSize.TextWrapping = TextWrapping.Wrap;
        _blendSize.SetResourceReference(TextBlock.ForegroundProperty, "Ts.TextSecondary");
        content.Children.Add(_blendSize);
        PresetBlendLivePreview.Content = Localization.Text("LivePreview");
        PresetBlendLivePreview.ToolTip = Localization.Text("ShowChangesWithoutSavingResultHistory");
        PresetBlendLivePreview.Margin = new Thickness(0, 8, 0, 0);
        PresetBlendLivePreview.Checked += (_, _) => PresetBlendChanged();
        PresetBlendLivePreview.Unchecked += (_, _) => PresetBlendChanged();
        content.Children.Add(PresetBlendLivePreview);
        _blendApply.Content = Localization.Text("Apply");
        _blendApply.Style = (Style)_editor.FindResource("PrimaryButton");
        _blendApply.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetName(_blendApply, Localization.Text("PresetBlendApply"));
        _editor.RegisterName("presetBlendApplyButton", _blendApply);
        content.Children.Add(_blendApply);
        PresetBlendGroup.Content = content;
        _editor.settingsPanel.Children.Add(PresetBlendGroup);
        _blendApply.Click += async (_, _) => await ApplyPresetBlend();
        _blendRatio.ValueChanged += (_, _) => PresetBlendChanged();
        _blendPaletteRatio.ValueChanged += (_, _) => PresetBlendChanged();
        _blendColors.ValueChanged += (_, _) => PresetBlendChanged();
        _blendFactor.ValueChanged += (_, _) => PresetBlendChanged();
        RefreshPresetBlendState();

        void AddSetting(string labelKey, Control control, string name, FrameworkElement? field = null)
        {
            string label = Localization.Text(labelKey);
            int row = settings.RowDefinitions.Count;
            settings.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var caption = new TextBlock
            {
                Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 8)
            };
            Grid.SetRow(caption, row);
            settings.Children.Add(caption);

            var input = field ?? control;
            input.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(input, row);
            Grid.SetColumn(input, 1);
            settings.Children.Add(input);
            AutomationProperties.SetName(control, label);
            _editor.RegisterName(name, control);
        }
    }

    internal PresetBlendSettings CapturePresetBlendSettings() => new()
    {
        HardEdgePercent = (int)_blendRatio.Value, OutputColors = _blendColors.Value, ReductionFactor = _blendFactor.Value,
        MedianCutPercent = (int)_blendPaletteRatio.Value
    };

    private void RestorePresetBlendSettings(PresetBlendSettings settings)
    {
        _blendRatio.Value = settings.HardEdgePercent;
        _blendColors.Value = settings.OutputColors;
        _blendFactor.Value = settings.ReductionFactor;
        _blendPaletteRatio.Value = settings.MedianCutPercent;
    }

    private void PresetBlendChanged()
    {
        RefreshPresetBlendState();
        if (_editor.Preview.ActiveLivePreviewTool == PresetBlendToolKey) _editor.Preview.ScheduleLiveToolPreviews();
    }

    private void RefreshPresetBlendState()
    {
        var basis = GetFilterBasis();
        var settings = CapturePresetBlendSettings();
        _blendApply.IsEnabled = basis is not null && !_editor._processing;
        _blendPercent.Text = $"{settings.HardEdgePercent}%";
        _connectedPercent.Text = Localization.Format("PresetBlendConnectivityFormat", 100 - settings.MedianCutPercent);
        _medianCutPercent.Text = Localization.Format("PresetBlendMedianCutFormat", settings.MedianCutPercent);
        if (basis is null) _blendSize.Text = "";
        else
        {
            var size = settings.OutputSize(basis.Size);
            _blendSize.Text = Localization.Format("PresetBlendOutputSizeFormat", size.Width, size.Height);
        }
    }

    private async Task ApplyPresetBlend()
    {
        if (_editor._processing || GetFilterBasis() is not Bitmap basis || _editor._activeSource is not { } document) return;
        var settings = CaptureSettings();
        var blend = settings.PresetBlend!;
        Guid? parentId = ReferenceEquals(basis, _editor._downscaledResult) ? document.SelectedGeneration?.Id : null;
        using var input = (Bitmap)basis.Clone();
        _editor.SetProcessingState(true);
        try
        {
            var entry = await Task.Run(() =>
            {
                using var output = PresetBlendProcessor.Apply(input, blend, progress: Host.CurrentProcessingProgress);
                return Host._library.SaveGeneration(document, output, null, new GenerationEntry
                {
                    Settings = settings,
                    Operation = Localization.Text("PresetBlendTitle"),
                    OperationId = ProcessingOperations.PresetBlend,
                    AppliedRecipe = HistoryRecipes.Single(new ProcessingStep
                    {
                        OperationId = ProcessingOperations.PresetBlend, PresetBlend = blend
                    }),
                    ParentGenerationId = parentId,
                    PreservesTransparency = true,
                    Caption = Localization.Format("PresetBlendCaptionFormat", output.Width, output.Height),
                    Log = Localization.Format("PresetBlendLogFormat", blend.HardEdgePercent, 100 - blend.HardEdgePercent,
                        blend.OutputColors, blend.ReductionFactor, 100 - blend.MedianCutPercent, blend.MedianCutPercent)
                });
            });
            if (_editor.History.CommitGeneration(document, entry))
            {
                PresetBlendLivePreview.IsChecked = false;
                Host.Notify(Localization.Text("PresetBlendSaved"), NotificationKind.Success);
            }
        }
        catch (Exception ex) { Host.Notify(Localization.Format("PresetBlendErrorFormat", ex.Message), NotificationKind.Error); }
        finally { _editor.SetProcessingState(false); }
    }
}
