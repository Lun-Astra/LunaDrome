using LunaDrome.Controls;
using LunaDrome.Core.Models;
using LunaDrome.Core.Services;
using LunaDrome.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml.Input;

namespace LunaDrome;

// "Wrong song…" (song menus, when SpotiDrome is connected): a song in the library that plays the
// wrong audio - SpotiDrome matched a same-titled song by someone else, a cover, a Let's Play -
// gets replaced from here. The dialog searches YouTube Music through SpotiDrome for the song,
// shows how far each result's length is from the library song's, and the picked result (or a
// pasted link) goes to SpotiDrome's /track/flag-wrong: it deletes the file, downloads the link,
// tags it like the old one and syncs it to Navidrome (1-3 minutes, the app keeps going).
public sealed partial class MainPage
{
    private bool CanReplaceSongs => _spotiDrome.IsConfigured;

    private void AddWrongSongMenuItem(MenuFlyout flyout, Song song)
    {
        if (CanReplaceSongs)
            AddMenuItem(flyout, "Wrong song…", () => ShowWrongSongDialog(song));
    }

    private async void ShowWrongSongDialog(Song song)
    {
        string? pickedUrl = null;
        Border? pickedRow = null;
        var accent = (Brush)Application.Current.Resources["AccentBrush"];
        var hint = (Style)Resources["SettingsHintStyle"];

        var queryBox = new TextBox { Text = $"{song.ArtistName} {song.Title}", PlaceholderText = "Search YouTube Music" };
        var searchButton = new Button { Content = "Search", Padding = new Thickness(14, 6, 14, 6) };
        var searchRow = new Grid { ColumnSpacing = 8 };
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.Children.Add(queryBox);
        Grid.SetColumn(searchButton, 1);
        searchRow.Children.Add(searchButton);

        var results = new StackPanel { Spacing = 4 };
        var status = new TextBlock { Style = hint, Margin = new Thickness(0), TextWrapping = TextWrapping.Wrap };
        var linkBox = new TextBox { PlaceholderText = "…or paste a YouTube / SoundCloud link" };

        var content = new StackPanel { Spacing = 10, MaxWidth = 460 };
        content.Children.Add(new TextBlock
        {
            Text = $"{song.Title} - {song.ArtistName}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(new TextBlock
        {
            Style = hint, Margin = new Thickness(0), TextWrapping = TextWrapping.Wrap,
            Text = $"{song.AlbumName} · {song.DurationDisplay} in your library. Pick the right version: SpotiDrome downloads it, "
                + "replaces the file and updates Navidrome."
        });
        content.Children.Add(searchRow);
        content.Children.Add(status);
        content.Children.Add(new ScrollViewer { Content = results, MaxHeight = 300 });
        content.Children.Add(linkBox);

        var dialog = new ContentDialog
        {
            Title = "Wrong song",
            Content = content,
            PrimaryButtonText = "Replace",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
            XamlRoot = this.XamlRoot
        };

        void Pick(Border? row, string? url)
        {
            if (pickedRow != null)
            {
                pickedRow.BorderBrush = new SolidColorBrush(Colors.Transparent);
                pickedRow.Background = new SolidColorBrush(Colors.Transparent);
            }
            pickedRow = row;
            pickedUrl = url;
            if (row != null)
            {
                row.BorderBrush = accent;
                row.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x30, 0x80, 0x80, 0x80));
            }
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrEmpty(pickedUrl);
        }

        linkBox.TextChanged += (_, _) =>
        {
            var link = linkBox.Text.Trim();
            if (link.Length > 0)
                Pick(null, Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme.StartsWith("http") ? link : null);
        };

        async Task SearchAsync()
        {
            var query = queryBox.Text.Trim();
            if (query.Length == 0)
                return;
            searchButton.IsEnabled = false;
            results.Children.Clear();
            Pick(null, null);
            status.Text = "Searching…";
            try
            {
                var found = await _spotiDrome.SearchAsync(query);
                var candidates = found.Songs.Concat(found.Videos).Where(t => !string.IsNullOrEmpty(t.Url)).Take(10).ToList();
                foreach (var track in candidates)
                    results.Children.Add(WrongSongCandidate(track, song, row => Pick(row, track.Url)));
                status.Text = candidates.Count == 0 ? "Nothing found - try other words, or paste a link."
                    : "Tap the right one. ▶ opens it in your browser to listen first.";
            }
            catch (Exception ex)
            {
                status.Text = $"Search failed: {ex.Message}";
            }
            searchButton.IsEnabled = true;
        }

        searchButton.Click += async (_, _) => await SearchAsync();
        queryBox.KeyDown += async (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
                await SearchAsync();
        };
        _ = SearchAsync();

        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        catch { return; }   // another dialog already open
        if (result != ContentDialogResult.Primary || pickedUrl is not { } url)
            return;

        ShowToast($"Replacing “{song.Title}” - SpotiDrome is downloading the right version (1-3 minutes)…");
        try
        {
            var message = await _spotiDrome.ReplaceWrongSongAsync(song.ArtistName, song.Title, song.AlbumName,
                song.AlbumArtistName, song.DurationSeconds, url);
            Log($"wrong song: replaced '{song.ArtistName} - {song.Title}' with {url}: {message}");
            ShowToast($"“{song.Title}” replaced: {message}");
        }
        catch (Exception ex)
        {
            await ShowErrorAsync($"Couldn't replace “{song.Title}”: {ex.Message}");
        }
    }

    /// <summary>One search result: cover, title, artist · album, its length next to the library
    /// song's (a wrong match is often a very different length), and ▶ to listen in the browser.</summary>
    private Border WrongSongCandidate(SpotiDromeTrack track, Song song, Action<Border> pick)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var art = new Image { Width = 44, Height = 44, Stretch = Stretch.UniformToFill };
        ImageRetry.SetUrl(art, track.Thumbnail);
        grid.Children.Add(new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(4), Child = art,
            Background = (Brush)Application.Current.Resources["PanelBrush"]
        });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = track.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock
        {
            Text = (track.Kind == "video" ? "Video · " : "") + track.Subtitle, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)Application.Current.Resources["TextSecondaryBrush"]
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var length = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        length.Children.Add(new TextBlock { Text = track.DurationDisplay, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right });
        if (track.Duration is > 0 && song.DurationSeconds > 0)
        {
            var diff = track.Duration.Value - song.DurationSeconds;
            var same = Math.Abs(diff) <= 3;
            length.Children.Add(new TextBlock
            {
                Text = same ? "same length" : $"{(diff > 0 ? "+" : "−")}{Math.Abs(diff) / 60}:{Math.Abs(diff) % 60:D2}",
                FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = (Brush)Application.Current.Resources[same ? "AccentBrush" : "TextSecondaryBrush"]
            });
        }
        Grid.SetColumn(length, 2);
        grid.Children.Add(length);

        var listen = new Button
        {
            Content = "▶", Width = 32, Height = 32, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Application.Current.Resources["IconButtonStyle"]
        };
        ToolTipService.SetToolTip(listen, "Listen in your browser");
        listen.Click += (_, _) => UpdateChecker.OpenUrl(track.Url!);
        Grid.SetColumn(listen, 3);
        grid.Children.Add(listen);

        var row = new Border
        {
            Child = grid, Padding = new Thickness(6), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Colors.Transparent), Background = new SolidColorBrush(Colors.Transparent)
        };
        Motion.SetHandCursor(row);
        row.Tapped += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && IsInside(source, listen))
                return;
            pick(row);
        };
        return row;
    }
}
