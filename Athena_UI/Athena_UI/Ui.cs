using Microsoft.Maui.Controls.Shapes;

namespace Athena_UI
{
    /// <summary>Segoe MDL2 Assets glyphs (part of Windows).</summary>
    public static class Glyph
    {
        public const string Back = "";
        public const string Forward = "";
        public const string ChevronLeft = "";
        public const string ChevronRight = "";
        public const string Add = "";
        public const string Delete = "";
        public const string Pin = "";
        public const string Unpin = "";
        public const string Pinned = "";
        public const string Settings = "";
        public const string Send = "";
        public const string Microphone = "";
        public const string Panel = "";
        public const string Close = "";
    }

    /// <summary>The shared look: spacing is a multiple of 8, panels are rounded and softly shadowed.</summary>
    public static class Ui
    {
        public const double Space = 8;

        private const string IconFont = "Segoe MDL2 Assets";

        public static T Themed<T>(this T view, BindableProperty property, string colour) where T : Element
        {
            view.SetDynamicResource(property, colour);
            return view;
        }

        public static Label Text(string text, double size = 14, string colour = Colour.Text, bool bold = false) =>
            new Label
            {
                Text = text,
                FontSize = size,
                FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
                LineBreakMode = LineBreakMode.WordWrap
            }.Themed(Label.TextColorProperty, colour);

        public static Label Muted(string text, double size = 12) => Text(text, size, Colour.Muted);

        public static Label Heading(string text) => Text(text, 16, bold: true);

        public static Label Icon(string glyph, double size = 14, string colour = Colour.Muted) =>
            new Label
            {
                Text = glyph,
                FontFamily = IconFont,
                FontSize = size,
                VerticalTextAlignment = TextAlignment.Center,
                HorizontalTextAlignment = TextAlignment.Center
            }.Themed(Label.TextColorProperty, colour);

        /// <summary>The main action of a form or panel.</summary>
        public static Button Primary(string text, Action onClick) =>
            Plain(text, onClick, Colour.Accent, Colour.OnAccent);

        public static Button Secondary(string text, Action onClick) =>
            Plain(text, onClick, Colour.Raised, Colour.Text);

        public static Button Quiet(string text, Action onClick) =>
            Plain(text, onClick, Colour.None, Colour.Muted);

        public static Button Dangerous(string text, Action onClick) =>
            Plain(text, onClick, Colour.Raised, Colour.Danger);

        /// <param name="name">Spoken name; also what UI automation sees instead of the glyph.</param>
        public static Button IconButton(string glyph, string name, Action onClick, string colour = Colour.Muted)
        {
            var button = Plain(glyph, onClick, Colour.None, colour);
            button.FontFamily = IconFont;
            button.Padding = new Thickness(0);
            button.WidthRequest = 32;
            button.HeightRequest = 32;
            button.MinimumWidthRequest = 32;
            button.MinimumHeightRequest = 32;
            SemanticProperties.SetDescription(button, name);
            ToolTipProperties.SetText(button, name);
            return button;
        }

        private static Button Plain(string text, Action onClick, string background, string colour)
        {
            var button = new Button
            {
                Text = text,
                FontSize = 13,
                CornerRadius = 8,
                BorderWidth = 0,
                Padding = new Thickness(16, 8),
                MinimumHeightRequest = 32,
                MinimumWidthRequest = 32
            }.Themed(Button.TextColorProperty, colour);

            // "No background" is a resource too: a value set directly would win over a later dynamic one.
            button.Themed(VisualElement.BackgroundColorProperty, background);

            button.Clicked += (_, _) => onClick();
            return button;
        }

        public static Border Card(View content, string background = Colour.Raised, double radius = 12, double padding = 16) =>
            new Border
            {
                Content = content,
                Padding = padding,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = radius }
            }.Themed(VisualElement.BackgroundColorProperty, background);

        /// <summary>A raised surface of the layout: side bar or main area.</summary>
        public static Border Panel(View content, double padding = 16)
        {
            var panel = Card(content, Colour.Panel, radius: 16, padding);
            panel.Shadow = new Shadow { Brush = Brush.Black, Opacity = 0.18f, Radius = 16, Offset = new Point(0, 4) };
            return panel;
        }

        public static void OnTap(this View view, Action action)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => action();
            view.GestureRecognizers.Add(tap);
        }

        public static VerticalStackLayout Column(double spacing, params View[] children)
        {
            var column = new VerticalStackLayout { Spacing = spacing };
            foreach (var child in children)
                column.Add(child);
            return column;
        }

        public static HorizontalStackLayout Row(double spacing, params View[] children)
        {
            var row = new HorizontalStackLayout { Spacing = spacing };
            foreach (var child in children)
                row.Add(child);
            return row;
        }

        /// <summary>Rows "Auto", except the one given, which takes the remaining height.</summary>
        public static Grid Stretch(int stretched, params View[] rows)
        {
            var grid = new Grid { RowSpacing = Space };
            for (var i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(i == stretched ? GridLength.Star : GridLength.Auto));
                grid.Add(rows[i], 0, i);
            }

            return grid;
        }

        /// <summary>Text field with a caption; the placeholder stays readable in both themes.</summary>
        public static View Field(string caption, View input) => Column(4, Muted(caption), input);

        public static Entry Input(string? value, string placeholder = "") =>
            new Entry { Text = value ?? "", Placeholder = placeholder, FontSize = 14 }
                .Themed(Entry.TextColorProperty, Colour.Text)
                .Themed(Entry.PlaceholderColorProperty, Colour.Muted)
                .Themed(VisualElement.BackgroundColorProperty, Colour.Raised);

        public static Editor MultilineInput(string? value, string placeholder = "", double minHeight = 64) =>
            new Editor
            {
                Text = value ?? "",
                Placeholder = placeholder,
                FontSize = 14,
                AutoSize = EditorAutoSizeOption.TextChanges,
                MinimumHeightRequest = minHeight,
                MaximumHeightRequest = 160
            }
                .Themed(Editor.TextColorProperty, Colour.Text)
                .Themed(Editor.PlaceholderColorProperty, Colour.Muted)
                .Themed(VisualElement.BackgroundColorProperty, Colour.Raised);
    }
}
