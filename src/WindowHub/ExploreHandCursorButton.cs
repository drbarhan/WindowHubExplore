// SPDX-License-Identifier: MPL-2.0
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace WindowHub;

/// <summary>
/// Explore-only clickable button: native WinUI styling, with a hand pointer.
/// The protected cursor API requires a Button subclass.
/// </summary>
public sealed class ExploreHandCursorButton : Button
{
    public ExploreHandCursorButton()
    {
        DefaultStyleKey = typeof(Button);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }
}
