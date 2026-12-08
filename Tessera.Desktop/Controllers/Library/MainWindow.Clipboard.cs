using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Tessera.Desktop;

public partial class MainWindow
{
    private void InitializeClipboardImport()
    {
        InputBindings.Add(new KeyBinding(ApplicationCommands.Paste, Key.V, ModifierKeys.Control));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste,
            async (_, _) =>
            {
                try { await PasteImageAsync(Clipboard.GetDataObject()); }
                catch (Exception ex) { Notify(Localization.Format("PasteImageFailed", ex.Message), NotificationKind.Error); }
            },
            (_, e) =>
            {
                var target = e.OriginalSource as DependencyObject;
                e.CanExecute = !WorkspaceBusy && (LibraryVisible || Editor.ImageEditorVisible) &&
                    ImageEditorPage.Within<TextBoxBase>(target) is null && ImageEditorPage.Within<PasswordBox>(target) is null;
                e.Handled = true;
            }));
    }

    internal async Task PasteImageAsync(IDataObject? data)
    {
        if (WorkspaceBusy || !(LibraryVisible || Editor.ImageEditorVisible)) return;
        using var image = ClipboardImage.Read(data);
        if (image is null)
        {
            string[] paths = data?.GetData(DataFormats.FileDrop) is string[] files
                ? files.Where(IsSupportedImage).ToArray()
                : [];
            if (paths.Length == 0)
            {
                Notify(Localization.Text("ClipboardHasNoImage"), NotificationKind.Warning);
                return;
            }
            await AddImagesAsync(paths);
            if (!_workspaceReady && Editor._sourceImage is not null) ShowEditor();
            return;
        }

        WorkspaceAsset? asset = null;
        Editor.SetProcessingState(true);
        try
        {
            string name = Localization.Text("Clipboard") + ".png";
            var source = await Task.Run(() => _library.ImportClipboardImage(image, name));
            _sources.Add(source);
            if (_workspaceCatalog is { } catalog)
            {
                asset = catalog.State.Assets.Single(a => a.Id == source.Id);
                UpdateImageMetadata(asset, source);
                AddNewWorkspaceAsset(asset);
            }
            else Editor.SelectSource(source);
            CompleteProcessingProgress();
        }
        finally { Editor.SetProcessingState(false); }

        if (asset is not null)
        {
            await OpenWorkspaceAssetAsync(asset);
            if (_workspaceActive?.Id != asset.Id) return;
        }
        Notify(Localization.Text("PastedFromClipboard"), NotificationKind.Success);
    }
}
