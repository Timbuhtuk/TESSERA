using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Tessera.Desktop;
using Tessera.WpfStyles.Themes;
using Localization = Tessera.Desktop.Localization;

namespace Tessera.RegressionTests;

internal static class SettingsNavigationChecks
{
    public static void Run()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { Verify(); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(45))) throw new TimeoutException("Settings navigation checks timed out");
        if (failure is not null) throw new Exception($"Settings navigation checks failed: {failure}", failure);
    }

    private static void Verify()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        string output = Path.GetFullPath(Path.Combine("artifacts", "wpf", "settings-navigation"));
        Directory.CreateDirectory(output);
        string profile = Path.Combine(Path.GetTempPath(), $"Tessera-settings-{Guid.NewGuid():N}.json");
        string originalLanguage = Localization.Language;
        try
        {
            CheckWindow("ru", TesseraTheme.Dark);
            CheckWindow("en", TesseraTheme.Light);
            Console.WriteLine($"  Settings navigation screenshots: {output}");
        }
        finally
        {
            Localization.Initialize(originalLanguage);
            AppearanceResources.Apply(TesseraTheme.Dark);
            File.Delete(profile);
        }

        void CheckWindow(string language, TesseraTheme theme)
        {
            Localization.Initialize(language);
            var settings = new AppearanceSettings { Language = language, Theme = theme };
            var window = new AppearanceWindow(theme, value => { AppearanceResources.Apply(value); return true; },
                language, _ => true, applyUndoDepth: value =>
                {
                    settings.HistoryUndoDepth = value;
                    settings.Save(profile);
                    return true;
                }, applyComparisonKey: _ => true)
            {
                Opacity = 0, ShowActivated = false, ShowInTaskbar = false, Width = 960, Height = 680
            };
            try
            {
                AppearanceResources.Apply(theme);
                window.ConfigureNotifications(settings.NotificationAnchor, _ => true);
                window.AddLensShortcuts(settings, (_, _) => settings);
                window.SetUpdateButton(new Button { Content = Localization.Text("CheckForUpdates") });
                window.Show(); Pump();

                var search = Get<TextBox>("settingsSearch");
                var clear = Get<Button>("clearSettingsSearch");
                var empty = Get<FrameworkElement>("noSettingsFound");
                var column = Get<ColumnDefinition>("navigationColumn");
                var pages = new Dictionary<string, FrameworkElement>
                {
                    ["appearanceNav"] = Get<ComboBox>("languageInput"),
                    ["notificationsNav"] = Get<Panel>("notificationPositions"),
                    ["shortcutsNav"] = Get<Panel>("lensShortcuts"),
                    ["historyNav"] = Get<IntegerInput>("historyUndoDepthInput"),
                    ["updatesNav"] = Get<Button>("uninstallButton"),
                    ["patchNotesNav"] = Get<ReleaseNotesView>("releaseNotesView")
                };
                var buttons = pages.Keys.ToDictionary(name => name, Get<RadioButton>);
                Require(column.Width.Value == 240 && buttons.Values.All(b => b.IsVisible), "Missing full settings navigation");
                CheckSelection("appearanceNav");
                Capture(window, Path.Combine(output, language == "ru" ? "ru-dark.png" : "en-light.png"));
                if (language == "en")
                {
                    Search("dark theme", "appearanceNav");
                    Require(Get<RadioButton>("lightTheme").IsChecked == true, "Search changed the theme");
                    return;
                }

                foreach (string name in pages.Keys)
                {
                    buttons[name].IsChecked = true; Pump();
                    CheckSelection(name);
                    if (name == "historyNav") Get<IntegerInput>("historyUndoDepthInput").Value = 23;
                }

                Search("ТЕМНАЯ тема", "appearanceNav");
                Search("тема тёмная", "appearanceNav");
                Search("язык", "appearanceNav");
                Search("удалить", "updatesNav");
                Capture(window, Path.Combine(output, "ru-search.png"));
                Search("Ctrl+Z", "historyNav");
                Require(Get<IntegerInput>("historyUndoDepthInput").Value == 23 &&
                    AppearanceSettings.Load(profile).HistoryUndoDepth == 23, "Switching settings pages lost the edited value");
                Search("линзы", "shortcutsNav");
                Search("положение", "notificationsNav");
                Search("патчноуты", "patchNotesNav");
                search.Text = "тема xyz987654"; Pump();
                Require(empty.IsVisible && buttons.Values.All(b => !b.IsVisible) && clear.IsVisible,
                    "Search did not require all words or lost the empty state");
                clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
                Require(search.Text == "" && !empty.IsVisible && buttons.Values.All(b => b.IsVisible), "Clear did not restore navigation");

                buttons["updatesNav"].IsChecked = true;
                AppearanceResources.Apply(TesseraTheme.Contrast); Pump();
                Require(Get<Button>("updateButton").IsVisible, "Updates lost the check button");
                Capture(window, Path.Combine(output, "ru-contrast-updates.png"));
                AppearanceResources.Apply(TesseraTheme.Dark);
                buttons["appearanceNav"].IsChecked = true;
                window.Width = 440; window.Height = 400; Pump();
                Require(column.Width.Value == 68 && search.IsVisible && search.ActualWidth > 0 && search.IsEnabled,
                    "Compact settings lost the search box or navigation rail");
                Capture(window, Path.Combine(output, "ru-compact.png"));
                Search("линзы", "shortcutsNav");
                Require(ApplicationCommands.Find.CanExecute(null, window), "Ctrl+F is unavailable in compact settings");
                ApplicationCommands.Find.Execute(null, window); Pump();
                Require(search.SelectionLength == search.Text.Length, "Find did not select the current query");
                Press(Key.Enter);
                Require(search.Text == "линзы" && buttons["shortcutsNav"].IsChecked == true, "Enter lost the selected search result");
                Press(Key.Escape);
                Require(window.IsVisible && search.Text == "", "First Escape should clear the search");
                Press(Key.Escape);
                Require(!window.IsVisible, "Second Escape should close settings");

                void CheckSelection(string name)
                {
                    Require(buttons[name].IsChecked == true && buttons[name].IsVisible &&
                        pages.All(pair => pair.Value.IsVisible == (pair.Key == name)), $"Incorrect page for {name} with '{search.Text}'");
                }

                void Search(string query, string name)
                {
                    search.Text = query; Pump();
                    Require(!empty.IsVisible && buttons.Values.Any(b => !b.IsVisible), $"No filtering for '{query}'");
                    CheckSelection(name);
                }

                void Press(Key key)
                {
                    var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, key)
                        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    search.RaiseEvent(args);
                    if (!args.Handled) { args.RoutedEvent = Keyboard.KeyDownEvent; search.RaiseEvent(args); }
                    Pump();
                    Require(args.Handled, $"Settings ignored {key}");
                }
            }
            finally { if (window.IsVisible) window.Close(); Pump(); }

            T Get<T>(string name) => (T)window.FindControl(name);
        }
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.SystemIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void Capture(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        content.UpdateLayout();
        var image = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
            96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
