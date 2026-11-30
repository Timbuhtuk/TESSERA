using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace Tessera.Desktop;

internal static class PhotoshopApplication
{
    private const string ExecutableName = "Photoshop.exe";
    private const string AppPathsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Photoshop.exe";
    private const uint AssocOpenByExeName = 0x00000002;
    private const uint AssocExecutable = 2;

    internal static string? FindExecutable(string? preferredPath = null)
    {
        if (ExistingExecutable(preferredPath) is { } preferred) return preferred;

        RegistryView[] views = Environment.Is64BitOperatingSystem
            ? [RegistryView.Registry64, RegistryView.Registry32] : [RegistryView.Default];
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in views)
        {
            if (FindAppPath(hive, view) is { } registered) return registered;
        }

        return FindOpenWithExecutable()
            ?? FindInProgramFiles(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
            ?? FindInProgramFiles(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
    }

    internal static bool TryOpen(string executable, string imagePath)
    {
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = false };
        start.ArgumentList.Add(imagePath);
        try
        {
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3 or 267 && !File.Exists(executable))
        {
            return false;
        }
    }

    private static string? FindAppPath(RegistryHive hive, RegistryView view)
    {
        try
        {
            using var registry = RegistryKey.OpenBaseKey(hive, view);
            using var key = registry.OpenSubKey(AppPathsKey);
            return key?.GetValue(null) is string value
                ? ExistingExecutable(Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'))) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    private static string? FindOpenWithExecutable()
    {
        uint length = 0;
        int result = AssocQueryStringW(AssocOpenByExeName, AssocExecutable, ExecutableName, "open", null, ref length);
        if (result != 1 || length == 0) return null;

        var path = new StringBuilder((int)length);
        result = AssocQueryStringW(AssocOpenByExeName, AssocExecutable, ExecutableName, "open", path, ref length);
        return result == 0 ? ExistingExecutable(path.ToString()) : null;
    }

    private static string? FindInProgramFiles(string programFiles)
    {
        if (string.IsNullOrEmpty(programFiles)) return null;

        try
        {
            return Directory.EnumerateDirectories(Path.Combine(programFiles, "Adobe"), "Adobe Photoshop*")
                .Select(directory => Path.Combine(directory, ExecutableName))
                .Where(File.Exists)
                .Select(path => new { Path = path, Version = FileVersionInfo.GetVersionInfo(path) })
                .OrderByDescending(candidate => candidate.Version.FileMajorPart)
                .ThenByDescending(candidate => candidate.Version.FileMinorPart)
                .ThenByDescending(candidate => candidate.Version.FileBuildPart)
                .Select(candidate => candidate.Path)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string? ExistingExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        return Path.IsPathFullyQualified(path) && string.Equals(Path.GetFileName(path), ExecutableName, StringComparison.OrdinalIgnoreCase)
            && File.Exists(path) ? path : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryStringW(uint flags, uint value, string association, string verb, [Out] StringBuilder? output, ref uint length);
}
