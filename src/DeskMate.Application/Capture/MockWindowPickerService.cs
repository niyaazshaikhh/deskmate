namespace DeskMate.Application.Capture;

/// <summary>Deterministic mock window picker used by tests, in-memory previews, and non-Windows hosts.</summary>
public sealed class MockWindowPickerService : IWindowPickerService
{
    private static readonly IReadOnlyList<OpenWindowCandidate> DefaultCandidates =
    [
        new OpenWindowCandidate(0x1001, "DeskMate.sln — Visual Studio Code", "Code", IsMinimized: false),
        new OpenWindowCandidate(0x1002, "Pull Requests · DeskMate — Firefox", "firefox", IsMinimized: false),
        new OpenWindowCandidate(0x1003, "Architecture Notes — Notepad", "notepad", IsMinimized: false),
        new OpenWindowCandidate(0x1004, "Terminal — PowerShell", "pwsh", IsMinimized: true)
    ];

    private readonly Func<IReadOnlyList<OpenWindowCandidate>> _candidatesFactory;
    private readonly TimeSpan _simulatedDelay;

    public OpenWindowCandidate? CurrentForegroundWindow { get; set; }

    public List<nint> FocusedWindowHandles { get; } = [];

    public MockWindowPickerService(
        IReadOnlyList<OpenWindowCandidate>? candidates = null,
        TimeSpan? simulatedDelay = null,
        OpenWindowCandidate? currentForegroundWindow = null)
        : this(
            candidates is null ? static () => DefaultCandidates : () => candidates,
            simulatedDelay ?? TimeSpan.Zero,
            currentForegroundWindow)
    {
    }

    public MockWindowPickerService(
        Func<IReadOnlyList<OpenWindowCandidate>> candidatesFactory,
        TimeSpan simulatedDelay,
        OpenWindowCandidate? currentForegroundWindow = null)
    {
        _candidatesFactory = candidatesFactory ?? throw new ArgumentNullException(nameof(candidatesFactory));
        _simulatedDelay = simulatedDelay < TimeSpan.Zero ? TimeSpan.Zero : simulatedDelay;
        CurrentForegroundWindow = currentForegroundWindow;
    }

    public OpenWindowCandidate? GetCurrentForegroundWindow() => CurrentForegroundWindow;

    public bool TryFocusWindow(nint windowHandle)
    {
        if (windowHandle == nint.Zero)
        {
            return false;
        }

        var exists = _candidatesFactory().Any(item => item.Handle == windowHandle) ||
                     CurrentForegroundWindow?.Handle == windowHandle;
        if (!exists)
        {
            return false;
        }

        FocusedWindowHandles.Add(windowHandle);
        return true;
    }

    public async Task<IReadOnlyList<OpenWindowCandidate>> GetOpenWindowsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_simulatedDelay > TimeSpan.Zero)
        {
            await Task.Delay(_simulatedDelay, ct);
        }

        return _candidatesFactory();
    }

    public async Task<WindowThumbnailBytes?> CaptureThumbnailAsync(
        nint windowHandle,
        int maxWidth = 320,
        int maxHeight = 180,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_simulatedDelay > TimeSpan.Zero)
        {
            await Task.Delay(_simulatedDelay, ct);
        }

        var candidate = _candidatesFactory().FirstOrDefault(item => item.Handle == windowHandle);
        if (candidate is null || candidate.IsMinimized || maxWidth <= 0 || maxHeight <= 0)
        {
            return null;
        }

        var width = Math.Clamp(320, 16, maxWidth);
        var height = Math.Clamp(180, 16, maxHeight);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        var seed = unchecked((uint)windowHandle.ToInt64());
        var accentR = (byte)(60 + (seed * 37 % 140));
        var accentG = (byte)(80 + (seed * 73 % 130));
        var accentB = (byte)(100 + (seed * 19 % 140));

        for (var y = 0; y < height; y++)
        {
            var isHeader = y < Math.Max(8, height / 7);
            for (var x = 0; x < width; x++)
            {
                var offset = y * stride + x * 4;
                if (isHeader)
                {
                    pixels[offset] = accentB;
                    pixels[offset + 1] = accentG;
                    pixels[offset + 2] = accentR;
                    pixels[offset + 3] = 255;
                }
                else
                {
                    var cardInset = x > 14 && x < width - 14 && y > height / 4 && y < height - 14;
                    pixels[offset] = cardInset ? (byte)242 : (byte)228;
                    pixels[offset + 1] = cardInset ? (byte)244 : (byte)231;
                    pixels[offset + 2] = cardInset ? (byte)247 : (byte)236;
                    pixels[offset + 3] = 255;
                }
            }
        }

        return new WindowThumbnailBytes(width, height, stride, pixels);
    }

    public Task<WindowThumbnailBytes?> GetAppIconAsync(
        nint windowHandle,
        int size = 32,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var candidate = _candidatesFactory().FirstOrDefault(item => item.Handle == windowHandle);
        if (candidate is null || size <= 0)
        {
            return Task.FromResult<WindowThumbnailBytes?>(null);
        }

        var clamped = Math.Clamp(size, 16, 64);
        var stride = clamped * 4;
        var pixels = new byte[stride * clamped];
        var seed = unchecked((uint)windowHandle.ToInt64());
        var r = (byte)(50 + (seed * 53 % 160));
        var g = (byte)(90 + (seed * 29 % 140));
        var b = (byte)(140 + (seed * 41 % 100));

        for (var y = 0; y < clamped; y++)
        {
            for (var x = 0; x < clamped; x++)
            {
                var offset = y * stride + x * 4;
                var border = x < 2 || y < 2 || x >= clamped - 2 || y >= clamped - 2;
                pixels[offset] = border ? (byte)220 : b;
                pixels[offset + 1] = border ? (byte)220 : g;
                pixels[offset + 2] = border ? (byte)220 : r;
                pixels[offset + 3] = border ? (byte)0 : (byte)255;
            }
        }

        return Task.FromResult<WindowThumbnailBytes?>(new WindowThumbnailBytes(clamped, clamped, stride, pixels));
    }
}
