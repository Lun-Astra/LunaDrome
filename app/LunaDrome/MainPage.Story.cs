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
// download via SpotiDrome - followed by the artist's other albums in the library. The most
// story-like sentence is lifted out as "Did you know?", and a song map (from the synced lyrics)
// shows the intro / verses / choruses / bridge to jump to. Looked up only while the tab is open,
// plus the next song's story ahead of time (SongStoryClient keeps them on disk).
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
        await LoadLyricsForCurrentSongAsync();   // the song map is made from the synced lyrics
        if (token != _storyToken)
            return;
        RenderStory(song, story, tiles);
        PrefetchNextStory();
    }

    /// <summary>While the Story tab is open, the next song's story is looked up already (a new
    /// song takes MusicBrainz 5-30 seconds), so it's there when the song starts.</summary>
    private void PrefetchNextStory()
    {
        var index = QueueIndex;
        if (index < 0 || index + 1 >= _queue.Count)
            return;
        var next = _queue[index + 1].Song;
        var artist = next.Artists.Count > 0 ? next.Artists[0].Name : next.ArtistName;
        _ = SongStoryClient.GetStoryAsync(artist, next.Title, next.AlbumName, next.DurationSeconds)
            .ContinueWith(t => _ = t.Exception, TaskScheduler.Default);   // only a head start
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
            if (SongStoryClient.PickHighlight(story.Paragraphs) is { } highlight)
                card.Children.Add(StoryHighlight(highlight));
            // The first paragraph, the rest behind "Show more" (intros run to 2000 characters).
            var rest = new StackPanel { Spacing = 10, Visibility = Visibility.Collapsed };
            for (var i = 0; i < story.Paragraphs.Count; i++)
                (i == 0 ? card : rest).Children.Add(new TextBlock
                {
                    Text = story.Paragraphs[i], FontSize = 15, LineHeight = 23, TextWrapping = TextWrapping.Wrap,
                    Foreground = StoryBrush("TextSecondaryBrush")
                });
            if (rest.Children.Count > 0)
            {
                card.Children.Add(rest);
                var more = new TextBlock { Text = "Show more ▾", FontSize = 13, FontWeight = FontWeights.SemiBold };
                Motion.SetHandCursor(more);
                more.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    var open = rest.Visibility != Visibility.Visible;
                    rest.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    more.Text = open ? "Show less ▴" : "Show more ▾";
                };
                card.Children.Add(more);
            }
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

        if (BuildSongMap(song) is { } map)
            AddStoryCard(map);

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

    // ---- the song map ----

    private sealed record SongSection(string Label, TimeSpan Start, TimeSpan End);

    private List<SongSection>? _songMap;
    private readonly List<Border> _songMapParts = new();
    private int _songMapActive = -1;

    /// <summary>The song's parts, worked out from its synced lyrics: lines that come back in
    /// several places are the chorus, the other runs of lines are verses, a new part after two choruses that
    /// leads into the last one is the bridge, and long gaps without lyrics are the intro,
    /// instrumental breaks and outro. Null without synced lyrics or a clear chorus.</summary>
    private List<SongSection>? SongSections(Song song)
    {
        if (!_lyricsAreSynced || _lyricsSongId != song.Id || song.DurationSeconds <= 0)
            return null;
        var duration = TimeSpan.FromSeconds(song.DurationSeconds);
        var lines = _lyricsLines.Where(l => l.Start <= duration).ToList();
        var sung = lines.Where(l => StoryKey(l.Text).Length > 0).ToList();
        if (sung.Count < 8)
            return null;
        // In how many places of the song each line comes back: repeats within 25 seconds are one
        // place (a bridge that repeats itself isn't a chorus).
        var places = sung.GroupBy(l => StoryKey(l.Text)).ToDictionary(g => g.Key, g =>
        {
            var times = g.Select(l => l.Start).OrderBy(t => t).ToList();
            return 1 + times.Zip(times.Skip(1)).Count(p => p.Second - p.First > TimeSpan.FromSeconds(25));
        });
        // Verses often share a hook with each other ("One thing, I don't know why"); when some
        // lines come back three times or more, only those are the chorus.
        var chorusAt = places.Values.Max() >= 3 ? 3 : 2;

        // Runs of lines that are either all chorus or all not, split at long silences.
        var runs = new List<(bool Repeated, TimeSpan Start, TimeSpan LastLine, int Lines)>();
        for (var i = 0; i < sung.Count; i++)
        {
            var repeated = places[StoryKey(sung[i].Text)] >= chorusAt;
            var gap = i > 0 && sung[i].Start - sung[i - 1].Start > TimeSpan.FromSeconds(12);
            if (runs.Count > 0 && runs[^1].Repeated == repeated && !gap)
                runs[^1] = runs[^1] with { LastLine = sung[i].Start, Lines = runs[^1].Lines + 1 };
            else
                runs.Add((repeated, sung[i].Start, sung[i].Start, 1));
        }
        // A single repeated line inside a verse ("Yeah!") isn't a chorus: fold it into its neighbours.
        for (var i = 0; i < runs.Count; i++)
            if (runs[i].Repeated && runs[i].Lines < 2)
                runs[i] = runs[i] with { Repeated = false };
        var merged = new List<(bool Repeated, TimeSpan Start, TimeSpan LastLine, int Lines)>();
        foreach (var run in runs)
            if (merged.Count > 0 && merged[^1].Repeated == run.Repeated && run.Start - merged[^1].LastLine <= TimeSpan.FromSeconds(12))
                merged[^1] = merged[^1] with { LastLine = run.LastLine, Lines = merged[^1].Lines + run.Lines };
            else
                merged.Add(run);
        var choruses = merged.Count(r => r.Repeated);
        if (choruses < 2)
            return null;

        var lastChorus = merged.FindLastIndex(r => r.Repeated);
        var sections = new List<SongSection>();
        if (merged[0].Start > TimeSpan.FromSeconds(6))
            sections.Add(new SongSection("Intro", TimeSpan.Zero, merged[0].Start));
        var seenChoruses = 0;
        for (var i = 0; i < merged.Count; i++)
        {
            var run = merged[i];
            var label = run.Repeated ? "Chorus"
                : seenChoruses >= 2 && i < lastChorus && !merged.Skip(i + 1).Take(lastChorus - i - 1).Any(r => !r.Repeated) ? "Bridge"
                : "Verse";
            if (run.Repeated)
                seenChoruses++;
            // A run ends about one line after its last line starts; a longer silence is a break.
            var end = run.LastLine + TimeSpan.FromSeconds(5);
            var next = i + 1 < merged.Count ? merged[i + 1].Start : duration;
            sections.Add(new SongSection(label, run.Start, end < next ? end : next));
            if (next - end > TimeSpan.FromSeconds(8))
                sections.Add(new SongSection(i + 1 < merged.Count ? "Instrumental" : "Outro", end, next));
            else
                sections[^1] = sections[^1] with { End = next };
        }
        return sections;
    }

    private StackPanel? BuildSongMap(Song song)
    {
        _songMap = SongSections(song);
        _songMapParts.Clear();
        _songMapActive = -1;
        if (_songMap == null)
            return null;

        var card = StoryCard("SONG MAP", null);
        var bar = new Grid { Height = 46, ColumnSpacing = 3 };
        foreach (var section in _songMap)
        {
            var seconds = Math.Max(1, (section.End - section.Start).TotalSeconds);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(seconds, GridUnitType.Star) });
            var strong = section.Label is "Chorus" or "Bridge";
            var label = new TextBlock
            {
                Text = section.Label, FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.Clip,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = StoryBrush(strong ? "OnAccentBrush" : "TextPrimaryBrush")
            };
            var part = new Border
            {
                CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                Background = StoryBrush(strong ? "AccentBrush" : "RaisedBrush"),
                Opacity = section.Label switch { "Chorus" => 0.9, "Bridge" => 0.55, "Verse" => 1, _ => 0.55 },
                Child = label
            };
            // A short part (a chorus is often 15 seconds) gets its first letter; the tooltip says it in full.
            part.SizeChanged += (_, e) => label.Text = e.NewSize.Width < 58 ? section.Label[..1] : section.Label;
            ToolTipService.SetToolTip(part, $"{section.Label} · {section.Start:m\\:ss} - jump there");
            Motion.SetHandCursor(part);
            var start = section.Start;
            part.Tapped += (_, e) =>
            {
                e.Handled = true;
                if (JamOwnsPlayback || _current == null)
                    return;   // the jam's timeline is shared
                var target = start + TimeSpan.FromSeconds(_lyricsOffset);
                if (target < TimeSpan.Zero)
                    target = TimeSpan.Zero;
                if (_loadedEntry != _current)
                {
                    // Restored queue, not loaded yet: like the progress bar, start there on Play.
                    _pendingSeek = target;
                    ProgressSlider.Value = target.TotalSeconds;
                    ElapsedText.Text = FormatTime(target);
                }
                else
                {
                    _player.PlaybackSession.Position = target;
                    ResetStallWatch();
                }
                UpdateSongMap(target);
            };
            Grid.SetColumn(part, bar.ColumnDefinitions.Count - 1);
            bar.Children.Add(part);
            _songMapParts.Add(part);
        }
        card.Children.Add(bar);
        card.Children.Add(new TextBlock
        {
            Text = "Worked out from the synced lyrics: lines that come back are the chorus. Tap a part to jump there.",
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = StoryBrush("TextSecondaryBrush")
        });
        UpdateSongMap(_loadedEntry != null && _loadedEntry == _current ? _player.PlaybackSession.Position : _pendingSeek);
        return card;
    }

    /// <summary>Outlines the part that's playing (called by the lyrics timer while the map shows).</summary>
    private void UpdateSongMap(TimeSpan position)
    {
        if (_songMap == null || _songMapParts.Count != _songMap.Count)
            return;
        position -= TimeSpan.FromSeconds(_lyricsOffset);
        var index = _songMap.FindLastIndex(s => s.Start <= position);
        if (index == _songMapActive)
            return;
        if (_songMapActive >= 0 && _songMapActive < _songMapParts.Count)
            _songMapParts[_songMapActive].BorderBrush = new SolidColorBrush(Colors.Transparent);
        _songMapActive = index;
        if (index >= 0)
            _songMapParts[index].BorderBrush = StoryBrush("TextPrimaryBrush");
    }

    // ---- building blocks ----

    /// <summary>"Did you know?": the most story-like sentence, set apart with an accent bar.</summary>
    private FrameworkElement StoryHighlight(string sentence)
    {
        var grid = new Grid { ColumnSpacing = 14, Margin = new Thickness(0, 2, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = StoryBrush("AccentBrush") });
        var text = new StackPanel { Spacing = 4 };
        text.Children.Add(new TextBlock
        {
            Text = "DID YOU KNOW?", FontSize = 11, FontWeight = FontWeights.Bold, CharacterSpacing = 60, Foreground = StoryBrush("TextSecondaryBrush")
        });
        text.Children.Add(new TextBlock { Text = sentence, FontSize = 17, LineHeight = 25, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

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
