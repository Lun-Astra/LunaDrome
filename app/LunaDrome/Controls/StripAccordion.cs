using LunaDrome.Core.Models;

namespace LunaDrome.Controls;

/// <summary>
/// Home's "Favorite Tracks" (Gamify-style): one song open as a wide card (cover, title, artist,
/// play button) and the next ones as narrow cover strips with the title running up the side.
/// Hovering (mouse) or tapping a strip opens it, the open one narrows back to a strip; tapping
/// the open card plays it. As many strips as fit the width are shown.
/// </summary>
public sealed class StripAccordion : Grid
{
    private const double StripWidth = 54;
    private const double Gap = 8;
    private const int TweenMs = 220;

    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = Gap };
    private readonly List<Grid> _items = new();
    private List<Song> _songs = new();
    private int _open;
    private double _openWidth;
    private DispatcherTimer? _tween;
    private int _shownCount = -1;

    /// <summary>Index into the song list; the page plays the list from there.</summary>
    public event Action<int>? PlayRequested;

    public double PanelHeight { get; private set; } = 260;

    public StripAccordion()
    {
        Height = PanelHeight;
        Children.Add(_row);
        SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5)
                Rebuild();
        };
    }

    public void SetPanelHeight(double height)
    {
        if (Math.Abs(height - PanelHeight) < 0.5)
            return;
        PanelHeight = height;
        Height = height;
        _shownCount = -1;
        Rebuild();
    }

    public void SetSongs(List<Song> songs)
    {
        _songs = songs;
        _open = 0;
        _shownCount = -1;
        Rebuild();
    }

    private void Rebuild()
    {
        var width = ActualWidth;
        if (width <= 0 || _songs.Count == 0)
        {
            _row.Children.Clear();
            _items.Clear();
            return;
        }
        // The open card takes ~40% (at most 300px, at least 190px); strips fill the rest.
        _openWidth = Math.Clamp(width * 0.4, 190, 300);
        var strips = (int)Math.Floor((width - _openWidth + Gap) / (StripWidth + Gap));
        var count = Math.Min(_songs.Count, 1 + Math.Max(0, strips));
        if (count != _shownCount)
        {
            _shownCount = count;
            _open = Math.Min(_open, count - 1);
            _row.Children.Clear();
            _items.Clear();
            for (var i = 0; i < count; i++)
            {
                var item = BuildItem(_songs[i], i);
                _items.Add(item);
                _row.Children.Add(item);
            }
        }
        for (var i = 0; i < _items.Count; i++)
            SetOpenState(_items[i], i == _open, instant: true);
    }

    private void Open(int index)
    {
        if (index == _open || index >= _items.Count)
            return;
        var from = _items[_open];
        var to = _items[index];
        _open = index;
        SetOpenState(from, false, instant: false);
        SetOpenState(to, true, instant: false);

        // Width tween on a timer: dependent Width animations aren't reliable on every Uno backend.
        _tween?.Stop();
        var start = DateTime.UtcNow;
        double fromStart = from.Width, toStart = to.Width;
        _tween = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        _tween.Tick += (_, _) =>
        {
            var p = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / TweenMs);
            var e = 1 - Math.Pow(1 - p, 3);   // ease out
            from.Width = fromStart + (StripWidth - fromStart) * e;
            to.Width = toStart + (_openWidth - toStart) * e;
            foreach (var other in _items)
                if (other != from && other != to)
                    other.Width = StripWidth;
            if (p >= 1)
                _tween?.Stop();
        };
        _tween.Start();
    }

    // Children: 0 cover, 1 shade, 2 strip text (canvas), 3 open info, 4 accent frame.
    private void SetOpenState(Grid item, bool open, bool instant)
    {
        if (instant)
            item.Width = open ? _openWidth : StripWidth;
        item.Children[2].Opacity = open ? 0 : 1;
        item.Children[3].Opacity = open ? 1 : 0;
        item.Children[3].IsHitTestVisible = open;
        item.Children[4].Opacity = open ? 1 : 0;
        if (!instant && open)
            Motion.FadeIn(item.Children[3], rise: 8);
    }

    private Grid BuildItem(Song song, int index)
    {
        var res = Application.Current.Resources;
        var radius = new CornerRadius(12);
        var item = new Grid { Height = PanelHeight, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        Motion.SetHandCursor(item);

        item.Children.Add(new Border
        {
            CornerRadius = radius,
            Background = string.IsNullOrEmpty(song.CoverArtUrl) ? (Brush)res["RaisedBrush"]
                : new ImageBrush { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(song.CoverArtUrl)), Stretch = Stretch.UniformToFill },
        });
        item.Children.Add(new Border
        {
            CornerRadius = radius,
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0.3),
                EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0x55, 0x0C, 0x0C, 0x10), Offset = 0 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0xEE, 0x0C, 0x0C, 0x10), Offset = 1 },
                },
            },
        });

        // Strip: "Title · Artist" reading upwards, bottom-aligned like a book spine.
        var spine = new TextBlock
        {
            Width = PanelHeight - 28, FontSize = 14, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            RenderTransform = new RotateTransform { Angle = -90 },
        };
        spine.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = song.Title, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        spine.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = "  ·  " + song.ArtistName,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xB3, 255, 255, 255)),
        });
        var canvas = new Canvas { IsHitTestVisible = false };
        Canvas.SetLeft(spine, (StripWidth - 20) / 2);
        Canvas.SetTop(spine, PanelHeight - 14);
        canvas.Children.Add(spine);
        item.Children.Add(canvas);

        var info = new Grid();
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 66, 16) };
        text.Children.Add(new TextBlock
        {
            Text = song.Title, FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
        });
        text.Children.Add(new TextBlock
        {
            Text = song.ArtistName, FontSize = 13, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 255, 255, 255)),
        });
        info.Children.Add(text);
        var play = new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = (Brush)res["AccentBrush"],
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 12, 12),
            Child = new Microsoft.UI.Xaml.Shapes.Polygon
            {
                Points = { new(0, 0), new(13, 8), new(0, 16) }, Fill = (Brush)res["OnAccentBrush"],
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0),
            },
        };
        ToolTipService.SetToolTip(play, "Play");
        Motion.SetHoverScale(play, 1.08);
        info.Children.Add(play);
        item.Children.Add(info);

        item.Children.Add(new Border
        {
            CornerRadius = radius, BorderThickness = new Thickness(2.5), BorderBrush = (Brush)res["AccentBrush"], IsHitTestVisible = false,
        });

        item.PointerEntered += (_, e) =>
        {
            if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
                Open(index);
        };
        item.Tapped += (_, e) =>
        {
            e.Handled = true;
            if (index == _open)
                PlayRequested?.Invoke(index);
            else
                Open(index);
        };
        return item;
    }
}
