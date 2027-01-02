using System.IO;
using System.Windows;
using Tessera.Core.Imaging;
using Bitmap = System.Drawing.Bitmap;
using DrawingColor = System.Drawing.Color;

namespace Tessera.Desktop;

internal sealed partial class EditorTools
{
    private (Bitmap Result, string Settings, string Text)? _renderedGrid;

    internal void ClearRenderedGrid() => _renderedGrid = null;

    internal sealed record AsciiInput(Bitmap? Image, GenerationEntry? Stage, string? FileName = null)
    {
        internal System.Drawing.Size Size => Image?.Size ?? new System.Drawing.Size(Stage!.Width, Stage.Height);
        internal Bitmap Open() => Image is null ? ImageLibrary.ReadBitmap(FileName!) : (Bitmap)Image.Clone();
    }

    // Editing an ASCII result creates a sibling on its original input, never a second raster pass.
    internal AsciiInput? GetAsciiInput()
    {
        if (_editor._sourceImage is not { } original) return null;
        if (_editor.ProcessingBasis != 1 || _editor._downscaledResult is not { } current ||
            _editor._activeSource is not { SelectedGeneration: { } selected } source)
            return new AsciiInput(original, null);
        if (selected.IconOperationId != ProcessingOperations.Ascii && selected.Operation != "ASCII")
            return new AsciiInput(current, selected);
        if (selected.ParentGenerationId is not { } id) return new AsciiInput(original, null);
        var parent = source.Generations.FirstOrDefault(g => g.Id == id);
        if (parent is null || parent.Id == selected.Id) return null;
        string path = Host._library.ResultPath(source, parent);
        return File.Exists(path) ? new AsciiInput(null, parent, path) : null;
    }

    internal AsciiSettings CaptureAsciiSettings() => new()
    {
        Characters = _editor.asciiCharactersInput.Text,
        Columns = _editor.asciiColumnsInput.Value,
        KeepSourceSize = false,
        FitAutomaticColumns = true,
        InvertSource = _editor.asciiInvertSourceInput.IsChecked == true,
        InvertColors = _editor.asciiInvertRenderInput.IsChecked == true,
        ColorMode = (AsciiColorMode)_editor.asciiColorModeInput.SelectedIndex,
        ForegroundArgb = _asciiForegroundArgb,
        BackgroundArgb = _asciiBackgroundArgb,
        Dither = _editor.asciiDitherInput.IsChecked == true,
        AutoContrast = _editor.asciiAutoContrastInput.IsChecked == true,
        Thresholds = _editor.asciiManualInput.IsChecked == true ? _editor.asciiRamp.Thresholds : null,
        CharacterColors = _editor.asciiRamp.CharacterColors
    };

    internal void RestoreAsciiSettings(AsciiSettings settings)
    {
        _updatingAsciiRamp = true;
        try
        {
            _editor.asciiCharactersInput.Text = settings.Characters;
            int preset = ImageFilters.AsciiRampPresets.TakeWhile(p => p.Characters != settings.Characters).Count();
            _editor.asciiRampPresetInput.SelectedIndex = preset;
            _editor.asciiRamp.SetCharacters(settings.Characters, settings.Thresholds, settings.CharacterColors ?? []);
            _editor.asciiManualInput.IsChecked = settings.Thresholds is not null;
            _editor.asciiColumnsInput.Value = settings.Columns;
            _editor.asciiInvertSourceInput.IsChecked = settings.InvertSource;
            _editor.asciiInvertRenderInput.IsChecked = settings.InvertColors;
            _editor.asciiColorModeInput.SelectedIndex = (int)settings.ColorMode;
            _asciiForegroundArgb = settings.ForegroundArgb;
            _asciiBackgroundArgb = settings.BackgroundArgb;
            _editor.asciiDitherInput.IsChecked = settings.Dither;
            _editor.asciiAutoContrastInput.IsChecked = settings.AutoContrast;
            UpdateAsciiColorControls();
        }
        finally { _updatingAsciiRamp = false; }
    }

    private void ChooseCharacterColor(char character)
    {
        int initial = _editor.asciiRamp.CharacterColors?.GetValueOrDefault(character, _asciiForegroundArgb) ?? _asciiForegroundArgb;
        var picker = new ColorReplaceWindow(DrawingColor.FromArgb(initial), Localization.Format("AsciiColorFormat", character))
        { Owner = Window.GetWindow(_editor.asciiToolGroup) ?? Host };
        picker.ShowDialog();
        if (picker.SelectedColor is DrawingColor chosen) _editor.asciiRamp.SetColor(character, chosen.ToArgb());
    }

    internal void RefreshAsciiState()
    {
        var input = GetAsciiInput();
        bool valid = input is not null && _editor.asciiCharactersInput.Text.Length > 0;
        _editor.asciiSaveTextButton.IsEnabled = _editor.asciiRenderButton.IsEnabled = valid && !_editor._processing;
        _editor.asciiInputLabel.Text = _editor.asciiLayoutLabel.Text = "";
        string? warning = null;
        if (input is null)
        {
            if (_editor._sourceImage is not null) warning = Localization.Text("AsciiMissingInput");
        }
        else
        {
            var size = input.Size;
            string label = input.Stage?.Label ?? Localization.Format("AsciiSourceFormat", size.Width, size.Height);
            _editor.asciiInputLabel.Text = Localization.Format("AsciiInputFormat", label);
            var layout = ImageFilters.GetAsciiLayout(size, CaptureAsciiSettings());
            _editor.asciiLayoutLabel.Text = Localization.Format("AsciiGridFormat", layout.Columns, layout.Rows, layout.Width, layout.Height);
            if (!valid) warning = Localization.Text("AsciiEmptyRamp");
            else if (layout.Sparse) warning = Localization.Text("AsciiSparse");
        }
        _editor.asciiWarningText.Text = warning ?? "";
        _editor.asciiWarning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
