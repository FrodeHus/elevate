using Elevate.App.Services;
using Elevate.App.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using WinRT.Interop;

namespace Elevate.App.Shell;

/// <summary>
/// The flyout keeps the same client size across all views. Resize away from the tray
/// using the left or top edge, with the bottom right corner anchored.
/// Hides when it loses activation, like the Wi-Fi and Quick Settings flyouts.
/// </summary>
public sealed partial class FlyoutWindow : Window
{
    private double _width;
    private double _height;
    private double _availableHeight;
    private double _availableWidth;
    private (ResizeGrip Grip, int Coordinate, double Size)? _drag;

    private readonly OverlappedPresenter _presenter;
    private DateTimeOffset _hiddenAt = DateTimeOffset.MinValue;
    private DateTimeOffset _shownAt = DateTimeOffset.MinValue;
    private bool _shown;

    public FlyoutWindow(AppModel model)
    {
        InitializeComponent();
        Model = model;
        HeightGrip.UseVerticalCursor();
        Panel.Bind(model, this);
        SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };

        _presenter = OverlappedPresenter.Create();
        _presenter.IsResizable = false;
        _presenter.IsMaximizable = false;
        _presenter.IsMinimizable = false;
        _presenter.IsAlwaysOnTop = true;
        _presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(_presenter);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Title = "Elevate";

