using LunaDrome.Controls;
using LunaDrome.Core.Models;
using LunaDrome.Core.Services;
using LunaDrome.Services;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using ItemsRepeater = Microsoft.UI.Xaml.Controls.ItemsRepeater;
using UniformGridLayout = Microsoft.UI.Xaml.Controls.UniformGridLayout;

namespace LunaDrome;

// Home as a board of widgets (justifrusti's #44 + Luna's "widget system, with more widgets in
// store"). Preferences.HomeWidgets holds the board in order; each entry names a widget from the
// catalog below, a half-width flag (two halves share a row; full width on phones) and the
// widget's own settings. The Home sections from MainPage.xaml are the first widgets (each can be
// on the board once); the rest are built here and can be added more than once.
// Customize (top right of Home) puts a bar on every widget: move up/down, half/full width,
// settings, remove - and "+ Add widgets" opens the Store (MainPage.Store.cs). While customizing,
// a widget can also be dragged anywhere on its frame and dropped on another, and resized by
// dragging its left or right edge - it snaps to half or full width (MainPage.WidgetDrag.cs).
public sealed partial class MainPage
{
    private sealed record WidgetDef(string Type, string Name, string Description, string Category, string Icon,
        bool Single, bool Half, Func<HomeWidget, FrameworkElement> Build, Action<HomeWidget, FrameworkElement>? Configure = null);

    private List<WidgetDef>? _widgetCatalog;
    private Dictionary<string, FrameworkElement>? _sectionWidgets;
    private bool _homeEditing;
    private readonly List<Action> _nowPlayingWidgets = new();

    private const string IconSparkle = "M8,0 L9.6,6.4 L16,8 L9.6,9.6 L8,16 L6.4,9.6 L0,8 L6.4,6.4 Z";
    private const string IconClock = "M8,1 A7,7 0 1,1 7.99,1 M8,4 L8,8 L11,10";
    private const string IconNote = "M5,12 A2,2 0 1 1 5,11.99 M7,12 L7,2 L13,1 L13,10 M13,10 A2,2 0 1 1 13,9.99";
    private const string IconHeart = "M8,15 C8,15 1,10.5 1,5.8 C1,3 3,1.3 5.4,1.3 C6.9,1.3 7.7,2.1 8,2.6 C8.3,2.1 9.1,1.3 10.6,1.3 C13,1.3 15,3 15,5.8 C15,10.5 8,15 8,15 Z";
    private const string IconGrid = "M1,1 L7,1 L7,7 L1,7 Z M9,1 L15,1 L15,7 L9,7 Z M1,9 L7,9 L7,15 L1,15 Z M9,9 L15,9 L15,15 L9,15 Z";
    private const string IconList = "M1,3 L15,3 M1,8 L15,8 M1,13 L10,13";
    private const string IconPerson = "M8,7 A3,3 0 1,1 7.99,7 M2,15 C2,11.5 4.7,10 8,10 C11.3,10 14,11.5 14,15";
    private const string IconChart = "M1,15 L15,15 M3,15 L3,9 M7,15 L7,5 M11,15 L11,7 M15,15 L15,2";
    private const string IconDice = "M2,2 L14,2 L14,14 L2,14 Z M5,5 A0.5,0.5 0 1,1 4.99,5 M11,11 A0.5,0.5 0 1,1 10.99,11 M8,8 A0.5,0.5 0 1,1 7.99,8";
    private const string IconPlaylist = "M1,3 L11,3 M1,7 L11,7 M1,11 L7,11 M13,5 L13,13 A2,2 0 1,1 12.99,13 M13,5 L16,4";
    private const string IconCalendar = "M1,3 L15,3 L15,15 L1,15 Z M1,6 L15,6 M5,1 L5,4 M11,1 L11,4";
    private const string IconLink = "M6,10 L10,6 M7,3 L9,1 A3,3 0 0,1 15,7 L13,9 M9,13 L7,15 A3,3 0 0,1 1,9 L3,7";
    private const string IconPen = "M2,14 L2,11 L11,2 L14,5 L5,14 Z M9,4 L12,7";
    private const string IconPlay = "M4,2 L14,8 L4,14 Z";
    private const string IconRadio = "M8,5 A1.5,1.5 0 1,1 7.99,5 M4.5,2.5 A5,5 0 0,0 4.5,10.5 M11.5,2.5 A5,5 0 0,1 11.5,10.5 M2,0.5 A8,8 0 0,0 2,12.5 M14,0.5 A8,8 0 0,1 14,12.5";
    private const string IconCompass = "M8,1 A7,7 0 1,1 7.99,1 M10.5,5.5 L9,9 L5.5,10.5 L7,7 Z";

