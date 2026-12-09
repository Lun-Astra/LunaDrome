using System.Text;
using LunaDrome.Controls;
using LunaDrome.Core.Models;
using LunaDrome.Core.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace LunaDrome;

// The Store: everything that ships with LunaDrome to make it your own, in two tabs.
// Widgets - the Home widget catalog (MainPage.Widgets.cs), Add puts one at the end of Home.
// Themes (#44) - the classic themes, designer themes (Controls/ThemeLibrary.cs) and your own:
// theme files ("lunadrome-theme" JSON, Core/Models/ThemeFile.cs) made in the theme editor here
// or imported (pasted or from a file), exported to share (clipboard + a .json file).
public sealed partial class MainPage
{
    private string _storeTab = "widgets";
    private string _storeFilter = "All";
    private int _storeColumns;

    private void OpenStore(string tab)
    {
        if (_homeEditing && tab == "widgets")
        {
            _homeEditing = false;   // back on Home afterwards shows the normal board with the new widget
            RenderHomeBoard();
        }
        FullScreenPlayerOverlay.Visibility = Visibility.Collapsed;
        HideAllPages();
        ShowPage(StorePage, () => OpenStore(tab));
        ClearSidebarSelection();
        if (_storeTab != tab)
            _storeFilter = "All";
        _storeTab = tab;
        StorePage.ChangeView(null, 0, null, true);
        RefreshStore();
    }