        var hwnd = new HWND(WindowNative.GetWindowHandle(this));
        var preference = DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUND;
        unsafe
        {
            PInvoke.DwmSetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &preference, sizeof(DWM_WINDOW_CORNER_PREFERENCE));
        }

        Activated += OnActivated;
    }

    public AppModel Model { get; }

    internal HWND Handle => new(WindowNative.GetWindowHandle(this));

    public bool IsOpen => _shown;

    /// <summary>A native file dialog owned by the flyout is up: losing focus to it must not hide the panel.</summary>
    internal bool HoldOpen { get; set; }

    /// <summary>
    /// Opens the flyout near <paramref name="anchor"/> (the tray icon's rectangle) or the cursor.
    /// A click on the tray icon while the flyout is open deactivates it first, which hides it, so a
    /// toggle arriving right after a hide is treated as "close", not "reopen".
    /// </summary>
    internal void Toggle(RECT? anchor)
    {
        if (_shown)
        {
            Hide();
            return;
        }

        if (DateTimeOffset.UtcNow - _hiddenAt < TimeSpan.FromMilliseconds(300))
        {
            return;
        }

        Show(anchor);
    }

    internal void Show(RECT? anchor)
    {
        Model.PanelOpened();
        Panel.ResetSearch();
        Panel.Refresh();
        _shown = true;
        _shownAt = DateTimeOffset.UtcNow;
        var initialScale = Scale;
        FitToScreen(anchor);
        Place(anchor);
        // Moving between monitors can change the HWND's DPI.
        if (Scale != initialScale)
        {
            FitToScreen(anchor);
            Place(anchor);
        }
        AppWindow.Show(true);
        PInvoke.SetForegroundWindow(Handle);
        Activate();
        Panel.FocusDefault();
    }

    public void Hide()
    {
        if (!_shown)
        {
            return;
        }

        _shown = false;
        _hiddenAt = DateTimeOffset.UtcNow;
        AppWindow.Hide();
        Model.PanelClosed();
    }

    private double Scale => PInvoke.GetDpiForWindow(Handle) / 96.0;

    /// <summary>
    /// A width remembered on a larger display must still fit the one the flyout opens on, or its
    /// left edge, where the grip is, ends up off-screen. The setting itself is left alone.
    /// </summary>
    private void FitToScreen(RECT? anchor)
    {
        PInvoke.GetCursorPos(out var cursor);
        var at = anchor is { } a ? new System.Drawing.Point((a.left + a.right) / 2, (a.top + a.bottom) / 2) : cursor;
        var work = WindowPlacement.WorkAreaAt(at);
        _availableWidth = Math.Max(1, (work.right - work.left) / Scale - 24);
        _availableHeight = (work.bottom - work.top) / Scale;
        Root.Width = _width = Math.Min(Model.Settings.PanelWidth, _availableWidth);
        Root.Height = _height = AppSettings.FitPanelHeight(Model.Settings.PanelHeight, _availableHeight);
    }

    private void Place(RECT? anchor)
    {
        var (width, height) = PixelSize();
        var origin = WindowPlacement.FlyoutOrigin(width, height, anchor);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(origin.X, origin.Y, width, height));
    }

    /// <summary>
    /// The outer window size that gives the content its full width. The presenter keeps a border,
    /// and <see cref="Microsoft.UI.Windowing.AppWindow.Size"/> counts that invisible frame, so
    /// sizing the outer rectangle to the logical width left the client area a frame narrower and
    /// pushed the row buttons off the right edge. The frame is measured, not assumed: it differs
    /// per DPI and per Windows build.
    /// </summary>
    private (int Width, int Height) PixelSize()
    {
        var frameWidth = Math.Max(0, AppWindow.Size.Width - AppWindow.ClientSize.Width);
        var frameHeight = Math.Max(0, AppWindow.Size.Height - AppWindow.ClientSize.Height);
        return ((int)Math.Round(_width * Scale) + frameWidth, (int)Math.Round(_height * Scale) + frameHeight);
    }

    private void Resize(bool vertical, double requested, bool remember)
    {
        if (vertical)
        {
            Root.Height = _height = AppSettings.FitPanelHeight(requested, _availableHeight);
            if (remember) Model.Settings.PanelHeight = _height;
        }
        else
        {
            Root.Width = _width = Math.Min(_availableWidth, Math.Clamp(requested, AppSettings.MinPanelWidth, AppSettings.MaxPanelWidth));
            if (remember) Model.Settings.PanelWidth = _width;
        }

        var (width, height) = PixelSize();
        var current = AppWindow.Size;
        if (current.Height == height && current.Width == width)
        {
            return;
        }

        var position = AppWindow.Position;
        var bottom = position.Y + current.Height;
        // The right edge stays too: the flyout sits by the tray, and its left edge is the one that is dragged.
        var right = position.X + current.Width;
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(right - width, bottom - height, width, height));
    }

    private void OnGripPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not null || sender is not ResizeGrip grip || !grip.CapturePointer(e.Pointer)) return;
        PInvoke.GetCursorPos(out var cursor);
        var vertical = grip == HeightGrip;
        _drag = (grip, vertical ? cursor.Y : cursor.X, vertical ? _height : _width);
        e.Handled = true;
    }

    private void OnGripMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not { } drag || !ReferenceEquals(sender, drag.Grip)) return;
        PInvoke.GetCursorPos(out var cursor);
        var vertical = drag.Grip == HeightGrip;
        var delta = drag.Coordinate - (vertical ? cursor.Y : cursor.X);
        Resize(vertical, drag.Size + delta / Scale, remember: false);
        e.Handled = true;
    }

    private void OnGripReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not { } drag || !ReferenceEquals(sender, drag.Grip)) return;
        _drag = null;
        drag.Grip.ReleasePointerCapture(e.Pointer);
        var vertical = drag.Grip == HeightGrip;
        // A click without a drag must not save the size that was fitted to this screen.
        var size = vertical ? _height : _width;
        Resize(vertical, size, remember: size != drag.Size);
    }

    private void OnGripKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var vertical = ReferenceEquals(sender, HeightGrip);
        var step = (vertical, e.Key) switch
        {
            (true, Windows.System.VirtualKey.Up) or (false, Windows.System.VirtualKey.Left) => 40,
            (true, Windows.System.VirtualKey.Down) or (false, Windows.System.VirtualKey.Right) => -40,
            _ => 0,
        };
        if (step != 0)
        {
            Resize(vertical, (vertical ? _height : _width) + step, remember: true);
            e.Handled = true;
        }
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        // A deactivation in the first moments after Show is the foreground fight of the launch itself
        // (the shell may refuse to give a new window focus), not the user clicking elsewhere.
        if (args.WindowActivationState == WindowActivationState.Deactivated && !HoldOpen
            && DateTimeOffset.UtcNow - _shownAt > TimeSpan.FromMilliseconds(500))
        {
            Hide();
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            if (!Model.HandleEscape())
            {
                Hide();
            }

            e.Handled = true;
        }
    }
}
