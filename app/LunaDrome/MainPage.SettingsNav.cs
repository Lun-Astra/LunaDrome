using LunaDrome.Controls;
using LunaDrome.Services;
using Microsoft.UI.Xaml.Shapes;

namespace LunaDrome;

// Settings split into tabs. On a window: the tab list on the left, one section on the right.
// On a phone: a list of the sections (with a one-line summary each) that opens one section at a
// time, and back (the ‹ button or Android's back) returns to the list. The search box finds a
// single option and jumps to it.
public sealed partial class MainPage
{
    private sealed record SettingsTab(string Id, string Title, string Icon);

    private static readonly SettingsTab[] AllSettingsTabs =
    {
        new("appearance", "Appearance", "M12,3 A9,9 0 1 0 12,21 C13,21 13.5,20.3 13.5,19.5 C13.5,18.6 12.8,18.3 12.8,17.5 C12.8,16.7 13.4,16 14.3,16 L16,16 A5,5 0 0 0 21,11 C21,6.6 17,3 12,3 Z"),
        new("playback", "Playback", "M8,5 L8,19 L19,12 Z"),
        new("discord", "Discord", "M4,5 L20,5 L20,16 L9,16 L4,20 Z"),
        new("services", "Connected services", "M10,14 A4,4 0 0 0 15.7,14 L18.7,11 A4,4 0 0 0 13,5.3 L12,6.3 M14,10 A4,4 0 0 0 8.3,10 L5.3,13 A4,4 0 0 0 11,18.7 L12,17.7"),
        new("storage", "Downloads and storage", "M12,4 L12,15 M7,10 L12,15 L17,10 M5,20 L19,20"),
        new("about", "Account and about", "M12,4 A4,4 0 1 0 12,12 A4,4 0 1 0 12,4 Z M4,21 C5,17 8,15 12,15 C16,15 19,17 20,21"),
    };

    /// <summary>The open section; null on a phone = the list of sections.</summary>
    private string? _settingsSection;
    private bool? _themeListLight;

    private static bool DiscordAvailable => !OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS();

    private IEnumerable<SettingsTab> VisibleSettingsTabs => AllSettingsTabs.Where(t => t.Id != "discord" || DiscordAvailable);

    private StackPanel SettingsSectionPanel(string id) => id switch
    {
        "appearance" => SettingsAppearanceSection,
        "playback" => SettingsPlaybackSection,
        "discord" => DiscordPresenceSetting,
        "services" => SettingsServicesSection,
        "storage" => SettingsStorageSection,
        _ => SettingsAboutSection,
    };

    private void OpenSettingsSection(string? id, bool record = true)
    {
        if (id == null && !IsCompact)
            id = _settingsSection ?? "appearance";
        if (id == "discord" && !DiscordAvailable)
            id = "appearance";
        _settingsSection = id;
        foreach (var tab in AllSettingsTabs)
            SettingsSectionPanel(tab.Id).Visibility = tab.Id == id ? Visibility.Visible : Visibility.Collapsed;
        SettingsSectionTitle.Text = AllSettingsTabs.FirstOrDefault(t => t.Id == id)?.Title ?? "";
        UpdateSettingsLayout();
        SettingsScroll.ChangeView(null, 0, null, true);
        if (id != null && IsCompact)
            Motion.FadeIn(SettingsScroll, rise: 12);
        // A phone section is a page of its own for back: back returns to the list.
        if (record && IsCompact && id != null)
            RecordPage(() =>
            {
                SettingsButton_Click(this, new RoutedEventArgs());
                OpenSettingsSection(id);
            });
    }

    private void UpdateSettingsLayout()
    {
        var compact = IsCompact;
        if (!compact && _settingsSection == null)
        {
            _settingsSection = "appearance";
            foreach (var tab in AllSettingsTabs)
                SettingsSectionPanel(tab.Id).Visibility = tab.Id == _settingsSection ? Visibility.Visible : Visibility.Collapsed;
            SettingsSectionTitle.Text = "Appearance";
        }
        var showList = !compact || _settingsSection == null;
        var showSection = !compact || _settingsSection != null;
        SettingsNavColumn.Width = compact ? new GridLength(0) : new GridLength(250);
        Grid.SetColumn(SettingsScroll, compact ? 0 : 1);
        Grid.SetColumnSpan(SettingsScroll, compact ? 2 : 1);
        Grid.SetColumnSpan(SettingsNavScroll, compact ? 2 : 1);
        SettingsNavScroll.Visibility = showList ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.Visibility = showSection ? Visibility.Visible : Visibility.Collapsed;
        SettingsNav.Margin = compact ? new Thickness(0, 0, 0, 24) : new Thickness(0, 0, 20, 24);
        SettingsSectionBackButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        if (SettingsPage.Visibility == Visibility.Visible)
            BuildSettingsTabs();
    }

