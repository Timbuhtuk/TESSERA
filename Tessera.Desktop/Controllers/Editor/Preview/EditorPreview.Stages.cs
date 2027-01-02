using Bitmap = System.Drawing.Bitmap;

namespace Tessera.Desktop;

internal sealed partial class EditorPreview
{
    private sealed record StageChoice(GenerationEntry? Stage, string Label)
    {
        public override string ToString() => Label;
    }

    private Bitmap? _comparisonStageImage;
    private bool _updatingStages;

    private bool HasLiveComparison => _livePreviewBitmap is not null &&
        _activeLivePreviewTool is "ascii" or EditorTools.PresetBlendToolKey;

    private Bitmap? ComparisonResult => HasLiveComparison ? _livePreviewBitmap : _editor._downscaledResult;

    internal void RefreshComparisonStages(bool reload = false)
    {
        if (_editor.Atlas is null) return;
        var source = _editor._activeSource;
        var previous = (_editor.comparisonStage.SelectedItem as StageChoice)?.Stage;
        var choices = new List<StageChoice> { new(null, Localization.Text("ComparisonOriginal")) };
        if (ComparisonResult is not null && source?.SelectedGeneration is { } selected)
        {
            bool live = HasLiveComparison;
            var history = source.Generations.ToDictionary(g => g.Id);
            Guid? id = selected.ParentGenerationId;
            if (live) id = _editor.ProcessingBasis == 1 ? selected.Id : null;
            while (id is { } key && history.Remove(key, out var stage))
            {
                choices.Add(new(stage, $"{stage.ToolTipOperation} · {stage.Width} × {stage.Height}"));
                id = stage.ParentGenerationId;
            }
        }

        _updatingStages = true;
        try
        {
            _editor.comparisonStage.ItemsSource = choices;
            _editor.comparisonStage.SelectedItem = choices.FirstOrDefault(item => item.Stage == previous) ?? choices[0];
            _editor.comparisonStage.IsEnabled = choices.Count > 1;
            _editor.comparisonStage.ToolTip = (_editor.comparisonStage.SelectedItem as StageChoice)?.Stage?.Label ??
                Localization.Text("ComparisonStage");
        }
        finally { _updatingStages = false; }
        if (previous is not null && (reload || (_editor.comparisonStage.SelectedItem as StageChoice)?.Stage != previous))
            SelectComparisonStage(activate: false);
        UpdateComparisonKeyHints();
    }

    private void ReleaseComparisonStage()
    {
        if (_comparisonStageImage is null) return;
        if (ReferenceEquals(_comparisonPreview.Image, _comparisonStageImage)) _comparisonPreview.Image = null;
        _comparisonStageImage.Dispose();
        _comparisonStageImage = null;
    }

    private void SelectComparisonStage(bool activate = true)
    {
        if (_updatingStages) return;
        ReleaseComparisonStage();
        if (_editor.comparisonStage.SelectedItem is StageChoice { Stage: { } stage } && _editor._activeSource is { } source)
        {
            _editor.comparisonStage.ToolTip = stage.Label;
            try { _comparisonStageImage = ImageLibrary.ReadBitmap(Host._library.ResultPath(source, stage)); }
            catch (Exception ex)
            {
                Host.Notify(Localization.Format("PreviewUnavailableFormat", ex.Message), NotificationKind.Warning);
                _editor.comparisonStage.SelectedIndex = 0;
                return;
            }
        }
        else _editor.comparisonStage.ToolTip = Localization.Text("ComparisonStage");
        if (activate) AlternativePreview = true;
        else UpdateComparisonPreview();
    }
}
