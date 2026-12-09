using LunaDrome.Controls;
using LunaDrome.Core.Models;
using LunaDrome.Core.Services;
using LunaDrome.Services;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Input;

namespace LunaDrome;

// The full-screen player's Story tab, like liner notes: what Wikipedia says about the song (or
// its album, or the artist), the credits from MusicBrainz (writers, producer, mixer, vocals,
// studio, first release), and what's connected to it - the songs it samples, its remixes and the
// songs that sample it, each played next from the library or, when it isn't there, looked up to
// download via SpotiDrome - followed by the artist's other albums in the library. Looked up only
// while the tab is open (SongStoryClient keeps it on disk).
public sealed partial class MainPage
{
    private string? _storySongId;
    private int _storyToken;

    // The tab stays chosen while the player is closed (or the phone shows its player view):
    // only look songs up while the story can actually be seen.
    private bool StoryShown => StoryPanelView.Visibility == Visibility.Visible
        && FullScreenPlayerOverlay.Visibility == Visibility.Visible && FullScreenLayoutGrid.Visibility == Visibility.Visible;

    private async Task LoadStoryForCurrentSongAsync()
    {
        if (!StoryShown)
            return;
        var song = _current?.Song;
        if (song == null)
        {
            _storySongId = null;
            ShowStoryMessage("Nothing playing.");
            return;
        }
        if (_storySongId == song.Id)
            return;
        _storySongId = song.Id;
        var token = ++_storyToken;
        StoryPanelView.ChangeView(null, 0, null, true);
        if (_offlineMode)
        {
            ShowStoryMessage("The story behind the song needs an internet connection.");
            return;
        }
        ShowStoryMessage("Looking up the story behind this song on Wikipedia and MusicBrainz…");

        var artist = song.Artists.Count > 0 ? song.Artists[0].Name : song.ArtistName;
        SongStory story;
        try
        {
            story = await SongStoryClient.GetStoryAsync(artist, song.Title, song.AlbumName, song.DurationSeconds);
        }
        catch (Exception ex)
        {
            if (token == _storyToken)
            {
                _storySongId = null;   // try again when the tab is opened again
                ShowStoryMessage($"Couldn't look it up: {ex.Message}");
            }
            return;
        }
        if (token != _storyToken)
            return;

        var tiles = await StoryTilesAsync(song, artist, story);
        if (token != _storyToken)
            return;
        RenderStory(song, story, tiles);
    }

