using LunaDrome.Controls;
using LunaDrome.Core.Models;
using LunaDrome.Services;

namespace LunaDrome;

// Android Auto (#26): what the car's play/search/seek requests do while the app runs. The browse
// tree is in AutoLibrary (it also works without the app), the media ids are explained there.
public sealed partial class MainPage
{
    // Android's back button / gesture: one step back (player, menu, queue, previous page). With
    // nothing left it sends the app to the background like the home button, so playback keeps
    // going, instead of closing it.
    private void ConnectBackButton()
    {
        Droid.MainActivity.MenuOpen = () => XamlRoot != null && VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Count > 0;
        Droid.MainActivity.CloseMenus = () => DispatcherQueue.TryEnqueue(() =>
        {
            if (XamlRoot != null)
                foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot))
                    popup.IsOpen = false;
        });
        Windows.UI.Core.SystemNavigationManager.GetForCurrentView().BackRequested += (_, e) =>
        {
            e.Handled = true;
            Controls.SwipeToQueue.Trace("BACK");
            if (!HandleBack())
                (Uno.UI.ContextHelper.Current as Android.App.Activity)?.MoveTaskToBack(true);
        };
    }

    // Called when the media controls are set up and again after login; only a logged-in page
    // takes over from AutoPlayer.
    private void ConnectAndroidAuto()
    {
        if (!_client.IsAuthenticated)
            return;
        AutoLibrary.PageClient = _client;
        AndroidAutoBridge.PlayFromMediaId = id => DispatcherQueue.TryEnqueue(async () => await PlayFromAutoAsync(id));
        AndroidAutoBridge.PlayFromSearch = query => DispatcherQueue.TryEnqueue(async () => await PlayFromAutoSearchAsync(query));
        AndroidAutoBridge.Seek = position => DispatcherQueue.TryEnqueue(() => SeekFromAuto(position));
        TakeOverFromAutoPlayer();
    }

    // Android Auto started LunaDrome without the app and has been playing on its own: carry on
    // with that queue, at the same spot, in the app (before the saved queue is restored).
    // Settings > About: the playback log as text, to any app (mail, chat) - for car problems that
    // only show on a real phone.
    private void ShareLogAndroid()
    {
        var send = new Android.Content.Intent(Android.Content.Intent.ActionSend)
            .SetType("text/plain")!
            .PutExtra(Android.Content.Intent.ExtraSubject, $"LunaDrome {UpdateChecker.CurrentVersion} playback log")!
            .PutExtra(Android.Content.Intent.ExtraText, PlaybackLog.ReadRecent(100_000))!;
        var chooser = Android.Content.Intent.CreateChooser(send, "Share playback log")!
            .AddFlags(Android.Content.ActivityFlags.NewTask)!;
        Android.App.Application.Context.StartActivity(chooser);
    }

    private void TakeOverFromAutoPlayer()
    {
        if (AutoPlayer.TakeOver(() => AndroidMediaControls.Current?.ClaimFocusForPage()) is not { } handover)
            return;
        var entries = handover.Songs.Select(s => new QueueEntry(s)).ToList();
        PopulateSongArt(handover.Songs);
        // Shuffle stays as it was in the car (the Song objects are the same ones).
        _isShuffled = handover.Shuffled;
        UpdateShuffleIcon();
        if (_isShuffled && handover.Unshuffled != null)
        {
            var bySong = new Dictionary<Song, QueueEntry>(ReferenceEqualityComparer.Instance);
            foreach (var q in entries)
                bySong.TryAdd(q.Song, q);
            _unshuffledOrder = handover.Unshuffled.Where(bySong.ContainsKey).Select(s => bySong[s]).ToList();
        }
        else
            _unshuffledOrder = null;
        ReplaceQueue(entries);
        var entry = entries[Math.Clamp(handover.Index, 0, entries.Count - 1)];
        if (handover.Playing)
        {
            // The background player keeps playing while this one loads (#42).
            _autoHandoverSongId = entry.Song.Id;
            PlayEntry(entry, handover.Position);
            return;
        }
        SetCurrent(entry);
        SetPlaying(false);
        _pendingSeek = handover.Position;
        ProgressSlider.Maximum = Math.Max(1, entry.Song.DurationSeconds);
        ProgressSlider.Value = Math.Min(_pendingSeek.TotalSeconds, ProgressSlider.Maximum);
        ElapsedText.Text = FormatTime(_pendingSeek);
        DurationText.Text = FormatTime(TimeSpan.FromSeconds(entry.Song.DurationSeconds));
    }

    private string? _autoHandoverSongId;

    // The handed-over song is loaded: start where the background player is by now (it kept
    // playing during the load), a moment ahead for the seek itself.
    private void CatchUpWithAutoPlayer()
    {
        if (_autoHandoverSongId == null)
            return;
        if (_loadedEntry?.Song.Id == _autoHandoverSongId && AutoPlayer.HandOverPosition is { } position)
            _pendingSeek = position + TimeSpan.FromMilliseconds(150);
        _autoHandoverSongId = null;
    }

    private async Task PlayFromAutoAsync(string mediaId)
    {
        try
        {
            if (await AutoLibrary.ResolveAsync(mediaId) is { } target)
                PlayQueueFrom(target.Songs, target.Index);
        }
        catch (Exception ex)
        {
            Log($"android auto play {mediaId}: {ex.Message}");
        }
    }

    // "Hey Google, play <query> on LunaDrome". An empty query means "just play something".
    private async Task PlayFromAutoSearchAsync(string query)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(query) && _current != null)
            {
                Play();
                return;
            }
            var songs = await AutoLibrary.SearchAsync(query);
            if (songs.Count > 0)
                PlayQueueFrom(songs, 0);
        }
        catch (Exception ex)
        {
            Log($"android auto search '{query}': {ex.Message}");
        }
    }

    private void SeekFromAuto(TimeSpan position)
    {
        if (JamOwnsPlayback || _current == null)
            return;
        if (_loadedEntry != _current)
        {
            _pendingSeek = position;
            return;
        }
        _player.PlaybackSession.Position = position;
    }
}
