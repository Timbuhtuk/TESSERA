using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Tessera.Core.Imaging;
using Tessera.Rendering;
using Bitmap = System.Drawing.Bitmap;
using Color = System.Windows.Media.Color;

namespace Tessera.Desktop;

internal partial class SilhouetteVolumeTool : UserControl
{
    internal const string ToolKey = "silhouetteVolume";
    internal const string OperationId = "silhouette.volume";
    private readonly ImageEditorPage _editor;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _lifetimeToken;
    private CancellationTokenSource? _build;
    private Bitmap? _basis;
    private SilhouetteMask? _mask;
    private SilhouetteScene? _scene;
    private bool _initialized, _active, _released;
    private int _revision;
    private bool _rendering;
    private RenderRequest? _displayed;
    private ESilhouetteView? _view = ESilhouetteView.Angled;
    private Quaternion _orientation = SilhouetteCamera.Preset(ESilhouetteView.Angled);
    private Color _color = Color.FromRgb(0xCD, 0xB5, 0x7A);
    private Point? _mousePosition;

    private readonly record struct RenderRequest(SilhouetteScene Scene, int Width, int Height, Quaternion Orientation,
        double Depth, double Zoom, Color Color, bool Front)
    {
        public BitmapSource Render(CancellationToken token) =>
            SilhouetteRenderer.Render(Scene, Width, Height, Orientation, Depth, Zoom, Color, Front, token);
    }

    internal GroupBox SettingsGroup => settingsGroup;

    internal SilhouetteVolumeTool(ImageEditorPage editor)
    {
        _editor = editor;
        _lifetimeToken = _lifetime.Token;
        InitializeComponent();
        toolParts.Children.Clear();
        previewStage.SetBinding(Border.BackgroundProperty, new Binding(nameof(PixelPreview.Background)) { Source = editor.resultPreview });
        editor.resultPreviewHost.Children.Add(previewStage);
        editor.settingsPanel.Children.Add(settingsGroup);
        _initialized = true;
        ApplyColor(_color);
    }

    internal void SetActive(bool active)
    {
        _active = active;
        RefreshBasis();
    }

    internal void RefreshBasis()
    {
        if (_released) return;
        bool visible = _active && _editor.ImageEditorVisible;
        MainWindow.SetVisible(previewStage, visible);
        UpdateActions();
        if (visible && _editor._processing) return;
        var basis = visible ? _editor.Preview.LivePreviewBasis : null;
        if (ReferenceEquals(_basis, basis)) return;
        _basis = basis;
        _mask = null;
        _scene = null;
        _displayed = null;
        previewImage.Source = null;
        _build?.Cancel();
        _build = null;
        outputLabel.Text = "";
        sourceLabel.Text = "";
        SetStatus("");
        if (basis is null || _editor._activeSource is not { } source) return;

        sourceLabel.Text = _editor.ProcessingBasis == 1 && source.SelectedGeneration is { } result
            ? $"{source.Label} · {result.Label}"
            : source.Label;
        _ = BuildSceneAsync(basis);
    }

