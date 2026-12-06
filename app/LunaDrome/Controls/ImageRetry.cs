using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LunaDrome.Controls;

/// <summary>
/// Loads web covers through our own HttpClient instead of the image's built-in download: at most
/// 6 at a time, 4 tries with a growing pause, and the last ~32 MB of covers kept in memory. On
/// Windows the built-in download left part of a list's covers empty with no ImageFailed to retry
/// on, while the blurred backdrops (HttpClient + a new BitmapImage filled by SetSourceAsync, then
/// assigned) always showed - so covers are made exactly that way.
/// Templates bind <c>controls:ImageRetry.Url="{Binding CoverArtUrl}"</c> instead of Source (the
/// loader sets Source itself, which would cut a Source binding). Code that assigns a web
/// BitmapImage to Source directly is taken over by the implicit Image style in App.xaml (Enabled).
/// Refilling the bound BitmapImage in place worked on Linux but left every cover empty on Windows.
/// </summary>
public static class ImageRetry
{
    private const int MaxTries = 4;
    private const long CacheBytes = 32L * 1024 * 1024;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly SemaphoreSlim Gate = new(6);
    private static readonly ConditionalWeakTable<BitmapImage, object> s_ours = new();
    private static readonly ConditionalWeakTable<Image, StrongBox<string?>> s_wanted = new();
    private static readonly ConditionalWeakTable<Image, StrongBox<long>> s_callbacks = new();

    // LRU of downloaded covers by URL (song rows of one album share a URL, see PopulateSongArt).
    private static readonly object s_lock = new();
    private static readonly Dictionary<string, LinkedListNode<(string Url, byte[] Bytes)>> s_cache = new();
    private static readonly LinkedList<(string Url, byte[] Bytes)> s_order = new();
    private static long s_cachedBytes;
    private static readonly Dictionary<string, Task<byte[]?>> s_pending = new();

    // ---- Url: the cover to show (bound by templates) ----

    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(ImageRetry), new PropertyMetadata(null, (d, e) =>
        {
            if (d is Image image)
                Show(image, e.NewValue as string);
        }));

    public static string? GetUrl(DependencyObject d) => (string?)d.GetValue(UrlProperty);
    public static void SetUrl(DependencyObject d, string? value) => d.SetValue(UrlProperty, value);

    // ---- Enabled: take over web BitmapImages that code assigns to Source ----

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ImageRetry), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
            return;
        if (s_callbacks.TryGetValue(image, out var token))
        {
            image.UnregisterPropertyChangedCallback(Image.SourceProperty, token.Value);
            s_callbacks.Remove(image);
        }
        if (e.NewValue is not true)
            return;
        s_callbacks.Add(image, new StrongBox<long>(image.RegisterPropertyChangedCallback(Image.SourceProperty, (_, _) => TakeOver(image))));
        TakeOver(image);
    }

    private static void TakeOver(Image image)
    {
        if (image.Source is BitmapImage { UriSource: { } uri } bitmap
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && !s_ours.TryGetValue(bitmap, out _))
            Show(image, uri.AbsoluteUri);
    }

    // ---- Brushes (Border backgrounds: now playing, playlist mosaics, mix tiles, menu headers) ----

    /// <summary>An ImageBrush that gets the cover through the same loader.</summary>
    public static ImageBrush Brush(string url, Stretch stretch = Stretch.UniformToFill)
    {
        var brush = new ImageBrush { Stretch = stretch };
        // A brush that isn't drawn yet may have no DispatcherQueue; this is called on the UI thread.
        _ = LoadBrushAsync(brush, url, Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
        return brush;
    }

    private static async Task LoadBrushAsync(ImageBrush brush, string url, Microsoft.UI.Dispatching.DispatcherQueue? ui)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            brush.ImageSource = Uri.TryCreate(url, UriKind.Absolute, out uri) ? new BitmapImage(uri) : null;
            return;
        }
        var bytes = await GetBytesAsync(url);
        if (bytes == null)
            return;
        await RunOnUiAsync(ui ?? brush.DispatcherQueue, async () =>
        {
            try
            {
                var bitmap = new BitmapImage();
                using (var stream = new MemoryStream(bytes))
                    await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                brush.ImageSource = bitmap;
            }
            catch
            {
                // not an image - the border keeps its background color
            }
        });
    }

    // ---- Loading ----

    private static void Show(Image image, string? url)
    {
        var wanted = s_wanted.GetValue(image, _ => new StrongBox<string?>());
        wanted.Value = url;
        image.Source = null;   // a recycled row doesn't keep showing the previous song's cover
        if (string.IsNullOrEmpty(url))
            return;
        _ = LoadAsync(image, wanted, url);
    }

    private static async Task LoadAsync(Image image, StrongBox<string?> wanted, string url)
    {
        var bytes = await GetBytesAsync(url);
        if (bytes == null)
            return;
        await RunOnUiAsync(image.DispatcherQueue, async () =>
        {
            if (wanted.Value != url)
                return;   // the row was reused for another song meanwhile
            try
            {
                var bitmap = new BitmapImage();
                s_ours.AddOrUpdate(bitmap, url);
                using (var stream = new MemoryStream(bytes))
                    await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                if (wanted.Value == url)
                    image.Source = bitmap;
            }
            catch
            {
                // not an image - leaves the placeholder, like a failed load did
            }
        });
    }

    private static Task RunOnUiAsync(Microsoft.UI.Dispatching.DispatcherQueue? queue, Func<Task> work)
    {
        if (queue == null || queue.HasThreadAccess)
            return work();
        var done = new TaskCompletionSource();
        if (!queue.TryEnqueue(async () =>
            {
                try { await work(); }
                finally { done.TrySetResult(); }
            }))
            done.TrySetResult();
        return done.Task;
    }

    private static Task<byte[]?> GetBytesAsync(string url)
    {
        lock (s_lock)
        {
            if (s_cache.TryGetValue(url, out var node))
            {
                s_order.Remove(node);
                s_order.AddFirst(node);
                return Task.FromResult<byte[]?>(node.Value.Bytes);
            }
            if (s_pending.TryGetValue(url, out var pending))
                return pending;
            var task = Task.Run(() => DownloadAsync(url));
            s_pending[url] = task;
            return task;
        }
    }

    private static async Task<byte[]?> DownloadAsync(string url)
    {
        try
        {
            for (var attempt = 1; attempt <= MaxTries; attempt++)
            {
                await Gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    var bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false);
                    if (bytes.Length > 0)
                    {
                        Remember(url, bytes);
                        return bytes;
                    }
                }
                catch (HttpRequestException ex) when (ex.StatusCode is { } status && (int)status is >= 400 and < 500 and not 429)
                {
                    return null;   // the server says no (gone, not allowed) - trying again won't help
                }
                catch
                {
                    // timeout, dropped connection, 5xx, 429: try again after a pause
                }
                finally
                {
                    Gate.Release();
                }
                await Task.Delay(700 * attempt).ConfigureAwait(false);
            }
            return null;
        }
        finally
        {
            lock (s_lock)
                s_pending.Remove(url);
        }
    }

    private static void Remember(string url, byte[] bytes)
    {
        lock (s_lock)
        {
            if (s_cache.ContainsKey(url))
                return;
            s_cache[url] = s_order.AddFirst((url, bytes));
            s_cachedBytes += bytes.Length;
            while (s_cachedBytes > CacheBytes && s_order.Last is { } oldest)
            {
                s_order.RemoveLast();
                s_cache.Remove(oldest.Value.Url);
                s_cachedBytes -= oldest.Value.Bytes.Length;
            }
        }
    }
}
