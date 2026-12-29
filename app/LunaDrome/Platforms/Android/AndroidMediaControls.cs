using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Support.V4.Media;
using Android.Support.V4.Media.Session;
using LunaDrome.Core.Models;
using AndroidX.Core.App;
using MediaStyle = AndroidX.Media.App.NotificationCompat.MediaStyle;

namespace LunaDrome.Services;

/// <summary>
/// Android's media session (#26): the notification + lock-screen controls, headset/Bluetooth
/// buttons and Android Auto all talk to this one MediaSessionCompat. LunaMediaService hands its
/// token to Android Auto and keeps the app alive as a foreground service while music plays.
/// Called on the UI thread (the Android main looper), like the session callbacks.
/// </summary>
public sealed class AndroidMediaControls : IMediaControls
{
    private const string ChannelId = "playback";
    private const string ShuffleAction = "lunadrome.SHUFFLE";
    private const string FavoriteAction = "lunadrome.FAVORITE";
    internal const int NotificationId = 1;

    private static AndroidMediaControls? s_instance;
    private static readonly HttpClient s_http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly Context _context;
    private Song? _song;
    private Bitmap? _art;
    private bool? _playing;
    private bool _canPrevious, _canNext, _shuffled;
    private TimeSpan _position, _duration;
    private DateTime _positionReportedAt;

    public event Action<MediaCommand>? CommandReceived;

    internal MediaSessionCompat Session { get; }
    internal bool HasTrack => _song != null && _playing != null;
    internal bool IsPlaying => _playing == true;

    /// <summary>The session the service hands out, or null when the app UI never started.</summary>
    internal static AndroidMediaControls? Current => s_instance;