    private async void SurfaceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initialized && _basis is { } basis) await BuildSceneAsync(basis);
    }

    private async Task BuildSceneAsync(Bitmap basis)
    {
        var mode = (ESilhouetteSurface)surfaceInput.SelectedIndex;
        _build?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeToken);
        _build = request;
        _scene = null;
        _displayed = null;
        SetStatus(Localization.Text("LoadingAction"), loading: true);
        UpdateActions();
        try
        {
            var mask = _mask;
            using var snapshot = mask is null ? (Bitmap)basis.Clone() : null;
            var (input, scene) = await Task.Run(() =>
            {
                var silhouette = mask ?? ReadMask(snapshot!, request.Token);
                return (silhouette, silhouette is { IsEmpty: false } ? SilhouetteModel.Build(silhouette, mode, request.Token) : null);
            }, request.Token);
            if (_build != request || _released) return;
            _mask = input;
            _scene = scene;
            outputLabel.Text = scene is null ? "" : Localization.Format("SizePxFormat", input!.Width, input.Height);
            if (scene is null)
                SetStatus(Localization.Text(input is null ? "SilhouetteVolumeInvalidMask" : "SilhouetteVolumeEmptyMask"));
            else SetStatus("");
            if (scene is not null) RequestRender();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_build != request || _released) return;
            previewImage.Source = null;
            outputLabel.Text = "";
            SetStatus(Localization.Format("SilhouetteVolumeBuildFailed", ex.Message));
        }
        finally
        {
            if (_build == request)
            {
                _build = null;
                UpdateActions();
            }
        }
    }

    private static SilhouetteMask? ReadMask(Bitmap bitmap, CancellationToken token)
    {
        var source = PixelPreview.ToBitmapSource(bitmap);
        int stride = checked(source.PixelWidth * 4);
        var pixels = new byte[checked(stride * source.PixelHeight)];
        source.CopyPixels(pixels, stride, 0);
        SilhouetteMask.TryFromBlackAndWhiteBgra32(pixels, source.PixelWidth, source.PixelHeight, out var mask, token);
        return mask;
    }

    private RenderRequest? CaptureRender() => _scene is { } scene && _mask is { } mask
        ? new(scene, mask.Width, mask.Height, _orientation, depthInput.Value / 100, zoomInput.Value / 100, _color, _view == ESilhouetteView.Front)
        : null;

    private void RequestRender()
    {
        if (!_initialized || _released || _scene is null) return;
        _revision++;
        if (_rendering) return;
        _rendering = true;
        _ = RenderPreviewAsync();
    }

    private async Task RenderPreviewAsync()
    {
        try
        {
            while (!_released && CaptureRender() is { } request)
            {
                int revision = _revision;
                if (_displayed == request) return;
                var preview = await Task.Run(() => request.Render(_lifetimeToken), _lifetimeToken);
                if (_released) return;
                if (ReferenceEquals(_scene, request.Scene))
                {
                    previewImage.Source = preview;
                    _displayed = request;
                }
                if (revision == _revision) return;
            }
        }
        catch (OperationCanceledException) when (_released) { }
        catch (Exception ex)
        {
            if (!_released && _active) SetStatus(Localization.Format("SilhouetteVolumeRenderFailed", ex.Message));
        }
        finally { _rendering = false; }
    }

    private async void CreateClicked(object sender, RoutedEventArgs e)
    {
        if (!_active || _build is not null || _editor.Host.WorkspaceBusy || _editor._activeSource is not { } source ||
            CaptureRender() is not { } request) return;
        var host = _editor.Host;
        Guid? parent = _editor.ProcessingBasis == 1 ? source.SelectedGeneration?.Id : null;
        var settings = _editor.Tools.CaptureSettings();
        var preview = _displayed == request ? previewImage.Source as BitmapSource : null;
        string operation = Localization.Text("SilhouetteVolumeTitle");
        _editor.SetProcessingState(true);
        try
        {
            var generation = await Task.Run(() =>
            {
                var frame = preview ?? request.Render(_lifetimeToken);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using var buffer = new MemoryStream();
                encoder.Save(buffer);
                buffer.Position = 0;
                using var bitmap = new Bitmap(buffer);
                _lifetimeToken.ThrowIfCancellationRequested();
                return host._library.SaveGeneration(source, bitmap, null, new GenerationEntry
                {
                    Operation = operation, Caption = operation, OperationId = OperationId, ParentGenerationId = parent,
                    Settings = settings, PreservesTransparency = true,
                    RecipeUnavailableReason = Localization.Text("OperationParametersWereNotSaved")
                });
            }, _lifetimeToken);
            if (_released)
            {
                host._library.DeleteUnpublishedGeneration(source, generation);
                return;
            }
            if (!_editor.History.CommitGeneration(source, generation)) return;
            _editor.Dock.CloseDockedTool(ToolKey);
            host.Notify(Localization.Format("ResultSavedToHistory", generation.Width, generation.Height), NotificationKind.Success);
        }
        catch (OperationCanceledException) when (_released) { }
        catch (Exception ex)
        {
            if (!_released) host.Notify(Localization.Format("SilhouetteVolumeRenderFailed", ex.Message), NotificationKind.Error);
        }
        finally { if (!_released) _editor.SetProcessingState(false); }
    }

    private void SetStatus(string text, bool loading = false)
    {
        statusText.Text = text;
        MainWindow.SetVisible(statusPanel, text.Length > 0);
        MainWindow.SetVisible(previewProgress, loading);
    }

    private void UpdateActions()
    {
        bool validMask = _active && _editor.ImageEditorVisible && _mask is { IsEmpty: false };
        maskControls.IsEnabled = previewStage.IsEnabled = validMask && !_editor._processing;
        createButton.IsEnabled = validMask && _build is null && _scene is not null && !_editor._processing;
    }

    internal void Release()
    {
        _released = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