    private void SettingsSectionBack_Click(object sender, RoutedEventArgs e)
    {
        if (!HandleBack())
            OpenSettingsSection(null, record: false);
    }

    // ----- The tab list -----

    private void BuildSettingsTabs()
    {
        SettingsTabs.Children.Clear();
        if (IsCompact)
        {
            // Phone: one card of rows, each with an icon, the section, a summary and a chevron.
            var list = new StackPanel();
            var first = true;
            foreach (var tab in VisibleSettingsTabs)
            {
                if (!first)
                    list.Children.Add(new Border { Height = 1, Background = Res("BorderBrush2"), Margin = new Thickness(62, 0, 0, 0) });
                first = false;
                list.Children.Add(SettingsListRow(tab.Title, SettingsTabSummary(tab.Id), tab.Icon, () => OpenSettingsSection(tab.Id)));
            }
            SettingsTabs.Children.Add(new Border
            {
                Background = Res("PanelBrush"),
                BorderBrush = Res("BorderBrush2"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Child = list,
            });
            return;
        }
        foreach (var tab in VisibleSettingsTabs)
        {
            var item = new RadioButton
            {
                Style = (Style)Application.Current.Resources["NavItemStyle"],
                GroupName = "SettingsTabs",
                IsChecked = tab.Id == _settingsSection,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    Children = { IconPath(tab.Icon, 16, Res("TextPrimaryBrush")), new TextBlock { Text = tab.Title, VerticalAlignment = VerticalAlignment.Center } },
                },
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, tab.Title);
            item.Checked += (_, _) =>
            {
                if (_settingsSection != tab.Id)
                    OpenSettingsSection(tab.Id);
            };
            SettingsTabs.Children.Add(item);
        }
    }

    private string SettingsTabSummary(string id)
    {
        var theme = _prefs.Theme.StartsWith('#') ? "Custom theme"
            : _prefs.Theme.StartsWith(Themes.FilePrefix, StringComparison.Ordinal) ? _prefs.Theme[Themes.FilePrefix.Length..]
            : $"{_prefs.Theme} theme";
        return id switch
        {
            "appearance" => $"{theme}, accent and background",
            "playback" => OperatingSystem.IsAndroid() ? "Queue, quality, autoplay and lyrics" : "Queue, quality, crossfade and lyrics",
            "discord" => _prefs.DiscordPresence ? "On" : "Off",
            "services" => string.IsNullOrWhiteSpace(_prefs.SpotiDromeUrl) && string.IsNullOrWhiteSpace(_prefs.JamiDromeUrl)
                ? "SpotiDrome and JamiDrome"
                : string.Join(" and ", new[] { string.IsNullOrWhiteSpace(_prefs.SpotiDromeUrl) ? null : "SpotiDrome", string.IsNullOrWhiteSpace(_prefs.JamiDromeUrl) ? null : "JamiDrome" }
                    .Where(n => n != null)) + " connected",
            "storage" => "Download quality and cache",
            _ => $"Version {UpdateChecker.CurrentVersion} and sign out",
        };
    }

