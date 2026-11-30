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
/// The tray flyout: a borderless, always-on-top window with a Mica Alt backdrop, 516 px wide
/// (a 136 px sidebar and the 380 px main column) or as wide as its left edge was last dragged,
/// and 720 px tall while the list is showing (the list scrolls), sized to its content
/// in the setup and no-accounts states, placed above the taskbar near the icon.
/// Hides when it loses activation, like the Wi-Fi and Quick Settings flyouts.
/// </summary>
public sealed partial class FlyoutWindow : Window
{
    private const int MaxHeight = 720;

    /// <summary>The content width in effective pixels: the remembered one, or the live one mid-drag.</summary>
    private double _width;
    /// <summary>Where a drag of the grip began: the pointer's screen x and the width then. Null when no drag is on.</summary>
    private (int CursorX, double Width)? _drag;

    private readonly OverlappedPresenter _presenter;
    private DateTimeOffset _hiddenAt = DateTimeOffset.MinValue;
    private DateTimeOffset _shownAt = DateTimeOffset.MinValue;
    private bool _shown;

    public FlyoutWindow(AppModel model)
    {
        InitializeComponent();
        Model = model;
        _width = model.Settings.PanelWidth;
        Root.Width = _width;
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
        Root.SizeChanged += (_, _) => FitToContent();
        // After the layout pass that realises the new rows, never inside the redraw itself.
        Panel.ContentChanged += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, FitToContent);
    }

    public AppModel Model { get; }

    internal HWND Handle => new(WindowNative.GetWindowHandle(this));

    public bool IsOpen => _shown;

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
        FitWidthToScreen(anchor);
        Root.UpdateLayout();
        Place(anchor);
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
    private void FitWidthToScreen(RECT? anchor)
    {
        PInvoke.GetCursorPos(out var cursor);
        var at = anchor is { } a ? new System.Drawing.Point((a.left + a.right) / 2, (a.top + a.bottom) / 2) : cursor;
        var work = WindowPlacement.WorkAreaAt(at);
        var room = (work.right - work.left) / Scale - 24;
        _width = Math.Max(AppSettings.MinPanelWidth, Math.Min(Model.Settings.PanelWidth, room));
        Root.Width = _width;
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
        // Let the list realise its containers first, so the unbounded measure below sees every row.
        Root.UpdateLayout();
        Root.Measure(new Windows.Foundation.Size(_width, double.PositiveInfinity));
        // With the list showing, the flyout keeps one height and the list scrolls inside it: a
        // panel that grows and shrinks with every pivot moves the pivots and footer under the
        // cursor. Only the setup and no-accounts states, which have no list, size to their content.
        var desired = Panel.ListVisible ? MaxHeight : Math.Max(44, Math.Min(MaxHeight, Root.DesiredSize.Height));
        var frameWidth = Math.Max(0, AppWindow.Size.Width - AppWindow.ClientSize.Width);
        var frameHeight = Math.Max(0, AppWindow.Size.Height - AppWindow.ClientSize.Height);
        return ((int)Math.Round(_width * Scale) + frameWidth, (int)Math.Round(desired * Scale) + frameHeight);
    }

    /// <summary>Content grew or shrank while open: keep the bottom edge anchored to the taskbar.</summary>
    private void FitToContent()
    {
        if (!_shown)
        {
            return;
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

    /// <summary>Applies a new content width, live; <paramref name="remember"/> also saves it.</summary>
    private void SetWidth(double width, bool remember)
    {
        _width = Math.Clamp(width, AppSettings.MinPanelWidth, AppSettings.MaxPanelWidth);
        Root.Width = _width;
        FitToContent();
        if (remember)
        {
            Model.Settings.PanelWidth = _width;
        }
    }

    private void OnGripPressed(object sender, PointerRoutedEventArgs e)
    {
        // Screen coordinates: the window moves under the pointer during the drag.
        PInvoke.GetCursorPos(out var cursor);
        _drag = (cursor.X, _width);
        Grip.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnGripMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not { } drag)
        {
            return;
        }

        PInvoke.GetCursorPos(out var cursor);
        SetWidth(drag.Width + (drag.CursorX - cursor.X) / Scale, remember: false);
        e.Handled = true;
    }

    private void OnGripReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is null)
        {
            return;
        }

        _drag = null;
        Grip.ReleasePointerCapture(e.Pointer);
        SetWidth(_width, remember: true);
    }

    private void OnGripKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // The grip is on the left edge, so Left widens and Right narrows, as a drag would.
        var step = e.Key switch
        {
            Windows.System.VirtualKey.Left => 40,
            Windows.System.VirtualKey.Right => -40,
            _ => 0,
        };
        if (step != 0)
        {
            SetWidth(_width + step, remember: true);
            e.Handled = true;
        }
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        // A deactivation in the first moments after Show is the foreground fight of the launch itself
        // (the shell may refuse to give a new window focus), not the user clicking elsewhere.
        if (args.WindowActivationState == WindowActivationState.Deactivated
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
