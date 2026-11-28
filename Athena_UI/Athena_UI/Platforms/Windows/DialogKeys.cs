using Microsoft.UI.Xaml;

namespace Athena_UI.WinUI
{
    /// <summary>Esc closes the topmost dialog, wherever the keyboard focus is.</summary>
    public static class DialogKeys
    {
        public static void Attach(Microsoft.Maui.Controls.Window window, Dialogs dialogs)
        {
            if (window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
                return;

            native.Activated += OnActivated;

            void OnActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
            {
                if (native.Content is not { } root)
                    return;

                native.Activated -= OnActivated;
                // Preview: before a text box uses Esc for itself. Open drop-downs are outside this tree.
                root.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key == Windows.System.VirtualKey.Escape && dialogs.CloseTop())
                        e.Handled = true;
                };
            }
        }
    }
}
