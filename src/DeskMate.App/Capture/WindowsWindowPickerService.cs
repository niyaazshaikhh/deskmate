using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DeskMate.Application.Capture;

namespace DeskMate.App.Capture;

/// <summary>Snapshot of Win32 window attributes evaluated by <see cref="WindowDiscoveryFilter"/>.</summary>
public readonly record struct Win32WindowInspection(
    nint Handle,
    bool IsVisible,
    int TitleLength,
    string? Title,
    bool IsCloaked,
    nuint ExStyle,
    nint OwnerHandle,
    int Width,
    int Height,
    bool IsMinimized,
    uint ProcessId,
    uint CurrentProcessId,
    string? ClassName);

/// <summary>
/// Pure Win32 window filtering and thumbnail geometry rules shared by <see cref="WindowsWindowPickerService"/>
/// and unit tests.
/// </summary>
public static class WindowDiscoveryFilter
{
    public const nuint WsExToolWindow = 0x00000080;
    public const nuint WsExNoActivate = 0x08000000;
    public const nuint WsExAppWindow = 0x00040000;

    private static readonly HashSet<string> ExcludedShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "DV2ControlHost",
        "EdgeUiInputTopWndClass",
        "Windows.UI.Core.CoreWindow"
    };

    public static bool ShouldIncludeWindow(in Win32WindowInspection window)
    {
        if (window.Handle == nint.Zero || !window.IsVisible)
        {
            return false;
        }

        if (window.CurrentProcessId != 0 && window.ProcessId == window.CurrentProcessId)
        {
            return false;
        }

        if (window.TitleLength <= 0 || string.IsNullOrWhiteSpace(window.Title))
        {
            return false;
        }

        if (window.IsCloaked)
        {
            return false;
        }

        if ((window.ExStyle & WsExToolWindow) != 0)
        {
            return false;
        }

        if ((window.ExStyle & WsExNoActivate) != 0 && (window.ExStyle & WsExAppWindow) == 0)
        {
            return false;
        }

        if (window.OwnerHandle != nint.Zero && (window.ExStyle & WsExAppWindow) == 0)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(window.ClassName) && ExcludedShellClasses.Contains(window.ClassName))
        {
            return false;
        }

        if (!window.IsMinimized && (window.Width <= 1 || window.Height <= 1))
        {
            return false;
        }

        return true;
    }

    public static (int TargetWidth, int TargetHeight) ComputeThumbnailSize(
        int sourceWidth,
        int sourceHeight,
        int maxWidth,
        int maxHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || maxWidth <= 0 || maxHeight <= 0)
        {
            return (0, 0);
        }

        var scale = Math.Min(1.0d, Math.Min((double)maxWidth / sourceWidth, (double)maxHeight / sourceHeight));
        var targetWidth = Math.Clamp((int)Math.Round(sourceWidth * scale), 1, maxWidth);
        var targetHeight = Math.Clamp((int)Math.Round(sourceHeight * scale), 1, maxHeight);
        return (targetWidth, targetHeight);
    }
}

