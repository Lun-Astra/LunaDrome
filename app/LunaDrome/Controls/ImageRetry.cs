using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LunaDrome.Controls;

/// <summary>
/// Retries a cover that failed to load (up to 3 times, 0.8 / 1.6 / 2.4 s later). Home asks the
/// server for ~150 covers at once on startup, and over a slower connection a few downloads
/// failed - Image never tries again, so those squares stayed empty. The retry reloads the same
/// BitmapImage (UriSource off and on), so a bound Source keeps its binding.
/// Applied to every Image by the implicit Image style in App.xaml.
/// </summary>
public static class ImageRetry
{
    private const int MaxTries = 3;
    private static readonly ConditionalWeakTable<BitmapImage, StrongBox<int>> s_tries = new();

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ImageRetry), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
            return;
        image.ImageFailed -= OnFailed;
        if (e.NewValue is true)
            image.ImageFailed += OnFailed;
    }

    private static void OnFailed(object sender, ExceptionRoutedEventArgs e)
    {
        if (sender is not Image { Source: BitmapImage { UriSource: { } uri } bitmap } image)
            return;
        var tries = s_tries.GetOrCreateValue(bitmap);
        if (tries.Value >= MaxTries)
            return;
        tries.Value++;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800 * tries.Value) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (image.Source != bitmap)
                return;   // the row was reused for another song meanwhile
            bitmap.UriSource = null;
            bitmap.UriSource = uri;
        };
        timer.Start();
    }
}
