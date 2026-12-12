using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;
using Android.Runtime;
using Android.Support.V4.Media;
using AndroidX.Core.Content;
using AndroidX.Media;

namespace LunaDrome.Services;

/// <summary>
/// The media browser service Android Auto connects to (#26): it browses the library through
/// AndroidAutoBridge and controls playback through AndroidMediaControls' session. While a song
/// plays it also runs as a foreground service with the media notification, so Android doesn't
/// kill the app in the background.
/// </summary>
[Service(Exported = true, Label = "LunaDrome", ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
[IntentFilter(new[] { "android.media.browse.MediaBrowserService" })]
[IntentFilter(new[] { "android.intent.action.MEDIA_BUTTON" })]
public class LunaMediaService : MediaBrowserServiceCompat
{
    private const string RootId = "root";
    private const string ActionShow = "lunadrome.SHOW_PLAYBACK";
    private const string ExtraPlaying = "playing";

    private static LunaMediaService? s_running;
    private bool _foreground;

    // #43: with the screen off, the phone could fall asleep in the gap between two songs (no
    // audio playing, the next stream not open yet) and only woke up a minute or more later, or
    // when a button was pressed. So the CPU and Wi-Fi stay awake while music plays, and for a
    // while after it stops, which covers that gap.
    private static readonly TimeSpan AwakeAfterStop = TimeSpan.FromSeconds(30);
    private PowerManager.WakeLock? _wakeLock;
    private WifiManager.WifiLock? _wifiLock;
    private readonly Handler _handler = new(Looper.MainLooper!);
    private Java.Lang.IRunnable? _releaseAwake;

    /// <summary>Music is playing (the service is in the foreground).</summary>
    public static bool IsPlaying => s_running?._foreground == true;

    public LunaMediaService() { }
    protected LunaMediaService(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }

    /// <summary>Shows/updates the media notification; foreground while playing.</summary>
    internal static void ShowPlayback(Context context, bool playing)
    {
        if (s_running != null)
        {
            s_running.UpdateForeground(playing);
            return;
        }
        if (!playing)
            return; // nothing to keep alive; the service starts on the next Play
        var intent = new Intent(context, typeof(LunaMediaService)).SetAction(ActionShow)!.PutExtra(ExtraPlaying, true);
        ContextCompat.StartForegroundService(context, intent);
    }

    internal static void StopPlayback(Context context)
    {
        s_running?.UpdateForeground(null);
    }

    public override void OnCreate()
    {
        base.OnCreate();
        s_running = this;
        // Android Auto can start the service before the app UI; the session exists either way.
        SessionToken = AndroidMediaControls.Create().Session.SessionToken;
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var controls = AndroidMediaControls.Create();
        // Headset / notification buttons arrive here via MediaButtonReceiver.
        AndroidX.Media.Session.MediaButtonReceiver.HandleIntent(controls.Session, intent);

        // Started with startForegroundService (ours or MediaButtonReceiver's), so Android wants
        // StartForeground within seconds even if we're about to drop it again.
        if (intent?.Action == ActionShow || !_foreground)
        {
            StartForegroundCompat(controls.BuildNotification());
            _foreground = true;
            UpdateForeground(controls.HasTrack ? controls.IsPlaying : (bool?)null);
        }
        return StartCommandResult.NotSticky;
    }

    private void StartForegroundCompat(Notification notification)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            StartForeground(AndroidMediaControls.NotificationId, notification, ForegroundService.TypeMediaPlayback);
        else
            StartForeground(AndroidMediaControls.NotificationId, notification);
    }

    // playing: true = foreground + ongoing notification, false = notification stays but can be
    // swiped away (and Android may stop the app), null = nothing loaded, notification removed.
    private void UpdateForeground(bool? playing)
    {
        var controls = AndroidMediaControls.Current;
        if (controls == null || playing == null)
        {
            if (_foreground || playing == null)
                StopForegroundCompat(removeNotification: true);
            _foreground = false;
            ReleaseAwakeSoon();
            return;
        }

        var notification = controls.BuildNotification();
        if (playing == true)
        {
            StartForegroundCompat(notification);
            _foreground = true;
            StayAwake();
        }
        else
        {
            if (_foreground)
                StopForegroundCompat(removeNotification: false);
            _foreground = false;
            ReleaseAwakeSoon();
            var manager = (NotificationManager?)GetSystemService(NotificationService);
            manager?.Notify(AndroidMediaControls.NotificationId, notification);
        }
    }

    private void StayAwake()
    {
        if (_releaseAwake != null)
        {
            _handler.RemoveCallbacks(_releaseAwake);
            _releaseAwake = null;
        }
        try
        {
            _wakeLock ??= ((PowerManager?)GetSystemService(PowerService))?.NewWakeLock(WakeLockFlags.Partial, "LunaDrome:playback");
            if (_wakeLock is { IsHeld: false })
            {
                _wakeLock.SetReferenceCounted(false);
                _wakeLock.Acquire();
            }
#pragma warning disable CA1422, CS0618   // FullHighPerf is deprecated on Android 14 but still keeps Wi-Fi from dozing
            _wifiLock ??= ((WifiManager?)ApplicationContext?.GetSystemService(WifiService))?.CreateWifiLock(Android.Net.WifiMode.FullHighPerf, "LunaDrome:playback");
#pragma warning restore CA1422, CS0618
            if (_wifiLock is { IsHeld: false })
            {
                _wifiLock.SetReferenceCounted(false);
                _wifiLock.Acquire();
            }
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"keeping the phone awake: {ex.Message}");
        }
    }

    private void ReleaseAwakeSoon()
    {
        if (_releaseAwake != null || (_wakeLock?.IsHeld != true && _wifiLock?.IsHeld != true))
            return;
        _releaseAwake = new Java.Lang.Runnable(() =>
        {
            _releaseAwake = null;
            if (!_foreground)
                ReleaseAwake();
        });
        _handler.PostDelayed(_releaseAwake, (long)AwakeAfterStop.TotalMilliseconds);
    }

    private void ReleaseAwake()
    {
        try
        {
            if (_wakeLock?.IsHeld == true)
                _wakeLock.Release();
            if (_wifiLock?.IsHeld == true)
                _wifiLock.Release();
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"letting the phone sleep: {ex.Message}");
        }
    }

    private void StopForegroundCompat(bool removeNotification)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.N)
            StopForeground(removeNotification ? StopForegroundFlags.Remove : StopForegroundFlags.Detach);
        else
            StopForeground(removeNotification);
        if (removeNotification)
            ((NotificationManager?)GetSystemService(NotificationService))?.Cancel(AndroidMediaControls.NotificationId);
    }

    public override void OnTaskRemoved(Intent? rootIntent)
    {
        // Swiped out of recents while paused: nothing left to keep running for, and the
        // prebuffered tracks go too. (While playing, the music keeps going.)
        if (!_foreground)
        {
            LunaDrome.Services.TrackPrefetcher.DeleteCacheOnExit();
            StopSelf();
        }
        base.OnTaskRemoved(rootIntent);
    }

    public override void OnDestroy()
    {
        if (s_running == this)
            s_running = null;
        if (_releaseAwake != null)
            _handler.RemoveCallbacks(_releaseAwake);
        ReleaseAwake();
        base.OnDestroy();
    }

    public override BrowserRoot? OnGetRoot(string clientPackageName, int clientUid, Bundle? rootHints)
    {
        // Android Auto lays out the root's children as tabs when they're browsable.
        var extras = new Bundle();
        extras.PutBoolean("android.media.browse.CONTENT_STYLE_SUPPORTED", true);
        extras.PutInt("android.media.browse.CONTENT_STYLE_BROWSABLE_HINT", 2); // grid
        extras.PutInt("android.media.browse.CONTENT_STYLE_PLAYABLE_HINT", 1);  // list
        extras.PutBoolean("android.media.browse.SEARCH_SUPPORTED", true);      // the car's search screen
        return new BrowserRoot(RootId, extras);
    }

    public override void OnLoadChildren(string parentId, Result result)
    {
        result.Detach();
        _ = LoadChildrenAsync(parentId, result);
    }

    public override void OnSearch(string query, Bundle? extras, Result result)
    {
        result.Detach();
        _ = SearchAsync(query, result);
    }

    private static async Task SearchAsync(string query, Result result)
    {
        var items = new List<MediaBrowserCompat.MediaItem>();
        try
        {
            foreach (var item in await AutoLibrary.SearchItemsAsync(query))
                items.Add(Item(item));
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"auto search '{query}': {ex.Message}");
        }
        result.SendResult(new JavaList<MediaBrowserCompat.MediaItem>(items));
    }

    private static async Task LoadChildrenAsync(string parentId, Result result)
    {
        var items = new List<MediaBrowserCompat.MediaItem>();
        try
        {
            foreach (var item in await AutoLibrary.BrowseAsync(parentId == RootId ? "" : parentId))
                items.Add(Item(item));
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"browse {parentId}: {ex.Message}");
        }
        result.SendResult(new JavaList<MediaBrowserCompat.MediaItem>(items));
    }

    private static MediaBrowserCompat.MediaItem Item(BrowseItem item)
    {
        var description = new MediaDescriptionCompat.Builder()
            .SetMediaId(item.MediaId)!
            .SetTitle(item.Title)!
            .SetSubtitle(item.Subtitle)!;
        if (!string.IsNullOrEmpty(item.ArtUrl))
            description.SetIconUri(Android.Net.Uri.Parse(item.ArtUrl));
        if (item.Group != null || item.Style != null)
        {
            var extras = new Bundle();
            if (item.Group != null)
                extras.PutString("android.media.browse.CONTENT_STYLE_GROUP_TITLE_HINT", item.Group);
            if (item.Style is { } style)
                extras.PutInt("android.media.browse.CONTENT_STYLE_SINGLE_ITEM_HINT", style);
            description.SetExtras(extras);
        }
        int flags = (item.Browsable ? MediaBrowserCompat.MediaItem.FlagBrowsable : 0)
            | (item.Playable ? MediaBrowserCompat.MediaItem.FlagPlayable : 0);
        return new MediaBrowserCompat.MediaItem(description.Build()!, flags);
    }
}
