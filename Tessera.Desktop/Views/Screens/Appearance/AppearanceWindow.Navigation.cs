using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Tessera.Desktop;

public partial class AppearanceWindow
{
    private readonly List<(RadioButton Button, FrameworkElement Page, string Search)> _pages = [];
    private bool _compact;

    private void InitializeNavigation()
    {
        void Register(RadioButton button, FrameworkElement page, params string[] labels)
        {
            string terms = string.Join(" ", labels.Select(Localization.Text));
            _pages.Add((button, page, NormalizeSearch(button.Content + " " + terms)));
            button.Checked += (_, _) => ShowPage(button);
        }

        Register(appearanceNav, appearancePage, "ApplicationTheme", "LightThemeLabel", "DarkThemeLabel", "ContrastTheme",
            "SoftLightSurfaces", "CalmMonochrome", "DarkWithAnOrangeAccent", "InterfaceLanguage", "RussianLanguage",
            "LanguageAppliedNextTimeAppStarts", "ThemeAppliedImmediatelySavedAutomatically", "SettingsAppearanceTerms");
        Register(notificationsNav, notificationSettings, "NotificationPosition", "ShowANotification", "TopLeft", "TopCenter",
            "TopRight", "CenterLeft", "CenterRight", "BottomLeft", "BottomCenter", "BottomRight");
        Register(shortcutsNav, shortcutsPage, ["AlternativePreviewKey", "HoldKeyShowSourceAlternativePreview", "Lenses",
            "SettingsShortcutHint", "SettingsShortcutTerms", "Reset", .. AppearanceSettings.Lenses.Select(lens => lens.TitleKey)]);
        Register(historyNav, historyPage, "ActionsInBuffer164", "CtrlZUndoesResultTreeChanges");
        Register(updatesNav, updatesPage, "CheckForUpdates", "CurrentVersionFormat", "UninstallTesseraAction", "SettingsRemoveHint");
        Register(patchNotesNav, releaseNotesView, "ReleaseVersion", "SettingsPatchTerms");
        notificationsNav.IsEnabled = false;
        FilterPages();
    }

    private void ShowPage(RadioButton? selected)
    {
        foreach (var (button, page, _) in _pages)
            page.Visibility = button == selected ? Visibility.Visible : Visibility.Collapsed;
        noSettingsFound.Visibility = selected is null ? Visibility.Visible : Visibility.Collapsed;
        settingsHeading.Visibility = selected is null ? Visibility.Collapsed : Visibility.Visible;
        settingsHeading.Text = selected?.Content?.ToString() ?? "";
        settingsScroll.Visibility = selected is null || selected == patchNotesNav ? Visibility.Collapsed : Visibility.Visible;
        settingsScroll.ScrollToTop();
        notificationPreview.Clear();
        StopCapturingShortcut();
    }

    private static string NormalizeSearch(string value) => value.Replace("ё", "е", StringComparison.OrdinalIgnoreCase);

    private void FilterPages()
    {
        string[] words = NormalizeSearch(settingsSearch.Text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        searchHint.Visibility = settingsSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        clearSettingsSearch.Visibility = settingsSearch.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        RadioButton? first = null;
        RadioButton? current = null;
        foreach (var (button, _, search) in _pages)
        {
            bool matches = button.IsEnabled && words.All(word => search.Contains(word, StringComparison.OrdinalIgnoreCase));
            button.Visibility = matches ? Visibility.Visible : Visibility.Collapsed;
            if (!matches) continue;
            first ??= button;
            if (button.IsChecked == true) current = button;
        }
        if (first is null) ShowPage(null);
        else if (current is null) first.IsChecked = true;
        else if (noSettingsFound.Visibility == Visibility.Visible) ShowPage(current);
        UpdateGroupLabels();
    }

    private void UpdateGroupLabels()
    {
        Visibility Group(RadioButton first, RadioButton second) =>
            !_compact && (first.Visibility == Visibility.Visible || second.Visibility == Visibility.Visible)
                ? Visibility.Visible : Visibility.Collapsed;

        appGroup.Visibility = Group(appearanceNav, notificationsNav);
        editorGroup.Visibility = Group(shortcutsNav, historyNav);
        systemGroup.Visibility = Group(updatesNav, patchNotesNav);
    }

    private void SettingsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 760;
        if (compact == _compact) return;
        _compact = compact;
        navigationColumn.Width = new GridLength(compact ? 68 : 240);
        navigationPanel.Margin = compact ? new Thickness(10, 8, 10, 8) : new Thickness(14, 0, 15, 16);
        contentPanel.Margin = compact ? new Thickness(16, 8, 12, 16) : new Thickness(36, 24, 28, 30);
        sidebarVersion.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        settingsNavigation.Resources["Settings.NavLabelVisibility"] = sidebarVersion.Visibility;
        UpdateGroupLabels();

        // Keep the search field and its current query available beside the compact icon rail.
        Grid.SetColumn(searchPanel, compact ? 1 : 0);
        Grid.SetRow(navigationPanel, compact ? 0 : 1);
        Grid.SetRowSpan(navigationPanel, compact ? 2 : 1);
        Grid.SetRow(contentPanel, compact ? 1 : 0);
        Grid.SetRowSpan(contentPanel, compact ? 1 : 2);
    }

    private void SettingsSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_pages.Count > 0) FilterPages();
    }

    private void FindSettings(object sender, ExecutedRoutedEventArgs e)
    {
        settingsSearch.Focus();
        settingsSearch.SelectAll();
        e.Handled = true;
    }

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        settingsSearch.Clear();
        settingsSearch.Focus();
    }

    private void AppearanceKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource == settingsSearch)
        {
            var first = _pages.FirstOrDefault(page => page.Button.Visibility == Visibility.Visible).Button;
            if (first is not null)
            {
                first.IsChecked = true;
                first.Focus();
            }
            e.Handled = true;
        }
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (settingsSearch.Text.Length > 0) settingsSearch.Clear();
        else Close();
    }
}
