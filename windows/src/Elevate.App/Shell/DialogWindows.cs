using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Win32;
using Windows.Win32.Foundation;
using WinRT.Interop;

namespace Elevate.App.Shell;

/// <summary>
/// Chrome shared by the small windows (activation, configure roles, add account, settings, tenant
/// dialogs): Mica, a dialog-style presenter (title bar, not resizable), a size in effective pixels,
/// placement centred on the work area, Escape to close, and registration as the sign-in anchor
/// while the window is open.
/// </summary>
internal static class DialogWindows
{
    public static void Configure(Window window, string title, int width, int height, FrameworkElement root, bool autoHeight = false, bool resizable = false)
    {
        window.Title = title;
        window.SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
        var presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsResizable = resizable;
        presenter.IsMinimizable = false;
        presenter.IsMaximizable = false;
        window.AppWindow.SetPresenter(presenter);
        window.AppWindow.Title = title;
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Elevate.ico");
        if (File.Exists(icon))
        {
            window.AppWindow.SetIcon(icon);
        }

        var hwnd = new HWND(WindowNative.GetWindowHandle(window));
        var scale = PInvoke.GetDpiForWindow(hwnd) / 96.0;
        Place(window, (int)Math.Round(width * scale), (int)Math.Round(height * scale));
        if (resizable)
        {
            // Wider only: narrower than the design width would clip the fixed columns.
            presenter.PreferredMinimumWidth = (int)Math.Round(width * scale);
        }

        if (autoHeight)
        {
            root.SizeChanged += (_, _) =>
            {
                // A resizable window is measured at the width the user gave it; its height still follows the content.
                root.Measure(new Windows.Foundation.Size(resizable && root.ActualWidth > 0 ? root.ActualWidth : width, double.PositiveInfinity));
                var wanted = (int)Math.Round((root.DesiredSize.Height + TitleBarHeight) * scale);
                // Never taller than the work area: a tall window (Settings) scrolls instead of losing its buttons.
                PInvoke.GetCursorPos(out var cursor);
                var work = WindowPlacement.WorkAreaAt(cursor);
                wanted = Math.Min(wanted, work.bottom - work.top - (int)Math.Round(24 * scale));
                if (resizable)
                {
                    // Only the width is the user's: with the height free, a drag of the top or bottom
                    // edge fought this handler on every pointer move.
                    presenter.PreferredMinimumHeight = null;
                    presenter.PreferredMaximumHeight = wanted;
                    presenter.PreferredMinimumHeight = wanted;
                }

                var size = window.AppWindow.Size;
                if (Math.Abs(size.Height - wanted) > 2)
                {
                    var position = window.AppWindow.Position;
                    var y = Math.Max(work.top, Math.Min(position.Y, work.bottom - wanted));
                    window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(position.X, y, size.Width, wanted));
                }
            };
        }

        root.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape)
            {
                window.Close();
                e.Handled = true;
            }
        };

        window.Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated)
            {
                App.Current.InteractionAnchor = hwnd;
            }
        };
        window.Closed += (_, _) =>
        {
            if (App.Current.InteractionAnchor == hwnd)
            {
                App.Current.InteractionAnchor = IntPtr.Zero;
            }
        };
    }

    /// <summary>The standard title bar, in effective pixels, which the content's desired size does not include.</summary>
    private const int TitleBarHeight = 32;

    private static void Place(Window window, int width, int height)
    {
        PInvoke.GetCursorPos(out var cursor);
        var work = WindowPlacement.WorkAreaAt(cursor);
        var x = work.left + Math.Max(0, (work.right - work.left - width) / 2);
        var y = work.top + Math.Max(0, (work.bottom - work.top - height) / 2);
        window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, width, height));
    }

    /// <summary>Brings an already open window to the front.</summary>
    public static void Front(Window window)
    {
        window.AppWindow.Show(true);
        PInvoke.SetForegroundWindow(new HWND(WindowNative.GetWindowHandle(window)));
        window.Activate();
    }

    /// <summary>
    /// A confirmation for a destructive action: the action is the primary button, Cancel the close
    /// button, and Enter cancels so a stray keypress destroys nothing. Returns whether to go ahead.
    /// </summary>
    public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string action, string cancel = "Cancel")
    {
        var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = message,
            PrimaryButtonText = action,
            CloseButtonText = cancel,
            DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary;
    }

    /// <summary>
    /// The reason box is where the dialog starts: focused, with a remembered reason selected so
    /// typing replaces it, and Enter presses <paramref name="submit"/>. Shift+Enter is left to the
    /// box, which adds a line.
    /// </summary>
    public static void ReasonFirst(Microsoft.UI.Xaml.Controls.TextBox reason, Microsoft.UI.Xaml.Controls.Button submit, bool enterSubmits = true)
    {
        reason.Loaded += (_, _) =>
        {
            reason.Focus(FocusState.Programmatic);
            reason.SelectAll();
        };
        // The activation forms: Enter adds a line, and only the button sends.
        if (!enterSubmits)
        {
            return;
        }

        // Preview: a box that accepts Return handles Enter itself before KeyDown reaches anyone.
        reason.PreviewKeyDown += (_, e) =>
        {
            var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift);
            if (e.Key != Windows.System.VirtualKey.Enter || shift.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                return;
            }

            // Handled even when the button is disabled: Enter never adds a line.
            e.Handled = true;
            if (submit.IsEnabled)
            {
                new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(submit).Invoke();
            }
        };
    }

    /// <summary>Enter anywhere in the window presses the default button, unless a multi-line box has focus or <paramref name="when"/> says no.</summary>
    public static void DefaultButton(FrameworkElement root, Microsoft.UI.Xaml.Controls.Button button, Func<bool>? when = null)
    {
        root.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter || !button.IsEnabled || when?.Invoke() == false)
            {
                return;
            }

            if (e.OriginalSource is Microsoft.UI.Xaml.Controls.TextBox { AcceptsReturn: true })
            {
                return;
            }

            var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
            peer.Invoke();
            e.Handled = true;
        };
    }
}