    private List<WidgetDef> WidgetCatalog => _widgetCatalog ??= new()
    {
        // The Home sections (MainPage.xaml): one each.
        Section("greeting", "Greeting", "The date, a hello and the size of your library.", "Essentials", IconPerson),
        Section("pick", "Album pick", "One album from your library, big, with its cover glowing behind it.", "For you", IconSparkle),
        Section("quickstart", "Quick starts", "Library radio, genre mixes and your favorites, one tap each.", "Essentials", IconRadio),
        Section("madeforyou", "Made for you", "Artist mixes, a Discovery Mix and Forgotten Gems from your listening.", "For you", IconSparkle),
        Section("jumpbackin", "Jump back in", "The albums you played most recently.", "Listening", IconClock),
        Section("lastplayed", "Last played", "The songs you played most recently.", "Listening", IconClock),
        Section("genres", "Genres", "Your genres as pills, biggest first.", "Library", IconGrid),
        Section("recentlyadded", "Recently added", "The newest albums in your library.", "Library", IconCalendar),
        Section("toptracks", "Most played tracks", "Your all-time top songs with their play counts.", "Listening", IconChart),
        Section("topalbums", "Most played albums", "The albums you keep coming back to.", "Listening", IconChart),
        Section("rediscover", "Rediscover", "A row of random albums from your library.", "Library", IconDice),
        Section("playlists", "Playlists", "All your playlists in a row.", "Library", IconPlaylist),

        // Built here; can be added more than once.
        new("clock", "Clock", "A big clock with the date.", "Extras", IconClock, false, true, ClockWidget),
        new("nowplaying", "Now playing", "The playing song with play/pause and skip.", "Listening", IconNote, false, true, NowPlayingWidget),
        new("stats", "Listening stats", "This week's songs, your top artist, all-time plays and library length.", "Listening", IconChart, false, true, StatsWidget),
        new("topartists", "Top artists", "The artists you play most, as a row of pictures.", "Listening", IconPerson, false, false, TopArtistsWidget),
        new("onthisday", "On this day", "Albums you added around this date in earlier years.", "Library", IconCalendar, false, false, OnThisDayWidget),
        new("decades", "Decades", "Play fifty songs from the 70s, 80s, 90s...", "For you", IconCalendar, false, false, DecadesWidget),
        new("favorites", "Favorite songs", "Your favorite songs with Play all and Shuffle.", "Library", IconHeart, false, false, FavoritesWidget),
        new("playlist", "Pinned playlist", "One playlist of your choice, right on Home.", "Library", IconPlaylist, false, false, PinnedPlaylistWidget, ConfigurePlaylistWidget),
        new("genrespotlight", "Genre spotlight", "Albums from one genre (yours to pick, or a surprise each time).", "For you", IconGrid, false, false, GenreSpotlightWidget, ConfigureGenreWidget),
        new("artistspotlight", "Artist spotlight", "A random artist from your library with Radio and Open.", "For you", IconPerson, false, true, ArtistSpotlightWidget),
        new("randomsongs", "Random songs", "A handful of random songs, reshuffled with one tap.", "For you", IconDice, false, false, RandomSongsWidget),
        new("discoverlists", "Discover playlists", "SpotiDrome's Discover Weekly and Daily Discovery.", "For you", IconCompass, false, true, DiscoverListsWidget),
        new("note", "Sticky note", "A note to yourself on Home.", "Extras", IconPen, false, true, NoteWidget, ConfigureNoteWidget),
        new("quicklinks", "Quick links", "Buttons to Albums, Artists, Tracks, Stats and more.", "Extras", IconLink, false, true, QuickLinksWidget),
    };

    private WidgetDef Section(string type, string name, string description, string category, string icon) =>
        new(type, name, description, category, icon, true, false, _ => SectionWidgets[type]);

    private Dictionary<string, FrameworkElement> SectionWidgets => _sectionWidgets ??= new()
    {
        ["greeting"] = HomeGreeting,
        ["pick"] = HomeHero,
        ["quickstart"] = HomeQuickCards,
        ["madeforyou"] = HomeMixesSection,
        ["jumpbackin"] = HomeRecentlyPlayedSection,
        ["lastplayed"] = HomeLastPlayedSection,
        ["genres"] = HomeGenresSection,
        ["recentlyadded"] = HomeRecentlyAddedSection,
        ["toptracks"] = HomeTopTracksSection,
        ["topalbums"] = HomeMostPlayedSection,
        ["rediscover"] = HomeExploreSection,
        ["playlists"] = HomePlaylistsSection,
    };

    private static readonly string[] DefaultBoard =
        { "greeting", "pick", "quickstart", "madeforyou", "jumpbackin", "lastplayed", "genres", "recentlyadded", "toptracks", "topalbums", "rediscover", "playlists" };

    private List<HomeWidget> HomeBoardModel
    {
        get
        {
            _prefs.HomeWidgets ??= DefaultBoard.Select(t => new HomeWidget { Type = t }).ToList();
            return _prefs.HomeWidgets;
        }
    }

    private WidgetDef? DefFor(string type) => WidgetCatalog.FirstOrDefault(d => d.Type == type);

    // ---- The board ----

