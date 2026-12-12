using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Elevate.App.Shell;

/// <summary>
/// The strip along the flyout's left or top edge. A class of its own only because
/// <see cref="Microsoft.UI.Xaml.UIElement.ProtectedCursor"/> can be set from a subclass alone.
/// </summary>
public sealed partial class ResizeGrip : ContentControl
{
    internal void UseVerticalCursor() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);

    public ResizeGrip()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch;
        VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch;
        // A ContentControl draws no background of its own, and what draws nothing takes no pointer.
        Content = new Border { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    }
}
