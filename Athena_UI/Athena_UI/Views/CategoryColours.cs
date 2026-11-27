using Athena_Core.Modules.Calendar;
using Athena_UI.Logic;

namespace Athena_UI.Views
{
    /// <summary>The colour of an event's category, with text readable on it.</summary>
    public static class CategoryColours
    {
        /// <summary>Null for no category; the view then uses a neutral surface.</summary>
        public static (Color Background, Color Text)? Of(string? categoryId, IReadOnlyList<EventCategory> categories)
        {
            var category = categories.FirstOrDefault(c => c.Id == categoryId);
            return category is null
                ? null
                : (Color.FromArgb(category.Color), Color.FromArgb(Palette.ReadableOn(category.Color)));
        }

        /// <summary>A small square of the colour, e.g. next to the category name.</summary>
        public static BoxView Swatch(string colour, double size = 12) => new()
        {
            Color = Color.FromArgb(colour),
            CornerRadius = 4,
            WidthRequest = size,
            HeightRequest = size,
            VerticalOptions = LayoutOptions.Center
        };
    }
}
