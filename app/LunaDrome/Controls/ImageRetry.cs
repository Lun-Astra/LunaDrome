using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LunaDrome.Controls;

/// <summary>
/// Loads every web cover (an Image whose Source is a BitmapImage with an http(s) UriSource)
/// through our own HttpClient instead of the image's built-in download: at most 6 at a time,
/// 4 tries with a growing pause, and the last ~32 MB of covers kept in memory. On Windows the
/// built-in download left a part of a list's covers empty (Last Played: 4 of 13), with no
/// ImageFailed to retry on, while the blurred backdrops - fetched with HttpClient - always
/// showed. The bound BitmapImage is filled from the bytes (SetSourceAsync), so a bound Source
/// keeps its binding and a recycled row simply starts a new load.
/// Applied to every Image by the implicit Image style in App.xaml.
/// </summary>
public static class ImageRetry
{
    private const int MaxTries = 4;
    private const long CacheBytes = 32L * 1024 * 1024;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly SemaphoreSlim Gate = new(6);
    private static readonly ConditionalWeakTable<BitmapImage, object> s_taken = new();
    private static readonly ConditionalWeakTable<Image, StrongBox<long>> s_callbacks = new();

    // LRU of downloaded covers by URL (song rows of one album share a URL, see PopulateSongArt).
    private static readonly Dictionary<string, LinkedListNode<(string Url, byte[] Bytes)>> s_cache = new();
    private static readonly LinkedList<(string Url, byte[] Bytes)> s_order = new();
    private static long s_cachedBytes;
    private static readonly Dictionary<string, Task<byte[]?>> s_pending = new();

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
        if (image.Source is not BitmapImage { UriSource: { } uri } bitmap
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || s_taken.TryGetValue(bitmap, out _))
            return;
        s_taken.Add(bitmap, uri);
        bitmap.UriSource = null;   // stops the built-in download; the bytes come from LoadAsync
        _ = LoadAsync(image, bitmap, uri.AbsoluteUri);
    }

    private static async Task LoadAsync(Image image, BitmapImage bitmap, string url)
    {
        var bytes = await GetBytesAsync(url);
        if (bytes == null || image.Source != bitmap)
            return;   // gave up, or the row was reused for another song meanwhile
        try
        {
            using var stream = new MemoryStream(bytes);
            await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
        }
        catch
        {
            // not an image - leaves the placeholder, like a failed load did
        }
    }

    // UI thread only (callers are), so the cache needs no lock.
    private static Task<byte[]?> GetBytesAsync(string url)
    {
        if (s_cache.TryGetValue(url, out var node))
        {
            s_order.Remove(node);
            s_order.AddFirst(node);
            return Task.FromResult<byte[]?>(node.Value.Bytes);
        }
        if (s_pending.TryGetValue(url, out var pending))
            return pending;
        var task = DownloadAsync(url);
        s_pending[url] = task;
        return task;
    }

    private static async Task<byte[]?> DownloadAsync(string url)
    {
        try
        {
            for (var attempt = 1; attempt <= MaxTries; attempt++)
            {
                await Gate.WaitAsync();
                try
                {
                    var bytes = await Http.GetByteArrayAsync(url);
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
                await Task.Delay(700 * attempt);
            }
            return null;
        }
        finally
        {
            s_pending.Remove(url);
        }
    }

    private static void Remember(string url, byte[] bytes)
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