    private void RenderHomeBoard()
    {
        _nowPlayingWidgets.Clear();
        _editFrames.Clear();
        foreach (var section in SectionWidgets.Values)
        {
            Detach(section);
            section.Opacity = 1;   // dimmed while customizing
        }
        HomeBoard.Children.Clear();

        var board = HomeBoardModel.Where(w => DefFor(w.Type) != null).ToList();
        for (var i = 0; i < board.Count; i++)
        {
            var widget = board[i];
            var element = BuildWidget(widget);
            // Two half-width widgets in a row share it; a lone half takes the left half.
            if (widget.Half && !IsCompact)
            {
                var row = new Grid { ColumnSpacing = 16 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(element);
                if (i + 1 < board.Count && board[i + 1].Half)
                {
                    var right = BuildWidget(board[++i]);
                    Grid.SetColumn(right, 1);
                    row.Children.Add(right);
                }
                HomeBoard.Children.Add(row);
            }
            else
            {
                HomeBoard.Children.Add(element);
            }
        }

        HomeCustomizeButton.Visibility = _homeEditing ? Visibility.Collapsed : Visibility.Visible;
        // Customize floats over the greeting's empty right side; anything else up there (or a
        // widget beside the greeting) gets the button a row of its own.
        var first = board.FirstOrDefault();
        var floats = first?.Type == "greeting" && (!first.Half || IsCompact || board.Count < 2 || !board[1].Half);
        HomeTopBar.Height = floats ? 0 : 48;
        HomeCustomizeButton.Margin = floats ? new Thickness(0, 4, 16, -40) : new Thickness(0, 0, 16, 0);
        HomeEditBar.Visibility = _homeEditing ? Visibility.Visible : Visibility.Collapsed;
        if (_homeEditing)
            HomeBoard.Children.Add(AddWidgetsTile());
    }

    private FrameworkElement BuildWidget(HomeWidget widget)
    {
        var def = DefFor(widget.Type)!;
        var element = def.Build(widget);
        element.IsHitTestVisible = !_homeEditing;
        // Home's own sections are reused on every render: one that sat in the right half last
        // time still had Grid.Column 1 and was drawn over its new neighbour.
        Grid.SetColumn(element, 0);
        return _homeEditing ? EditFrame(widget, def, element) : element;
    }

    private static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel:
                panel.Children.Remove(element);
                break;
            case Border border:
                border.Child = null;
                break;
        }
    }

    // Customize mode: the widget dimmed under a bar with its name and the edit buttons.
    private Grid EditFrame(HomeWidget widget, WidgetDef def, FrameworkElement content)
    {
        var frame = new Grid { Margin = new Thickness(0, 0, 16, 16) };
        frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1.5),
            BorderBrush = Res("AccentBrush"), Background = Res("PanelBrush"),
        });
        Grid.SetRowSpan(frame.Children[0], 2);

        var bar = new Grid { Margin = new Thickness(14, 8, 8, 4) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock { Text = "⠿", FontSize = 16, Foreground = Res("TextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        title.Children.Add(IconPath(def.Icon, 14, Res("AccentBrush")));
        title.Children.Add(new TextBlock { Text = def.Name, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        if (content.Visibility == Visibility.Collapsed)
            title.Children.Add(new TextBlock { Text = "(nothing to show right now)", FontSize = 12, Foreground = Res("TextSecondaryBrush") });
        bar.Children.Add(title);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        tools.Children.Add(EditButton("↑", "Move up", () => MoveWidget(widget, -1)));
        tools.Children.Add(EditButton("↓", "Move down", () => MoveWidget(widget, 1)));
        if (!IsCompact)
            tools.Children.Add(EditButton(widget.Half ? "⇔" : "⇥", widget.Half ? "Make it full width" : "Make it half width", () =>
            {
                widget.Half = !widget.Half;
                SaveBoard();
            }));
        if (def.Configure != null)
        {
            Button? settings = null;
            settings = EditButton("⚙", "Settings", () => def.Configure(widget, settings!));
            tools.Children.Add(settings);
        }
        tools.Children.Add(EditButton("✕", "Remove", () =>
        {
            HomeBoardModel.Remove(widget);
            SaveBoard();
            ShowToast($"{def.Name} removed - add it again from the Store");
        }));
        Grid.SetColumn(tools, 1);
        bar.Children.Add(tools);
        frame.Children.Add(bar);

        content.Opacity = content.Visibility == Visibility.Collapsed ? 1 : 0.55;
        var holder = new Border { Margin = new Thickness(12, 0, 12, 4), Child = content, MaxHeight = 420 };
        Grid.SetRow(holder, 1);
        frame.Children.Add(holder);
        MakeDraggable(frame, widget);
        if (!IsCompact)
        {
            frame.Children.Add(ResizeHandle(frame, widget, -1));
            frame.Children.Add(ResizeHandle(frame, widget, 1));
        }
        return frame;
    }

    private static Button EditButton(string glyph, string tip, Action click)
    {
        var button = new Button
        {
            Content = glyph, Width = 32, Height = 30, Padding = new Thickness(0), FontSize = 14,
            Style = (Style)Application.Current.Resources["IconButtonStyle"],
        };
        ToolTipService.SetToolTip(button, tip);
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => click();
        return button;
    }

    private void MoveWidget(HomeWidget widget, int step)
    {
        var board = HomeBoardModel;
        var index = board.IndexOf(widget);
        var to = Math.Clamp(index + step, 0, board.Count - 1);
        if (to == index)
            return;
        board.RemoveAt(index);
        board.Insert(to, widget);
        SaveBoard();
    }

    private void SaveBoard()
    {
        PreferencesService.Save(_prefs);
        RenderHomeBoard();
    }

    private FrameworkElement AddWidgetsTile()
    {
        var tile = new Border
        {
            Height = 84, Margin = new Thickness(0, 0, 16, 24), CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1.5), BorderBrush = Res("BorderBrush2"), Background = Res("PanelBrush"),
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new TextBlock { Text = "+", FontSize = 26, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("AccentBrush") });
        content.Children.Add(new TextBlock { Text = "Add widgets from the Store", FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        tile.Child = content;
        Motion.SetPressScale(tile, true);
        Motion.SetHandCursor(tile);
        Motion.SetHoverBackground(tile, Res("RaisedBrush"));
        tile.Tapped += (_, _) => OpenStore("widgets");
        return tile;
    }

    private void HomeCustomize_Click(object sender, RoutedEventArgs e) => SetHomeEditing(true);

    private void HomeEditDone_Click(object sender, RoutedEventArgs e) => SetHomeEditing(false);

    private void HomeEditAdd_Click(object sender, RoutedEventArgs e) => OpenStore("widgets");

    private async void HomeEditReset_Click(object sender, RoutedEventArgs e)
    {
        var confirm = new ContentDialog
        {
            Title = "Reset Home?",
            Content = "Home goes back to the standard widgets in the standard order. Widgets you added are removed.",
            PrimaryButtonText = "Reset",
            CloseButtonText = "Cancel",
            XamlRoot = this.XamlRoot
        };
        try
        {
            if (await confirm.ShowAsync() != ContentDialogResult.Primary)
                return;
        }
        catch { return; /* another dialog already open */ }
        _prefs.HomeWidgets = null;
        SaveBoard();
    }

    private void SetHomeEditing(bool editing)
    {
        _homeEditing = editing;
        RenderHomeBoard();
        if (editing)
            ShowToast("Drag widgets to move them, drag their edges to resize them - Done when you're happy");
    }

    /// <summary>Adds a widget from the Store to the end of the board (or asks its settings first).</summary>
    private void AddWidget(string type, FrameworkElement anchor)
    {
        if (DefFor(type) is not { } def)
            return;
        if (def.Single && HomeBoardModel.Any(w => w.Type == type))
        {
            ShowToast($"{def.Name} is already on Home");
            return;
        }
        var widget = new HomeWidget { Type = type, Half = def.Half };
        void Commit()
        {
            HomeBoardModel.Add(widget);
            PreferencesService.Save(_prefs);
            RenderHomeBoard();
            RefreshStore();
            ShowToast($"{def.Name} added to Home", "Show", () => NavHome.IsChecked = true);
        }
        if (def.Configure == null)
        {
            Commit();
            return;
        }
        // Widgets that need a choice (which playlist, which genre, the note's text) ask it first.
        widget.Settings["_pendingAdd"] = "1";
        _pendingWidgetCommit = Commit;
        def.Configure(widget, anchor);
    }

    private Action? _pendingWidgetCommit;

    // Called by a widget's settings once its choice is made: finishes a pending add, or redraws.
    private void WidgetConfigured(HomeWidget widget)
    {
        if (widget.Settings.Remove("_pendingAdd"))
        {
            var commit = _pendingWidgetCommit;
            _pendingWidgetCommit = null;
            commit?.Invoke();
            return;
        }
        SaveBoard();
    }

    // Song changed / play-pause: the Now playing widgets follow.
    private void RefreshNowPlayingWidgets()
    {
        foreach (var refresh in _nowPlayingWidgets)
            refresh();
    }

    // ---- Building blocks ----

    private static Microsoft.UI.Xaml.Shapes.Path IconPath(string data, double size, Brush stroke) => new()
    {
        Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), data),
        Width = size, Height = size, Stretch = Stretch.Uniform, Stroke = stroke, StrokeThickness = 1.6,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>The widget's outer box: the same spacing as the Home sections.</summary>
    private static StackPanel WidgetBox() => new() { Margin = new Thickness(0, 0, 16, 30) };

    /// <summary>Title + quiet subtitle on the left, action buttons on the right.</summary>
    private static Grid WidgetHeader(string title, string? subtitle, params Button[] actions)
    {
        var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = title, FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(subtitle))
            titles.Children.Add(new TextBlock { Text = subtitle, FontSize = 13, Margin = new Thickness(0, 2, 0, 0), Foreground = Res("TextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        header.Children.Add(titles);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        foreach (var action in actions)
            buttons.Children.Add(action);
        Grid.SetColumn(buttons, 1);
        header.Children.Add(buttons);
        return header;
    }

    private static Button Pill(string text, Action click, bool accent = false, string? icon = null)
    {
        var fg = accent ? Res("OnAccentBrush") : Res("TextPrimaryBrush");
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        if (icon == IconPlay)
            content.Children.Add(new Microsoft.UI.Xaml.Shapes.Polygon { Points = { new(0, 0), new(9, 6), new(0, 12) }, Fill = fg, VerticalAlignment = VerticalAlignment.Center });
        else if (icon != null)
            content.Children.Add(IconPath(icon, 13, fg));
        content.Children.Add(new TextBlock { Text = text, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = fg });
        var button = new Button
        {
            Content = content,
            Style = (Style)Application.Current.Resources[accent ? "PillButtonStyle" : "GhostPillButtonStyle"],
            Padding = new Thickness(14, 0, 14, 0),
        };
        button.Click += (_, _) => click();
        return button;
    }

    private const string ShuffleIcon = "M1,4 L6,4 L15,13 M11,13 L15,13 L15,9 M1,12 L6,12 L15,3 M11,3 L15,3 L15,7";
    private const string RefreshIcon = "M14,8 A6,6 0 1,1 12,3.5 M12,0.5 L12,3.5 L9,3.5";

    private ItemsRepeater TrackRows(List<Song> songs, Func<Song, string> note)
    {
        PopulateSongArt(songs);
        return new ItemsRepeater
        {
            ItemTemplate = (DataTemplate)Resources["HomeTrackRowTemplate"],
            Layout = new UniformGridLayout { MinItemWidth = 280, MinItemHeight = 54, ItemsStretch = UniformGridLayoutItemsStretch.Fill, MinColumnSpacing = 14, MinRowSpacing = 2 },
            ItemsSource = songs.Select(s => new HomeTrackRow(s,
                string.IsNullOrWhiteSpace(s.AlbumName) ? s.ArtistName : $"{s.ArtistName} · {s.AlbumName}", note(s), songs)).ToList(),
        };
    }

    private static string Plays(int n) => $"{n} play{(n == 1 ? "" : "s")}";

    /// <summary>A small album card (cover, title, artist) built in code; tap opens the album.</summary>
    private FrameworkElement AlbumTile(Album album, double size)
    {
        var card = new StackPanel { Width = size, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        var cover = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(8), Background = Res("RaisedBrush") };
        SetImage(cover, album.CoverArtUrl ?? _client.GetCoverArtUrl(album.Id, 240));
        card.Children.Add(cover);
        card.Children.Add(new TextBlock { Text = album.Name, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        card.Children.Add(new TextBlock { Text = album.ArtistName, FontSize = 12, Foreground = Res("TextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        Motion.SetPressScale(card, true);
        Motion.SetHandCursor(card);
        card.Tapped += (_, _) => _ = OpenAlbumAsync(album);
        return card;
    }

    private static ScrollViewer HorizontalRow(IEnumerable<UIElement> items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        foreach (var item in items)
            panel.Children.Add(item);
        return new ScrollViewer
        {
            Content = panel, HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Res("TextSecondaryBrush"),
    };

    // ---- The widgets built here ----

    private FrameworkElement ClockWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        var card = new Border { CornerRadius = new CornerRadius(16), Background = Res("PanelBrush"), Padding = new Thickness(24, 18, 24, 18), MinHeight = 150 };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var time = new TextBlock { FontSize = 56, FontWeight = Microsoft.UI.Text.FontWeights.Bold, CharacterSpacing = -20 };
        var date = new TextBlock { FontSize = 15, Foreground = Res("TextSecondaryBrush") };
        stack.Children.Add(time);
        stack.Children.Add(date);
        card.Child = stack;
        box.Children.Add(card);
        void Tick()
        {
            var now = DateTime.Now;
            time.Text = now.ToString("HH:mm");
            date.Text = now.ToString("dddd d MMMM yyyy");
        }
        Tick();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += (_, _) => Tick();
        box.Loaded += (_, _) => timer.Start();
        box.Unloaded += (_, _) => timer.Stop();
        return box;
    }

    private FrameworkElement NowPlayingWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        var card = new Grid { CornerRadius = new CornerRadius(16), MinHeight = 150 };
        var back = new Image { Stretch = Stretch.UniformToFill, Opacity = 0.5 };
        card.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = Res("PanelBrush") });
        card.Children.Add(new Border { CornerRadius = new CornerRadius(16), Child = back });
        var row = new Grid { Margin = new Thickness(18), ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var art = new Border { Width = 112, Height = 112, CornerRadius = new CornerRadius(10), Background = Res("RaisedBrush") };
        row.Children.Add(art);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 1);
        var label = new TextBlock { Text = "NOW PLAYING", FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Bold, CharacterSpacing = 120, Foreground = Res("AccentBrush") };
        var title = new TextBlock { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var artist = new TextBlock { FontSize = 13, Foreground = Res("TextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 12, 0, 0) };
        var playPause = Pill("Play", TogglePlayPause, accent: true, icon: IconPlay);
        controls.Children.Add(EditButton("⏮", "Previous", PlayPrevious));
        controls.Children.Add(playPause);
        controls.Children.Add(EditButton("⏭", "Next", PlayNext));
        info.Children.Add(label);
        info.Children.Add(title);
        info.Children.Add(artist);
        info.Children.Add(controls);
        row.Children.Add(info);
        card.Children.Add(row);
        box.Children.Add(card);

        string? shownArt = null;
        async void Refresh()
        {
            var song = _current?.Song;
            title.Text = song?.Title ?? "Nothing playing";
            artist.Text = song?.ArtistName ?? "Pick something on Home to start";
            ((TextBlock)((StackPanel)playPause.Content).Children[^1]).Text = _isPlaying ? "Pause" : "Play";
            var url = song == null ? null : _client.GetCoverArtUrl(song.AlbumId, 240);
            if (song?.AlbumId == shownArt)
                return;
            shownArt = song?.AlbumId;
            SetImage(art, url);
            back.Source = url == null ? null : await BlurredArt.LoadAsync(url);
        }
        Refresh();
        _nowPlayingWidgets.Add(Refresh);
        return box;
    }

    private FrameworkElement StatsWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        box.Children.Add(WidgetHeader("Your listening", "From your play history"));
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        box.Children.Add(grid);
        _ = Fill();
        return box;

        async Task Fill()
        {
            var library = await GetLibrarySongsQuietly();
            var weekAgo = DateTime.Now.AddDays(-7);
            var week = library.Where(s => s.PlayedAt is { } at && at.ToLocalTime() > weekAgo).ToList();
            var topArtist = week.GroupBy(s => s.Artists.Count > 0 ? s.Artists[0].Name : s.ArtistName).OrderByDescending(g => g.Count()).FirstOrDefault();
            var hours = library.Sum(s => (long)s.DurationSeconds) / 3600;
            var tiles = new (string Value, string Label)[]
            {
                (week.Count.ToString("N0"), "songs played this week"),
                (topArtist?.Key ?? "—", "top artist this week"),
                (library.Sum(s => (long)s.PlayCount).ToString("N0"), "plays all time"),
                ($"{hours:N0} h", "of music in your library"),
            };
            for (var i = 0; i < tiles.Length; i++)
            {
                var tile = new Border { CornerRadius = new CornerRadius(12), Background = Res("PanelBrush"), Padding = new Thickness(16, 12, 16, 12) };
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock { Text = tiles[i].Value, FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
                stack.Children.Add(new TextBlock { Text = tiles[i].Label, FontSize = 12, Foreground = Res("TextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
                tile.Child = stack;
                Grid.SetColumn(tile, i % 2);
                Grid.SetRow(tile, i / 2);
                grid.Children.Add(tile);
            }
        }
    }

    private async Task<List<Song>> GetLibrarySongsQuietly()
    {
        try
        {
            var library = await GetLibrarySongsAsync();
            PopulateSongArt(library);
            return library;
        }
        catch (Exception ex)
        {
            Log($"widgets: library failed - {ex.Message}");
            return new List<Song>();
        }
    }

    private FrameworkElement TopArtistsWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        box.Children.Add(WidgetHeader("Your top artists", "By plays, all time"));
        _ = Fill();
        return box;

        async Task Fill()
        {
            var library = await GetLibrarySongsQuietly();
            var artists = library.Where(s => s.PlayCount > 0)
                .GroupBy(s => s.Artists.Count > 0 ? (s.Artists[0].Id, s.Artists[0].Name) : (s.ArtistId, s.ArtistName))
                .Where(g => !string.IsNullOrEmpty(g.Key.Item1))
                .OrderByDescending(g => g.Sum(s => s.PlayCount)).Take(12).ToList();
            if (artists.Count == 0)
            {
                box.Children.Add(Hint("Play some music and your top artists show up here."));
                return;
            }
            box.Children.Add(HorizontalRow(artists.Select(g =>
            {
                var (id, name) = g.Key;
                var item = new StackPanel { Width = 112, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
                var picture = new Border { Width = 112, Height = 112, CornerRadius = new CornerRadius(56), Background = Res("RaisedBrush") };
                SetImage(picture, _client.GetCoverArtUrl(id, 240));
                item.Children.Add(picture);
                item.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                item.Children.Add(new TextBlock { Text = Plays(g.Sum(s => s.PlayCount)), FontSize = 12, TextAlignment = TextAlignment.Center, Foreground = Res("TextSecondaryBrush") });
                Motion.SetPressScale(item, true);
                Motion.SetHandCursor(item);
                item.Tapped += (_, _) => _ = NavigateToArtistAsync(id, name);
                return (UIElement)item;
            })));
        }
    }

    private FrameworkElement OnThisDayWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        box.Children.Add(WidgetHeader("On this day", $"Added around {DateTime.Now:d MMMM} in earlier years"));
        _ = Fill();
        return box;

        async Task Fill()
        {
            var library = await GetLibrarySongsQuietly();
            var today = DateTime.Now;
            var albums = library.Where(s => s.CreatedAt is { } c && c.ToLocalTime().Year < today.Year
                                            && Math.Abs((c.ToLocalTime().AddYears(today.Year - c.ToLocalTime().Year) - today).TotalDays) <= 7)
                .GroupBy(s => s.AlbumId).Select(g => g.First())
                .OrderByDescending(s => s.CreatedAt).Take(16)
                .Select(s => new Album { Id = s.AlbumId, Name = s.AlbumName ?? "", ArtistId = s.ArtistId, ArtistName = s.AlbumArtistName ?? s.ArtistName, Year = s.Year })
                .ToList();
            if (albums.Count == 0)
            {
                box.Children.Add(Hint("Nothing was added around this date in earlier years - check back tomorrow."));
                return;
            }
            box.Children.Add(HorizontalRow(albums.Select(a => AlbumTile(a, 150))));
        }
    }

    private FrameworkElement DecadesWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        box.Children.Add(WidgetHeader("Decades", "Fifty random songs from any decade"));
        _ = Fill();
        return box;

        async Task Fill()
        {
            var library = await GetLibrarySongsQuietly();
            var decades = library.Where(s => s.Year is > 1900).GroupBy(s => s.Year!.Value / 10 * 10)
                .Where(g => g.Count() >= 5).OrderBy(g => g.Key).ToList();
            if (decades.Count == 0)
            {
                box.Children.Add(Hint("Your songs don't have years in their tags yet."));
                return;
            }
            box.Children.Add(HorizontalRow(decades.Select(d =>
            {
                var hue = (SolidColorBrush)new GenreColorConverter().Convert(d.Key.ToString(), typeof(Brush), null!, "");
                var chip = new Border
                {
                    Width = 132, Height = 84, CornerRadius = new CornerRadius(14),
                    Background = new LinearGradientBrush
                    {
                        StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1),
                        GradientStops =
                        {
                            new GradientStop { Color = hue.Color, Offset = 0 },
                            new GradientStop { Color = Windows.UI.Color.FromArgb(255, (byte)(hue.Color.R * 0.45), (byte)(hue.Color.G * 0.45), (byte)(hue.Color.B * 0.45)), Offset = 1 },
                        },
                    },
                };
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 8, 0) };
                stack.Children.Add(new TextBlock { Text = d.Key >= 2000 ? $"{d.Key}s" : $"'{d.Key % 100:00}s", FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) });
                stack.Children.Add(new TextBlock { Text = $"{d.Count():N0} songs", FontSize = 12, Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 255, 255, 255)) });
                chip.Child = stack;
                Motion.SetPressScale(chip, true);
                Motion.SetHandCursor(chip);
                chip.Tapped += async (_, _) =>
                {
                    try
                    {
                        var songs = await _client.GetRandomSongsAsync(null, 50, d.Key, d.Key + 9);
                        PopulateSongArt(songs);
                        if (songs.Count > 0)
                        {
                            PlayQueueFrom(songs, 0);
                            ShowToast($"The {d.Key}s: {songs.Count} songs");
                        }
                    }
                    catch (Exception ex)
                    {
                        ShowToast($"Couldn't make the mix: {ex.Message}");
                    }
                };
                return (UIElement)chip;
            })));
        }
    }

    private FrameworkElement FavoritesWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        var list = new List<Song>();
        box.Children.Add(WidgetHeader("Favorite songs", "The songs you ♥'d",
            Pill("Shuffle", () => PlayShuffled(list), icon: ShuffleIcon), Pill("Play all", () => { if (list.Count > 0) PlayQueueFrom(list, 0); }, accent: true, icon: IconPlay)));
        _ = Fill();
        return box;

        async Task Fill()
        {
            try
            {
                var favorites = _homeFavorites.Count > 0 ? _homeFavorites : await _client.GetFavoriteSongsAsync();
                list.AddRange(favorites);
                if (list.Count == 0)
                {
                    box.Children.Add(Hint("Tap ♥ on a song and it shows up here."));
                    return;
                }
                box.Children.Add(TrackRows(list.Take(HomeTrackRows).ToList(), s => s.Year is > 0 ? s.Year.Value.ToString() : ""));
            }
            catch (Exception ex)
            {
                box.Children.Add(Hint($"Couldn't load your favorites: {ex.Message}"));
            }
        }
    }

    private FrameworkElement PinnedPlaylistWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        var playlist = _playlists.FirstOrDefault(p => p.Id == widget.Settings.GetValueOrDefault("playlistId"));
        if (playlist == null)
        {
            box.Children.Add(WidgetHeader("Pinned playlist", "Pick a playlist in Customize → ⚙"));
            return box;
        }
        var songs = new List<Song>();
        box.Children.Add(WidgetHeader(playlist.Name, $"{playlist.SongCount} songs",
            Pill("Shuffle", () => PlayShuffled(songs), icon: ShuffleIcon), Pill("Play", () => { if (songs.Count > 0) PlayQueueFrom(songs, 0); }, accent: true, icon: IconPlay)));
        _ = Fill();
        return box;

        async Task Fill()
        {
            try
            {
                songs.AddRange(await _client.GetPlaylistSongsAsync(playlist.Id));
                box.Children.Add(songs.Count == 0 ? Hint("This playlist is empty.") : TrackRows(songs.Take(HomeTrackRows).ToList(), s => s.Year is > 0 ? s.Year.Value.ToString() : ""));
            }
            catch (Exception ex)
            {
                box.Children.Add(Hint($"Couldn't load the playlist: {ex.Message}"));
            }
        }
    }

    private void ConfigurePlaylistWidget(HomeWidget widget, FrameworkElement anchor)
    {
        var flyout = new MenuFlyout();
        foreach (var playlist in _playlists)
            AddMenuItem(flyout, playlist.Name, () =>
            {
                widget.Settings["playlistId"] = playlist.Id;
                WidgetConfigured(widget);
            });
        if (flyout.Items.Count == 0)
        {
            ShowToast("You don't have any playlists yet");
            return;
        }
        RichMenu.ShowAt(flyout, anchor);
    }

    private FrameworkElement GenreSpotlightWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        _ = Fill();
        return box;

        async Task Fill()
        {
            try
            {
                var genres = _homeGenres.Count > 0 ? _homeGenres : await _client.GetGenresAsync();
                var chosen = widget.Settings.GetValueOrDefault("genre");
                var genre = genres.FirstOrDefault(g => g.Name == chosen)
                            ?? genres.Where(g => g.AlbumCount >= 3).OrderBy(_ => _random.Next()).FirstOrDefault();
                if (genre == null)
                {
                    box.Children.Add(WidgetHeader("Genre spotlight", null));
                    box.Children.Add(Hint("Your library has no genres yet."));
                    return;
                }
                box.Children.Add(WidgetHeader($"Spotlight: {genre.Name}", genre.Summary,
                    Pill("Play a mix", () => _ = PlayGenreMixAsync(genre.Name), accent: true, icon: IconPlay)));
                var albums = await _client.GetAlbumsByGenreAsync(genre.Name, 20);
                box.Children.Add(HorizontalRow(albums.OrderBy(_ => _random.Next()).Select(a => AlbumTile(a, 150))));
            }
            catch (Exception ex)
            {
                box.Children.Add(Hint($"Couldn't load the genre: {ex.Message}"));
            }
        }
    }

    private void ConfigureGenreWidget(HomeWidget widget, FrameworkElement anchor)
    {
        var flyout = new MenuFlyout();
        AddMenuItem(flyout, "Surprise me (a different genre each time)", () =>
        {
            widget.Settings.Remove("genre");
            WidgetConfigured(widget);
        });
        flyout.Items.Add(new MenuFlyoutSeparator());
        foreach (var genre in _homeGenres.OrderByDescending(g => g.SongCount).Take(30))
            AddMenuItem(flyout, genre.Name, () =>
            {
                widget.Settings["genre"] = genre.Name;
                WidgetConfigured(widget);
            });
        RichMenu.ShowAt(flyout, anchor);
    }

    private FrameworkElement ArtistSpotlightWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        box.Children.Add(WidgetHeader("Artist spotlight", "Someone from your library"));
        var card = new Grid { CornerRadius = new CornerRadius(16), MinHeight = 150 };
        card.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = Res("PanelBrush") });
        var row = new Grid { Margin = new Thickness(18), ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        card.Children.Add(row);
        box.Children.Add(card);
        _ = Fill();
        return box;

        async Task Fill()
        {
            var library = await GetLibrarySongsQuietly();
            var pick = library.Where(s => !string.IsNullOrEmpty(s.ArtistId)).GroupBy(s => (s.ArtistId, s.ArtistName))
                .Where(g => g.Select(s => s.AlbumId).Distinct().Count() >= 2).OrderBy(_ => _random.Next()).FirstOrDefault()
                ?? library.GroupBy(s => (s.ArtistId, s.ArtistName)).OrderBy(_ => _random.Next()).FirstOrDefault();
            if (pick == null)
                return;
            var (id, name) = pick.Key;
            var picture = new Border { Width = 112, Height = 112, CornerRadius = new CornerRadius(56), Background = Res("RaisedBrush") };
            SetImage(picture, _client.GetCoverArtUrl(id, 240));
            row.Children.Add(picture);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(info, 1);
            info.Children.Add(new TextBlock { Text = name, FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock
            {
                Text = $"{pick.Select(s => s.AlbumId).Distinct().Count()} albums  ·  {pick.Count()} songs  ·  {Plays(pick.Sum(s => s.PlayCount))}",
                FontSize = 13, Foreground = Res("TextSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(Pill("Radio", () => _ = StartArtistRadioAsync(id, name), accent: true, icon: IconRadio));
            buttons.Children.Add(Pill("Open", () => _ = NavigateToArtistAsync(id, name)));
            info.Children.Add(buttons);
            row.Children.Add(info);
        }
    }

    private FrameworkElement RandomSongsWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        var songs = new List<Song>();
        ItemsRepeater? rows = null;
        box.Children.Add(WidgetHeader("Random songs", "A handful from anywhere in your library",
            Pill("Reshuffle", () => _ = Fill(), icon: RefreshIcon), Pill("Play all", () => { if (songs.Count > 0) PlayQueueFrom(songs, 0); }, accent: true, icon: IconPlay)));
        _ = Fill();
        return box;

        async Task Fill()
        {
            try
            {
                var fresh = await _client.GetRandomSongsAsync(null, IsCompact ? 6 : 12);
                songs.Clear();
                songs.AddRange(fresh);
                if (rows != null)
                    box.Children.Remove(rows);
                rows = TrackRows(songs, s => s.Year is > 0 ? s.Year.Value.ToString() : "");
                box.Children.Add(rows);
            }
            catch (Exception ex)
            {
                ShowToast($"Couldn't load random songs: {ex.Message}");
            }
        }
    }

    private FrameworkElement DiscoverListsWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        box.Children.Add(WidgetHeader("Discover", "New music picked by SpotiDrome"));
        var mixes = _playlists.Where(p => p.Name is "Discover Weekly" or "Daily Discovery").ToList();
        if (mixes.Count == 0)
        {
            box.Children.Add(Hint("No Discover playlists yet - switch Discover on in SpotiDrome (Settings → Discover)."));
            return box;
        }
        var stack = new StackPanel { Spacing = 10 };
        foreach (var mix in mixes)
        {
            var row = new Grid { ColumnSpacing = 14, Padding = new Thickness(10), CornerRadius = new CornerRadius(12), Background = Res("PanelBrush") };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var cover = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(8), Background = Res("RaisedBrush") };
            SetImage(cover, mix.CoverArtUrl);
            row.Children.Add(cover);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = mix.Name, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = $"{mix.SongCount} songs", FontSize = 12, Foreground = Res("TextSecondaryBrush") });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var play = Pill("Play", async () =>
            {
                try
                {
                    var songs = await _client.GetPlaylistSongsAsync(mix.Id);
                    PopulateSongArt(songs);
                    if (songs.Count > 0)
                        PlayQueueFrom(songs, 0);
                }
                catch (Exception ex)
                {
                    ShowToast($"Couldn't play {mix.Name}: {ex.Message}");
                }
            }, accent: true, icon: IconPlay);
            play.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(play, 2);
            row.Children.Add(play);
            stack.Children.Add(row);
        }
        box.Children.Add(stack);
        return box;
    }

    private FrameworkElement NoteWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        var note = new Border
        {
            CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 16, 20, 18), MinHeight = 120,
            Background = Res("RaisedBrush"), BorderThickness = new Thickness(0, 4, 0, 0), BorderBrush = Res("AccentBrush"),
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "NOTE", FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Bold, CharacterSpacing = 120, Foreground = Res("AccentBrush") });
        var text = widget.Settings.GetValueOrDefault("text");
        stack.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(text) ? "Write something in Customize → ⚙" : text,
            FontSize = 16, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap,
            Foreground = string.IsNullOrWhiteSpace(text) ? Res("TextSecondaryBrush") : Res("TextPrimaryBrush"),
        });
        note.Child = stack;
        box.Children.Add(note);
        return box;
    }

    private async void ConfigureNoteWidget(HomeWidget widget, FrameworkElement anchor)
    {
        var box = new TextBox
        {
            Text = widget.Settings.GetValueOrDefault("text") ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MinHeight = 120, MinWidth = 320, PlaceholderText = "Albums to check out, a reminder, anything",
        };
        var dialog = new ContentDialog
        {
            Title = "Sticky note",
            Content = box,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            XamlRoot = this.XamlRoot
        };
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                widget.Settings.Remove("_pendingAdd");
                return;
            }
        }
        catch { return; /* another dialog already open */ }
        widget.Settings["text"] = box.Text.Trim();
        WidgetConfigured(widget);
    }

    private FrameworkElement QuickLinksWidget(HomeWidget widget)
    {
        var box = WidgetBox();
        box.Children.Add(WidgetHeader("Quick links", null));
        var links = new (string Label, string Icon, Action Go)[]
        {
            ("Albums", IconGrid, () => NavAlbums.IsChecked = true),
            ("Artists", IconPerson, () => NavArtists.IsChecked = true),
            ("Tracks", IconList, () => NavSongs.IsChecked = true),
            ("Genres", IconGrid, () => NavGenres.IsChecked = true),
            ("Stats", IconChart, () => NavStats.IsChecked = true),
            ("Downloaded", IconNote, () => NavDownloaded.IsChecked = true),
            ("Discover", IconCompass, () => NavDiscover.IsChecked = true),
            ("Store", IconSparkle, () => OpenStore("widgets")),
        };
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        const int columns = 4;
        for (var c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < (links.Length + columns - 1) / columns; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < links.Length; i++)
        {
            var (label, icon, go) = links[i];
            var tile = new Border { CornerRadius = new CornerRadius(12), Background = Res("PanelBrush"), Padding = new Thickness(8, 12, 8, 10) };
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 6 };
            var path = IconPath(icon, 18, Res("AccentBrush"));
            path.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(path);
            stack.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
            tile.Child = stack;
            Motion.SetPressScale(tile, true);
            Motion.SetHandCursor(tile);
            Motion.SetHoverBackground(tile, Res("RaisedBrush"));
            tile.Tapped += (_, _) => go();
            Grid.SetColumn(tile, i % columns);
            Grid.SetRow(tile, i / columns);
            grid.Children.Add(tile);
        }
        box.Children.Add(grid);
        return box;
    }
}
