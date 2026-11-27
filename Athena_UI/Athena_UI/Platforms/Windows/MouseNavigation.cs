using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Athena_UI.WinUI
{
    /// <summary>"Back" and "forward" side buttons of the mouse.</summary>
    public static class MouseNavigation
    {
        public static void Attach(Microsoft.Maui.Controls.Window window, MainPage page)
        {
            if (window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
                return;

            // The window content may not exist yet when the handler appears.
            native.Activated += OnActivated;

            void OnActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
            {
                if (native.Content is not { } root)
                    return;

                native.Activated -= OnActivated;
                // handledEventsToo: the buttons work wherever the pointer is, also above a control.
                root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => Press(root, e, page)), true);
                root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) => Release(root, e)), true);
            }
        }

        private static void Press(UIElement root, PointerRoutedEventArgs e, MainPage page)
        {
            // Handled = true: the press must not go on and act as a click on whatever is under the
            // pointer after the screen changes (a pitfall the author met before).
            switch (e.GetCurrentPoint(root).Properties.PointerUpdateKind)
            {
                case PointerUpdateKind.XButton1Pressed:
                    e.Handled = true;
                    page.GoBack();
                    break;
                case PointerUpdateKind.XButton2Pressed:
                    e.Handled = true;
                    page.GoForward();
                    break;
            }
        }

        private static void Release(UIElement root, PointerRoutedEventArgs e)
        {
            if (e.GetCurrentPoint(root).Properties.PointerUpdateKind
                is PointerUpdateKind.XButton1Released or PointerUpdateKind.XButton2Released)
                e.Handled = true;
        }
    }
}
