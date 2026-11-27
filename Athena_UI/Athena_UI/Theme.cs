using Athena_Core.Core;
using Athena_UI.Logic;

namespace Athena_UI
{
    /// <summary>
    /// Puts the colours of the chosen theme into the application resources.
    /// Views refer to them dynamically, so switching repaints everything at once.
    /// </summary>
    public sealed class ThemeService(IStorageProvider storage)
    {
        private const string Key = "settings/theme";

        public bool IsDark { get; private set; } = true;

        public Palette Current => IsDark ? Palette.Dark : Palette.Light;

        /// <summary>Raised after a switch, for views that draw with fixed colours.</summary>
        public event Action? Changed;

        public async Task LoadAsync()
        {
            IsDark = await storage.GetAsync<string>(Key) != "light";
            Apply();
        }

        public Task SetAsync(bool dark)
        {
            IsDark = dark;
            Apply();
            Changed?.Invoke();
            return storage.SetAsync(Key, dark ? "dark" : "light");
        }

        public void Apply()
        {
            if (Application.Current is not { } app)
                return;

            var palette = Current;
            var resources = app.Resources;
            resources[Colour.Background] = Color.FromArgb(palette.Background);
            resources[Colour.Panel] = Color.FromArgb(palette.Panel);
            resources[Colour.Raised] = Color.FromArgb(palette.Raised);
            resources[Colour.Text] = Color.FromArgb(palette.Text);
            resources[Colour.Muted] = Color.FromArgb(palette.Muted);
            resources[Colour.Accent] = Color.FromArgb(palette.Accent);
            resources[Colour.OnAccent] = Color.FromArgb(palette.OnAccent);
            resources[Colour.Accent2] = Color.FromArgb(palette.Accent2);
            resources[Colour.Line] = Color.FromArgb(palette.Line);
            resources[Colour.Danger] = Color.FromArgb(palette.Danger);
            resources[Colour.None] = Colors.Transparent;
            // Native controls (text boxes, switches, pickers) follow the system theme setting.
            app.UserAppTheme = IsDark ? AppTheme.Dark : AppTheme.Light;
        }
    }

    /// <summary>Resource keys of the theme colours.</summary>
    public static class Colour
    {
        public const string Background = "AthenaBackground";
        public const string Panel = "AthenaPanel";
        public const string Raised = "AthenaRaised";
        public const string Text = "AthenaText";
        public const string Muted = "AthenaMuted";
        public const string Accent = "AthenaAccent";
        public const string OnAccent = "AthenaOnAccent";
        public const string Accent2 = "AthenaAccent2";
        public const string Line = "AthenaLine";
        public const string Danger = "AthenaDanger";
        public const string None = "AthenaNone";
    }
}
