using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DrawingColor = System.Drawing.Color;

namespace Tessera.Desktop;

public sealed class AsciiRampEditor : Grid
{
    private const double RowHeight = 52;
    private const double PaddingY = 16;
    private readonly Canvas _scale = new() { Width = 52 };
    private readonly StackPanel _rows = new();
    private readonly Dictionary<char, int> _colors = [];
    private readonly List<(Line Link, Border Marker, IntegerInput Level, Button Color, Button Reset)> _controls = [];
    private string _characters = "";
    private string _defaultColorLabel = "";
    private int[] _levels = [];
    private bool _syncing;
    private double ScaleHeight => Height - 2 * PaddingY;

    public event Action? ThresholdChanged;
    public event Action? ColorsChanged;
    public event Action<char>? ChooseColor;
    public int[] Thresholds => [.. _levels];
    public Dictionary<char, int>? CharacterColors => _colors.Count == 0 ? null : new(_colors);

    public AsciiRampEditor()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        Children.Add(_scale);
        SetColumn(_rows, 1);
        Children.Add(_rows);
        SizeChanged += (_, e) =>
        {
            if ((e.PreviousSize.Width < 295) != (e.NewSize.Width < 295)) SetDefaultColor(_defaultColorLabel);
        };
        IsVisibleChanged += (_, _) => { if (IsVisible && _controls.Count == 0) BuildRows(); };
    }

    public void SetCharacters(string characters, int[]? thresholds = null, Dictionary<char, int>? colors = null)
    {
        if (colors is not null)
        {
            _colors.Clear();
            foreach (var (character, color) in colors) _colors[character] = color;
        }
        foreach (char key in _colors.Keys.Where(c => !characters.Contains(c)).ToArray())
            _colors.Remove(key);
        _characters = characters;
        if (thresholds is not null) _levels = [.. thresholds];
        else if (_levels.Length != characters.Length) _levels = EqualLevels();
        _controls.Clear();
        _scale.Children.Clear();
        _rows.Children.Clear();
        if (IsVisible) BuildRows();
    }

    private void BuildRows()
    {
        string characters = _characters;
        Height = characters.Length == 0 ? 0 : Math.Max(168, characters.Length * RowHeight);
        if (characters.Length == 0) return;

        var strip = new Border
        {
            Width = 22, Height = ScaleHeight,
            Background = new LinearGradientBrush(Colors.Black, Colors.White, 90),
            BorderThickness = new Thickness(1)
        };
        strip.SetResourceReference(Border.BorderBrushProperty, "Ts.Border");
        Canvas.SetTop(strip, PaddingY);
        Canvas.SetLeft(strip, 5);
        _scale.Children.Add(strip);

        for (int q = 0; q < characters.Length; q++) AddRow(q);
        RefreshLevels();
        SetDefaultColor(_defaultColorLabel);
    }

    public void ResetLevels()
    {
        _levels = EqualLevels();
        RefreshLevels();
        ThresholdChanged?.Invoke();
    }

    private int[] EqualLevels()
        => Enumerable.Range(0, _characters.Length).Select(q => q * 256 / _characters.Length).ToArray();

    private void AddRow(int index)
    {
        char character = _characters[index];
        string symbol = character == ' ' ? "␣" : character.ToString();
        string hint = Localization.Format("AsciiThresholdFormat", symbol);
        double rowHeight = Height / _characters.Length;
        var link = new Line { X1 = 29, X2 = 49, Y2 = (index + 0.5) * rowHeight, StrokeThickness = 1.5, IsHitTestVisible = false };
        link.SetResourceReference(Shape.StrokeProperty, "Ts.Border");
        _scale.Children.Add(link);
        var marker = new Border
        {
            Width = 32, Height = 24, BorderThickness = new Thickness(1), ToolTip = hint,
            Cursor = index == 0 ? Cursors.Arrow : Cursors.SizeNS,
            Child = new TextBlock { Text = symbol, FontFamily = new FontFamily("Consolas"), FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        marker.SetResourceReference(Border.BackgroundProperty, "Ts.Panel");
        marker.SetResourceReference(Border.BorderBrushProperty, "Ts.Accent");
        SetZIndex(marker, 1);
        _scale.Children.Add(marker);
        if (index > 0)
        {
            marker.MouseLeftButtonDown += (_, e) =>
            {
                marker.CaptureMouse();
                SetZIndex(marker, 2);
                e.Handled = true;
            };
            marker.MouseMove += (_, e) =>
            {
                if (marker.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
                    MoveThreshold(index, (int)Math.Round((e.GetPosition(_scale).Y - PaddingY) * 255 / ScaleHeight));
            };
            marker.MouseLeftButtonUp += (_, _) => marker.ReleaseMouseCapture();
            marker.LostMouseCapture += (_, _) => SetZIndex(marker, 1);
        }

        var row = new DockPanel { Height = rowHeight };
        var label = new TextBlock { Text = symbol, Width = 16, VerticalAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Consolas"), FontSize = 16, ToolTip = hint };
        row.Children.Add(label);
        var level = new IntegerInput { Minimum = 0, Maximum = 255, Width = 70, VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = index != 0, ToolTip = hint };
        AutomationProperties.SetName(level, hint);
        level.ValueChanged += (_, _) => { if (!_syncing) MoveThreshold(index, level.Value); };
        row.Children.Add(level);
        var reset = new Button { Content = "↺", ToolTip = Localization.Text("Reset"), Width = 24, Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) };
        AutomationProperties.SetName(reset, Localization.Text("Reset") + " " + symbol);
        reset.Click += (_, _) => SetColor(character, null);
        DockPanel.SetDock(reset, Dock.Right);
        row.Children.Add(reset);
        var color = new Button { ToolTip = Localization.Format("AsciiColorFormat", symbol), FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(2, 4, 2, 4), Margin = new Thickness(4, 0, 0, 0) };
        AutomationProperties.SetName(color, (string)color.ToolTip);
        color.Click += (_, _) => ChooseColor?.Invoke(character);
        row.Children.Add(color);
        _rows.Children.Add(row);
        _controls.Add((link, marker, level, color, reset));
    }

    internal void MoveThreshold(int index, int level)
    {
        if (index == 0) return;
        int max = index + 1 == _levels.Length ? 255 : _levels[index + 1] - 1;
        _levels[index] = Math.Clamp(level, _levels[index - 1] + 1, max);
        RefreshLevels();
        ThresholdChanged?.Invoke();
    }

    private void RefreshLevels()
    {
        _syncing = true;
        for (int q = 0; q < _controls.Count; q++)
        {
            var row = _controls[q];
            double y = PaddingY + _levels[q] / 255d * ScaleHeight;
            row.Link.Y1 = y;
            Canvas.SetTop(row.Marker, y - 12);
            row.Level.Value = _levels[q];
        }
        _syncing = false;
    }

    internal void SetColor(char character, int? color)
    {
        if (color.HasValue) _colors[character] = color.Value;
        else _colors.Remove(character);
        SetDefaultColor(_defaultColorLabel);
        ColorsChanged?.Invoke();
    }

    public void SetDefaultColor(string label)
    {
        _defaultColorLabel = label;
        for (int q = 0; q < _controls.Count; q++)
        {
            var row = _controls[q];
            bool custom = _colors.TryGetValue(_characters[q], out int argb);
            row.Reset.IsEnabled = custom;
            var entry = custom ? new PaletteColorEntry(DrawingColor.FromArgb(argb)) : null;
            string value = entry?.Hex ?? label;
            row.Color.ToolTip = Localization.Format("AsciiColorFormat", _characters[q]) + " · " + value;
            if (ActualWidth < 295)
            {
                var text = new TextBlock
                {
                    Text = value == Localization.Text("AsciiAutoColor") ? Localization.Text("AsciiInheritedColor") : value,
                    FontFamily = new FontFamily("Consolas"), FontSize = 12, TextAlignment = TextAlignment.Center,
                    Padding = new Thickness(2, 3, 2, 3)
                };
                if (entry is not null)
                {
                    text.Background = entry.Brush;
                    text.Foreground = entry.Color.GetBrightness() > 0.55 || entry.Color.G > 160 ? Brushes.Black : Brushes.White;
                }
                row.Color.Content = text;
            }
            else if (entry is null) row.Color.Content = value;
            else
            {
                var swatch = new StackPanel { Orientation = Orientation.Horizontal };
                swatch.Children.Add(new Border { Background = entry.Brush, Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0) });
                swatch.Children.Add(new TextBlock { Text = entry.Hex, FontSize = 12 });
                row.Color.Content = swatch;
            }
        }
    }
}
