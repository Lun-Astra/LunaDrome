using LunaDrome.Controls;
using LunaDrome.Core.Models;
using LunaDrome.Services;
using Microsoft.UI.Xaml.Input;

namespace LunaDrome;

// Home's showcase sections (2026-12 redesign, after Gamify and Chilpa): a greeting with the
// library's size and Shuffle all, the Random Picks cover flow over the middle cover's blur,
// genre pills, the Favorite Tracks accordion, and two song lists - Last Played and Most Played
// Tracks - worked out from the whole song list (one paged search3, ~0.5 s for 4000 songs),
// which loads after the album rows so it never holds them up.
public sealed partial class MainPage
{
    public sealed record HomeTrackRow(Song Song, string Subtitle, string Note, List<Song> List);

    // 12 fills 2, 3 or 4 columns evenly; a phone (one column) shows 6.
    private int HomeTrackRows => IsCompact ? 6 : 12;

    private bool _homeShowcaseHooked;
    private List<Song> _homeFavorites = new();
    private List<Song> _homeLastPlayed = new();
    private List<Song> _homeTopTracks = new();
    private int _homePicksBlurToken;

    private void HookHomeShowcase()
    {
        if (_homeShowcaseHooked)
            return;
        _homeShowcaseHooked = true;
        HomePicksFlow.PlayRequested += album => _ = PlayAlbumAsync(album);
        HomePicksFlow.OpenRequested += album => _ = OpenAlbumAsync(album);
        HomePicksFlow.IndexChanged += _ => ShowHomePick();
        HomeFavoritesStrips.PlayRequested += index => PlayQueueFrom(_homeFavorites, index);
    }

    private void UpdateHomeGreeting()
    {
        var hour = DateTime.Now.Hour;
        var greeting = hour < 5 ? "Good night" : hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
        HomeGreetingText.Text = string.IsNullOrWhiteSpace(_client.Username) ? greeting : $"{greeting}, {_client.Username}";
    }

    // ---- Random Picks ----

    private void BindHomePicks(List<Album> albums)
    {
        HookHomeShowcase();
        foreach (var album in albums)
            album.CoverArtUrl = _client.GetCoverArtUrl(album.Id, 480);
        HomePicksFlow.SetItems(albums);
        HomePicksSection.Visibility = albums.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ShowHomePick()
    {
        HomePicksCounter.Text = HomePicksFlow.Count > 0 ? $"{HomePicksFlow.Index + 1} / {HomePicksFlow.Count}" : "";
        if (HomePicksFlow.Current is not { } album)
            return;
        // Blur renders off-thread; drop it if the pick moved on meanwhile.
        var token = ++_homePicksBlurToken;
        var blurred = await BlurredArt.LoadAsync(album.CoverArtUrl);
        if (token == _homePicksBlurToken)
        {
            HomePicksBackdrop.Source = blurred;
            Motion.FadeIn(HomePicksBackdrop);
        }
    }

    private void HomePicksPrev_Click(object sender, RoutedEventArgs e) => HomePicksFlow.Move(-1);

    private void HomePicksNext_Click(object sender, RoutedEventArgs e) => HomePicksFlow.Move(1);

    private async void HomePicksShuffleButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            BindHomePicks(await _client.GetAlbumListAsync("random", 12));
        }
        catch (Exception ex)
        {
            await ShowErrorAsync($"Couldn't load new picks: {ex.Message}");
        }
    }

    private async void HomeShuffleAllButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var songs = await _client.GetRandomSongsAsync(null, 200);
            PopulateSongArt(songs);
            if (songs.Count > 0)
            {
                PlayQueueFrom(songs, 0);
                ShowToast($"Shuffling {songs.Count} songs from your library");
            }
        }
        catch (Exception ex)
        {
            await ShowErrorAsync($"Couldn't shuffle the library: {ex.Message}");
        }
    }

    // ---- Favorite Tracks, Last Played, Most Played Tracks ----

    private async Task LoadHomeSongsAsync()
    {
        HookHomeShowcase();
        var favoritesTask = _client.GetFavoriteSongsAsync();
        var libraryTask = _client.GetAllSongsAsync();

        try
        {
            var favorites = await favoritesTask;
            PopulateSongArt(favorites);
            _homeFavorites = favorites;
            HomeFavoritesCount.Text = favorites.Count.ToString();
            HomeFavoritesStrips.SetSongs(favorites.Take(30).ToList());
            HomeFavoritesSection.Visibility = favorites.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log($"home: favorites failed - {ex.Message}");
        }

        try
        {
            var library = await libraryTask;
            _librarySongs = library;
            _librarySongsAt = DateTime.UtcNow;
            var albums = library.Select(s => s.AlbumId).Distinct().Count();
            var artists = library.Select(s => s.ArtistId).Distinct().Count();
            HomeLibraryStatsText.Text = $"{albums:N0} albums  ·  {library.Count:N0} tracks  ·  {artists:N0} artists";

            _homeLastPlayed = library.Where(s => s.PlayedAt != null).OrderByDescending(s => s.PlayedAt).Take(HomeTrackRows).ToList();
            _homeTopTracks = library.Where(s => s.PlayCount > 0).OrderByDescending(s => s.PlayCount).ThenByDescending(s => s.PlayedAt)
                .Take(HomeTrackRows).ToList();
            PopulateSongArt(_homeLastPlayed.Concat(_homeTopTracks));
            BindHomeTracks(HomeLastPlayedSection, HomeLastPlayedList, _homeLastPlayed, s => Ago(s.PlayedAt!.Value));
            BindHomeTracks(HomeTopTracksSection, HomeTopTracksList, _homeTopTracks,
                s => $"{s.PlayCount} play{(s.PlayCount == 1 ? "" : "s")}");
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

    private void HomeFavoritesPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_homeFavorites.Count > 0)
            PlayQueueFrom(_homeFavorites, 0);
    }

    private void HomeFavoritesShuffle_Click(object sender, RoutedEventArgs e) => PlayShuffled(_homeFavorites);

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
