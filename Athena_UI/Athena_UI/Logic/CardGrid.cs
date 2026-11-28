namespace Athena_UI.Logic;

public static class CardGrid
{
    /// <summary>As many equal columns as fit without a card getting narrower than the minimum.</summary>
    public static int Columns(double width, double minimum, double gap) =>
        width <= 0 ? 1 : Math.Max(1, (int)((width + gap) / (minimum + gap)));
}
