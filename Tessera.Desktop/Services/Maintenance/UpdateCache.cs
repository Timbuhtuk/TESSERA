using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;

namespace Tessera.Desktop;

internal static class UpdateCache
{
    private static readonly Version CleanupPatch = new(3, 4, 1);
    private static readonly Regex DownloadName = new(@"\ATessera-(v[0-9]+\.[0-9]+\.[0-9]+)-[0-9a-f]{32}\.exe\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static string Folder
    {
        get
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(local)) throw new IOException(Localization.Text("CouldNotLocateTheTesseraFolders"));
            return Path.Combine(local, "Tessera", "Updates");
        }
    }

    internal static async Task CleanAsync(string folder, Version version, string executable, string? installedFileName)
    {
        var current = new Version(version.Major, version.Minor, version.Build);
        if (current < CleanupPatch || !Directory.Exists(folder)) return;

        try
        {
            TesseraUninstaller.CheckPath(folder);
            // Another instance may still be between verifying its download and starting the installer.
            DateTime staleBefore = DateTime.UtcNow.AddMinutes(-15);
            var files = new DirectoryInfo(folder).EnumerateFiles("Tessera-v*.exe");
            foreach (var file in files.OrderByDescending(f => f.Name.Equals(installedFileName, StringComparison.OrdinalIgnoreCase)))
            {
                var name = DownloadName.Match(file.Name);
                if (!name.Success || !GitHubUpdater.TryVersion(name.Groups[1].Value, out var cached) || cached > current ||
                    file.FullName.Equals(executable, StringComparison.OrdinalIgnoreCase)) continue;

                // Only 3.4.1 migrates the archive left by older releases.
                if (cached < CleanupPatch && current != CleanupPatch) continue;
                bool installed = cached == current && file.Name.Equals(installedFileName, StringComparison.OrdinalIgnoreCase);
                if (!installed && file.LastWriteTimeUtc > staleBefore) continue;

                // Windows may still have the relaunching helper mapped as an executable.
                int attempts = installed ? 9 : 1;
                for (int q = 0; q < attempts; q++)
                {
                    if (q > 0) await Task.Delay(250).ConfigureAwait(false);
                    if (TryDelete(file.FullName)) break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static bool TryDelete(string path)
    {
        try
        {
            if (!DownloadName.IsMatch(Path.GetFileName(path))) return false;
            TesseraUninstaller.CheckPath(path);
            if (!TesseraUninstaller.IsTesseraExecutable(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { return false; }
    }
}
