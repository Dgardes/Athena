namespace Athena_UI.Views
{
    /// <summary>Main area between side panels that can be hidden.</summary>
    public sealed class SideLayout : Grid
    {
        private const double SideWidth = 272;

        public SideLayout(View? left, View center, View? right)
        {
            ColumnSpacing = 16;
            ColumnDefinitions =
            [
                new ColumnDefinition(left is null ? new GridLength(0) : GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(right is null ? new GridLength(0) : GridLength.Auto)
            ];

            if (left is not null)
                this.Add(Side(left, "ліву панель", LayoutOptions.End), 0);
            this.Add(center, 1);
            if (right is not null)
                this.Add(Side(right, "праву панель", LayoutOptions.Start), 2);
        }

        private static View Side(View content, string which, LayoutOptions buttonSide)
        {
            var open = true;
            Border panel = null!;
            Button toggle = null!;
            toggle = Ui.IconButton(Glyph.Panel, $"Приховати {which}", () =>
            {
                open = !open;
                content.IsVisible = open;
                panel.WidthRequest = open ? SideWidth : 48;
                panel.Padding = open ? 16 : 8;
                var name = $"{(open ? "Приховати" : "Показати")} {which}";
                SemanticProperties.SetDescription(toggle, name);
                ToolTipProperties.SetText(toggle, name);
            });
            toggle.HorizontalOptions = buttonSide;

            panel = Ui.Panel(Ui.Stretch(1, toggle, content));
            panel.WidthRequest = SideWidth;
            return panel;
        }
    }
}
