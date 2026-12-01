namespace DeskMate.Application;

/// <summary>Tracks primary-page navigation and supports browser-style back/forward movement.</summary>
public sealed class NavigationHistory
{
    private readonly List<string> _tabs = [];
    private int _currentIndex = -1;

    public string? Current => _currentIndex >= 0 ? _tabs[_currentIndex] : null;

    public bool CanGoBack => _currentIndex > 0;

    public bool CanGoForward => _currentIndex >= 0 && _currentIndex < _tabs.Count - 1;

    /// <summary>Adds a manually selected tab, suppressing adjacent duplicates and dropping forward history.</summary>
    public void Navigate(string tab)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tab);
        if (StringComparer.Ordinal.Equals(Current, tab))
        {
            return;
        }

        if (CanGoForward)
        {
            _tabs.RemoveRange(_currentIndex + 1, _tabs.Count - _currentIndex - 1);
        }

        _tabs.Add(tab);
        _currentIndex = _tabs.Count - 1;
    }

    public string? GoBack()
    {
        if (!CanGoBack)
        {
            return null;
        }

        _currentIndex--;
        return Current;
    }

    public string? GoForward()
    {
        if (!CanGoForward)
        {
            return null;
        }

        _currentIndex++;
        return Current;
    }
}