    private void StorePage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (StoreColumns() != _storeColumns)
            RefreshStore();
    }

    private int StoreColumns() => Math.Max(1, (int)((StorePage.ActualWidth - 16 + 16) / (IsCompact ? 240 : 290)));

    private void RefreshStore()
    {
        if (StorePage.Visibility != Visibility.Visible)
            return;
        BuildStoreTabs();
        var cards = _storeTab == "themes" ? ThemeCards() : WidgetCards();
        StoreActions.Visibility = _storeTab == "themes" ? Visibility.Visible : Visibility.Collapsed;

        _storeColumns = StoreColumns();
        StoreGrid.Children.Clear();
        StoreGrid.ColumnDefinitions.Clear();
        StoreGrid.RowDefinitions.Clear();
        for (var c = 0; c < _storeColumns; c++)
            StoreGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < (cards.Count + _storeColumns - 1) / _storeColumns; r++)
            StoreGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < cards.Count; i++)
        {
            Grid.SetColumn(cards[i], i % _storeColumns);
            Grid.SetRow(cards[i], i / _storeColumns);
            StoreGrid.Children.Add(cards[i]);
        }
        if (cards.Count == 0)
            StoreGrid.Children.Add(Hint(_storeFilter == "Yours"
                ? "No themes of your own yet - make one with + New theme, or import one someone shared."
                : "Nothing here."));
    }

    private void BuildStoreTabs()
    {
        StoreTabs.Children.Clear();
        foreach (var (key, label) in new[] { ("widgets", "Widgets"), ("themes", "Themes") })
            StoreTabs.Children.Add(StoreChip(label, _storeTab == key, () =>
            {
                _storeTab = key;
                _storeFilter = "All";
                RefreshStore();
            }, big: true));

        StoreFilters.Children.Clear();
        var filters = _storeTab == "themes"
            ? new[] { "All", "Yours", "Designer", "Classic", "Dark", "Light" }
            : new[] { "All" }.Concat(WidgetCatalog.Select(d => d.Category).Distinct()).ToArray();
        foreach (var filter in filters)
            StoreFilters.Children.Add(StoreChip(filter, _storeFilter == filter, () =>
            {
                _storeFilter = filter;
                RefreshStore();
            }));
    }

    private static Border StoreChip(string text, bool selected, Action click, bool big = false)
    {
        var chip = new Border
        {
            Height = big ? 38 : 32, Padding = new Thickness(big ? 18 : 14, 0, big ? 18 : 14, 0), CornerRadius = new CornerRadius(big ? 19 : 16),
            Background = selected ? Res("AccentBrush") : Res("PanelBrush"),
            BorderThickness = new Thickness(selected ? 0 : 1), BorderBrush = Res("BorderBrush2"),
            Child = new TextBlock
            {
                Text = text, FontSize = big ? 15 : 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                Foreground = selected ? Res("OnAccentBrush") : Res("TextPrimaryBrush"),
            },
        };
        Motion.SetPressScale(chip, true);
        Motion.SetHandCursor(chip);
        chip.Tapped += (_, _) => click();
        return chip;
    }

    // ---- Widgets tab ----

    private List<FrameworkElement> WidgetCards()
    {
        var cards = new List<FrameworkElement>();
        foreach (var def in WidgetCatalog.Where(d => _storeFilter == "All" || d.Category == _storeFilter))
        {
            var onBoard = HomeBoardModel.Count(w => w.Type == def.Type);
            var card = StoreCard();
            var stack = (StackPanel)card.Child;

            var top = new Grid { ColumnSpacing = 12 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var badge = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(12), Background = Res("RaisedBrush") };
            var icon = IconPath(def.Icon, 20, Res("AccentBrush"));
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            badge.Child = icon;
            top.Children.Add(badge);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock { Text = def.Name, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
            names.Children.Add(new TextBlock
            {
                Text = def.Category + (def.Half ? "  ·  half width" : "") + (def.Single ? "" : "  ·  repeatable"),
                FontSize = 12, Foreground = Res("TextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Grid.SetColumn(names, 1);
            top.Children.Add(names);
            stack.Children.Add(top);

            stack.Children.Add(new TextBlock
            {
                Text = def.Description, FontSize = 13, Margin = new Thickness(0, 12, 0, 14), TextWrapping = TextWrapping.Wrap,
                MaxLines = 3, Height = 52, Foreground = Res("TextSecondaryBrush"),
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (def.Single && onBoard > 0)
            {
                actions.Children.Add(new TextBlock { Text = "✓ On your Home", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("AccentBrush") });
            }
            else
            {
                Button? add = null;
                add = Pill(onBoard > 0 ? "Add another" : "Add to Home", () => AddWidget(def.Type, add!), accent: true);
                actions.Children.Add(add);
                if (onBoard > 0)
                    actions.Children.Add(new TextBlock { Text = $"{onBoard} on Home", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("TextSecondaryBrush") });
            }
            stack.Children.Add(actions);
            cards.Add(card);
        }
        return cards;
    }

    private static Border StoreCard() => new()
    {
        CornerRadius = new CornerRadius(16), Padding = new Thickness(16), Background = Res("PanelBrush"),
        BorderThickness = new Thickness(1), BorderBrush = Res("BorderBrush2"), Child = new StackPanel(),
    };

    // ---- Themes tab ----

    private sealed record StoreTheme(string Key, string Name, string Author, string Description, ThemeFile? File, bool Yours, bool Classic);

    private IEnumerable<StoreTheme> AllStoreThemes() =>
        _prefs.CustomThemes.Select(f => new StoreTheme(Themes.KeyFor(f), f.Name, f.Author, f.Description, f, true, false))
            .Concat(ThemeLibrary.All.Where(f => !_prefs.CustomThemes.Any(c => c.Name == f.Name))
                .Select(f => new StoreTheme(Themes.KeyFor(f), f.Name, f.Author, f.Description, f, false, false)))
            .Concat(Themes.ThemeNames.Select(n => new StoreTheme(n, n, "LunaDrome", "One of LunaDrome's own themes.", null, false, true)));

    private List<FrameworkElement> ThemeCards()
    {
        var themes = AllStoreThemes().Where(t => _storeFilter switch
        {
            "Yours" => t.Yours,
            "Designer" => !t.Yours && !t.Classic,
            "Classic" => t.Classic,
            "Dark" => !IsLightTheme(t.Key),
            "Light" => IsLightTheme(t.Key),
            _ => true,
        });
        return themes.Select(ThemeCard).ToList<FrameworkElement>();
    }

    private static bool IsLightTheme(string key) => IsLightColor(Themes.Colors(key)[0]);

    private static bool IsLightColor(Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B > 128;

    private FrameworkElement ThemeCard(StoreTheme theme)
    {
        var inUse = _prefs.Theme == theme.Key;
        var card = StoreCard();
        if (inUse)
        {
            card.BorderBrush = Res("AccentBrush");
            card.BorderThickness = new Thickness(2);
        }
        var stack = (StackPanel)card.Child;
        stack.Children.Add(ThemePreview(Themes.Colors(theme.Key)));
        stack.Children.Add(new TextBlock { Text = theme.Name, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Margin = new Thickness(0, 12, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(new TextBlock
        {
            Text = (theme.Yours ? "Yours" : theme.Classic ? "Classic" : "Designer") + (string.IsNullOrWhiteSpace(theme.Author) ? "" : $"  ·  {theme.Author}"),
            FontSize = 12, Foreground = Res("TextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        stack.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(theme.Description) ? " " : theme.Description, FontSize = 13, Margin = new Thickness(0, 6, 0, 12),
            TextWrapping = TextWrapping.Wrap, MaxLines = 2, Height = 36, Foreground = Res("TextSecondaryBrush"),
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (inUse)
            actions.Children.Add(new TextBlock { Text = "✓ In use", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("AccentBrush"), Margin = new Thickness(0, 0, 4, 0) });
        else
            actions.Children.Add(Pill("Use", () => UseTheme(theme.Key, theme.File), accent: true));
        if (theme.Yours && theme.File != null)
        {
            var file = theme.File;
            actions.Children.Add(Pill("Edit", () => _ = EditThemeAsync(file)));
            actions.Children.Add(Pill("Share", () => ExportTheme(file)));
            actions.Children.Add(EditButton("✕", "Delete", () => _ = DeleteThemeAsync(file)));
        }
        else
        {
            // A designer or classic theme is the start of your own.
            actions.Children.Add(Pill("Customize", () =>
            {
                var copy = Themes.ToFile(theme.Key, theme.Name + " (mine)");
                copy.BackgroundStyle = theme.File?.BackgroundStyle;
                copy.BackgroundStrength = theme.File?.BackgroundStrength;
                _ = EditThemeAsync(copy);
            }));
        }
        stack.Children.Add(actions);
        return card;
    }

    /// <summary>A small mock window in the theme's colors: sidebar, a highlighted row, cards,
    /// text lines and an accent button.</summary>
    private static Border ThemePreview(Color[] c)
    {
        Brush B(Color color) => new SolidColorBrush(color);
        var preview = new Border { Height = 112, CornerRadius = new CornerRadius(10), Background = B(c[0]), BorderThickness = new Thickness(1), BorderBrush = B(c[4]) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.28, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.72, GridUnitType.Star) });
        var side = new StackPanel { Background = B(c[1]), Padding = new Thickness(8, 10, 8, 10), Spacing = 6 };
        side.Children.Add(new Border { Height = 6, Width = 34, CornerRadius = new CornerRadius(3), Background = B(c[5]), HorizontalAlignment = HorizontalAlignment.Left });
        side.Children.Add(new Border { Height = 14, CornerRadius = new CornerRadius(4), Background = B(c[3]) });
        for (var i = 0; i < 3; i++)
            side.Children.Add(new Border { Height = 5, Width = 28 + i * 6, CornerRadius = new CornerRadius(3), Background = B(c[6]), HorizontalAlignment = HorizontalAlignment.Left });
        grid.Children.Add(side);
        var main = new StackPanel { Padding = new Thickness(10, 10, 10, 8), Spacing = 6 };
        main.Children.Add(new Border { Height = 8, Width = 70, CornerRadius = new CornerRadius(4), Background = B(c[5]), HorizontalAlignment = HorizontalAlignment.Left });
        var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        for (var i = 0; i < 3; i++)
            cards.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(5), Background = B(c[2]) });
        main.Children.Add(cards);
        main.Children.Add(new Border { Height = 5, Width = 90, CornerRadius = new CornerRadius(3), Background = B(c[6]), HorizontalAlignment = HorizontalAlignment.Left });
        var button = new Border { Height = 16, Width = 48, CornerRadius = new CornerRadius(8), Background = B(c[7]), HorizontalAlignment = HorizontalAlignment.Left };
        button.Child = new Border { Height = 4, Width = 22, CornerRadius = new CornerRadius(2), Background = B(c[8]), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        main.Children.Add(button);
        Grid.SetColumn(main, 1);
        grid.Children.Add(main);
        preview.Child = grid;
        return preview;
    }

    private void UseTheme(string key, ThemeFile? file)
    {
        _prefs.Theme = key;
        if (file != null)
        {
            _prefs.Accent = "White";   // = the theme's own accent
            if (file.BackgroundStyle is "Plain" or "Glow" or "Stars" or "NowPlaying")
                _prefs.BackgroundStyle = file.BackgroundStyle;
            if (file.BackgroundStrength is { } strength)
                _prefs.BackgroundStrength = Math.Clamp(strength, 5, 60);
        }
        PreferencesService.Save(_prefs);
        ApplyAppearance();
        BuildSettingsChoices();
        RefreshStore();
    }

    private void SaveCustomTheme(ThemeFile file)
    {
        _prefs.CustomThemes.RemoveAll(t => string.Equals(t.Name, file.Name, StringComparison.OrdinalIgnoreCase));
        _prefs.CustomThemes.Add(file);
        Themes.SetThemeFiles(_prefs.CustomThemes);
    }

    // ---- Theme editor ----

    private static readonly (string Label, string Hint)[] ThemeRoles =
    {
        ("Background", "Behind every page"),
        ("Panels", "Sidebar, cards, the playback bar"),
        ("Raised", "Album covers' placeholders, buttons"),
        ("Hover", "Rows and buttons under the mouse"),
        ("Borders", "Lines and outlines"),
        ("Text", "Titles and most text"),
        ("Secondary text", "Artists, counts, hints"),
        ("Accent", "Play buttons, highlights, the progress bar"),
        ("On accent", "Text and icons on accent buttons"),
    };

    private void NewTheme_Click(object sender, RoutedEventArgs e)
    {
        var name = "My theme";
        for (var n = 2; _prefs.CustomThemes.Any(t => t.Name == name); n++)
            name = $"My theme {n}";
        _ = EditThemeAsync(Themes.ToFile(_prefs.Theme, name));
    }

    private async Task EditThemeAsync(ThemeFile original)
    {
        var editing = original;
        var previousName = original.Name;
        var colors = Themes.Colors(editing);

        var nameBox = new TextBox { Header = "Name", Text = editing.Name };
        var authorBox = new TextBox { Header = "Made by (optional)", Text = editing.Author };
        var rows = new StackPanel { Spacing = 6, Margin = new Thickness(0, 12, 0, 0) };
        var swatches = new Border[ThemeRoles.Length];
        var hexes = new TextBox[ThemeRoles.Length];

        void Preview()
        {
            var file = BuildFile();
            Themes.SetThemeFiles(_prefs.CustomThemes.Where(t => t.Name != previousName).Append(file));
            Themes.Apply(Themes.KeyFor(file), "White");
        }

        ThemeFile BuildFile() => new()
        {
            Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "My theme" : nameBox.Text.Trim(),
            Author = authorBox.Text.Trim(),
            Description = editing.Description,
            BackgroundStyle = editing.BackgroundStyle,
            BackgroundStrength = editing.BackgroundStrength,
            Colors = new ThemeFileColors
            {
                Background = Themes.ToHex(colors[0]), Panel = Themes.ToHex(colors[1]), Raised = Themes.ToHex(colors[2]),
                Hover = Themes.ToHex(colors[3]), Border = Themes.ToHex(colors[4]), Text = Themes.ToHex(colors[5]),
                TextSecondary = Themes.ToHex(colors[6]), Accent = Themes.ToHex(colors[7]), OnAccent = Themes.ToHex(colors[8]),
            },
        };

        for (var i = 0; i < ThemeRoles.Length; i++)
        {
            var index = i;
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            var swatch = new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(colors[i]),
                BorderThickness = new Thickness(1), BorderBrush = Res("BorderBrush2"),
            };
            Motion.SetHandCursor(swatch);
            swatches[i] = swatch;
            row.Children.Add(swatch);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(new TextBlock { Text = ThemeRoles[i].Label, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            labels.Children.Add(new TextBlock { Text = ThemeRoles[i].Hint, FontSize = 12, Foreground = Res("TextSecondaryBrush") });
            Grid.SetColumn(labels, 1);
            row.Children.Add(labels);
            var hex = new TextBox { Text = Themes.ToHex(colors[i]), VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            hexes[i] = hex;
            hex.LostFocus += (_, _) =>
            {
                if (Themes.TryParseColor(hex.Text.Trim(), out var typed))
                    SetColor(index, typed);
                else
                    hex.Text = Themes.ToHex(colors[index]);
            };
            Grid.SetColumn(hex, 2);
            row.Children.Add(hex);

            var picker = new ColorPicker
            {
                Color = colors[i], IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorChannelTextInputVisible = false,
                IsHexInputVisible = true, ColorSpectrumShape = ColorSpectrumShape.Ring,
            };
            picker.ColorChanged += (_, args) => SetColor(index, args.NewColor);
            var flyout = new Flyout { Content = picker };
            swatch.Tapped += (_, _) =>
            {
                picker.Color = colors[index];
                flyout.ShowAt(swatch);
            };
            rows.Children.Add(row);
        }

        void SetColor(int index, Color color)
        {
            colors[index] = color;
            swatches[index].Background = new SolidColorBrush(color);
            hexes[index].Text = Themes.ToHex(color);
            Preview();
        }

        var content = new StackPanel { Spacing = 8, MinWidth = 380 };
        content.Children.Add(new TextBlock
        {
            Text = "Every change shows right away behind this window. Save keeps it as your theme; Cancel puts the old one back.",
            FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Res("TextSecondaryBrush"),
        });
        content.Children.Add(nameBox);
        content.Children.Add(authorBox);
        content.Children.Add(rows);

        var dialog = new ContentDialog
        {
            Title = "Theme editor",
            Content = new ScrollViewer { Content = content, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            XamlRoot = this.XamlRoot,
            // In the theme being edited (it follows every change), not the system's dialog colors -
            // otherwise its light text could land on a light dialog.
            Background = Res("PanelBrush"),
            Foreground = Res("TextPrimaryBrush"),
            BorderBrush = Res("BorderBrush2"),
            RequestedTheme = IsLightColor(colors[0]) ? ElementTheme.Light : ElementTheme.Dark,
        };
        Preview();
        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        catch
        {
            ApplyAppearance();
            return;
        }
        if (result != ContentDialogResult.Primary)
        {
            ApplyAppearance();   // back to the theme in use
            return;
        }

        var saved = BuildFile();
        if (!string.Equals(saved.Name, previousName, StringComparison.OrdinalIgnoreCase) && _prefs.CustomThemes.Any(t => t.Name == previousName)
            && _prefs.Theme == Themes.FilePrefix + previousName)
            _prefs.CustomThemes.RemoveAll(t => t.Name == previousName);   // renamed the theme in use
        SaveCustomTheme(saved);
        UseTheme(Themes.KeyFor(saved), saved);
        _storeFilter = "Yours";
        RefreshStore();
        ShowToast($"Saved \"{saved.Name}\" - Share puts it on your clipboard and in a file");
    }

    // ---- Import / export / delete ----

    // Documents\LunaDrome Themes. Some Linux setups have no Documents folder registered
    // (MyDocuments comes back empty), so fall back to ~/Documents.
    private static string ThemesFolder
    {
        get
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(documents))
                documents = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");
            return Path.Combine(documents, "LunaDrome Themes");
        }
    }

    private void ExportTheme(ThemeFile file)
    {
        var json = file.ToJson();
        var package = new DataPackage();
        package.SetText(json);
        Clipboard.SetContent(package);
        try
        {
            Directory.CreateDirectory(ThemesFolder);
            var safe = string.Concat(file.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
            var path = Path.Combine(ThemesFolder, safe + ".json");
            File.WriteAllText(path, json, new UTF8Encoding(false));
            ShowToast($"\"{file.Name}\" copied to the clipboard and saved to {path}");
        }
        catch
        {
            ShowToast($"\"{file.Name}\" copied to the clipboard - paste it anywhere to share it");
        }
    }

    private async void ImportTheme_Click(object sender, RoutedEventArgs e)
    {
        var box = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 180, MinWidth = 380,
            PlaceholderText = "Paste a theme here ({ \"format\": \"lunadrome-theme\", ... })",
        };
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Res("TextSecondaryBrush") };
        var fileButton = new Button { Content = "Choose a file…" };
        fileButton.Click += async (_, _) =>
        {
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                picker.FileTypeFilter.Add(".json");
                picker.FileTypeFilter.Add(".ldtheme");
                var picked = await picker.PickSingleFileAsync();
                if (picked == null)
                    return;
                using var stream = await picked.OpenStreamForReadAsync();
                using var reader = new StreamReader(stream);
                box.Text = await reader.ReadToEndAsync();
                status.Text = $"Loaded {picked.Name}";
            }
            catch (Exception ex)
            {
                status.Text = $"Couldn't open the file: {ex.Message}";
            }
        };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(box);
        content.Children.Add(fileButton);
        content.Children.Add(status);
        var dialog = new ContentDialog
        {
            Title = "Import a theme",
            Content = content,
            PrimaryButtonText = "Import and use",
            CloseButtonText = "Cancel",
            XamlRoot = this.XamlRoot
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (ThemeFile.Parse(box.Text, out var error) == null)
            {
                status.Text = $"That doesn't work: {error}.";
                args.Cancel = true;
            }
        };
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;
        }
        catch { return; /* another dialog already open */ }

        var theme = ThemeFile.Parse(box.Text, out _)!;
        SaveCustomTheme(theme);
        UseTheme(Themes.KeyFor(theme), theme);
        _storeFilter = "Yours";
        RefreshStore();
        ShowToast($"Imported \"{theme.Name}\"");
    }

    private async Task DeleteThemeAsync(ThemeFile file)
    {
        var confirm = new ContentDialog
        {
            Title = $"Delete \"{file.Name}\"?",
            Content = "It's removed from LunaDrome. A copy you shared or saved stays where it is.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            XamlRoot = this.XamlRoot
        };
        try
        {
            if (await confirm.ShowAsync() != ContentDialogResult.Primary)
                return;
        }
        catch { return; /* another dialog already open */ }
        var key = Themes.KeyFor(file);
        _prefs.CustomThemes.RemoveAll(t => t.Name == file.Name);
        Themes.SetThemeFiles(_prefs.CustomThemes);
        if (_prefs.Theme == key)
            _prefs.Theme = Themes.FileFor(key) != null ? key : "Dark";   // a designer theme of the same name stays usable
        PreferencesService.Save(_prefs);
        ApplyAppearance();
        RefreshStore();
    }

    private void OpenThemeStore_Click(object sender, RoutedEventArgs e) => OpenStore("themes");
}
