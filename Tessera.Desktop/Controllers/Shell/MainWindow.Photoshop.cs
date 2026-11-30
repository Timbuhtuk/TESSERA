using System.Drawing.Imaging;
using System.IO;
using Microsoft.Win32;

namespace Tessera.Desktop;

public partial class MainWindow
{
    private void SendToPhotoshop()
    {
        if (!sendToPhotoshopMenuItem.IsEnabled || Editor._sourceImage is null) return;

        var image = _workspaceReady ? Editor.WorkspaceBasis() : Editor._downscaledResult;
        if (image is null) return;

        var directory = Directory.CreateTempSubdirectory("Tessera-Photoshop-");
        string path = Path.Combine(directory.FullName, "Tessera.png");
        bool handedOff = false;
        try
        {
            image.Save(path, ImageFormat.Png);
            if (PhotoshopApplication.FindExecutable(_appearanceSettings.PhotoshopExecutablePath) is { } executable &&
                PhotoshopApplication.TryOpen(executable, path))
            {
                handedOff = true;
                return;
            }

            var dialog = new OpenFileDialog
            {
                Title = Localization.Text("OpenWithPhotoshop"),
                Filter = "Adobe Photoshop (Photoshop.exe)|Photoshop.exe",
                CheckFileExists = true,
                AddToRecent = false
            };
            if (dialog.ShowDialog(this) != true) return;
            if (PhotoshopApplication.ExistingExecutable(dialog.FileName) is not { } selected ||
                !PhotoshopApplication.TryOpen(selected, path))
                throw new FileNotFoundException(Localization.Text("ChooseAnExistingPhotoshopExecutable"));

            handedOff = true;
            RememberPhotoshopExecutable(selected);
        }
        finally
        {
            // The selected application may read the PNG after the dialog returns.
            if (!handedOff)
            {
                try { File.Delete(path); directory.Delete(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private void RememberPhotoshopExecutable(string executable)
    {
        var settings = _appearanceSettings.Copy();
        settings.PhotoshopExecutablePath = executable;
        _appearanceSettings = settings;
        try { settings.Save(_appearancePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify(Localization.Format("CouldNotRememberPhotoshopPath", ex.Message), NotificationKind.Warning);
        }
    }
}
