using LunaDrome.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace LunaDrome;

// Back navigation: the pages are swapped in place (HideAllPages + ShowPage), so there was no
// history and Android's back button closed the app. Every page switch now passes how to reopen
// that page, and HandleBack() walks back through overlays first, then the pages.
public sealed partial class MainPage
{
    private const int MaxBackHistory = 30;
    private readonly List<Action> _backHistory = new();
    private Action? _currentPageReopen;
    private bool _navigatingBack;

    /// <summary>Called by ShowPage: remembers how to get back to the page that was showing.</summary>
    private void RecordPage(Action? reopen)
    {
        if (reopen == null)
            return;
        if (!_navigatingBack && _currentPageReopen != null)
        {
            _backHistory.Add(_currentPageReopen);
            if (_backHistory.Count > MaxBackHistory)
                _backHistory.RemoveAt(0);
        }
        _currentPageReopen = reopen;
        UpdateBackButton();
    }

    // ----- #45: back on the desktop too (Android has its own back button) -----

    private bool _altDown;

    private void UpdateBackButton()
    {
        BackButton.IsEnabled = _backHistory.Count > 0;
        BackButton.Opacity = BackButton.IsEnabled ? 1 : 0.35;
    }

    private void ConnectDesktopBack()
    {
        if (OperatingSystem.IsAndroid())
        {
            BackButton.Visibility = Visibility.Collapsed;
            return;
        }
        // handledEventsToo: a list or button under the mouse shouldn't swallow the back button.
        PageRoot.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.GetCurrentPoint(PageRoot).Properties.IsXButton1Pressed)
            {
                DesktopBack();
                e.Handled = true;
            }
        }), true);
        // The window's own key events: those also arrive when nothing has the focus (after a click
        // on an album card, say), which the page's never do. The page's are the fallback.
        if (Windows.UI.Core.CoreWindow.GetForCurrentThread() is { } window)
        {
            window.KeyDown += (_, e) =>
            {
                if (e.VirtualKey == Windows.System.VirtualKey.Left && _altDown && !e.Handled)
                {
                    DesktopBack();
                    e.Handled = true;
                }
                else if (e.VirtualKey is Windows.System.VirtualKey.Menu or Windows.System.VirtualKey.LeftMenu or Windows.System.VirtualKey.RightMenu)
                    _altDown = true;
            };
            window.KeyUp += (_, e) =>
            {
                if (e.VirtualKey is Windows.System.VirtualKey.Menu or Windows.System.VirtualKey.LeftMenu or Windows.System.VirtualKey.RightMenu)
                    _altDown = false;
            };
            return;   // the page's events below would go back a second time
        }
        PageRoot.AddHandler(KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key is Windows.System.VirtualKey.Menu or Windows.System.VirtualKey.LeftMenu or Windows.System.VirtualKey.RightMenu)
                _altDown = true;
            else if (e.Key == Windows.System.VirtualKey.Left && _altDown)
            {
                DesktopBack();
                e.Handled = true;
            }
        }), true);
        PageRoot.AddHandler(KeyUpEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key is Windows.System.VirtualKey.Menu or Windows.System.VirtualKey.LeftMenu or Windows.System.VirtualKey.RightMenu)
                _altDown = false;
        }), true);
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) => DesktopBack();

    // Keys only reach the page through the focused element, and the page that had it may have just
    // been hidden: put the focus on the back button (or the gear once there's no more history),
    // so Alt+Left keeps working.
    private void DesktopBack()
    {
        HandleBack();
        if (XamlRoot != null && FocusManager.GetFocusedElement(XamlRoot) is not TextBox)
            _ = BackButton.IsEnabled ? BackButton.Focus(FocusState.Programmatic) : SettingsButton.Focus(FocusState.Programmatic);
    }

    // A nav item that's already checked doesn't raise Checked again, so uncheck it first.
    private static void Reselect(RadioButton nav)
    {
        nav.IsChecked = false;
        nav.IsChecked = true;
    }

    /// <summary>One step back. False when there's nothing left to go back to.</summary>
    private bool HandleBack()
    {
        // An open menu (flyout) closes first, like everywhere else on Android.
        if (XamlRoot != null)
        {
            var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot);
            if (popups.Count > 0)
            {
                foreach (var popup in popups)
                    popup.IsOpen = false;
                return true;
            }
        }
        if (KaraokeOverlay.Visibility == Visibility.Visible)
        {
            CloseKaraoke();
            return true;
        }
        if (InSelectionMode)
        {
            ExitSelection();
            return true;
        }
        if (FullScreenPlayerOverlay.Visibility == Visibility.Visible)
        {
            if (IsCompact && _compactPlayerTabs)
            {
                _compactPlayerTabs = false;
                UpdateCompactPlayerMode();
            }
            else
            {
                FullScreenPlayerOverlay.Visibility = Visibility.Collapsed;
                UpdateVisualizerCaptureState();
            }
            return true;
        }
        if (IsCompact && _compactSidebarOpen)
        {
            CloseCompactSidebar();
            return true;
        }
        if (QueueSidePanel.Visibility == Visibility.Visible)
        {
            QueueSidePanel.Visibility = Visibility.Collapsed;
            return true;
        }
        if (_backHistory.Count == 0)
            return false;

        var reopen = _backHistory[^1];
        _backHistory.RemoveAt(_backHistory.Count - 1);
        UpdateBackButton();
        _navigatingBack = true;
        try
        {
            reopen();
        }
        finally
        {
            _navigatingBack = false;
        }
        return true;
    }

    // ----- #29 follow-up: the phone's bottom bar -----

    // Tapping the bar anywhere except its buttons / progress bar / heart opens the player.
    private void PlaybackBar_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (!IsCompact || e.Handled || FullScreenPlayerOverlay.Visibility == Visibility.Visible
            || (_current == null && !JamOwnsPlayback))   // nothing to show yet
            return;
        for (var element = e.OriginalSource as DependencyObject; element != null && element != PlaybackBarBorder;
             element = VisualTreeHelper.GetParent(element))
        {
            if (element is ButtonBase or RangeBase || element == NowPlayingFavorite)
                return;
        }
        FullScreenPlayerOverlay.Visibility = Visibility.Visible;
        Motion.SlideIn(FullScreenPlayerOverlay, 0, Math.Max(120, ActualHeight / 3), 320);   // comes up from the bar
        UpdateVisualizerCaptureState();
        ScrollQueuesToCurrent();
        _ = LoadStoryForCurrentSongAsync();
        e.Handled = true;
    }

    // Tooltips are for a mouse; on a touchscreen they pop up on a tap ("Show/hide Queue, Lyrics,
    // Visualizer" covering the bar). The phone layout drops the bottom bar's tooltips.
    private readonly Dictionary<DependencyObject, object> _barToolTips = new();

    private void ApplyBarToolTips(bool compact)
    {
        DependencyObject[] elements = { NowPlayingTitleLink, NowPlayingArtistLink, NowPlayingFavorite,
                                        PreviousButton, PlayPauseButton, NextButton, QueueToggleButton };
        foreach (var element in elements)
        {
            if (compact)
            {
                if (!_barToolTips.ContainsKey(element) && ToolTipService.GetToolTip(element) is { } tip)
                    _barToolTips[element] = tip;
                ToolTipService.SetToolTip(element, null);
            }
            else if (_barToolTips.TryGetValue(element, out var tip))
            {
                ToolTipService.SetToolTip(element, tip);
            }
        }
    }
}