    private void ShowStoryMessage(string text)
    {
        StoryContent.Children.Clear();
        StoryContent.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = StoryBrush("TextSecondaryBrush")
        });
    }

    private void RenderStory(Song song, SongStory story, List<StoryTile> tiles)
    {
        StoryContent.Children.Clear();

        if (story.Paragraphs.Count > 0)
        {
            var card = StoryCard(story.AboutKind switch
            {
                "album" => "ABOUT THE ALBUM",
                "artist" => "ABOUT THE ARTIST",
                _ => "BEHIND THE SONG",
            }, null);
            card.Children.Add(new TextBlock
            {
                Text = story.AboutTitle, FontSize = 22, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4)
            });
            foreach (var paragraph in story.Paragraphs)
                card.Children.Add(new TextBlock
                {
                    Text = paragraph, FontSize = 15, LineHeight = 23, TextWrapping = TextWrapping.Wrap,
                    Foreground = StoryBrush("TextSecondaryBrush")
                });
            card.Children.Add(StoryLinkText("Wikipedia · read more ›", story.WikipediaUrl!));
            AddStoryCard(card);
        }

        if (story.Credits.Count > 0)
        {
            var card = StoryCard("CREDITS", story.MusicBrainzUrl);
            var grid = new Grid { ColumnSpacing = 24, RowSpacing = 14 };
            var columns = IsCompact ? 1 : 2;
            for (var c = 0; c < columns; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i < story.Credits.Count; i++)
            {
                if (i % columns == 0)
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var cell = new StackPanel { Spacing = 2 };
                cell.Children.Add(new TextBlock { Text = story.Credits[i].Role, FontSize = 13, Foreground = StoryBrush("TextSecondaryBrush") });
                cell.Children.Add(new TextBlock
                {
                    Text = story.Credits[i].Names, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
                });
                Grid.SetRow(cell, i / columns);
                Grid.SetColumn(cell, i % columns);
                grid.Children.Add(cell);
            }
            card.Children.Add(grid);
            AddStoryCard(card);
        }

        if (tiles.Count > 0)
        {
            var card = StoryCard(story.Related.Count > 0 ? "CONNECTED TO THIS SONG" : $"MORE FROM {song.ArtistName.ToUpperInvariant()}", null);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            foreach (var tile in tiles)
                row.Children.Add(StoryTileView(tile));
            card.Children.Add(new ScrollViewer
            {
                Content = row, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 0, 10)
            });
            AddStoryCard(card);
        }

        if (StoryContent.Children.Count == 0)
        {
            ShowStoryMessage("Wikipedia and MusicBrainz don't know this song yet.");
            return;
        }
        StoryContent.Children.Add(new TextBlock
        {
            Text = "From Wikipedia (CC BY-SA) and MusicBrainz.", FontSize = 11, Foreground = StoryBrush("TextSecondaryBrush"), Opacity = 0.7
        });
    }

    // ---- the connected tiles ----

    /// <summary>Kind: "song" (in the library: plays next), "missing" (not in the library) or "album".</summary>
    private sealed record StoryTile(string Kind, string Title, string Subtitle, string? CoverUrl, Song? Song = null,
        Album? Album = null, string? Query = null);

    private async Task<List<StoryTile>> StoryTilesAsync(Song song, string artist, SongStory story)
    {
        // The connected recordings, each looked for in the library.
        var lookups = story.Related.Select(async link =>
        {
            var match = await FindInLibraryAsync(link.Title, link.Artist);
            var subtitle = $"{link.Kind} · {link.Artist}";
            return match != null
                ? new StoryTile("song", match.Title, subtitle, _client.GetCoverArtUrl(match.AlbumId, 300), Song: match)
                : new StoryTile("missing", link.Title, subtitle, null, Query: $"{FirstArtist(link.Artist)} {link.Title}");
        });
        var found = await Task.WhenAll(lookups);
        // Missing ones are only placeholders: two at most, so the library's own tiles still show.
        var tiles = found.Where(t => t.Kind == "song").Concat(found.Where(t => t.Kind == "missing").Take(2)).ToList();

        // Then the artist's other albums in the library, oldest first (a discography to walk through).
        try
        {
            if (!string.IsNullOrEmpty(song.ArtistId))
            {
                var (_, albums) = await _client.GetArtistDetailAsync(song.ArtistId);
                foreach (var album in albums.Where(a => a.Id != song.AlbumId && a.Name != "Unknown Album" && a.Name != "[Unknown Album]").OrderBy(a => a.Year ?? 9999).Take(8 - tiles.Count))
                {
                    album.CoverArtUrl = _client.GetCoverArtUrl(album.Id, 300);
                    tiles.Add(new StoryTile("album", album.Name, album.Year is { } year ? year.ToString() : "Album",
                        album.CoverArtUrl, Album: album));
                }
            }
        }
        catch
        {
            // the connected songs are enough
        }
        return tiles;
    }

    private async Task<Song?> FindInLibraryAsync(string title, string artist)
    {
        try
        {
            var (_, _, songs) = await _client.SearchAsync($"{FirstArtist(artist)} {title}", 0, 0, 10);
            if (songs.Count == 0)
                (_, _, songs) = await _client.SearchAsync(title, 0, 0, 20);
            var key = StoryKey(title);
            var artistKey = StoryKey(FirstArtist(artist));
            return songs.FirstOrDefault(s => StoryKey(s.Title) == key && StoryKey(s.ArtistName).Contains(artistKey));
        }
        catch
        {
            return null;
        }
    }

    private static string FirstArtist(string credit) =>
        credit.Split([" feat. ", " & ", ", ", " reinterpreted by ", " vs. ", " x "], StringSplitOptions.None)[0];

    private static string StoryKey(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private FrameworkElement StoryTileView(StoryTile tile)
    {
        const double Size = 150;
        var panel = new StackPanel { Width = Size, Spacing = 2 };

        var art = new Grid { Width = Size, Height = Size };
        if (tile.Kind == "missing")
        {
            art.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5),
                BorderBrush = StoryBrush("AccentBrush"), Background = StoryBrush("RaisedBrush"), Opacity = 0.9
            });
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 4 };
            label.Children.Add(new TextBlock { Text = "+", FontSize = 34, HorizontalAlignment = HorizontalAlignment.Center, Foreground = StoryBrush("AccentBrush") });
            label.Children.Add(new TextBlock { Text = "not in your library", FontSize = 12, Foreground = StoryBrush("TextSecondaryBrush") });
            art.Children.Add(label);
        }
        else
        {
            art.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = StoryBrush("RaisedBrush") });
            var image = new Image { Stretch = Stretch.UniformToFill };
            ImageRetry.SetUrl(image, tile.CoverUrl);
            art.Children.Add(new Border { CornerRadius = new CornerRadius(10), Child = image });
        }
        panel.Children.Add(art);
        panel.Children.Add(new TextBlock
        {
            Text = tile.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 8, 0, 0)
        });
        panel.Children.Add(new TextBlock
        {
            Text = tile.Subtitle, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = StoryBrush("TextSecondaryBrush")
        });
        ToolTipService.SetToolTip(panel, tile.Kind switch
        {
            "song" => $"{tile.Title}: play next",
            "album" => $"Open {tile.Title}",
            _ => $"{tile.Title} isn't in your library",
        });

        if (tile.Kind == "missing")
        {
            if (_spotiDrome.IsConfigured)
            {
                var get = new Button
                {
                    Content = "Get it via SpotiDrome", FontSize = 11, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 6, 0, 0),
                    Style = (Style)Application.Current.Resources["PrimaryButtonStyle"]
                };
                get.Click += async (_, _) => await RunSearchAsync(tile.Query!);
                panel.Children.Add(get);
            }
            return panel;
        }

        Motion.SetHandCursor(panel);
        Motion.SetPressScale(panel, true);
        panel.Background = new SolidColorBrush(Colors.Transparent);   // the gaps count for the tap too
        panel.Tapped += async (_, e) =>
        {
            e.Handled = true;
            if (tile.Song is { } s)
            {
                QueueSongsNext([s]);
                ShowToast($"“{s.Title}” plays next");
            }
            else if (tile.Album is { } album)
                await OpenAlbumAsync(album);
        };
        return panel;
    }

    // ---- building blocks ----

    private StackPanel StoryCard(string label, string? sourceUrl)
    {
        var content = new StackPanel { Spacing = 10 };
        var header = new Grid();
        header.Children.Add(new TextBlock
        {
            Text = label, FontSize = 12, FontWeight = FontWeights.Bold, CharacterSpacing = 60, Foreground = StoryBrush("AccentBrush")
        });
        if (sourceUrl != null)
        {
            var source = StoryLinkText("MusicBrainz ›", sourceUrl);
            source.HorizontalAlignment = HorizontalAlignment.Right;
            header.Children.Add(source);
        }
        content.Children.Add(header);
        return content;
    }

    private void AddStoryCard(StackPanel content)
    {
        var raised = (StoryBrush("RaisedBrush") as SolidColorBrush)?.Color ?? Windows.UI.Color.FromArgb(255, 37, 38, 43);
        var card = new Border
        {
            Child = content, CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 20, 24, 20),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xB8, raised.R, raised.G, raised.B)),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1)
        };
        StoryContent.Children.Add(card);
        Motion.FadeIn(card, rise: 8);
    }

    private TextBlock StoryLinkText(string text, string url)
    {
        var link = new TextBlock { Text = text, FontSize = 12, Foreground = StoryBrush("TextSecondaryBrush") };
        Motion.SetHandCursor(link);
        link.Tapped += (_, e) =>
        {
            e.Handled = true;
            UpdateChecker.OpenUrl(url);
        };
        return link;
    }

    private static Brush StoryBrush(string key) => (Brush)Application.Current.Resources[key];
}
