using LunaDrome.Core.Models;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;

namespace LunaDrome.Controls;

/// <summary>
/// Home's "Random Picks": album covers in a fanned row (cover flow), the picked one big in the
/// middle with its title and a play button, the neighbours smaller, slanted and dimmed behind
/// it. Tapping a side cover (or swiping on a phone) brings it to the middle; the row wraps
/// around. Covers glide with a 380 ms ease when the pick changes.
/// </summary>
public sealed class CoverFlow : Grid
{
    private const int MsMove = 380;

    private readonly Canvas _canvas = new();
    private readonly List<Grid> _cards = new();
    private List<Album> _items = new();
    private int _index;
    private double _swipeX;

    public event Action<Album>? PlayRequested;
    public event Action<Album>? OpenRequested;
    public event Action<int>? IndexChanged;

    /// <summary>Side of the middle cover; the others scale down from it.</summary>
    public double CardSize { get; private set; } = 236;

    /// <summary>How many covers show on each side of the middle one (2 on desktop, 1 on phones).</summary>
    public int SideCount { get; set; } = 2;

    public int Index => _index;
    public int Count => _items.Count;
    public Album? Current => _items.Count > 0 ? _items[_index] : null;

    public CoverFlow()
    {
        Children.Add(_canvas);
        Height = CardSize + 16;
        SizeChanged += (_, e) =>
        {
            // Side covers stay inside the stage (on a phone they'd reach past its rounded edges).
            Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            Arrange(animate: false);
        };
        ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateRailsX;
        ManipulationStarted += (_, _) => _swipeX = 0;
        ManipulationDelta += (_, e) => _swipeX = e.Cumulative.Translation.X;
        ManipulationCompleted += (_, _) =>
        {
            if (Math.Abs(_swipeX) > 40)
                Move(_swipeX < 0 ? 1 : -1);
        };
    }

    public void SetCardSize(double size)
    {
        if (Math.Abs(size - CardSize) < 0.5)
            return;
        CardSize = size;
        Height = size + 16;
        SetItems(_items, _index);
    }

