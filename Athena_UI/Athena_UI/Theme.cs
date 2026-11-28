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


        public async Task LoadAsync()
        {
            IsDark = await storage.GetAsync<string>(Key) != "light";
            Apply();
        }

        public Task SetAsync(bool dark)
        {
            IsDark = dark;
            Apply();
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
            Depth.Apply(IsDark);
            // Native controls (text boxes, switches, pickers) follow the system theme setting.
            app.UserAppTheme = IsDark ? AppTheme.Dark : AppTheme.Light;
        }
    }

    /// <summary>
    /// Shadows and edges of the theme. Every panel gets a shadow of its own: one shared through
    /// a resource, like a shadow put on a tab button, crashed the Windows app at start.
    /// </summary>
    public static class Depth
    {
        private static readonly List<WeakReference<VisualElement>> Panels = [];
        private static bool _dark = true;

        /// <summary>
        /// A raised panel. In the dark theme depth comes from its lighter surface; the blur under
        /// it is barely visible, otherwise it reads as an outline.
        /// </summary>
        public static void Raise(VisualElement panel)
        {
            panel.Shadow = Under();
            Panels.RemoveAll(p => !p.TryGetTarget(out _));
            Panels.Add(new WeakReference<VisualElement>(panel));
        }

        public static Brush DialogEdge() =>
            new SolidColorBrush(_dark ? Colors.Transparent : Colors.Gray.WithAlpha(0.35f));

        public static void Apply(bool dark)
        {
            _dark = dark;
            foreach (var reference in Panels)
            {
                if (reference.TryGetTarget(out var panel))
                    panel.Shadow = Under();
            }
        }

        private static Shadow Under() => new()
        {
            Brush = Brush.Black,
            Opacity = _dark ? 0.12f : 0.18f,
            Radius = _dark ? 24 : 16,
            Offset = new Point(0, _dark ? 2 : 4)
        };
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
