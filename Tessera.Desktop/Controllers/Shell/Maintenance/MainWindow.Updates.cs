using System.Diagnostics;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Tessera.Desktop;

public partial class MainWindow
{
    private Button updateButton = null!;
    private TesseraRelease? _availableRelease;
    private bool _checkingUpdates;
    private bool _autoCheckUpdates;
    private bool _installingUpdate, _updatesClosed;
    private readonly HashSet<string> _notifiedReleaseTags = [];
    private readonly DispatcherTimer _updateCheckTimer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly DispatcherTimer _updateOfferTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    internal Func<Task<TesseraRelease?>> ReleaseCheckAsync { get; set; } = () => GitHubUpdater.CheckAsync();

    private void InitializeUpdates()
    {
        updateButton = new Button { Content = Localization.Text("CheckForUpdates"), Visibility = Visibility.Collapsed };
        RegisterName(nameof(updateButton), updateButton);
        updateButton.Click += async (_, _) =>
        {
            if (_availableRelease is null) await CheckForUpdatesAsync(true);
            else await InstallUpdateAsync();
        };
        checkUpdatesMenuItem.Click += async (_, _) =>
        {
            CloseNavigationMenus();
            await CheckForUpdatesAsync(true);
        };
        Loaded += async (_, _) =>
        {
            if (!_autoCheckUpdates) return;
            _updateCheckTimer.Start();
            await CheckForUpdatesAsync(false);
        };
        _updateCheckTimer.Tick += async (_, _) => { if (_autoCheckUpdates) await CheckForUpdatesAsync(false); };
        _updateOfferTimer.Tick += async (_, _) => await OfferUpdateWhenReadyAsync();
        Closed += (_, _) => { _updatesClosed = true; _updateCheckTimer.Stop(); _updateOfferTimer.Stop(); };
    }

    private async Task CheckForUpdatesAsync(bool showResult)
    {
        if (_checkingUpdates || _installingUpdate || _updatesClosed) return;
        _checkingUpdates = true;
        updateButton.IsEnabled = checkUpdatesMenuItem.IsEnabled = false;
        updateButton.Content = Localization.Text("CheckingAction");
        try
        {
            _availableRelease = await ReleaseCheckAsync();
            if (_updatesClosed) return;
            updateButton.Content = UpdateButtonText();
            if (showResult && _availableRelease is null)
                TesseraDialogs.Show(this, Localization.Format("TheCurrentVersionIsUpToFormat", GitHubUpdater.CurrentVersion.ToString(3)),
                    "Tessera", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _mainProgress?.Dispose();
            if (_updatesClosed) return;
            updateButton.Content = UpdateButtonText();
            if (showResult) TesseraDialogs.Show(this, Localization.Format("CouldNotCheckForUpdatesFormat", ex.Message), "Tessera", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            _checkingUpdates = false;
            updateButton.IsEnabled = checkUpdatesMenuItem.IsEnabled = true;
        }
        if (_updatesClosed || _availableRelease is null) { _updateOfferTimer.Stop(); return; }
        if (showResult) await InstallUpdateAsync();
        else if (!_notifiedReleaseTags.Contains(_availableRelease.Tag)) _updateOfferTimer.Start();
    }

    private async Task OfferUpdateWhenReadyAsync()
    {
        if (_updatesClosed || _availableRelease is null || _notifiedReleaseTags.Contains(_availableRelease.Tag))
        { _updateOfferTimer.Stop(); return; }
        if (_checkingUpdates || _installingUpdate || WorkspaceBusy || !IsVisible || !IsActive || !IsEnabled || WindowState == WindowState.Minimized ||
            OwnedWindows.Cast<Window>().Any(w => w.IsVisible) || Mouse.Captured is not null || mainMenu.Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen)) return;
        _updateOfferTimer.Stop();
        await InstallUpdateAsync();
    }

    private async Task InstallUpdateAsync()
    {
        if (_installingUpdate || _uninstalling || _updatesClosed || _availableRelease is not { } release) return;
        if (WorkspaceBusy)
        {
            TesseraDialogs.Show(this, Localization.Text("WaitForProcessingToFinishBefore"), "Tessera",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _installingUpdate = true;
        string? downloaded = null;
        try
        {
            _notifiedReleaseTags.Add(release.Tag);
            string message = GitHubUpdater.CanInstall
                ? Localization.Format("DownloadUpdateConfirmation", release.Tag)
                : Localization.Format("OpenReleaseConfirmation", release.Tag);
            var choice = TesseraDialogs.Show(this, message, Localization.Text("TesseraUpdate"), MessageBoxButton.YesNo, MessageBoxImage.Question,
                Localization.Text(GitHubUpdater.CanInstall ? "Update" : "OpenRelease"), Localization.Text("Later"));
            if (choice != MessageBoxResult.Yes || _updatesClosed) return;
            if (!GitHubUpdater.CanInstall)
            {
                Process.Start(new ProcessStartInfo(release.Page.AbsoluteUri) { UseShellExecute = true });
                return;
            }
            updateButton.IsEnabled = checkUpdatesMenuItem.IsEnabled = false;
            updateButton.Content = Localization.Text("LoadingAction");
            downloaded = await GitHubUpdater.DownloadAsync(release);
            if (_updatesClosed) return;
            if (WorkspaceBusy)
                throw new InvalidOperationException(Localization.Text("WaitProcessingFinishThenTryUpdating"));
            if (TryCloseWithHelper(() => GitHubUpdater.StartInstall(downloaded, release.Sha256)))
                downloaded = null;
            else
                statusLabel.Text = Localization.Text("UpdateCanceledTheApplicationStayedOpen");
        }
        catch (Exception ex)
        {
            _mainProgress?.Dispose();
            if (!_updatesClosed) TesseraDialogs.Show(this, Localization.Format("CouldNotUpdateTesseraFormat", ex.Message), "Tessera", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (downloaded is not null) UpdateCache.TryDelete(downloaded);
            _installingUpdate = false;
            updateButton.Content = UpdateButtonText();
            updateButton.IsEnabled = checkUpdatesMenuItem.IsEnabled = true;
        }
    }

    private string UpdateButtonText() => _availableRelease is null ? Localization.Text("CheckForUpdates") :
        GitHubUpdater.CanInstall ? Localization.Format("UpdateToFormat", _availableRelease.Tag) : Localization.Format("OpenReleaseFormat", _availableRelease.Tag);

    private bool TryCloseWithHelper(Action startHelper)
    {
        bool started = false;
        Exception? error = null;
        CancelEventHandler prepare = (_, e) =>
        {
            if (e.Cancel) return;
            try { startHelper(); started = true; }
            catch (Exception ex) { error = ex; e.Cancel = true; }
        };
        Closing += prepare;
        try { Close(); }
        finally { Closing -= prepare; }
        if (error is not null) throw new InvalidOperationException(error.Message, error);
        return started;
    }
}
