using System.Runtime.InteropServices;
using Avalonia;
using DeskMate.App.Capture;
using DeskMate.App.Views.Overlay;
using DeskMate.Application.Capture;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class OverlayCaptureExclusionTests
{
    private const string LiveTestEnvVar = "DESKMATE_RUN_LIVE_WGC_OVERLAY_TEST";

    [Theory]
    [InlineData(Architecture.X64, false, false, false, false)]
    [InlineData(Architecture.X64, true, false, false, true)]
    [InlineData(Architecture.X64, false, true, false, true)]
    [InlineData(Architecture.Arm64, false, false, false, false)]
    [InlineData(Architecture.Arm64, true, false, false, false)]
    [InlineData(Architecture.Arm64, true, true, false, true)]
    [InlineData(Architecture.X86, true, false, false, false)]
    public void OverlayCaptureExclusionPolicy_EnforcesFailClosedMatrix(
        Architecture arch,
        bool isExclusionVerified,
        bool isDebugPreview,
        bool allowArm64Override,
        bool expected)
    {
        Assert.Equal(
            expected,
            OverlayCaptureExclusionPolicy.ShouldAllowLiveCaptureOverlay(
                arch,
                isExclusionVerified,
                isDebugPreview,
                allowArm64Override));
    }

    [Fact]
    public void OverlayCaptureExclusionPolicy_X64AndArm64OverrideMatchBuildAndVerificationState()
    {
        Assert.True(OverlayCaptureExclusionPolicy.IsX64Verified);
        Assert.True(
            OverlayCaptureExclusionPolicy.ShouldAllowLiveCaptureOverlay(
                Architecture.X64,
                isExclusionVerified: true,
                isDebugPreview: false));
        Assert.False(
            OverlayCaptureExclusionPolicy.ShouldAllowLiveCaptureOverlay(
                Architecture.Arm64,
                isExclusionVerified: true,
                isDebugPreview: false,
                allowUnverifiedArm64DebugOverride: false));

#if DEBUG
        Assert.True(OverlayCaptureExclusionPolicy.ShouldAllowLiveCaptureOverlay(
            Architecture.Arm64,
            isExclusionVerified: true,
            isDebugPreview: false,
            allowUnverifiedArm64DebugOverride: true));
#else
        Assert.False(OverlayCaptureExclusionPolicy.ShouldAllowLiveCaptureOverlay(
            Architecture.Arm64,
            isExclusionVerified: true,
            isDebugPreview: false,
            allowUnverifiedArm64DebugOverride: true));
#endif
    }

    [Fact]
    public void FramePixelInspector_DetectsMagentaMarkerAndConfirmsZeroLeakage()
    {
        const int width = 64;
        const int height = 64;
        var buffer = new byte[width * height * 4];

        // Fill entire buffer with solid blue target (#0044FF => BGRA: FF, 44, 00, FF).
        FillRectBgra(buffer, width, 0, 0, width, height, r: 0, g: 68, b: 255);
        Assert.Equal(0, FramePixelInspector.CountMagentaMarkerPixels(buffer, width, height));
        Assert.Equal(width * height, FramePixelInspector.CountBlueTargetPixels(buffer, width, height));

        // Paint a 16x16 solid magenta (#FF00FF) overlay region at (20, 20).
        FillRectBgra(buffer, width, 20, 20, 16, 16, r: 255, g: 0, b: 255);
        Assert.Equal(256, FramePixelInspector.CountMagentaMarkerPixels(buffer, width, height));
        Assert.Equal(256, FramePixelInspector.CountMagentaMarkerPixels(buffer, width, height, 18, 18, 20, 20));
        Assert.Equal(0, FramePixelInspector.CountMagentaMarkerPixels(buffer, width, height, 0, 0, 16, 16));
    }

    [Fact]
    public void TryExcludeOverlay_ReturnsFalseForZeroHandle()
    {
        Assert.False(WindowsScreenCaptureService.TryExcludeOverlay(nint.Zero));
        Assert.False(WindowsScreenCaptureService.TryExcludeOverlay(nint.Zero, out var win32Error, out var actualAffinity));
        Assert.Equal(0, win32Error);
        Assert.Equal(0u, actualAffinity);
    }

    [Fact]
    public void ZeroFlashLifecycle_KeepsWindowOpacityConfigured_HidesRootUntilVerified_AndFailsClosed()
    {
        var failedAffinity = OverlayCaptureExclusionPolicy.EvaluateOpenedVerificationCore(
            Architecture.X64,
            requireCaptureExclusion: true,
            exclusionSucceeded: false,
            isDebugPreview: false,
            configuredOpacity: 1.0,
            isX64Verified: true,
            allowUnverifiedArm64DebugOverride: false);
        Assert.False(failedAffinity.IsCaptureExclusionVerified);
        Assert.False(failedAffinity.ShouldReveal);
        Assert.True(failedAffinity.ShouldCloseFailClosed);
        Assert.Equal(1.0, failedAffinity.WindowOpacity, precision: 3);
        Assert.False(failedAffinity.RootIsVisible);
        Assert.Equal(0d, failedAffinity.RootOpacity);
        Assert.False(failedAffinity.Topmost);

        var unverifiedX64 = OverlayCaptureExclusionPolicy.EvaluateOpenedVerificationCore(
            Architecture.X64,
            requireCaptureExclusion: true,
            exclusionSucceeded: true,
            isDebugPreview: false,
            configuredOpacity: 1.0,
            isX64Verified: false,
            allowUnverifiedArm64DebugOverride: false);
        Assert.True(unverifiedX64.IsCaptureExclusionVerified);
        Assert.False(unverifiedX64.IsPolicyAllowed);
        Assert.False(unverifiedX64.ShouldReveal);
        Assert.True(unverifiedX64.ShouldCloseFailClosed);
        Assert.False(unverifiedX64.RootIsVisible);
        Assert.Equal(0d, unverifiedX64.RootOpacity);

        var verifiedX64 = OverlayCaptureExclusionPolicy.EvaluateOpenedVerificationCore(
            Architecture.X64,
            requireCaptureExclusion: true,
            exclusionSucceeded: true,
            isDebugPreview: false,
            configuredOpacity: 0.75,
            isX64Verified: true,
            allowUnverifiedArm64DebugOverride: false);
        Assert.True(verifiedX64.IsCaptureExclusionVerified);
        Assert.True(verifiedX64.IsPolicyAllowed);
        Assert.True(verifiedX64.ShouldReveal);
        Assert.False(verifiedX64.ShouldCloseFailClosed);
        Assert.Equal(0.75, verifiedX64.WindowOpacity, precision: 3);
        Assert.True(verifiedX64.RootIsVisible);
        Assert.Equal(1.0, verifiedX64.RootOpacity, precision: 3);
        Assert.True(verifiedX64.Topmost);
    }

    [Theory]
    [InlineData(1.0, 100, -5000, -5000, 56)]
    [InlineData(1.25, 100, -120, -40, 70)]
    [InlineData(1.5, 150, 99999, 99999, 126)]
    [InlineData(2.0, 75, 4000, -800, 84)]
    public void DpiAwareCoordinateClamping_KeepsSavedOverlayInsideWorkingAreaBounds(
        double scaling,
        int sizePercent,
        int savedX,
        int savedY,
        int expectedPhysicalSize)
    {
        var display = new OverlayDisplayBounds(
            WorkAreaX: 0,
            WorkAreaY: 0,
            WorkAreaWidth: 1920,
            WorkAreaHeight: 1032,
            Scaling: scaling);

        var clamped = SessionOverlayWindow.ResolveInitialPosition(
            new PixelPoint(savedX, savedY),
            display,
            sizePercent);

        Assert.InRange(clamped.X, display.WorkAreaX, display.WorkAreaX + display.WorkAreaWidth - expectedPhysicalSize);
        Assert.InRange(clamped.Y, display.WorkAreaY, display.WorkAreaY + display.WorkAreaHeight - expectedPhysicalSize);
    }

    [Fact]
    public async Task LiveWgc_ExcludesVerifiedOverlayFromBothMonitorAndWindowFrames()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(LiveTestEnvVar)?.Trim(), "1", StringComparison.Ordinal))
        {
            return;
        }

        Assert.True(OperatingSystem.IsWindows(), "Live WGC overlay test requires Windows.");
        var ct = TestContext.Current.CancellationToken;

        using var harness = new Win32OverlayTestHarness();
        await harness.StartAsync(ct);

        // 1. Main-display (CreateForMonitor): positive control BEFORE exclusion, then verify 0% leakage AFTER.
        var monitorGuard = new CaptureScopeGuard();
        await using (var monitorCapture = new WindowsScreenCaptureService(monitorGuard, (_, _) => true))
        {
            var tcsPre = new TaskCompletionSource<CapturedFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<CapturedFrame>? tcsPost = null;
            var acceptPostAfterUtc = DateTimeOffset.MaxValue;

            monitorCapture.FrameCaptured += (_, frame) =>
            {
                if (!tcsPre.Task.IsCompleted)
                {
                    tcsPre.TrySetResult(frame);
                }
                else if (tcsPost is not null && frame.CapturedAtUtc >= acceptPostAfterUtc)
                {
                    tcsPost.TrySetResult(frame);
                }
            };

            await monitorCapture.StartAsync(
                new CaptureStartOptions(CaptureSource.FullScreen, 0, 0, TimeSpan.FromMilliseconds(120)),
                ct);

            var preFrame = await tcsPre.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            var (prePixels, preW, preH) = await DecodeJpegToBgraAsync(preFrame.EncodedBytes, ct);
            var preMagentaCount = FramePixelInspector.CountMagentaMarkerPixels(prePixels, preW, preH);

            Assert.True(
                preMagentaCount >= 500,
                $"Positive control failed: expected >= 500 visible magenta overlay pixels before exclusion, observed {preMagentaCount} in {preW}x{preH} ({harness.GetDiagnostics()}). Run in an interactive WinSta0\\Default session.");

            // Now apply WDA_EXCLUDEFROMCAPTURE with GetWindowDisplayAffinity read-back check.
            Assert.True(
                WindowsScreenCaptureService.TryExcludeOverlay(harness.OverlayHwnd),
                "TryExcludeOverlay / GetWindowDisplayAffinity read-back failed.");

            await Task.Delay(350, ct);
            acceptPostAfterUtc = DateTimeOffset.UtcNow;
            tcsPost = new TaskCompletionSource<CapturedFrame>(TaskCreationOptions.RunContinuationsAsynchronously);

            var postFrame = await tcsPost.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            var (postPixels, postW, postH) = await DecodeJpegToBgraAsync(postFrame.EncodedBytes, ct);
            var postMagentaCount = FramePixelInspector.CountMagentaMarkerPixels(postPixels, postW, postH);

            Console.WriteLine(
                $"[CreateForMonitor] Frame={preW}x{preH}, PositiveMagenta={preMagentaCount}, PostExclusionMagenta={postMagentaCount}");
            Assert.Equal(0, postMagentaCount);

            await monitorCapture.StopAsync(ct);
        }

        // 2. Single-window (CreateForWindow): overlapping excluded magenta overlay leaks 0% into blue target frame.
        var windowGuard = new CaptureScopeGuard();
        var targetHwnd = harness.BlueTargetHwnd;
        var pid = Environment.ProcessId;
        windowGuard.LockToWindow(targetHwnd, pid, DateTimeOffset.UtcNow);

        await using (var windowCapture = new WindowsScreenCaptureService(
            windowGuard,
            (h, p) => h == targetHwnd && p == pid))
        {
            var tcsWindow = new TaskCompletionSource<CapturedFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
            windowCapture.FrameCaptured += (_, frame) => tcsWindow.TrySetResult(frame);

            await windowCapture.StartAsync(
                new CaptureStartOptions(CaptureSource.Window, targetHwnd, pid, TimeSpan.FromMilliseconds(120)),
                ct);

            var windowFrame = await tcsWindow.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            var (winPixels, winW, winH) = await DecodeJpegToBgraAsync(windowFrame.EncodedBytes, ct);
            var blueCount = FramePixelInspector.CountBlueTargetPixels(winPixels, winW, winH);
            var leakedMagentaCount = FramePixelInspector.CountMagentaMarkerPixels(winPixels, winW, winH);

            Console.WriteLine(
                $"[CreateForWindow] Frame={winW}x{winH}, TargetBluePixels={blueCount}, LeakedMagentaPixels={leakedMagentaCount}");
            Assert.True(blueCount >= 1000, $"Expected solid blue target pixels >= 1000, observed {blueCount}.");
            Assert.Equal(0, leakedMagentaCount);

            await windowCapture.StopAsync(ct);
        }
    }

    private static async Task<(byte[] Pixels, int Width, int Height)> DecodeJpegToBgraAsync(
        ReadOnlyMemory<byte> jpegBytes,
        CancellationToken cancellationToken)
    {
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(jpegBytes.ToArray());
            await writer.StoreAsync().AsTask(cancellationToken).ConfigureAwait(false);
        }

        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.JpegDecoderId, stream)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore)
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        var width = softwareBitmap.PixelWidth;
        var height = softwareBitmap.PixelHeight;
        var pixels = new byte[width * height * 4];
        var buffer = new Windows.Storage.Streams.Buffer((uint)pixels.Length);
        softwareBitmap.CopyToBuffer(buffer);
        using var reader = DataReader.FromBuffer(buffer);
        reader.ReadBytes(pixels);
        return (pixels, width, height);
    }

    private static void FillRectBgra(
        byte[] buffer,
        int strideWidth,
        int x,
        int y,
        int rectWidth,
        int rectHeight,
        byte r,
        byte g,
        byte b)
    {
        for (var row = y; row < y + rectHeight; row++)
        {
            for (var col = x; col < x + rectWidth; col++)
            {
                var idx = ((row * strideWidth) + col) * 4;
                buffer[idx] = b;
                buffer[idx + 1] = g;
                buffer[idx + 2] = r;
                buffer[idx + 3] = 255;
            }
        }
    }

    private sealed class Win32OverlayTestHarness : IDisposable
    {
        public const int BackdropX = 80;
        public const int BackdropY = 80;
        public const int BackdropSize = 420;
        private const int OverlayX = 180;
        public const int OverlayY = 180;
        private const int OverlaySize = 220;

        private const uint WsOverlappedWindow = 0x00CF0000;
        private const uint WsPopup = 0x80000000;
        private const uint WsVisible = 0x10000000;
        private const uint WsExTopmost = 0x00000008;
        private const uint WsExToolWindow = 0x00000080;
        private const uint WsExNoActivate = 0x08000000;
        private const uint WmPaint = 0x000F;
        private const uint WmEraseBkgnd = 0x0014;
        private const uint WmQuit = 0x0012;
        private const int SwShowNoActivate = 4;
        private const int SwShow = 5;
        private static readonly nint HwndTopMost = new(-1);
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpShowWindow = 0x0040;
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoSize = 0x0001;

        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _stopped = new(false);
        private Thread? _uiThread;
        private uint _uiThreadId;
        private nint _navyBrush;
        private nint _blueBrush;
        private nint _magentaBrush;
        private string? _navyClass;
        private string? _blueClass;
        private string? _magentaClass;
        private WndProcDelegate? _wndProc;

        public nint BackdropHwnd { get; private set; }
        public nint BlueTargetHwnd { get; private set; }
        public nint OverlayHwnd { get; private set; }
        public int PaintCount { get; private set; }
        public string? LoopError { get; private set; }

        public string GetDiagnostics()
        {
            _ = GetWindowRect(OverlayHwnd, out var rect);
            _ = DwmGetWindowAttribute(OverlayHwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int));
            var hDesk = GetThreadDesktop(GetCurrentThreadId());
            var desktopName = new char[128];
            _ = GetUserObjectInformationW(hDesk, 2 /* UOI_NAME */, desktopName, desktopName.Length * 2, out _);
            var deskStr = new string(desktopName).TrimEnd('\0');
            return $"OverlayVis={IsWindowVisible(OverlayHwnd)},Paints={PaintCount},Rect=({rect.Left},{rect.Top},{rect.Right},{rect.Bottom}),Cloaked={cloaked},Desk={deskStr},Err={LoopError ?? "none"}";
        }

        public async Task StartAsync(CancellationToken ct)
        {
            _uiThread = new TaskThreadWrapper(RunMessageLoop).Thread;
            _uiThread.SetApartmentState(ApartmentState.STA);
            _uiThread.IsBackground = true;
            _uiThread.Start();
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            await Task.Delay(350, ct).ConfigureAwait(false);
        }

        private nint CustomWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
        {
            if (msg == WmEraseBkgnd)
            {
                return 1;
            }

            if (msg == WmPaint)
            {
                PaintCount++;
                var hdc = BeginPaint(hwnd, out var ps);
                try
                {
                    var brush = hwnd == OverlayHwnd ? _magentaBrush :
                                hwnd == BlueTargetHwnd ? _blueBrush : _navyBrush;
                    if (hdc != nint.Zero && brush != nint.Zero && GetClientRect(hwnd, out var rect))
                    {
                        _ = FillRect(hdc, ref rect, brush);
                    }
                }
                finally
                {
                    _ = EndPaint(hwnd, ref ps);
                }

                return nint.Zero;
            }

            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        private void RunMessageLoop()
        {
            try
            {
                _uiThreadId = GetCurrentThreadId();
                var hInstance = GetModuleHandleW(null);
                _wndProc = CustomWndProc;

                _navyBrush = CreateSolidBrush(0x00442200);    // #002244
                _blueBrush = CreateSolidBrush(0x00FF4400);    // #0044FF
                _magentaBrush = CreateSolidBrush(0x00FF00FF); // #FF00FF

                var suffix = Guid.NewGuid().ToString("N")[..8];
                _navyClass = RegisterClassHelper(hInstance, $"DM_Navy_{suffix}", _navyBrush);
                _blueClass = RegisterClassHelper(hInstance, $"DM_Blue_{suffix}", _blueBrush);
                _magentaClass = RegisterClassHelper(hInstance, $"DM_Magenta_{suffix}", _magentaBrush);

                BlueTargetHwnd = CreateWindowExW(
                    WsExTopmost,
                    _blueClass,
                    "DeskMateBlueTarget",
                    WsOverlappedWindow | WsVisible,
                    BackdropX, BackdropY, BackdropSize, BackdropSize,
                    nint.Zero, nint.Zero, hInstance, nint.Zero);

                BackdropHwnd = CreateWindowExW(
                    WsExTopmost,
                    _navyClass,
                    "DeskMateNavyBackdrop",
                    WsOverlappedWindow | WsVisible,
                    BackdropX, BackdropY, BackdropSize, BackdropSize,
                    nint.Zero, nint.Zero, hInstance, nint.Zero);

                OverlayHwnd = CreateWindowExW(
                    WsExTopmost | WsExToolWindow | WsExNoActivate,
                    _magentaClass,
                    "DeskMateMagentaOverlay",
                    WsPopup | WsVisible,
                    OverlayX, OverlayY, OverlaySize, OverlaySize,
                    nint.Zero, nint.Zero, hInstance, nint.Zero);

                if (BlueTargetHwnd == nint.Zero || BackdropHwnd == nint.Zero || OverlayHwnd == nint.Zero)
                {
                    throw new InvalidOperationException($"Failed to create native test windows (Win32 error {Marshal.GetLastWin32Error()}).");
                }

                _ = ShowWindow(BlueTargetHwnd, SwShow);
                _ = UpdateWindow(BlueTargetHwnd);
                _ = ShowWindow(BackdropHwnd, SwShowNoActivate);
                _ = UpdateWindow(BackdropHwnd);
                _ = ShowWindow(OverlayHwnd, SwShowNoActivate);
                _ = SetWindowPos(OverlayHwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
                _ = UpdateWindow(OverlayHwnd);
                _ready.TrySetResult();

                while (GetMessageW(out var msg, nint.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }
            }
            catch (Exception ex)
            {
                LoopError = ex.ToString();
                _ready.TrySetException(ex);
            }
            finally
            {
                DestroyIfValid(OverlayHwnd);
                DestroyIfValid(BackdropHwnd);
                DestroyIfValid(BlueTargetHwnd);
                var hInstance = GetModuleHandleW(null);
                UnregisterIfValid(_magentaClass, hInstance);
                UnregisterIfValid(_navyClass, hInstance);
                UnregisterIfValid(_blueClass, hInstance);
                DeleteBrushIfValid(_magentaBrush);
                DeleteBrushIfValid(_navyBrush);
                DeleteBrushIfValid(_blueBrush);
                _stopped.Set();
            }
        }

        private string RegisterClassHelper(nint hInstance, string className, nint hBrush)
        {
            var wc = new WndClassExW
            {
                cbSize = (uint)Marshal.SizeOf<WndClassExW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc!),
                hInstance = hInstance,
                hbrBackground = hBrush,
                lpszClassName = className
            };
            if (RegisterClassExW(ref wc) == 0)
            {
                throw new InvalidOperationException($"RegisterClassExW failed for {className} ({Marshal.GetLastWin32Error()}).");
            }

            return className;
        }

        private static void DestroyIfValid(nint hwnd)
        {
            if (hwnd != nint.Zero)
            {
                _ = DestroyWindow(hwnd);
            }
        }

        private static void UnregisterIfValid(string? name, nint hInstance)
        {
            if (name is not null)
            {
                _ = UnregisterClassW(name, hInstance);
            }
        }

        private static void DeleteBrushIfValid(nint hBrush)
        {
            if (hBrush != nint.Zero)
            {
                _ = DeleteObject(hBrush);
            }
        }

        public void Dispose()
        {
            if (_uiThreadId != 0)
            {
                _ = PostThreadMessageW(_uiThreadId, WmQuit, nint.Zero, nint.Zero);
                _stopped.Wait(TimeSpan.FromSeconds(3));
            }

            _stopped.Dispose();
        }

        private sealed class TaskThreadWrapper(ThreadStart start)
        {
            public Thread Thread { get; } = new(start);
        }

        private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WndClassExW
        {
            public uint cbSize;
            public uint style;
            public nint lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public nint hInstance;
            public nint hIcon;
            public nint hCursor;
            public nint hbrBackground;
            public string? lpszMenuName;
            public string lpszClassName;
            public nint hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Msg
        {
            public nint hwnd;
            public uint message;
            public nint wParam;
            public nint lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintStruct
        {
            public nint Hdc;
            public int FErase;
            public Rect RcPaint;
            public int FRestore;
            public int FIncUpdate;
            public long Reserved0;
            public long Reserved1;
            public long Reserved2;
            public long Reserved3;
        }

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        private static extern int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(nint hwnd, int nCmdShow);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateWindow(nint hwnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            nint hwnd,
            nint hwndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint BeginPaint(nint hwnd, out PaintStruct lpPaint);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EndPaint(nint hwnd, ref PaintStruct lpPaint);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(nint hwnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(nint hwnd, out Rect lpRect);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClientRect(nint hwnd, out Rect lpRect);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern int FillRect(nint hdc, ref Rect lprc, nint hbr);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint GetModuleHandleW(string? lpModuleName);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern nint CreateSolidBrush(uint color);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(nint hObject);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassExW(ref WndClassExW lpwcx);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterClassW(string lpClassName, nint hInstance);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint CreateWindowExW(
            uint dwExStyle,
            string lpClassName,
            string lpWindowName,
            uint dwStyle,
            int x,
            int y,
            int nWidth,
            int nHeight,
            nint hWndParent,
            nint hMenu,
            nint hInstance,
            nint lpParam);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyWindow(nint hwnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern int GetMessageW(out Msg lpMsg, nint hwnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TranslateMessage(ref Msg lpMsg);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint DispatchMessageW(ref Msg lpMsg);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern nint GetThreadDesktop(uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetUserObjectInformationW(nint hObj, int nIndex, [Out] char[] pvInfo, int nLength, out int lpnLengthNeeded);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostThreadMessageW(uint idThread, uint msg, nint wParam, nint lParam);
    }
}
