using LunaDrome.Controls;
using LunaDrome.Core.Models;
using LunaDrome.Services;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LunaDrome;

// Home (2026-12 redesign after the apps on navidrome.org/apps): a dated greeting with the
// library's size; one album picked for you, big, with its cover glowing behind it (Primuse's
// "Tonight's pick", SoundFlow's daily pick); wide quick-start cards - Library radio, Genre
// mixes, Favorites - and "Made for you" mixes from your own listening (Musicola); then the
// album rows with a quiet subtitle each, Last Played / Most Played Tracks and genre pills.
// The song-based parts come from the whole song list (one paged search3, ~0.5 s for 4000
// songs), loaded after the album rows so it never holds them up.
public sealed partial class MainPage
{
    public sealed record HomeTrackRow(Song Song, string Subtitle, string Note, List<Song> List);

    // 12 fills 2, 3 or 4 columns evenly; a phone (one column) shows 6.
    private int HomeTrackRows => IsCompact ? 6 : 12;

    private List<Album> _homePicks = new();
    private int _homePickIndex;
    private int _homeHeroBlurToken;
    private List<Song> _homeFavorites = new();
    private List<Song> _homeLastPlayed = new();
    private List<Song> _homeTopTracks = new();

    private void UpdateHomeGreeting()
    {
        var now = DateTime.Now;
        var greeting = now.Hour < 5 ? "Good night" : now.Hour < 12 ? "Good morning" : now.Hour < 18 ? "Good afternoon" : "Good evening";
        HomeGreetingText.Text = string.IsNullOrWhiteSpace(_client.Username) ? greeting : $"{greeting}, {_client.Username}";
        HomeDateText.Text = now.ToString("dddd d MMMM").ToUpperInvariant();
    }

    // ---- The pick ----

    private void BindHomeHero(List<Album> albums)
    {
        foreach (var album in albums)
            album.CoverArtUrl = _client.GetCoverArtUrl(album.Id, 480);
        _homePicks = albums;
        _homePickIndex = 0;
        HomeHero.Visibility = albums.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (albums.Count > 0)
            ShowHomePick(0);
        BuildHomeQuickCards();
    }

    private async void ShowHomePick(int direction)
    {
        var album = _homePicks[_homePickIndex];
        var hour = DateTime.Now.Hour;
        HomeHeroEyebrow.Text = hour is >= 5 and < 12 ? "THIS MORNING'S PICK" : hour is >= 12 and < 18 ? "THIS AFTERNOON'S PICK" : "TONIGHT'S PICK";
        HomeHeroTitle.Text = album.Name;
        var meta = new List<string> { album.ArtistName };
        if (album.Year is > 0)
            meta.Add(album.Year.Value.ToString());
        if (album.SongCount > 0)
            meta.Add($"{album.SongCount} song{(album.SongCount == 1 ? "" : "s")}");
        if (!string.IsNullOrWhiteSpace(album.Genre))
            meta.Add(album.Genre);
        HomeHeroMeta.Text = string.Join("  ·  ", meta);
        SetImage(HomeHeroArt, album.CoverArtUrl);
        if (direction != 0)
        {
            Motion.SlideIn(HomeHeroText, direction * 30, 0);
            Motion.SwapIn(HomeHeroArt);
        }

        // Blur renders off-thread; drop it if another pick was shown meanwhile.
        var token = ++_homeHeroBlurToken;
        var blurred = await BlurredArt.LoadAsync(album.CoverArtUrl);
        if (token == _homeHeroBlurToken)
        {
            HomeHeroBackdrop.Source = blurred;
            Motion.FadeIn(HomeHeroBackdrop);
        }
    }

    private Album? HomePick => _homePicks.Count > 0 ? _homePicks[_homePickIndex] : null;

    private void HomeHeroPrev_Click(object sender, RoutedEventArgs e) => StepHomePick(-1);

    private void HomeHeroNext_Click(object sender, RoutedEventArgs e) => StepHomePick(1);

    private void StepHomePick(int step)
    {
        if (_homePicks.Count < 2)
            return;
        _homePickIndex = ((_homePickIndex + step) % _homePicks.Count + _homePicks.Count) % _homePicks.Count;
        ShowHomePick(step);
    }

    private async void HomeHeroPlay_Click(object sender, RoutedEventArgs e)
    {
        if (HomePick is { } album)
            await PlayAlbumAsync(album);
    }

    private async void HomeHeroShuffle_Click(object sender, RoutedEventArgs e)
    {
        if (HomePick is { } album)
            PlayShuffled(await GetAlbumSongsAsync(album));
    }