    private Button SettingsListRow(string title, string summary, string? icon, Action open)
    {
        var grid = new Grid { ColumnSpacing = 14, MinHeight = 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (icon != null)
            grid.Children.Add(new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(9),
                Background = Res("RaisedBrush"),
                Child = new Grid { Children = { IconPath(icon, 16, Res("TextPrimaryBrush")) } },
                VerticalAlignment = VerticalAlignment.Center,
            });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = summary, FontSize = 12, Foreground = Res("TextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var chevron = IconPath("M9,6 L15,12 L9,18", 12, Res("TextSecondaryBrush"));
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);
        var button = new Button
        {
            Content = grid,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 10, 14, 10),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, title);
        button.Click += (_, _) => open();
        return button;
    }

    // ----- Search -----

    private sealed record SettingsEntry(string Label, string Keywords, string Section, Func<FrameworkElement> Target, Func<bool>? Available = null);

    private SettingsEntry[]? _settingsEntries;

    private SettingsEntry[] SettingsEntries => _settingsEntries ??= new SettingsEntry[]
    {
        new("Theme", "dark light colors custom lunar midnight", "appearance", () => ThemeOptions),
        new("More themes and theme editor", "store import editor", "appearance", () => ThemeOptions),
        new("Accent color", "color highlight", "appearance", () => AccentOptions),
        new("Background", "picture stars glow wallpaper soften strength", "appearance", () => BackgroundOptions),
        new("Cassette player", "tape deck retro", "appearance", () => CassettePlayerSetting,
            () => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS()),
        new("Pre-buffer the next song", "prefetch next buffer", "playback", () => PrefetchRow),
        new("Resume the queue on startup", "restore queue", "playback", () => ResumeQueueRow),
        new("Autoplay similar songs", "radio continue", "playback", () => AutoplayRow),
        new("Streaming quality", "bitrate data mobile", "playback", () => StreamingQualityRow),
        new("Crossfade between songs", "fade gapless", "playback", () => CrossfadeSetting, () => !OperatingSystem.IsAndroid()),
        new("Mouse wheel volume step", "volume scroll", "playback", () => VolumeStepRow),
        new("Find lyrics online", "lrclib lyrics", "playback", () => OnlineLyricsRow),
        new("Show what I'm listening to on Discord", "discord presence status", "discord", () => DiscordPresenceSetting, () => DiscordAvailable),
        new("Album cover on Discord", "discord cover art", "discord", () => DiscordAlbumArtRow, () => DiscordAvailable),
        new("Discord buttons and Jam info", "discord youtube music jam invite", "discord", () => DiscordLinksRow, () => DiscordAvailable),
        new("SpotiDrome", "download api key youtube music lyrics", "services", () => SpotiDromeCard),
        new("JamiDrome", "jam api key friends", "services", () => JamiDromeCard),
        new("Download quality", "offline bitrate", "storage", () => DownloadQualityRow),
        new("Downloaded songs", "offline remove delete", "storage", () => DownloadedRow),
        new("Cache", "clear storage space", "storage", () => CacheRow),
        new("Sign out", "account log out user server", "about", () => AccountRow),
        new("Check for updates", "version update", "about", () => VersionRow),
        new("Check for updates when signing in", "automatic updates", "about", () => AutoUpdateRow),
        new("Report a problem", "bug github issue", "about", () => VersionRow),
    };

    private void SettingsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var words = SettingsSearchBox.Text.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        SettingsSearchResults.Children.Clear();
        if (words.Length == 0)
        {
            SettingsSearchResults.Visibility = Visibility.Collapsed;
            SettingsTabs.Visibility = Visibility.Visible;
            return;
        }
        SettingsTabs.Visibility = Visibility.Collapsed;
        SettingsSearchResults.Visibility = Visibility.Visible;
        var hits = SettingsEntries
            .Where(entry => entry.Available?.Invoke() ?? true)
            .Where(entry =>
            {
                var haystack = $"{entry.Label} {entry.Keywords}".ToLowerInvariant();
                return words.All(haystack.Contains);
            })
            .ToList();
        if (hits.Count == 0)
        {
            SettingsSearchResults.Children.Add(new TextBlock
            {
                Text = "No setting matches.",
                Margin = new Thickness(6, 4, 0, 0),
                Style = (Style)Resources["SettingsRowHintStyle"],
            });
            return;
        }
        foreach (var hit in hits)
        {
            var section = AllSettingsTabs.First(t => t.Id == hit.Section).Title;
            SettingsSearchResults.Children.Add(SettingsListRow(hit.Label, section, null, () => JumpToSetting(hit)));
        }
    }

    private void JumpToSetting(SettingsEntry entry)
    {
        OpenSettingsSection(entry.Section, record: IsCompact);
        var target = entry.Target();
        // After the section has been laid out: scroll so the option sits near the top.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try
            {
                var y = target.TransformToVisual(SettingsPageContent).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
                SettingsScroll.ChangeView(null, Math.Max(0, y - 16), null, false);
                Motion.FadeIn(target);
            }
            catch
            {
                // not laid out (yet); the section is open, which is the main thing
            }
        });
    }

    // ----- Theme cards -----

    // Theme cards: a small preview of each theme (its background, two lines of text in its text
    // colors and a dot in the accent), dark or light themes at a time.
    private void BuildThemeCards()
    {
        var light = _themeListLight ??= SafeIsLight(_prefs.Theme);
        ThemeModeOptions.Children.Clear();
        foreach (var (label, isLight) in new[] { ("Dark", false), ("Light", true) })
        {
            var selected = light == isLight;
            var segment = new Button
            {
                Content = new TextBlock { Text = label, FontSize = 13, FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal },
                Padding = new Thickness(16, 6, 16, 6),
                Background = selected ? Res("RaisedBrush") : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Foreground = Res(selected ? "TextPrimaryBrush" : "TextSecondaryBrush"),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(segment, $"{label} themes");
            segment.Click += (_, _) =>
            {
                _themeListLight = isLight;
                BuildThemeCards();
            };
            ThemeModeOptions.Children.Add(segment);
        }

        ThemeOptions.Children.Clear();
        var perRow = IsCompact ? 3 : 6;
        var width = IsCompact ? 88.0 : 100.0;
        StackPanel? row = null;
        void Add(UIElement card)
        {
            if (row == null || row.Children.Count >= perRow)
            {
                row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                ThemeOptions.Children.Add(row);
            }
            row.Children.Add(card);
        }

        foreach (var theme in Themes.ThemeNames.Where(t => SafeIsLight(t) == light))
            Add(ChoiceButton(ThemeCard(theme, _prefs.Theme == theme, Themes.Colors(theme), Themes.AccentSwatch(_prefs.Accent, theme), width),
                theme, () =>
                {
                    _prefs.Theme = theme;
                    if (theme == "Lunar")
                    {
                        _prefs.BackgroundStyle = "Stars";
                        _prefs.BackgroundStrength = Math.Max(_prefs.BackgroundStrength, 40);
                    }
                    ThemeColorPicker.Visibility = Visibility.Collapsed;
                }));

        // "Custom": a theme worked out from one background color, picked on the wheel.
        var customTheme = _prefs.Theme.StartsWith('#');
        var hasCustom = Themes.TryAccentColor(_prefs.CustomTheme, out _);
        Add(ChoiceButton(ThemeCard("Custom", customTheme, hasCustom ? Themes.Colors(_prefs.CustomTheme) : null,
                Themes.AccentSwatch(_prefs.Accent, hasCustom ? _prefs.CustomTheme : _prefs.Theme), width),
            "Custom theme", () =>
            {
                if (!Themes.TryAccentColor(_prefs.CustomTheme, out _))
                    _prefs.CustomTheme = Themes.ToHex(Themes.ThemeBackground(_prefs.Theme));
                _prefs.Theme = _prefs.CustomTheme;
                ShowThemeColorPicker();
            }));
    }

    private static bool SafeIsLight(string theme)
    {
        try { return Themes.IsLight(theme); }
        catch { return false; }
    }

    private static StackPanel ThemeCard(string name, bool selected, Windows.UI.Color[]? colors, Windows.UI.Color accent, double width)
    {
        var preview = new Border
        {
            Width = width,
            Height = 58,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(selected ? 2 : 1),
            BorderBrush = Res(selected ? "AccentBrush" : "BorderBrush2"),
            Background = colors != null ? new SolidColorBrush(colors[0]) : RainbowBrush(),
            Padding = new Thickness(10),
        };
        if (colors != null)
            preview.Child = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    new Rectangle { Width = width * 0.55, Height = 5, RadiusX = 2.5, RadiusY = 2.5, HorizontalAlignment = HorizontalAlignment.Left, Fill = new SolidColorBrush(colors[5]) },
                    new Rectangle { Width = width * 0.35, Height = 5, RadiusX = 2.5, RadiusY = 2.5, HorizontalAlignment = HorizontalAlignment.Left, Fill = new SolidColorBrush(colors[6]) },
                    new Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Fill = new SolidColorBrush(accent) },
                },
            };
        return new StackPanel
        {
            Spacing = 6,
            Width = width,
            Children =
            {
                preview,
                new TextBlock
                {
                    Text = name,
                    FontSize = 12,
                    FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    HorizontalAlignment = HorizontalAlignment.Left,
                },
            },
        };
    }
}
