using Athena_UI.Logic;

namespace Athena_UI
{
    public enum Tab { Chat, Calendar, People, Settings }

    /// <summary>Which tab is shown, with "back" and "forward".</summary>
    public sealed class Navigator
    {
        private readonly NavigationHistory<Tab> _history = new(Tab.Chat);

        public Tab Current => _history.Current;

        public bool CanGoBack => _history.CanGoBack;

        public bool CanGoForward => _history.CanGoForward;

        public event Action? Changed;

        public void Go(Tab tab) => Notify(_history.Go(tab));

        public void Back() => Notify(_history.Back());

        public void Forward() => Notify(_history.Forward());

        private void Notify(bool moved)
        {
            if (moved)
                Changed?.Invoke();
        }
    }

    /// <summary>A tab's content.</summary>
    public interface IScreen
    {
        /// <summary>Called every time the tab is shown, to read current data.</summary>
        Task RefreshAsync();
    }
}
