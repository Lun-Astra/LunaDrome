using Android.Content;
using Android.Media;
using Android.OS;
using LunaDrome.Core.Models;
using LunaDrome.Core.Services;
using AndroidPlayer = Android.Media.MediaPlayer;

namespace LunaDrome.Services;

/// <summary>
/// Plays music for Android Auto while the app's page isn't running (the car started LunaDrome
/// on its own, the phone stays in a pocket). A plain queue on Android's MediaPlayer, driven by
/// the media session. When the app is opened later, the page takes the queue over
/// (<see cref="TakeOver"/>). Everything runs on the main looper, like the session callbacks.
/// </summary>
internal sealed class AutoPlayer : Java.Lang.Object, AndroidPlayer.IOnPreparedListener,
    AndroidPlayer.IOnCompletionListener, AndroidPlayer.IOnErrorListener, AudioManager.IOnAudioFocusChangeListener
{
    private static readonly Handler s_main = new(Looper.MainLooper!);
    private static AutoPlayer? s_current;
    // After a take-over: still playing until the page's player is (#42), see FinishTakeOver.
    private static AutoPlayer? s_handingOver;

    private readonly Context _context = Android.App.Application.Context;
    private readonly AudioManager? _audio;
    private AudioFocusRequestClass? _focusRequest;
    private NavidromeClient? _client;
    private AndroidPlayer? _player;
    private List<Song> _songs = new();
    private int _index = -1;
    // Shuffle on: _songs has what's after the current song in random order and this is the
    // album/playlist order to go back to. Static: it stays on for the next thing played.
    private static bool s_shuffled;
    private List<Song>? _unshuffled;
    private bool _prepared, _playWhenReady, _resumeOnFocusGain, _ticking, _handedOver;
    private int _failuresInARow;
    private TimeSpan _startAt;
    private DateTime _lastSave;

    private AutoPlayer()
    {
        _audio = (AudioManager?)_context.GetSystemService(Context.AudioService);
        // The car or headphones went away: pause, like any music app (the page's player does
        // this itself).
        _context.RegisterReceiver(new NoisyReceiver(), new IntentFilter(AudioManager.ActionAudioBecomingNoisy));
    }

    private sealed class NoisyReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (s_current is { _playWhenReady: true } player && !player._handedOver)
            {
                AndroidLog.Write("background player: audio output went away - pausing");
                player.PauseInternal();
            }
        }
    }

    /// <summary>The player, while it has something loaded.</summary>
    public static bool IsActive => s_current?._index >= 0;

    private static AutoPlayer Current => s_current ??= new AutoPlayer();
    private static AndroidMediaControls Controls => AndroidMediaControls.Create();

    public static void Post(Action action) => s_main.Post(action);

    // --- Session commands (from AndroidMediaControls while the page isn't connected) ---

    public static void Play()
    {
        var player = Current;
        if (player._index >= 0)
            player.Resume();
        else
            _ = player.RestoreSavedQueueAsync();
    }

    public static void Pause() => s_current?.PauseInternal();
    public static void Next() => s_current?.Skip(+1);
    public static void Previous() => s_current?.Skip(-1);
    public static void SeekTo(TimeSpan position) => s_current?.Seek(position);

    /// <summary>The heart on Android Auto's player (#42).</summary>
    public static async void ToggleFavorite()
    {
        if (s_current is not { _index: >= 0 } player || player._client is not { } client)
            return;
        var song = player._songs[player._index];
        try
        {
            if (song.IsFavorited)
                await client.UnstarSongAsync(song.Id);
            else
                await client.StarSongAsync(song.Id);
            song.IsFavorited = !song.IsFavorited;
            Post(() => Controls.RefreshFavorite());
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"auto player favorite: {ex.Message}");
        }
    }

    /// <summary>Shuffle on: what's left of the album/playlist after the playing song gets mixed up
    /// (never the songs already played, never the whole library). Off: back to the list order.</summary>
    public static void ToggleShuffle()
    {
        s_shuffled = !s_shuffled;
        AndroidLog.Write($"background player: shuffle {(s_shuffled ? "on" : "off")}");
        if (s_current is { _index: >= 0 } player)
        {
            var song = player._songs[player._index];
            if (s_shuffled)
            {
                player._unshuffled = player._songs.ToList();
                var upcoming = player._songs.Skip(player._index + 1).ToArray();
                Random.Shared.Shuffle(upcoming);
                player._songs = player._songs.Take(player._index + 1).Concat(upcoming).ToList();
            }
            else if (player._unshuffled != null)
            {
                player._songs = player._unshuffled;
                player._unshuffled = null;
                player._index = Math.Max(0, player._songs.IndexOf(song));
            }
            Controls.SetCanGoPreviousNext(true, player._index < player._songs.Count - 1);
            player.SaveQueue();
        }
        Controls.SetShuffled(s_shuffled);
    }

    public static async void PlayFromMediaId(string mediaId)
    {
        var target = await AutoLibrary.ResolveAsync(mediaId);
        if (target is { } t)
            Post(() => Current.Start(t.Songs, t.Index, TimeSpan.Zero, play: true));
    }

    public static async void PlayFromSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query) && s_current?._index >= 0)
        {
            Post(() => s_current?.Resume());
            return;
        }
        var songs = await AutoLibrary.SearchAsync(query);
        if (songs.Count > 0)
            Post(() => Current.Start(songs, 0, TimeSpan.Zero, play: true));
    }

    /// <summary>Hands this player's queue to the page (null when nothing's loaded).
    /// <paramref name="claimFocus"/> takes the audio focus for the page first, so there's no moment
    /// without it - Android Auto may switch the car away from LunaDrome in that gap. A playing
    /// player keeps playing until the page's player has started (<see cref="FinishTakeOver"/>):
    /// stopping it right away left the car silent for the seconds the page needed to load the
    /// song (#42).</summary>
    public static (List<Song> Songs, int Index, TimeSpan Position, bool Playing, bool Shuffled, List<Song>? Unshuffled)? TakeOver(Action? claimFocus = null)
    {
        var player = s_current;
        if (player == null || player._index < 0)
            return null;
        var state = (player._songs, player._index, player.Position, player._playWhenReady, s_shuffled, player._unshuffled);
        AndroidLog.Write($"the app takes over from the background player: {player._songs[player._index].Title} at {state.Position:m\\:ss}, playing={state._playWhenReady}");
        player._handedOver = true;   // the focus loss that follows is the page, not a pause
        claimFocus?.Invoke();
        player.SaveQueue();
        s_current = null;            // the page owns the session now; this one only plays on
        if (state._playWhenReady && player._prepared && player._player?.IsPlaying == true)
        {
            s_handingOver = player;
            // Never two players for long, also when the page's never starts.
            s_main.PostDelayed(() => FinishTakeOver(), 15_000);
        }
        else
            player.Stop();
        return state;
    }

    /// <summary>Where the player that's handing over is now, so the page's player can start
    /// at the same spot (null when none is playing).</summary>
    public static TimeSpan? HandOverPosition => s_handingOver?.Position;

    /// <summary>The page's player plays: stop the one that kept the music going.</summary>
    public static void FinishTakeOver()
    {
        var player = s_handingOver;
        if (player == null)
            return;
        s_handingOver = null;
        AndroidLog.Write($"background player: handed over at {player.Position:m\\:ss}");
        player.Stop();
    }

    private void Stop()
    {
        Release();
        AbandonFocus();
        _index = -1;
    }

    // --- Playback ---

    private TimeSpan Position
    {
        get
        {
            try { return _prepared && _player != null ? TimeSpan.FromMilliseconds(_player.CurrentPosition) : _startAt; }
            catch { return _startAt; }
        }
    }

    // "Play" with nothing loaded: pick up the queue the app saved (the same one it resumes).
    private async Task RestoreSavedQueueAsync()
    {
        var client = await AutoLibrary.GetClientAsync();
        var state = QueueStateService.Load();
        if (client != null && state is { Songs.Count: > 0 }
            && string.Equals(state.ServerUrl, client.ServerUrl, StringComparison.OrdinalIgnoreCase)
            && state.Username == client.Username)
        {
            var index = Math.Clamp(state.CurrentIndex, 0, state.Songs.Count - 1);
            // The app's shuffle carries on in the car (already in shuffled order: not again).
            var unshuffled = state.Shuffled && state.UnshuffledOrder != null
                ? state.UnshuffledOrder.Where(i => i >= 0 && i < state.Songs.Count).Distinct().Select(i => state.Songs[i]).ToList()
                : null;
            Post(() =>
            {
                s_shuffled = state.Shuffled;
                Controls.SetShuffled(s_shuffled);
                Start(state.Songs, index, TimeSpan.FromSeconds(Math.Max(0, state.PositionSeconds)), play: true, unshuffled);
            });
        }
        else
        {
            PlayFromSearch(""); // nothing saved: a random album
        }
    }

    // A new album/playlist with shuffle on: its first pick plays first, the rest mixed up
    // (pass unshuffled when songs is already in shuffled order).
    private void Start(List<Song> songs, int index, TimeSpan startAt, bool play, List<Song>? unshuffled = null)
    {
        if (unshuffled != null)
            _unshuffled = unshuffled;
        else if (s_shuffled && index >= 0 && index < songs.Count)
        {
            _unshuffled = songs;
            var rest = songs.Where((_, i) => i != index).ToArray();
            Random.Shared.Shuffle(rest);
            songs = new List<Song> { songs[index] }.Concat(rest).ToList();
            index = 0;
        }
        else
            _unshuffled = null;
        _songs = songs;
        _failuresInARow = 0;
        Load(index, startAt, play);
    }

    private async void Load(int index, TimeSpan startAt, bool play)
    {
        if (index < 0 || index >= _songs.Count)
            return;
        var client = await AutoLibrary.GetClientAsync();
        if (client != null)
            Post(() => LoadWith(client, index, startAt, play));
    }

    private void LoadWith(NavidromeClient client, int index, TimeSpan startAt, bool play)
    {
        if (s_current != this || index < 0 || index >= _songs.Count)
            return;
        _client = client;
        Release();
        _index = index;
        _startAt = startAt;
        _prepared = false;
        _playWhenReady = play;
        var song = _songs[index];
        AndroidLog.Write($"auto player: {song.Title} ({index + 1}/{_songs.Count}), play={play}");

        Controls.SetTrack(song, _client.GetCoverArtUrl(song.AlbumId, 480));
        Controls.SetCanGoPreviousNext(true, index < _songs.Count - 1);
        Controls.SetPlaybackState(play);
        Controls.SetPosition(startAt, TimeSpan.FromSeconds(song.DurationSeconds));

        try
        {
            _player = new AndroidPlayer();
            _player.SetAudioAttributes(new AudioAttributes.Builder()
                .SetUsage(AudioUsageKind.Media)!
                .SetContentType(AudioContentType.Music)!
                .Build()!);
            _player.SetWakeMode(_context, WakeLockFlags.Partial);
            _player.SetOnPreparedListener(this);
            _player.SetOnCompletionListener(this);
            _player.SetOnErrorListener(this);
            _player.SetDataSource(_client.GetStreamUrl(song.Id));
            _player.PrepareAsync();
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"auto player load: {ex.Message}");
            Failed();
        }
        SaveQueue();
    }

    public void OnPrepared(AndroidPlayer? mp)
    {
        if (mp != _player)
            return;
        _prepared = true;
        _failuresInARow = 0;
        if (_startAt > TimeSpan.Zero)
            mp!.SeekTo((int)_startAt.TotalMilliseconds);
        if (_playWhenReady)
            Resume();
        var song = _songs[_index];
        _ = ScrobbleAsync(song.Id);
    }

    public void OnCompletion(AndroidPlayer? mp)
    {
        if (mp != _player)
            return;
        if (_handedOver)
        {
            FinishTakeOver();
            return;
        }
        if (_index < _songs.Count - 1)
            Load(_index + 1, TimeSpan.Zero, play: true);
        else
        {
            _playWhenReady = false;
            _startAt = TimeSpan.Zero;
            Release();
            Controls.SetPlaybackState(false);
            AbandonFocus();
        }
    }

    public bool OnError(AndroidPlayer? mp, MediaError what, int extra)
    {
        if (mp == _player && _handedOver)
            FinishTakeOver();
        else if (mp == _player)
        {
            AndroidLog.Write($"auto player error {what} {extra}");
            Failed();
        }
        return true;
    }

    // A song that won't play: the next one, but stop after a few in a row (offline).
    private void Failed()
    {
        Release();
        if (++_failuresInARow < 3 && _index < _songs.Count - 1)
            Load(_index + 1, TimeSpan.Zero, _playWhenReady);
        else
        {
            _playWhenReady = false;
            Controls.SetPlaybackState(false);
        }
    }

    private void Resume()
    {
        if (_index < 0)
            return;
        _playWhenReady = true;
        if (_player == null)
        {
            Load(_index, _startAt, play: true);
            return;
        }
        if (!RequestFocus())
            return;
        if (_prepared)
        {
            _player.Start();
            Controls.SetPosition(Position, TimeSpan.FromSeconds(_songs[_index].DurationSeconds));
            StartTicking();
        }
        Controls.SetPlaybackState(true);
    }

    private void PauseInternal()
    {
        _playWhenReady = false;
        _resumeOnFocusGain = false;
        if (_prepared && _player?.IsPlaying == true)
            _player.Pause();
        _startAt = Position;
        Controls.SetPlaybackState(false);
        Controls.SetPosition(_startAt, TimeSpan.FromSeconds(_songs.ElementAtOrDefault(_index)?.DurationSeconds ?? 0));
        SaveQueue();
    }

    private void Skip(int direction)
    {
        if (_index < 0)
            return;
        // Previous within the first seconds goes back a song, later it restarts this one.
        if (direction < 0 && Position > TimeSpan.FromSeconds(3))
        {
            Seek(TimeSpan.Zero);
            return;
        }
        var target = _index + direction;
        if (target >= 0 && target < _songs.Count)
            Load(target, TimeSpan.Zero, play: true);
    }

    private void Seek(TimeSpan position)
    {
        if (_prepared && _player != null)
            _player.SeekTo((int)position.TotalMilliseconds);
        else
            _startAt = position;
        Controls.SetPosition(position, TimeSpan.FromSeconds(_songs.ElementAtOrDefault(_index)?.DurationSeconds ?? 0));
    }

    private void Release()
    {
        var player = _player;
        _player = null;
        _prepared = false;
        if (player == null)
            return;
        try
        {
            player.Reset();
            player.Release();
        }
        catch { }
    }

    // While playing: keep the car's position bar honest and save the queue now and then.
    private void StartTicking()
    {
        if (_ticking)
            return;
        _ticking = true;
        s_main.PostDelayed(Tick, 1000);
    }

    private void Tick()
    {
        if (s_current != this || !_prepared || _player?.IsPlaying != true)
        {
            _ticking = false;
            return;
        }
        Controls.SetPosition(Position, TimeSpan.FromSeconds(_songs[_index].DurationSeconds));
        if (DateTime.UtcNow - _lastSave > TimeSpan.FromSeconds(15))
            SaveQueue();
        s_main.PostDelayed(Tick, 1000);
    }

    // The queue the app resumes on its next start, so it carries on where the car stopped.
    private void SaveQueue()
    {
        if (_client == null || _index < 0)
            return;
        _lastSave = DateTime.UtcNow;
        try
        {
            QueueStateService.SaveInBackground(new QueueState
            {
                ServerUrl = _client.ServerUrl,
                Username = _client.Username,
                Songs = _songs,
                CurrentIndex = _index,
                PositionSeconds = Position.TotalSeconds,
                Shuffled = s_shuffled,
                UnshuffledOrder = _unshuffled?.Select(s => _songs.IndexOf(s)).Where(i => i >= 0).ToList(),
            }, ex => AndroidLog.Write($"auto player save: {ex.Message}"));
        }
        catch { }
    }

    private async Task ScrobbleAsync(string songId)
    {
        try { if (_client != null) await _client.ScrobbleAsync(songId); }
        catch { /* best-effort */ }
    }

    // --- Audio focus: pause for calls and navigation prompts, like any music app ---

    private bool RequestFocus()
    {
        if (_audio == null)
            return true;
        AudioFocusRequest result;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            _focusRequest ??= new AudioFocusRequestClass.Builder(AudioFocus.Gain)
                .SetAudioAttributes(new AudioAttributes.Builder().SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!)!
                .SetOnAudioFocusChangeListener(this)!
                .Build();
            result = _audio.RequestAudioFocus(_focusRequest!);
        }
        else
        {
#pragma warning disable CA1422, CS0618 // the pre-Android 8 API
            result = _audio.RequestAudioFocus(this, Android.Media.Stream.Music, AudioFocus.Gain);
#pragma warning restore CA1422, CS0618
        }
        return result == AudioFocusRequest.Granted;
    }

    private void AbandonFocus()
    {
        if (_audio == null)
            return;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            if (_focusRequest != null)
                _audio.AbandonAudioFocusRequest(_focusRequest);
        }
        else
        {
#pragma warning disable CA1422, CS0618
            _audio.AbandonAudioFocus(this);
#pragma warning restore CA1422, CS0618
        }
    }

    public void OnAudioFocusChange(AudioFocus focusChange)
    {
        AndroidLog.Write($"background player: audio focus {focusChange}{(_handedOver ? " (handed over, ignored)" : "")}");
        if (_handedOver)
            return;
        switch (focusChange)
        {
            case AudioFocus.Gain:
                _player?.SetVolume(1f, 1f);
                if (_resumeOnFocusGain)
                {
                    _resumeOnFocusGain = false;
                    Resume();
                }
                break;
            case AudioFocus.LossTransientCanDuck:
                _player?.SetVolume(0.2f, 0.2f);
                break;
            case AudioFocus.LossTransient:
                var wasPlaying = _playWhenReady;
                PauseInternal();
                _resumeOnFocusGain = wasPlaying;
                break;
            case AudioFocus.Loss:
                PauseInternal();
                break;
        }
    }
}