/// <summary>
/// Windows desktop implementation of <see cref="IWindowPickerService"/> using direct Win32/DWM/GDI P/Invoke
/// with deterministic GDI handle and DIB cleanup.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsWindowPickerService : IWindowPickerService
{
    private const int GwlExStyle = -20;
    private const int GclpHIcon = -14;
    private const int GclpHIconSm = -34;
    private const uint GwOwner = 4;
    private const uint DwmwaExtendedFrameBounds = 9;
    private const uint DwmwaCloaked = 14;
    private const uint PwRenderFullContent = 0x00000002;
    private const int Halftone = 4;
    private const uint SrcCopy = 0x00CC0020;
    private const uint DibRgbColors = 0;
    private const uint BiRgb = 0;
    private const uint WmGetIcon = 0x007F;
    private const nuint IconSmall = 0;
    private const nuint IconBig = 1;
    private const nuint IconSmall2 = 2;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint DiMask = 0x0001;
    private const uint DiNormal = 0x0003;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiSmallIcon = 0x000000001;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private const uint GaRoot = 2;
    private const int SwRestore = 9;

    private static readonly uint CurrentPid = unchecked((uint)Environment.ProcessId);

    private readonly ICaptureScopeGuard? _scopeGuard;
    private readonly PickerWorkQueue _work = new();

    public Task<IDisposable?> DrainPendingWorkAsync(TimeSpan timeout) => _work.DrainPendingWorkAsync(timeout);

    public WindowsWindowPickerService(ICaptureScopeGuard? scopeGuard = null)
    {
        _scopeGuard = scopeGuard;
    }

    /// <summary>Marks a floating overlay window with WS_EX_TOOLWINDOW so Windows Alt+Tab and Task View exclude it.</summary>
    internal static void HideFromAltTabAndTaskView(nint windowHandle)
    {
        if (!OperatingSystem.IsWindows() || windowHandle == nint.Zero)
        {
            return;
        }

        var exStyle = unchecked((nuint)GetWindowLongPtrSafe(windowHandle, GwlExStyle));
        var updated = (exStyle | WindowDiscoveryFilter.WsExToolWindow) & ~WindowDiscoveryFilter.WsExAppWindow;
        if (updated != exStyle)
        {
            _ = SetWindowLongPtrSafe(windowHandle, GwlExStyle, unchecked((nint)updated));
            _ = SetWindowPos(
                windowHandle,
                nint.Zero,
                0,
                0,
                0,
                0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
    }

    /// <summary>Places a non-activated floating overlay at the top of the Win32 topmost Z-order.</summary>
    internal static void PromoteTopmostWithoutActivating(nint windowHandle)
    {
        if (!OperatingSystem.IsWindows() || windowHandle == nint.Zero)
        {
            return;
        }

        _ = SetWindowPos(
            windowHandle,
            new nint(-1),
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    public Task<IReadOnlyList<OpenWindowCandidate>> GetOpenWindowsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _scopeGuard?.EnsureEnumerationPermitted(nameof(GetOpenWindowsAsync));
        return _work.RunAsync(token => Task.Run<IReadOnlyList<OpenWindowCandidate>>(() =>
        {
            token.ThrowIfCancellationRequested();
            _scopeGuard?.EnsureEnumerationPermitted(nameof(GetOpenWindowsAsync));
            if (!OperatingSystem.IsWindows())
            {
                return Array.Empty<OpenWindowCandidate>();
            }

            var results = new List<OpenWindowCandidate>();
            var processNames = new Dictionary<uint, string>();

            _ = EnumWindows((hWnd, lParam) =>
            {
                if (token.IsCancellationRequested)
                {
                    return false;
                }

                if (TryCreateCandidate(hWnd, processNames) is { } candidate)
                {
                    results.Add(candidate);
                }

                return true;
            }, nint.Zero);

            token.ThrowIfCancellationRequested();
            // Stable partition: visible live thumbnails first, minimized windows after.
            return results.OrderBy(item => item.IsMinimized).ToArray();
        }, token), ct);
    }

    public OpenWindowCandidate? GetCurrentForegroundWindow()
    {
        if (!OperatingSystem.IsWindows() || _scopeGuard?.IsWindowLocked == true)
        {
            return null;
        }

        var foregroundHwnd = GetForegroundWindow();
        if (foregroundHwnd == nint.Zero)
        {
            return null;
        }

        var rootHwnd = GetAncestor(foregroundHwnd, GaRoot);
        var candidateHwnd = rootHwnd != nint.Zero ? rootHwnd : foregroundHwnd;
        return TryCreateCandidate(candidateHwnd, processNames: null);
    }

    public bool TryFocusWindow(nint windowHandle, int expectedProcessId = 0)
    {
        var processId = GetOwningProcessId(windowHandle);
        if (processId <= 0 || (expectedProcessId > 0 && expectedProcessId != processId) ||
            _scopeGuard?.IsAccessPermitted(windowHandle, processId) == false)
        {
            return false;
        }

        if (IsIconic(windowHandle))
        {
            _ = ShowWindow(windowHandle, SwRestore);
        }

        return GetOwningProcessId(windowHandle) == processId && SetForegroundWindow(windowHandle);
    }

    public bool ValidateWindowIntegrity(nint windowHandle, int expectedProcessId)
    {
        var processId = GetOwningProcessId(windowHandle);
        return processId > 0 && (expectedProcessId <= 0 || processId == expectedProcessId);
    }

    private static int GetOwningProcessId(nint windowHandle) =>
        OperatingSystem.IsWindows() && windowHandle != nint.Zero &&
        GetWindowThreadProcessId(windowHandle, out var processId) != 0
            ? unchecked((int)processId)
            : 0;

    private OpenWindowCandidate? TryCreateCandidate(nint hWnd, Dictionary<uint, string>? processNames)
    {
        if (hWnd == nint.Zero || !IsWindow(hWnd) || !IsWindowVisible(hWnd))
        {
            return null;
        }

        var titleLength = GetWindowTextLengthW(hWnd);
        if (titleLength <= 0)
        {
            return null;
        }

        _ = GetWindowThreadProcessId(hWnd, out var processId);
        if (processId == 0 || processId == CurrentPid)
        {
            return null;
        }

        var isCloaked = DwmGetWindowAttributeInt(hWnd, DwmwaCloaked, out var cloaked) == 0 && cloaked != 0;
        var exStyle = unchecked((nuint)GetWindowLongPtrSafe(hWnd, GwlExStyle));
        var ownerHandle = GetWindow(hWnd, GwOwner);
        var isMinimized = IsIconic(hWnd);
        var hasRect = GetWindowRect(hWnd, out var rect);
        var width = hasRect ? rect.Right - rect.Left : 0;
        var height = hasRect ? rect.Bottom - rect.Top : 0;
        var title = ReadWindowText(hWnd, titleLength);
        var className = ReadClassName(hWnd);

        var inspection = new Win32WindowInspection(
            Handle: hWnd,
            IsVisible: true,
            TitleLength: titleLength,
            Title: title,
            IsCloaked: isCloaked,
            ExStyle: exStyle,
            OwnerHandle: ownerHandle,
            Width: width,
            Height: height,
            IsMinimized: isMinimized,
            ProcessId: processId,
            CurrentProcessId: CurrentPid,
            ClassName: className);

        if (!WindowDiscoveryFilter.ShouldIncludeWindow(inspection) || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        string processName;
        if (processNames is not null)
        {
            if (!processNames.TryGetValue(processId, out processName!))
            {
                processName = ResolveProcessName(processId);
                processNames[processId] = processName;
            }
        }
        else
        {
            processName = ResolveProcessName(processId);
        }

        return new OpenWindowCandidate(
            hWnd,
            title.Trim(),
            processName,
            isMinimized,
            unchecked((int)processId));
    }

    public Task<WindowThumbnailBytes?> CaptureThumbnailAsync(
        nint windowHandle,
        int maxWidth = 320,
        int maxHeight = 180,
        CancellationToken ct = default,
        int expectedProcessId = 0) =>
        RunMediaAsync(windowHandle, expectedProcessId, nameof(CaptureThumbnailAsync),
            (processId, token) => CaptureThumbnailCore(windowHandle, processId, maxWidth, maxHeight, token), ct);

    public Task<WindowThumbnailBytes?> GetAppIconAsync(
        nint windowHandle,
        int size = 32,
        CancellationToken ct = default,
        int expectedProcessId = 0) =>
        RunMediaAsync(windowHandle, expectedProcessId, nameof(GetAppIconAsync),
            (_, token) => ExtractAppIconCore(windowHandle, size, token), ct);

    private Task<WindowThumbnailBytes?> RunMediaAsync(
        nint windowHandle,
        int expectedProcessId,
        string operation,
        Func<int, CancellationToken, WindowThumbnailBytes?> load,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var processId = GetOwningProcessId(windowHandle);
        _scopeGuard?.EnsureWindowAccessPermitted(windowHandle, processId, operation);
        if (processId <= 0 || (expectedProcessId > 0 && processId != expectedProcessId))
        {
            return Task.FromResult<WindowThumbnailBytes?>(null);
        }

        return _work.RunAsync(token => Task.Run(() =>
        {
            var liveProcessId = GetOwningProcessId(windowHandle);
            _scopeGuard?.EnsureWindowAccessPermitted(windowHandle, liveProcessId, operation);
            if (liveProcessId != processId)
            {
                return null;
            }

            var result = load(processId, token);
            token.ThrowIfCancellationRequested();
            return GetOwningProcessId(windowHandle) == processId ? result : null;
        }, token), ct);
    }

    private static WindowThumbnailBytes? CaptureThumbnailCore(
        nint hWnd,
        int processId,
        int maxWidth,
        int maxHeight,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (maxWidth <= 0 ||
            maxHeight <= 0 ||
            !IsWindow(hWnd) ||
            !IsWindowVisible(hWnd) ||
            IsIconic(hWnd) ||
            !GetWindowRect(hWnd, out var winRect))
        {
            return null;
        }

        // A 4096 x 4096 source at 32 bits per pixel consumes 64 MiB.
        const int maxSourceSide = 4096;
        var width = (long)winRect.Right - winRect.Left;
        var height = (long)winRect.Bottom - winRect.Top;
        if (width is <= 1 or > maxSourceSide || height is <= 1 or > maxSourceSide)
        {
            return null;
        }

        var fullWidth = (int)width;
        var fullHeight = (int)height;
        var srcX = 0;
        var srcY = 0;
        var srcWidth = fullWidth;
        var srcHeight = fullHeight;
        if (DwmGetWindowAttributeRect(hWnd, DwmwaExtendedFrameBounds, out var frameRect) == 0)
        {
            var clampedLeft = Math.Clamp(frameRect.Left - winRect.Left, 0, fullWidth - 1);
            var clampedTop = Math.Clamp(frameRect.Top - winRect.Top, 0, fullHeight - 1);
            var clampedWidth = frameRect.Right - frameRect.Left;
            var clampedHeight = frameRect.Bottom - frameRect.Top;
            if (clampedWidth > 1 && clampedHeight > 1)
            {
                srcX = clampedLeft;
                srcY = clampedTop;
                srcWidth = Math.Min(clampedWidth, fullWidth - clampedLeft);
                srcHeight = Math.Min(clampedHeight, fullHeight - clampedTop);
            }
        }

        var (targetWidth, targetHeight) = WindowDiscoveryFilter.ComputeThumbnailSize(srcWidth, srcHeight, maxWidth, maxHeight);
        if (targetWidth <= 0 || targetHeight <= 0)
        {
            return null;
        }

        var screenDc = GetDC(nint.Zero);
        if (screenDc == nint.Zero)
        {
            return null;
        }

        var fullDc = nint.Zero;
        var fullBitmap = nint.Zero;
        var oldFullBitmap = nint.Zero;
        var destDc = nint.Zero;
        var destBitmap = nint.Zero;
        var oldDestBitmap = nint.Zero;

        try
        {
            fullDc = CreateCompatibleDC(screenDc);
            ct.ThrowIfCancellationRequested();
            fullBitmap = CreateCompatibleBitmap(screenDc, fullWidth, fullHeight);
            if (fullDc == nint.Zero || fullBitmap == nint.Zero)
            {
                return null;
            }

            oldFullBitmap = SelectObject(fullDc, fullBitmap);
            ct.ThrowIfCancellationRequested();
            if (GetOwningProcessId(hWnd) != processId)
            {
                return null;
            }

            var printed = PrintWindow(hWnd, fullDc, PwRenderFullContent);
            ct.ThrowIfCancellationRequested();
            if (!printed && GetOwningProcessId(hWnd) == processId)
            {
                printed = PrintWindow(hWnd, fullDc, 0);
                ct.ThrowIfCancellationRequested();
            }

            if (!printed)
            {
                return null;
            }

            destDc = CreateCompatibleDC(screenDc);
            if (destDc == nint.Zero)
            {
                return null;
            }

            var bmi = CreateTopDownBgraBitmapInfo(targetWidth, targetHeight);
            ct.ThrowIfCancellationRequested();
            destBitmap = CreateDIBSection(destDc, ref bmi, DibRgbColors, out var bitsPtr, nint.Zero, 0);
            if (destBitmap == nint.Zero || bitsPtr == nint.Zero)
            {
                return null;
            }

            oldDestBitmap = SelectObject(destDc, destBitmap);
            _ = SetStretchBltMode(destDc, Halftone);
            _ = SetBrushOrgEx(destDc, 0, 0, nint.Zero);
            if (!StretchBlt(destDc, 0, 0, targetWidth, targetHeight, fullDc, srcX, srcY, srcWidth, srcHeight, SrcCopy))
            {
                return null;
            }

            _ = GdiFlush();
            ct.ThrowIfCancellationRequested();

            var stride = targetWidth * 4;
            var pixels = new byte[stride * targetHeight];
            Marshal.Copy(bitsPtr, pixels, 0, pixels.Length);

            // Classic GDI controls often write alpha 0x00 into captured DIBs; ensure opaque presentation.
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }

            return new WindowThumbnailBytes(targetWidth, targetHeight, stride, pixels);
        }
        finally
        {
            if (oldDestBitmap != nint.Zero && destDc != nint.Zero)
            {
                _ = SelectObject(destDc, oldDestBitmap);
            }

            if (destBitmap != nint.Zero)
            {
                _ = DeleteObject(destBitmap);
            }

            if (destDc != nint.Zero)
            {
                _ = DeleteDC(destDc);
            }

            if (oldFullBitmap != nint.Zero && fullDc != nint.Zero)
            {
                _ = SelectObject(fullDc, oldFullBitmap);
            }

            if (fullBitmap != nint.Zero)
            {
                _ = DeleteObject(fullBitmap);
            }

            if (fullDc != nint.Zero)
            {
                _ = DeleteDC(fullDc);
            }

            _ = ReleaseDC(nint.Zero, screenDc);
        }
    }

    private static WindowThumbnailBytes? ExtractAppIconCore(nint hWnd, int size, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (size <= 0 || !IsWindow(hWnd))
        {
            return null;
        }

        var clampedSize = Math.Clamp(size, 16, 64);
        var (hIcon, ownsIcon) = ResolveWindowIcon(hWnd);
        if (hIcon == nint.Zero)
        {
            return null;
        }

        var screenDc = nint.Zero;
        var memDc = nint.Zero;
        var dibBitmap = nint.Zero;
        var oldBitmap = nint.Zero;

        try
        {
            screenDc = GetDC(nint.Zero);
            memDc = screenDc != nint.Zero ? CreateCompatibleDC(screenDc) : nint.Zero;
            if (memDc == nint.Zero)
            {
                return null;
            }

            var bmi = CreateTopDownBgraBitmapInfo(clampedSize, clampedSize);
            ct.ThrowIfCancellationRequested();
            dibBitmap = CreateDIBSection(memDc, ref bmi, DibRgbColors, out var bitsPtr, nint.Zero, 0);
            if (dibBitmap == nint.Zero || bitsPtr == nint.Zero)
            {
                return null;
            }

            oldBitmap = SelectObject(memDc, dibBitmap);
            if (!DrawIconEx(memDc, 0, 0, hIcon, clampedSize, clampedSize, 0, nint.Zero, DiNormal))
            {
                return null;
            }

            _ = GdiFlush();
            if (ct.IsCancellationRequested)
            {
                return null;
            }

            var stride = clampedSize * 4;
            var pixels = new byte[stride * clampedSize];
            Marshal.Copy(bitsPtr, pixels, 0, pixels.Length);

            var hasAlpha = false;
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                {
                    hasAlpha = true;
                    break;
                }
            }

            if (!hasAlpha)
            {
                // Legacy 24-bit icons render RGB with alpha=0; draw DI_MASK into a clean buffer to recover transparency.
                var maskBytes = new byte[pixels.Length];
                Array.Fill(maskBytes, (byte)255);
                Marshal.Copy(maskBytes, 0, bitsPtr, maskBytes.Length);
                if (DrawIconEx(memDc, 0, 0, hIcon, clampedSize, clampedSize, 0, nint.Zero, DiMask))
                {
                    _ = GdiFlush();
                    Marshal.Copy(bitsPtr, maskBytes, 0, maskBytes.Length);
                    for (var i = 0; i < pixels.Length; i += 4)
                    {
                        var isTransparent = maskBytes[i] == 255 && maskBytes[i + 1] == 255 && maskBytes[i + 2] == 255;
                        pixels[i + 3] = isTransparent ? (byte)0 : (byte)255;
                    }
                }
                else
                {
                    for (var i = 0; i < pixels.Length; i += 4)
                    {
                        if ((pixels[i] | pixels[i + 1] | pixels[i + 2]) != 0)
                        {
                            pixels[i + 3] = 255;
                        }
                    }
                }
            }

            return new WindowThumbnailBytes(clampedSize, clampedSize, stride, pixels);
        }
        finally
        {
            if (oldBitmap != nint.Zero && memDc != nint.Zero)
            {
                _ = SelectObject(memDc, oldBitmap);
            }

            if (dibBitmap != nint.Zero)
            {
                _ = DeleteObject(dibBitmap);
            }

            if (memDc != nint.Zero)
            {
                _ = DeleteDC(memDc);
            }

            if (screenDc != nint.Zero)
            {
                _ = ReleaseDC(nint.Zero, screenDc);
            }

            if (ownsIcon && hIcon != nint.Zero)
            {
                _ = DestroyIcon(hIcon);
            }
        }
    }

    private static (nint Handle, bool OwnsHandle) ResolveWindowIcon(nint hWnd)
    {
        if (TrySendGetIcon(hWnd, IconSmall2, out var hIcon) ||
            TrySendGetIcon(hWnd, IconSmall, out hIcon) ||
            TrySendGetIcon(hWnd, IconBig, out hIcon))
        {
            return (hIcon, OwnsHandle: false);
        }

        hIcon = GetClassLongPtrSafe(hWnd, GclpHIconSm);
        if (hIcon != nint.Zero)
        {
            return (hIcon, OwnsHandle: false);
        }

        hIcon = GetClassLongPtrSafe(hWnd, GclpHIcon);
        if (hIcon != nint.Zero)
        {
            return (hIcon, OwnsHandle: false);
        }

        _ = GetWindowThreadProcessId(hWnd, out var pid);
        var exePath = TryQueryProcessExecutablePath(pid);
        if (!string.IsNullOrEmpty(exePath))
        {
            var shfi = new SHFILEINFOW();
            if (SHGetFileInfoW(exePath, 0, ref shfi, (uint)Marshal.SizeOf<SHFILEINFOW>(), ShgfiIcon | ShgfiSmallIcon) != nint.Zero &&
                shfi.hIcon != nint.Zero)
            {
                return (shfi.hIcon, OwnsHandle: true);
            }
        }

        return (nint.Zero, OwnsHandle: false);
    }

    private static bool TrySendGetIcon(nint hWnd, nuint iconType, out nint hIcon)
    {
        hIcon = nint.Zero;
        if (SendMessageTimeoutW(hWnd, WmGetIcon, iconType, nint.Zero, SmtoAbortIfHung, 100, out var result) != nint.Zero &&
            result != nint.Zero)
        {
            hIcon = result;
            return true;
        }

        return false;
    }

    private static string ResolveProcessName(uint processId)
    {
        var exePath = TryQueryProcessExecutablePath(processId);
        if (!string.IsNullOrEmpty(exePath))
        {
            var fileName = Path.GetFileNameWithoutExtension(exePath);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                return fileName;
            }
        }

        return "Application";
    }

    private static string? TryQueryProcessExecutablePath(uint processId)
    {
        if (processId == 0)
        {
            return null;
        }

        var hProcess = OpenProcess(ProcessQueryLimitedInformation, bInheritHandle: false, processId);
        if (hProcess == nint.Zero)
        {
            return null;
        }

        var buffer = ArrayPool<char>.Shared.Rent(1024);
        try
        {
            var capacity = (uint)buffer.Length;
            if (QueryFullProcessImageNameW(hProcess, 0, buffer, ref capacity) && capacity > 0)
            {
                return new string(buffer, 0, (int)capacity);
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
            _ = CloseHandle(hProcess);
        }

        return null;
    }

    private static string? ReadWindowText(nint hWnd, int expectedLength)
    {
        var capacity = Math.Max(expectedLength + 2, 2);
        var buffer = ArrayPool<char>.Shared.Rent(capacity);
        try
        {
            var copied = GetWindowTextW(hWnd, buffer, buffer.Length);
            return copied > 0 ? new string(buffer, 0, copied) : null;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    private static string? ReadClassName(nint hWnd)
    {
        var buffer = ArrayPool<char>.Shared.Rent(256);
        try
        {
            var copied = GetClassNameW(hWnd, buffer, buffer.Length);
            return copied > 0 ? new string(buffer, 0, copied) : null;
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    private static BITMAPINFO CreateTopDownBgraBitmapInfo(int width, int height) =>
        new()
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BiRgb
            }
        };

    private static nint GetWindowLongPtrSafe(nint hWnd, int nIndex) =>
        nint.Size == 8 ? GetWindowLongPtrW(hWnd, nIndex) : GetWindowLongW(hWnd, nIndex);

    private static nint SetWindowLongPtrSafe(nint hWnd, int nIndex, nint dwNewLong) =>
        nint.Size == 8 ? SetWindowLongPtrW(hWnd, nIndex, dwNewLong) : SetWindowLongW(hWnd, nIndex, dwNewLong);

    private static nint GetClassLongPtrSafe(nint hWnd, int nIndex) =>
        nint.Size == 8 ? GetClassLongPtrW(hWnd, nIndex) : GetClassLongW(hWnd, nIndex);

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint gaFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hWnd, [Out] char[] lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hWnd, [Out] char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hWnd, uint uCmd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern nint GetWindowLongW(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern nint SetWindowLongW(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    private static extern nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern nint GetClassLongW(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern nint GetClassLongPtrW(nint hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeoutW(
        nint hWnd,
        uint msg,
        nuint wParam,
        nint lParam,
        uint fuFlags,
        uint uTimeout,
        out nint lpdwResult);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(nint hWnd, nint hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DrawIconEx(
        nint hdc,
        int xLeft,
        int yTop,
        nint hIcon,
        int cxWidth,
        int cyWidth,
        uint istepIfAniCur,
        nint hbrFlickerFreeDraw,
        uint diFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(
        nint hdc,
        [In] ref BITMAPINFO pbmi,
        uint usage,
        out nint ppvBits,
        nint hSection,
        uint offset);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint h);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint ho);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(nint hdc, int mode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetBrushOrgEx(nint hdc, int x, int y, nint lppt);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(
        nint hdcDest,
        int xDest,
        int yDest,
        int wDest,
        int hDest,
        nint hdcSrc,
        int xSrc,
        int ySrc,
        int wSrc,
        int hSrc,
        uint rop);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetWindowAttributeInt(nint hWnd, uint dwAttribute, out int pvAttribute, int cbAttribute = 4);

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetWindowAttributeRect(nint hWnd, uint dwAttribute, out RECT pvAttribute, int cbAttribute = 16);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfoW(string pszPath, uint dwFileAttributes, ref SHFILEINFOW psfi, uint cbFileInfo, uint uFlags);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, [Out] char[] lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);
}