    private async void HomeHeroOpen_Click(object sender, RoutedEventArgs e)
    {
        if (HomePick is { } album)
            await OpenAlbumAsync(album);
    }

    private async void HomeHeroTitle_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (HomePick is { } album)
            await OpenAlbumAsync(album);
    }

    // ---- Quick-start cards ----

    private void BuildHomeQuickCards()
    {
        HomeQuickCards.Children.Clear();
        var picks = _homePicks.Select(a => a.CoverArtUrl).ToList();
        var favorites = _homeFavorites.Select(s => s.CoverArtUrl).Distinct().ToList();
        HomeQuickCards.Children.Add(QuickCard("Library radio", "Endless songs from everything you own",
            "M8,5 A1.5,1.5 0 1,1 7.99,5 M4.5,2.5 A5,5 0 0,0 4.5,10.5 M11.5,2.5 A5,5 0 0,1 11.5,10.5 M2,0.5 A8,8 0 0,0 2,12.5 M14,0.5 A8,8 0 0,1 14,12.5",
            Windows.UI.Color.FromArgb(255, 0x7A, 0x26, 0x38), picks.Take(3), (_, _) => StartLibraryRadio()));
        HomeQuickCards.Children.Add(QuickCard("Genre mixes", "Fifty songs from any genre",
            "M8,1 L15,4.5 L8,8 L1,4.5 Z M1,8 L8,11.5 L15,8 M1,11.5 L8,15 L15,11.5",
            Windows.UI.Color.FromArgb(255, 0x2E, 0x37, 0x86), picks.Skip(3).Take(3), (s, _) => ShowGenreMixMenu((FrameworkElement)s)));
        if (_homeFavorites.Count > 0)
            HomeQuickCards.Children.Add(QuickCard("Your favorites", $"{_homeFavorites.Count} songs you love, shuffled",
                "M8,15 C8,15 1,10.5 1,5.8 C1,3 3,1.3 5.4,1.3 C6.9,1.3 7.7,2.1 8,2.6 C8.3,2.1 9.1,1.3 10.6,1.3 C13,1.3 15,3 15,5.8 C15,10.5 8,15 8,15 Z",
                Windows.UI.Color.FromArgb(255, 0x1E, 0x5E, 0x52), favorites.Take(3), (_, _) => PlayShuffled(_homeFavorites)));
        LayoutHomeQuickCards();
    }

    // Side by side on desktop, stacked on a phone.
    private void LayoutHomeQuickCards()
    {
        var cards = HomeQuickCards.Children.OfType<FrameworkElement>().ToList();
        var columns = IsCompact ? 1 : Math.Max(1, cards.Count);
        HomeQuickCards.ColumnDefinitions.Clear();
        HomeQuickCards.RowDefinitions.Clear();
        for (var c = 0; c < columns; c++)
            HomeQuickCards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < (cards.Count + columns - 1) / columns; r++)
            HomeQuickCards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < cards.Count; i++)
        {
            Grid.SetColumn(cards[i], i % columns);
            Grid.SetRow(cards[i], i / columns);
        }
    }

    private static Grid QuickCard(string title, string caption, string icon, Windows.UI.Color color,
        IEnumerable<string?> covers, TappedEventHandler tapped)
    {
        var dark = Windows.UI.Color.FromArgb(255, (byte)(color.R * 0.55), (byte)(color.G * 0.55), (byte)(color.B * 0.55));
        var card = new Grid { Height = 112, CornerRadius = new CornerRadius(16) };
        card.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(0x55, (byte)Math.Min(255, color.R + 60), (byte)Math.Min(255, color.G + 60), (byte)Math.Min(255, color.B + 60))),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops = { new GradientStop { Color = color, Offset = 0 }, new GradientStop { Color = dark, Offset = 1 } },
            },
        });

        // A few covers fanned out on the right, like records leaning on each other.
        var fan = new Canvas { Width = 130, Height = 112, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false };
        var list = covers.Where(c => !string.IsNullOrEmpty(c)).Take(3).ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var size = 62.0;
            var cover = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(6),
                Background = new ImageBrush { ImageSource = new BitmapImage(new Uri(list[i]!)), Stretch = Stretch.UniformToFill },
                BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(0x40, 255, 255, 255)),
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
                RenderTransform = new RotateTransform { Angle = (i - (list.Count - 1) / 2.0) * 9 },
            };
            Canvas.SetLeft(cover, 14 + i * 26);
            Canvas.SetTop(cover, 25 + Math.Abs(i - (list.Count - 1) / 2.0) * 4);
            fan.Children.Add(cover);
        }
        card.Children.Add(fan);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 124, 0) };
        text.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), icon),
            Width = 18, Height = 16, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
            Stroke = new SolidColorBrush(Microsoft.UI.Colors.White), StrokeThickness = 1.6, Margin = new Thickness(0, 0, 0, 6),
        });
        text.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) });
        text.Children.Add(new TextBlock
        {
            Text = caption, FontSize = 13, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 255, 255, 255)),
        });
        card.Children.Add(text);

        Motion.SetPressScale(card, true);
        Motion.SetHandCursor(card);
        card.Tapped += tapped;
        return card;
    }

    private async void StartLibraryRadio()
    {
        try
        {
            var songs = await _client.GetRandomSongsAsync(null, 200);
            PopulateSongArt(songs);
            if (songs.Count == 0)
                return;
            PlayQueueFrom(songs, 0);
            ShowToast($"Library radio: {songs.Count} songs from everything you own, and it keeps going");
        }
        catch (Exception ex)
        {
            await ShowErrorAsync($"Couldn't start the library radio: {ex.Message}");
        }
    }

    private void ShowGenreMixMenu(FrameworkElement anchor)
    {
        var flyout = new MenuFlyout();
        foreach (var genre in _homeGenres.OrderByDescending(g => g.SongCount).Take(14))
            AddMenuItem(flyout, $"{genre.Name}  ({genre.SongCount})", () => _ = PlayGenreMixAsync(genre.Name));
        if (flyout.Items.Count > 0)
            RichMenu.ShowAt(flyout, anchor);
    }

    private async Task PlayGenreMixAsync(string genre)
    {
        try
        {
            var songs = await _client.GetRandomSongsAsync(genre, 50);
            PopulateSongArt(songs);
            if (songs.Count == 0)
                return;
            PlayQueueFrom(songs, 0);
            ShowToast($"{genre} mix: {songs.Count} songs");
        }
        catch (Exception ex)
        {
            await ShowErrorAsync($"Couldn't make the {genre} mix: {ex.Message}");
        }
    }

    // ---- Made for you ----

    private sealed record HomeMix(string Title, string Caption, string? Cover, string Icon, Action Play);

    private const string MixPersonIcon = "M6,6 A3,3 0 1,1 5.99,6 M1,15 C1,11 3.5,9.5 6,9.5 C8.5,9.5 11,11 11,15 M13,4 A4,4 0 0,1 13,10 M15.5,2 A7,7 0 0,1 15.5,12";
    private const string MixSparkleIcon = "M8,0 L9.6,6.4 L16,8 L9.6,9.6 L8,16 L6.4,9.6 L0,8 L6.4,6.4 Z";
    private const string MixClockIcon = "M2.5,10 A7.5,7.5 0 1 0 5,4.4 M2,1.5 L2.3,5 L5.8,4.7 M10,5.5 L10,10 L13,12";

    private void BuildHomeMixes(List<Song> library)
    {
        var mixes = new List<HomeMix>();

        // An artist mix for each of the four artists you play most (a song by several artists
        // counts for the first one: "Jeff Williams Mix", not "Jeff Williams, Casey Lee Williams Mix").
        static (string Id, string Name) Lead(Song s) =>
            s.Artists.Count > 0 ? (s.Artists[0].Id, s.Artists[0].Name) : (s.ArtistId, s.ArtistName);
        foreach (var artist in library.Where(s => s.PlayCount > 0 && !string.IsNullOrEmpty(Lead(s).Id))
                     .GroupBy(Lead).OrderByDescending(g => g.Sum(s => s.PlayCount)).Take(4))
        {
            var top = artist.OrderByDescending(s => s.PlayCount).First();
            var (id, name) = artist.Key;
            mixes.Add(new HomeMix($"{name} Mix", $"{name} and artists like them", top.CoverArtUrl, MixPersonIcon,
                () => _ = StartArtistRadioAsync(id, name)));
        }

        // Never played, in the genres you play most.
        var topGenres = library.Where(s => s.PlayCount > 0 && !string.IsNullOrWhiteSpace(s.Genre))
            .GroupBy(s => s.Genre).OrderByDescending(g => g.Sum(s => s.PlayCount)).Take(6).Select(g => g.Key).ToHashSet();
        var discovery = library.Where(s => s.PlayCount == 0 && s.Genre != null && topGenres.Contains(s.Genre))
            .OrderBy(_ => _random.Next()).Take(50).ToList();
        if (discovery.Count >= 10)
            mixes.Add(new HomeMix("Discovery Mix", "Songs you've never played, like the ones you do", discovery[0].CoverArtUrl,
                MixSparkleIcon, () => PlayQueueFrom(discovery, 0)));

        // Played a lot once, not in the last three months.
        var cutoff = DateTime.Now.AddDays(-90);
        var gems = library.Where(s => s.PlayCount >= 3 && s.PlayedAt is { } at && at.ToLocalTime() < cutoff)
            .OrderBy(_ => _random.Next()).Take(50).ToList();
        if (gems.Count >= 5)
            mixes.Add(new HomeMix("Forgotten Gems", "Songs you loved and haven't played in a while", gems[0].CoverArtUrl,
                MixClockIcon, () => PlayQueueFrom(gems, 0)));

        HomeMixesList.Children.Clear();
        var size = IsCompact ? 156 : 196;
        foreach (var mix in mixes)
            HomeMixesList.Children.Add(MixTile(mix, size));
        HomeMixesSection.Visibility = mixes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // A square of the mix's cover, blurred, with its icon and name on it; the caption under it.
    private StackPanel MixTile(HomeMix mix, double size)
    {
        var tint = (SolidColorBrush)new GenreColorConverter().Convert(mix.Title, typeof(Brush), null!, "");
        var c = tint.Color;
        var tile = new Grid { Width = size, Height = size, CornerRadius = new CornerRadius(14) };
        var art = new Border { CornerRadius = new CornerRadius(14), Background = (Brush)Application.Current.Resources["RaisedBrush"] };
        tile.Children.Add(art);
        tile.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0.25), EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0x10, c.R, c.G, c.B), Offset = 0 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0xE6, (byte)(c.R * 0.45), (byte)(c.G * 0.45), (byte)(c.B * 0.45)), Offset = 1 },
                },
            },
        });
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 14, 14) };
        label.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), mix.Icon),
            Width = 18, Height = 16, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
            Stroke = new SolidColorBrush(Microsoft.UI.Colors.White), StrokeThickness = 1.5, Margin = new Thickness(0, 0, 0, 6),
        });
        label.Children.Add(new TextBlock
        {
            Text = mix.Title, FontSize = size < 180 ? 16 : 19, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextWrapping = TextWrapping.Wrap,
            MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
        });
        tile.Children.Add(label);

        var panel = new StackPanel { Width = size, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        panel.Children.Add(tile);
        panel.Children.Add(new TextBlock
        {
            Text = mix.Caption, FontSize = 13, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)Application.Current.Resources["TextSecondaryBrush"],
        });
        Motion.SetPressScale(panel, true);
        Motion.SetHandCursor(panel);
        panel.Tapped += (_, e) =>
        {
            e.Handled = true;
            mix.Play();
        };

        // Blurred like Musicola's mixes, so the title reads; the sharp cover shows until it's ready.
        if (!string.IsNullOrEmpty(mix.Cover))
        {
            art.Background = new ImageBrush { ImageSource = new BitmapImage(new Uri(mix.Cover)), Stretch = Stretch.UniformToFill };
            _ = BlurTileAsync(art, mix.Cover);
        }
        return panel;
    }

    private static async Task BlurTileAsync(Border art, string url)
    {
        if (await BlurredArt.LoadAsync(url) is { } blurred)
            art.Background = new ImageBrush { ImageSource = blurred, Stretch = Stretch.UniformToFill };
    }

    // ---- Song lists ----

    private async Task LoadHomeSongsAsync()
    {
        var favoritesTask = _client.GetFavoriteSongsAsync();
        var libraryTask = _client.GetAllSongsAsync();

        try
        {
            var favorites = await favoritesTask;
            PopulateSongArt(favorites);
            _homeFavorites = favorites;
            BuildHomeQuickCards();
        }
        catch (Exception ex)
        {
            Log($"home: favorites failed - {ex.Message}");
        }

        try
        {
            var library = await libraryTask;
            PopulateSongArt(library);   // just URLs; the lists and mixes below need them
            _librarySongs = library;
            _librarySongsAt = DateTime.UtcNow;
            var albums = library.Select(s => s.AlbumId).Distinct().Count();
            var artists = library.Select(s => s.ArtistId).Distinct().Count();
            HomeLibraryStatsText.Text = $"{albums:N0} albums  ·  {library.Count:N0} tracks  ·  {artists:N0} artists";

            _homeLastPlayed = library.Where(s => s.PlayedAt != null).OrderByDescending(s => s.PlayedAt).Take(HomeTrackRows).ToList();
            _homeTopTracks = library.Where(s => s.PlayCount > 0).OrderByDescending(s => s.PlayCount).ThenByDescending(s => s.PlayedAt)
                .Take(HomeTrackRows).ToList();
            BindHomeTracks(HomeLastPlayedSection, HomeLastPlayedList, _homeLastPlayed, s => Ago(s.PlayedAt!.Value));
            BindHomeTracks(HomeTopTracksSection, HomeTopTracksList, _homeTopTracks,
                s => $"{s.PlayCount} play{(s.PlayCount == 1 ? "" : "s")}");
            BuildHomeMixes(library);
        }
        catch (Exception ex)
        {
            Log($"home: song lists failed - {ex.Message}");
        }
    }

    private static void BindHomeTracks(FrameworkElement section, Microsoft.UI.Xaml.Controls.ItemsRepeater list, List<Song> songs, Func<Song, string> note)
    {
        list.ItemsSource = songs.Select(s => new HomeTrackRow(s,
            string.IsNullOrWhiteSpace(s.AlbumName) ? s.ArtistName : $"{s.ArtistName} · {s.AlbumName}", note(s), songs)).ToList();
        section.Visibility = songs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HomeTrackRow_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: HomeTrackRow row })
            PlayQueueFrom(row.List, row.List.IndexOf(row.Song));
    }

    private void HomeTrackRow_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: HomeTrackRow row } element)
            return;
        RichMenu.ShowAt(BuildSongMenu(row.Song, row.List), element, e.GetPosition(element));
        e.Handled = true;
    }

    private void HomeLastPlayedPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_homeLastPlayed.Count > 0)
            PlayQueueFrom(_homeLastPlayed, 0);
    }

    private void HomeTopTracksPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_homeTopTracks.Count > 0)
            PlayQueueFrom(_homeTopTracks, 0);
    }

    // ---- Album / artist page extras ----

    // The whole song list, shared by Home and the artist page's Popular list; reloaded after
    // 10 minutes so new plays show up.
    private List<Song>? _librarySongs;
    private DateTime _librarySongsAt;

    private async Task<List<Song>> GetLibrarySongsAsync()
    {
        if (_librarySongs == null || DateTime.UtcNow - _librarySongsAt > TimeSpan.FromMinutes(10))
        {
            _librarySongs = await _client.GetAllSongsAsync();
            _librarySongsAt = DateTime.UtcNow;
        }
        return _librarySongs;
    }

    private async Task LoadArtistPopularAsync(Artist artist, int token)
    {
        try
        {
            var library = await GetLibrarySongsAsync();
            var popular = library
                .Where(s => s.PlayCount > 0 && (s.ArtistId == artist.Id || s.Artists.Any(a => a.Id == artist.Id)))
                .OrderByDescending(s => s.PlayCount).ThenByDescending(s => s.PlayedAt)
                .Take(IsCompact ? 5 : 6).ToList();
            if (token != _artistLoadToken)
                return;
            PopulateSongArt(popular);
            ArtistPopularList.ItemsSource = popular.Select(s => new HomeTrackRow(s, s.AlbumName ?? "",
                $"{s.PlayCount} play{(s.PlayCount == 1 ? "" : "s")}", popular)).ToList();
            ArtistPopularSection.Visibility = popular.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (popular.Count > 0)
                Motion.FadeIn(ArtistPopularSection, rise: 8);
        }
        catch (Exception ex)
        {
            Log($"artist: popular songs failed - {ex.Message}");
        }
    }

    // The album header's blurred cover and the "More by" row under the tracks.
    private async Task LoadAlbumExtrasAsync(Album album, string? artUrl, int token)
    {
        try
        {
            var backdrop = BlurredArt.LoadAsync(artUrl);
            var others = string.IsNullOrEmpty(album.ArtistId) ? Task.FromResult(new List<Album>())
                : _client.GetAlbumsForArtistAsync(album.ArtistId);
            var blurred = await backdrop;
            if (token != _albumLoadToken)
                return;
            AlbumHeaderBackdrop.Source = blurred;
            Motion.FadeIn(AlbumHeaderBackdrop);

            var more = (await others).Where(a => a.Id != album.Id).OrderByDescending(a => a.Year ?? 0).ToList();
            if (token != _albumLoadToken || more.Count == 0)
                return;
            foreach (var other in more)
                other.CoverArtUrl = _client.GetCoverArtUrl(other.Id, 240);
            AlbumMoreHeader.Title = $"More by {album.ArtistName}";
            AlbumMoreList.ItemsSource = more;
            AlbumMoreSection.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Log($"album: extras failed - {ex.Message}");
        }
    }

    /// <summary>Plays the songs in a random order (the shuffle button's state stays as it is).</summary>
    private void PlayShuffled(List<Song> songs)
    {
        if (songs.Count > 0)
            PlayQueueFrom(songs.OrderBy(_ => _random.Next()).ToList(), 0);
    }
}
