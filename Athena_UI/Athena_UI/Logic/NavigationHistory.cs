namespace Athena_UI.Logic;

/// <summary>Browser-like history of visited places.</summary>
public sealed class NavigationHistory<T>(T start) where T : notnull
{
    private readonly Stack<T> _back = new();
    private readonly Stack<T> _forward = new();

    public T Current { get; private set; } = start;

    public bool CanGoBack => _back.Count > 0;

    public bool CanGoForward => _forward.Count > 0;

    /// <summary>Visiting a new place forgets the forward branch.</summary>
    public bool Go(T place)
    {
        if (EqualityComparer<T>.Default.Equals(place, Current))
            return false;

        _back.Push(Current);
        _forward.Clear();
        Current = place;
        return true;
    }

    public bool Back() => Move(_back, _forward);

    public bool Forward() => Move(_forward, _back);

    private bool Move(Stack<T> from, Stack<T> to)
    {
        if (!from.TryPop(out var place))
            return false;

        to.Push(Current);
        Current = place;
        return true;
    }
}
