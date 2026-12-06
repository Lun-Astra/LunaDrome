using LunaDrome.Controls;
using LunaDrome.Core.Models;
using Microsoft.UI.Xaml.Input;

namespace LunaDrome;

/// <summary>
/// The Artists and Albums pages: a header with the library counts and Shuffle, sort chips with a
/// filter box, and a grid (round artist pictures / album covers). Shuffle plays the songs of what's
/// shown, so "Favorites" + Shuffle shuffles your favorite artists.
/// </summary>
public sealed partial class MainPage
{
    private string _artistsSort = "A–Z";
    private string _albumsSort = "A–Z";
    private List<Album> _albumsSorted = new();   // the chosen sort, before the filter box
    private int _albumsLoadToken;

    private static readonly (string Label, string? ServerType)[] AlbumSorts =
    [
        ("A–Z", null), ("Recently added", "newest"), ("Most played", "frequent"),
        ("Recently played", "recent"), ("Release year", null), ("Favorites", "starred"), ("Random", "random"),
    ];

    private static readonly string[] ArtistSorts = ["A–Z", "Most albums", "Favorites", "Random"];

    // ================= Artists =================

    private void ArtistSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshArtists();

    private void RefreshArtists()
    {
        if (ArtistSearchBox == null)
            return;

        ArtistsSortChips.Children.Clear();
        foreach (var label in ArtistSorts)
            ArtistsSortChips.Children.Add(StoreChip(label, _artistsSort == label, () =>
            {
                _artistsSort = label;
                RefreshArtists();
            }));

        IEnumerable<Artist> artists = _artistsSort switch
        {
            "Most albums" => _artistsRaw.OrderByDescending(a => a.AlbumCount).ThenBy(a => a.Name),
            "Favorites" => _artistsRaw.Where(a => a.IsFavorited),
            "Random" => _artistsRaw.OrderBy(_ => _random.Next()),
            _ => _artistsRaw,
        };
        var q = ArtistSearchBox.Text.Trim();
        if (q.Length > 0)
            artists = artists.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        var shown = artists.ToList();
        ArtistsList.ItemsSource = shown;

        var albums = _artistsRaw.Sum(a => a.AlbumCount);
        ArtistsSummaryText.Text = $"{_artistsRaw.Count:N0} artists · {albums:N0} albums"
            + (shown.Count != _artistsRaw.Count ? $" · showing {shown.Count:N0}" : "");
        ArtistsEmptyText.Text = q.Length > 0 ? $"No artist matches “{q}”."
            : _artistsSort == "Favorites" ? "No favorite artists yet: tap the heart on an artist's page." : "";
        ArtistsEmptyText.Visibility = shown.Count == 0 && ArtistsEmptyText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ArtistCard_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Artist artist })
            await NavigateToArtistAsync(artist.Id, artist.Name);
    }

    private async void ArtistCardPlay_Tapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: Artist artist })
            await StartArtistRadioAsync(artist.Id, artist.Name);
    }

    private void ArtistCard_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Artist artist } card)
            return;

        var flyout = new MenuFlyout();
        AddMenuItem(flyout, "Shuffle their songs", async () => PlayShuffled(await SongsOfArtistsAsync([artist])));
        AddMenuItem(flyout, "Artist radio", async () => await StartArtistRadioAsync(artist.Id, artist.Name));
        flyout.Items.Add(new MenuFlyoutSeparator());
        AddMenuItem(flyout, "Go to artist", async () => await NavigateToArtistAsync(artist.Id, artist.Name));
        RichMenu.SetHeader(flyout, artist.CoverArtUrl, artist.Name, artist.AlbumSummary);
        RichMenu.ShowAt(flyout, card, e.GetPosition(card));
        e.Handled = true;
    }

    private async void ArtistsShuffle_Click(object sender, RoutedEventArgs e)
    {
        var shown = ArtistsList.ItemsSource as List<Artist> ?? _artistsRaw;
        var songs = shown.Count == _artistsRaw.Count
            ? await GetLibrarySongsAsync()
            : await SongsOfArtistsAsync(shown);
        if (songs.Count == 0)
            ShowToast("No songs to shuffle here.");
        PlayShuffled(songs);
    }

    /// <summary>The library songs by (or featuring) these artists.</summary>
    private async Task<List<Song>> SongsOfArtistsAsync(IReadOnlyCollection<Artist> artists)
    {
        var ids = artists.Select(a => a.Id).ToHashSet();
        var library = await GetLibrarySongsAsync();
        return library.Where(s => ids.Contains(s.ArtistId) || s.Artists.Any(a => ids.Contains(a.Id))).ToList();
    }

    // ================= Albums =================

    /// <param name="reload">Fetch the library's albums again (first visit, new songs); a sort
    /// chip passes false and only fetches its own list.</param>
    private async Task LoadAllAlbumsAsync(bool reload = true)
    {
        var token = ++_albumsLoadToken;
        BuildAlbumSortChips();
        try
        {
            var serverType = AlbumSorts.First(s => s.Label == _albumsSort).ServerType;
            if (reload || _allAlbumsRaw.Count == 0)
            {
                AlbumsSummaryText.Text = "Loading…";
                _allAlbumsRaw = await _client.GetAllAlbumsAsync();
                foreach (var album in _allAlbumsRaw)
                    album.CoverArtUrl = _client.GetCoverArtUrl(album.Id, 240);
            }

            List<Album> sorted;
            if (serverType == null)
                sorted = _albumsSort == "Release year"
                    ? _allAlbumsRaw.OrderByDescending(a => a.Year ?? 0).ThenBy(a => a.Name).ToList()
                    : _allAlbumsRaw;
            else
            {
                sorted = await _client.GetAlbumListAsync(serverType, 500);
                foreach (var album in sorted)
                    album.CoverArtUrl = _client.GetCoverArtUrl(album.Id, 240);
            }
            if (token != _albumsLoadToken)
                return;
            _albumsSorted = sorted;
            RefreshAllAlbums();
            AllAlbumsScroller.ChangeView(null, 0, null, true);
        }
        catch (Exception ex)
        {
            if (token != _albumsLoadToken)
                return;
            _albumsPageLoaded = false;
            AlbumsSummaryText.Text = "";
            await ShowErrorAsync($"Failed to load albums: {ex.Message}");
        }
    }

    private void BuildAlbumSortChips()
    {
        AlbumsSortChips.Children.Clear();
        foreach (var (label, _) in AlbumSorts)
            AlbumsSortChips.Children.Add(StoreChip(label, _albumsSort == label, () =>
            {
                if (_albumsSort == label && label != "Random")
                    return;
                _albumsSort = label;
                _ = LoadAllAlbumsAsync(reload: false);
            }));
    }

    private void AllAlbumsSearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshAllAlbums();

    private void RefreshAllAlbums()
    {
        if (AllAlbumsSearchBox == null)
            return;

        var q = AllAlbumsSearchBox.Text.Trim();
        var shown = string.IsNullOrEmpty(q)
            ? _albumsSorted
            : _albumsSorted.Where(a =>
                a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                a.ArtistName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        AllAlbumsList.ItemsSource = shown;

        var artists = _allAlbumsRaw.Select(a => a.ArtistId).Distinct().Count();
        AlbumsSummaryText.Text = $"{_allAlbumsRaw.Count:N0} albums by {artists:N0} artists"
            + (q.Length > 0 || _albumsSort == "Favorites" ? $" · showing {shown.Count:N0}" : "");
        AllAlbumsEmptyText.Text = q.Length > 0 ? $"No album matches “{q}”."
            : _albumsSort == "Favorites" ? "No favorite albums yet: tap the heart on an album's page."
            : _albumsSort == "Recently played" || _albumsSort == "Most played" ? "Nothing played yet." : "";
        AllAlbumsEmptyText.Visibility = shown.Count == 0 && AllAlbumsEmptyText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void AlbumsShuffle_Click(object sender, RoutedEventArgs e)
    {
        var shown = AllAlbumsList.ItemsSource as List<Album> ?? _albumsSorted;
        var ids = shown.Select(a => a.Id).ToHashSet();
        var library = await GetLibrarySongsAsync();
        var songs = shown.Count == _allAlbumsRaw.Count ? library : library.Where(s => ids.Contains(s.AlbumId)).ToList();
        if (songs.Count == 0)
            ShowToast("No songs to shuffle here.");
        PlayShuffled(songs);
    }
}
