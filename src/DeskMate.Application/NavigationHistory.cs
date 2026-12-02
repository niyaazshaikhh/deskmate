namespace DeskMate.Application;

/// <summary>Tracks primary-page navigation with bounded FIFO retention for browser-style back/forward movement.</summary>
public sealed class NavigationHistory
{
    /// <summary>Maximum number of back-navigation steps retained so long-lived sessions never grow unbounded.</summary>
    public const int DefaultMaxBackEntries = 64;

    private readonly List<string> _tabs = [];
    private readonly int _maxBackEntries;
    private int _currentIndex = -1;

    public NavigationHistory(int maxBackEntries = DefaultMaxBackEntries)
    {
        if (maxBackEntries < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBackEntries), "Navigation history must retain at least 1 back entry.");
        }

        _maxBackEntries = maxBackEntries;
    }

    public int MaxBackEntries => _maxBackEntries;

    public int BackCount => Math.Max(0, _currentIndex);

    public int Count => _tabs.Count;

    public string? Current => _currentIndex >= 0 ? _tabs[_currentIndex] : null;

    public bool CanGoBack => _currentIndex > 0;

    public bool CanGoForward => _currentIndex >= 0 && _currentIndex < _tabs.Count - 1;

    /// <summary>Adds a manually selected tab, suppressing adjacent duplicates, dropping forward history, and trimming oldest entries past <see cref="MaxBackEntries"/>.</summary>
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

        while (_currentIndex > _maxBackEntries)
        {
            _tabs.RemoveAt(0);
            _currentIndex--;
        }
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