    private AndroidMediaControls(Context context)
    {
        _context = context;
        Session = new MediaSessionCompat(context, "LunaDrome");
        Session.SetCallback(new SessionCallback(this));
        var launch = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!);
        if (launch != null)
            Session.SetSessionActivity(PendingIntent.GetActivity(context, 0, launch, PendingIntentFlags.Immutable));
        Session.Active = true;
        PublishState();
        // Unplugged from the car / car switched off: stop, don't carry on from the phone.
        CarConnection.Watch(() =>
        {
            if (AndroidAutoBridge.PlayFromMediaId != null)
                Raise(MediaCommand.Pause);
            else
                AutoPlayer.Pause();
        });
    }

    public static AndroidMediaControls Create()
    {
        s_instance ??= new AndroidMediaControls(Android.App.Application.Context);
        return s_instance;
    }

    public void SetTrack(Song? song, string? artUrl = null)
    {
        var changed = song?.Id != _song?.Id;
        _song = song;
        if (changed)
            _art = null;
        _duration = TimeSpan.FromSeconds(song?.DurationSeconds ?? 0);
        PublishMetadata();
        if (changed)
            PublishState();   // the heart is the new song's
        UpdateNotification();
        if (song != null && changed && !string.IsNullOrEmpty(artUrl))
            _ = LoadArtAsync(song.Id, artUrl);
    }

    public void SetPlaybackState(bool? playing)
    {
        // Also when unchanged: after taking over from AutoPlayer the state is already "playing",
        // but the focus was AutoPlayer's.
        if (AndroidAutoBridge.PlayFromMediaId != null)   // the page is playing, not AutoPlayer
            PageAudioFocus.Update(playing, Raise);
        if (_playing == playing)
            return;
        _playing = playing;
        PublishState();
        UpdateNotification();
    }

    public void SetCanGoPreviousNext(bool canGoPrevious, bool canGoNext)
    {
        if (_canPrevious == canGoPrevious && _canNext == canGoNext)
            return;
        _canPrevious = canGoPrevious;
        _canNext = canGoNext;
        PublishState();
    }

    public void SetPosition(TimeSpan position, TimeSpan duration)
    {
        if (duration > TimeSpan.Zero && Math.Abs((duration - _duration).TotalSeconds) > 1)
        {
            _duration = duration;
            PublishMetadata();
        }
        // The session extrapolates the position from the last state while playing, so only
        // republish when the real position drifted from that (a seek, a stall).
        var expected = _playing == true ? _position + (DateTime.UtcNow - _positionReportedAt) : _position;
        if (Math.Abs((position - expected).TotalSeconds) < 1.5)
            return;
        _position = position;
        PublishState();
    }

    public void SetShuffled(bool shuffled)
    {
        if (_shuffled == shuffled)
            return;
        _shuffled = shuffled;
        Session.SetShuffleMode(shuffled ? PlaybackStateCompat.ShuffleModeAll : PlaybackStateCompat.ShuffleModeNone);
        PublishState();
    }

    private void PublishMetadata()
    {
        if (_song == null)
        {
            Session.SetMetadata(null);
            return;
        }
        var builder = new MediaMetadataCompat.Builder()
            .PutString(MediaMetadataCompat.MetadataKeyMediaId, _song.Id)!
            .PutString(MediaMetadataCompat.MetadataKeyTitle, _song.Title)!
            .PutString(MediaMetadataCompat.MetadataKeyArtist, _song.ArtistName)!
            .PutString(MediaMetadataCompat.MetadataKeyAlbum, _song.AlbumName)!
            .PutString(MediaMetadataCompat.MetadataKeyAlbumArtist, string.IsNullOrEmpty(_song.AlbumArtistName) ? _song.ArtistName : _song.AlbumArtistName)!
            .PutLong(MediaMetadataCompat.MetadataKeyDuration, (long)_duration.TotalMilliseconds)!;
        if (_art != null)
            builder.PutBitmap(MediaMetadataCompat.MetadataKeyAlbumArt, _art);
        Session.SetMetadata(builder.Build());
    }

    private void PublishState()
    {
        long actions = PlaybackStateCompat.ActionPlay | PlaybackStateCompat.ActionPause | PlaybackStateCompat.ActionPlayPause
            | PlaybackStateCompat.ActionStop | PlaybackStateCompat.ActionSeekTo
            | PlaybackStateCompat.ActionPlayFromMediaId | PlaybackStateCompat.ActionPlayFromSearch
            | PlaybackStateCompat.ActionSetShuffleMode;
        if (_canPrevious)
            actions |= PlaybackStateCompat.ActionSkipToPrevious;
        if (_canNext)
            actions |= PlaybackStateCompat.ActionSkipToNext;

        int state = _playing switch
        {
            true => PlaybackStateCompat.StatePlaying,
            false => PlaybackStateCompat.StatePaused,
            null => PlaybackStateCompat.StateStopped,
        };
        _positionReportedAt = DateTime.UtcNow;
        Session.SetPlaybackState(new PlaybackStateCompat.Builder()
            .SetActions(actions)!
            // A heart (#42) and a shuffle switch on Android Auto's player screen. Shuffle only
            // mixes up what's left of the album/playlist that's playing (the whole library is
            // the Song mix tile in the browse tree).
            .AddCustomAction(new PlaybackStateCompat.CustomAction.Builder(FavoriteAction,
                _song?.IsFavorited == true ? "Remove from favorites" : "Add to favorites",
                _song?.IsFavorited == true ? Resource.Drawable.lunadrome_heart_filled : Resource.Drawable.lunadrome_heart).Build())!
            .AddCustomAction(new PlaybackStateCompat.CustomAction.Builder(ShuffleAction,
                _shuffled ? "Shuffle off" : "Shuffle on",
                _shuffled ? Resource.Drawable.lunadrome_shuffle_on : Resource.Drawable.lunadrome_shuffle).Build())!
            .SetState(state, (long)_position.TotalMilliseconds, _playing == true ? 1f : 0f)!
            .Build());
    }

    private async Task LoadArtAsync(string songId, string url)
    {
        try
        {
            var bytes = await s_http.GetByteArrayAsync(url);
            var bitmap = await BitmapFactory.DecodeByteArrayAsync(bytes, 0, bytes.Length);
            if (bitmap == null || _song?.Id != songId)
                return;
            _art = bitmap;
            PublishMetadata();
            UpdateNotification();
        }
        catch
        {
            // No art is fine - the controls work without it.
        }
    }

    // --- Notification (shown by LunaMediaService while there's something to play) ---

    private void UpdateNotification()
    {
        try
        {
            if (_song == null || _playing == null)
            {
                LunaMediaService.StopPlayback(_context);
                return;
            }
            LunaMediaService.ShowPlayback(_context, _playing == true);
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"media notification: {ex.Message}");
        }
    }

    internal Notification BuildNotification()
    {
        EnsureChannel();
        var playing = _playing == true;
        var builder = new NotificationCompat.Builder(_context, ChannelId)
            .SetSmallIcon(Resource.Mipmap.icon)!
            .SetContentTitle(_song?.Title ?? "LunaDrome")!
            .SetContentText(_song?.ArtistName ?? "")!
            .SetSubText(_song?.AlbumName ?? "")!
            .SetLargeIcon(_art)!
            .SetContentIntent(Session.Controller?.SessionActivity)!
            .SetDeleteIntent(ButtonIntent(PlaybackStateCompat.ActionStop))!
            .SetVisibility(NotificationCompat.VisibilityPublic)!
            .SetOnlyAlertOnce(true)!
            .SetOngoing(playing)!
            .AddAction(Resource.Drawable.lunadrome_previous, "Previous", ButtonIntent(PlaybackStateCompat.ActionSkipToPrevious))!
            .AddAction(playing ? Resource.Drawable.lunadrome_pause : Resource.Drawable.lunadrome_play,
                playing ? "Pause" : "Play", ButtonIntent(PlaybackStateCompat.ActionPlayPause))!
            .AddAction(Resource.Drawable.lunadrome_next, "Next", ButtonIntent(PlaybackStateCompat.ActionSkipToNext))!
            .SetStyle(new MediaStyle()
                .SetMediaSession(Session.SessionToken)!
                .SetShowActionsInCompactView(0, 1, 2))!;
        return builder.Build()!;
    }

    private PendingIntent? ButtonIntent(long action) =>
        AndroidX.Media.Session.MediaButtonReceiver.BuildMediaButtonPendingIntent(_context, action);

    private void EnsureChannel()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;
        var manager = (NotificationManager?)_context.GetSystemService(Context.NotificationService);
        if (manager?.GetNotificationChannel(ChannelId) != null)
            return;
        var channel = new NotificationChannel(ChannelId, "Playback", NotificationImportance.Low)
        {
            Description = "The song that's playing, with play/pause and skip",
        };
        channel.SetShowBadge(false);
        manager?.CreateNotificationChannel(channel);
    }

    public void Dispose()
    {
        // The session lives as long as the process: Android Auto and the notification keep
        // talking to it after the page is gone.
    }

    private void Raise(MediaCommand command) => CommandReceived?.Invoke(command);

    /// <summary>The playing song was (un)favorited: the heart on the car's screen follows.</summary>
    internal void RefreshFavorite() => PublishState();

    /// <summary>The page takes the audio focus (before the background player gives it up).</summary>
    internal void ClaimFocusForPage() => PageAudioFocus.Update(true, Raise);

    private sealed class SessionCallback : MediaSessionCompat.Callback
    {
        private readonly AndroidMediaControls _owner;

        public SessionCallback(AndroidMediaControls owner) => _owner = owner;

        // The page plays when it's running; otherwise (Android Auto started the app on its own)
        // AutoPlayer does.
        private static bool PageConnected => AndroidAutoBridge.PlayFromMediaId != null;

        public override void OnPlay() => Command(MediaCommand.Play, AutoPlayer.Play);
        public override void OnPause() => Command(MediaCommand.Pause, AutoPlayer.Pause);
        public override void OnStop() => Command(MediaCommand.Pause, AutoPlayer.Pause);
        public override void OnSkipToNext() => Command(MediaCommand.Next, AutoPlayer.Next);
        public override void OnSkipToPrevious() => Command(MediaCommand.Previous, AutoPlayer.Previous);

        private void Command(MediaCommand command, Action withoutPage)
        {
            AndroidLog.Write($"media session: {command} -> {(PageConnected ? "app" : "background player")}");
            if (PageConnected)
                _owner.Raise(command);
            else
                withoutPage();
        }

        public override void OnSeekTo(long pos)
        {
            var position = TimeSpan.FromMilliseconds(pos);
            if (PageConnected)
                AndroidAutoBridge.Seek?.Invoke(position);
            else
                AutoPlayer.SeekTo(position);
        }

        public override void OnPlayFromMediaId(string? mediaId, Bundle? extras)
        {
            if (string.IsNullOrEmpty(mediaId))
                return;
            AndroidLog.Write($"media session: play {mediaId} -> {(PageConnected ? "app" : "background player")}");
            if (PageConnected)
                AndroidAutoBridge.PlayFromMediaId?.Invoke(mediaId);
            else
                AutoPlayer.PlayFromMediaId(mediaId);
        }

        public override void OnCustomAction(string? action, Bundle? extras)
        {
            if (action == ShuffleAction)
                Command(MediaCommand.ToggleShuffle, AutoPlayer.ToggleShuffle);
            else if (action == FavoriteAction)
                Command(MediaCommand.ToggleFavorite, AutoPlayer.ToggleFavorite);
        }

        // "Shuffle on/off" from the Assistant or another controller: the same switch.
        public override void OnSetShuffleMode(int shuffleMode)
        {
            if ((shuffleMode != PlaybackStateCompat.ShuffleModeNone) != _owner._shuffled)
                Command(MediaCommand.ToggleShuffle, AutoPlayer.ToggleShuffle);
        }

        public override void OnPlayFromSearch(string? query, Bundle? extras)
        {
            if (PageConnected)
                AndroidAutoBridge.PlayFromSearch?.Invoke(query ?? "");
            else
                AutoPlayer.PlayFromSearch(query ?? "");
        }
    }
}

/// <summary>A row in Android Auto's browse tree.</summary>
/// <param name="Group">Rows in a row with the same group get a heading over them (a shelf).</param>
/// <param name="Style">1 = list row, 2 = grid tile (null: the car's default for the kind).</param>
public sealed record BrowseItem(string MediaId, string Title, string? Subtitle, string? ArtUrl, bool Browsable, bool Playable,
    string? Group = null, int? Style = null);

/// <summary>
/// What the Android side needs from the page: ways to start playback. MainPage fills these in
/// (Platforms/Android/MainPage.Android.cs) once it's logged in; until then AutoPlayer plays.
/// </summary>
public static class AndroidAutoBridge
{
    public static Action<string>? PlayFromMediaId;
    public static Action<string>? PlayFromSearch;
    public static Action<TimeSpan>? Seek;
}
