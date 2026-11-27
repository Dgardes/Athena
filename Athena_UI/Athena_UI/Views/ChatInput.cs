namespace Athena_UI.Views
{
    /// <summary>Multi-line message box: Enter sends, Shift+Enter starts a new line.</summary>
    public static class ChatInput
    {
        public static Editor Create(Action send)
        {
            var editor = Ui.MultilineInput("", "Напишіть, що зробити (Shift+Enter — новий рядок)", minHeight: 40);
            SemanticProperties.SetDescription(editor, "Повідомлення");
#if WINDOWS
            editor.HandlerChanged += (_, _) =>
            {
                if (editor.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.TextBox box)
                    return;

                // Preview: before the text box turns Enter into a line break.
                box.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key != Windows.System.VirtualKey.Enter)
                        return;

                    var shift = Microsoft.UI.Input.InputKeyboardSource
                        .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                    if (shift)
                        return;

                    e.Handled = true;
                    send();
                };
            };
#endif
            return editor;
        }

        /// <summary>The Windows text box separates lines with a bare carriage return.</summary>
        public static string Normalize(string? text) =>
            (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }
}
