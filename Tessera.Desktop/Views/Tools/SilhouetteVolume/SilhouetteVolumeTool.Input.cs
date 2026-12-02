using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Tessera.Core.Imaging;
using Tessera.Rendering;
using Color = System.Windows.Media.Color;
using DrawingColor = System.Drawing.Color;

namespace Tessera.Desktop;

internal partial class SilhouetteVolumeTool
{
    private void SettingsChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized) return;
        depthLabel.Text = $"{depthInput.Value / 100:P0}";
        zoomLabel.Text = $"{zoomInput.Value / 100:P0}";
        RequestRender();
    }

    private void ColorClicked(object sender, RoutedEventArgs e)
    {
        var picker = new ColorReplaceWindow(DrawingColor.FromArgb(_color.R, _color.G, _color.B),
            Localization.Text("Color")) { Owner = _editor.Host };
        if (picker.ShowDialog() == true && picker.SelectedColor is { } selected)
            ApplyColor(Color.FromRgb(selected.R, selected.G, selected.B));
    }

    internal void ApplyColor(Color color)
    {
        _color = color;
        colorLabel.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        colorSwatch.Background = new SolidColorBrush(color);
        RequestRender();
    }

    private void SetView(ESilhouetteView view)
    {
        SetOrientation(SilhouetteCamera.Preset(view), view);
        previewStage.Focus();
    }

    private void SetOrientation(Quaternion value, ESilhouetteView? view)
    {
        _orientation = value;
        _view = view;
        viewLabel.Text = Localization.Text(view switch
        {
            ESilhouetteView.Front => "SilhouetteVolumeFront",
            ESilhouetteView.Side => "SilhouetteVolumeSide",
            ESilhouetteView.Top => "SilhouetteVolumeTop",
            ESilhouetteView.Angled => "SilhouetteVolumeAngled",
            _ => "SilhouetteVolumeFreeView"
        });
        RequestRender();
    }

    private void ResetView()
    {
        zoomInput.Value = 100;
        SetView(ESilhouetteView.Angled);
    }

    private void ViewClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<ESilhouetteView>(tag, out var view))
            SetView(view);
    }

    private void ResetClicked(object sender, RoutedEventArgs e) => ResetView();

    private void StageMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null) return;
        previewStage.Focus();
        _mousePosition = e.GetPosition(previewStage);
        previewStage.CaptureMouse();
        e.Handled = true;
    }

    private void StageMouseMove(object sender, MouseEventArgs e)
    {
        if (_mousePosition is not { } previous || e.LeftButton != MouseButtonState.Pressed) return;
        var current = e.GetPosition(previewStage);
        _mousePosition = current;
        RotatePreview(previous, current);
    }

    private void StageMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_mousePosition is null) return;
        _mousePosition = null;
        previewStage.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void StageLostMouseCapture(object sender, MouseEventArgs e) => _mousePosition = null;

    private void StageMouseWheel(object sender, MouseWheelEventArgs e)
    {
        ChangeZoom(Math.Exp(e.Delta / 120.0 * .25));
        e.Handled = true;
    }

    private void StageManipulationStarting(object sender, ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = previewStage;
        e.Mode = ManipulationModes.Scale | ManipulationModes.Translate;
        e.Handled = true;
    }

    private void StageManipulationDelta(object sender, ManipulationDeltaEventArgs e)
    {
        if (e.Manipulators.Skip(1).Any())
            ChangeZoom(Math.Sqrt(e.DeltaManipulation.Scale.X * e.DeltaManipulation.Scale.Y));
        else
            RotatePreview(e.ManipulationOrigin - e.DeltaManipulation.Translation, e.ManipulationOrigin);
        e.Handled = true;
    }

    private void RotatePreview(Point start, Point end)
    {
        double radius = Math.Min(previewStage.ActualWidth, previewStage.ActualHeight) * .42;
        if (start == end || radius <= 0) return;
        double centerX = previewStage.ActualWidth / 2, centerY = previewStage.ActualHeight / 2;
        SetOrientation(SilhouetteCamera.Drag(_orientation, Project(start), Project(end)), null);

        SilhouettePoint Project(Point point) => new((point.X - centerX) / radius, (centerY - point.Y) / radius);
    }

    private void ChangeZoom(double factor)
    {
        if (double.IsFinite(factor) && factor > 0) zoomInput.Value = Math.Clamp(zoomInput.Value * factor, zoomInput.Minimum, zoomInput.Maximum);
    }

    private void StageKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            Vector3D axis = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? new(0, 0, 1)
                : e.Key is Key.Up or Key.Down ? new(1, 0, 0) : new(0, 1, 0);
            double degrees = e.Key is Key.Left or Key.Down ? -12 : 12;
            SetOrientation(SilhouetteCamera.Turn(_orientation, axis, degrees), null);
        }
        else if (e.Key is Key.Add or Key.OemPlus) ChangeZoom(1.15);
        else if (e.Key is Key.Subtract or Key.OemMinus) ChangeZoom(1 / 1.15);
        else if (e.Key == Key.Home) ResetView();
        else return;
        e.Handled = true;
    }

}