    public void SetItems(List<Album> items, int index = 0)
    {
        _items = items;
        _index = items.Count == 0 ? 0 : Math.Clamp(index, 0, items.Count - 1);
        _canvas.Children.Clear();
        _cards.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            var card = BuildCard(items[i], i);
            _cards.Add(card);
            _canvas.Children.Add(card);
        }
        Arrange(animate: false);
        IndexChanged?.Invoke(_index);
    }

    public void Move(int delta)
    {
        if (_items.Count < 2)
            return;
        _index = ((_index + delta) % _items.Count + _items.Count) % _items.Count;
        Arrange(animate: true);
        IndexChanged?.Invoke(_index);
    }

    // Signed distance from the middle on a ring, so the row wraps around both ways.
    private int Offset(int i)
    {
        var n = _items.Count;
        var d = ((i - _index) % n + n) % n;
        return d > n / 2 ? d - n : d;
    }

    private void Arrange(bool animate)
    {
        if (_cards.Count == 0 || ActualWidth <= 0)
            return;
        var left = (ActualWidth - CardSize) / 2;
        var storyboard = animate ? new Storyboard() : null;
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            var d = Offset(i);
            var a = Math.Abs(d);
            var visible = a <= SideCount;
            var steps = Math.Min(a, SideCount + 1);
            // Each step out: smaller, further aside (overlapping the one in front), slanted and dimmer.
            var scale = steps switch { 0 => 1.0, 1 => 0.8, 2 => 0.64, _ => 0.5 };
            var shift = steps switch { 0 => 0.0, 1 => CardSize * 0.66, 2 => CardSize * 1.16, _ => CardSize * 1.5 };
            var x = Math.Sign(d) * shift;
            var skew = -Math.Sign(d) * Math.Min(steps, 2) * 3.5;
            var opacity = !visible ? 0 : steps switch { 0 => 1.0, 1 => 0.85, _ => 0.55 };

            Canvas.SetLeft(card, left);
            Canvas.SetZIndex(card, 100 - a);
            card.IsHitTestVisible = visible;
            if (card.Children[^1] is UIElement info)
                info.IsHitTestVisible = d == 0;
            var t = (CompositeTransform)card.RenderTransform;
            if (storyboard == null)
            {
                t.TranslateX = x;
                t.ScaleX = t.ScaleY = scale;
                t.SkewY = skew;
                card.Opacity = opacity;
                SetInfoOpacity(card, d == 0 ? 1 : 0, null);
                continue;
            }
            Add(storyboard, t, nameof(CompositeTransform.TranslateX), x);
            Add(storyboard, t, nameof(CompositeTransform.ScaleX), scale);
            Add(storyboard, t, nameof(CompositeTransform.ScaleY), scale);
            Add(storyboard, t, nameof(CompositeTransform.SkewY), skew);
            Add(storyboard, card, nameof(Opacity), opacity);
            SetInfoOpacity(card, d == 0 ? 1 : 0, storyboard);
        }
        storyboard?.Begin();
    }

    private static void SetInfoOpacity(Grid card, double to, Storyboard? storyboard)
    {
        if (card.Children[^1] is not UIElement info)
            return;
        if (storyboard == null)
            info.Opacity = to;
        else
            Add(storyboard, info, nameof(Opacity), to);
    }

    private static void Add(Storyboard storyboard, DependencyObject target, string property, double to)
    {
        var animation = new DoubleAnimation
        {
            To = to,
            Duration = TimeSpan.FromMilliseconds(MsMove),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }

    private Grid BuildCard(Album album, int i)
    {
        var res = Application.Current.Resources;
        var radius = new CornerRadius(14);
        var card = new Grid
        {
            Width = CardSize,
            Height = CardSize,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new CompositeTransform(),
        };
        card.Children.Add(new Border { CornerRadius = radius, Background = (Brush)res["RaisedBrush"] });
        card.Children.Add(new Border
        {
            CornerRadius = radius,
            Background = string.IsNullOrEmpty(album.CoverArtUrl) ? null
                : new ImageBrush { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(album.CoverArtUrl)), Stretch = Stretch.UniformToFill },
        });
        card.Tapped += (_, e) =>
        {
            e.Handled = true;
            var d = Offset(i);
            if (d != 0)
                Move(d);
            else
                OpenRequested?.Invoke(album);
        };
        Motion.SetHandCursor(card);

        // Middle cover only: a dark fade at the bottom with the title / artist and a play button,
        // inside an accent frame (Gamify's highlighted pick).
        var info = new Grid { IsHitTestVisible = false };
        info.Children.Add(new Border
        {
            CornerRadius = radius,
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0.45),
                EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0, 0, 0, 0), Offset = 0 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0xE6, 0x0C, 0x0C, 0x10), Offset = 1 },
                },
            },
        });
        info.Children.Add(new Border { CornerRadius = radius, BorderThickness = new Thickness(2.5), BorderBrush = (Brush)res["AccentBrush"] });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 64, 14) };
        text.Children.Add(new TextBlock
        {
            Text = album.Name, FontSize = CardSize < 200 ? 15 : 17, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = album.ArtistName, FontSize = 13, Margin = new Thickness(0, 2, 0, 0),
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xCC, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        info.Children.Add(text);
        var play = new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = (Brush)res["AccentBrush"],
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 12, 12),
            Child = new Microsoft.UI.Xaml.Shapes.Polygon
            {
                Points = { new(0, 0), new(13, 8), new(0, 16) }, Fill = (Brush)res["OnAccentBrush"],
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0),
            },
        };
        ToolTipService.SetToolTip(play, "Play");
        Motion.SetHoverScale(play, 1.08);
        play.Tapped += (_, e) =>
        {
            e.Handled = true;
            PlayRequested?.Invoke(album);
        };
        info.Children.Add(play);
        card.Children.Add(info);
        return card;
    }
}
