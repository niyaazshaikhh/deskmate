using System.Diagnostics;
using System.Runtime.InteropServices;
using DeskMate.Application.Capture;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Security.Authorization.AppCapabilityAccess;
using Windows.Storage.Streams;
using WinRT;

namespace DeskMate.App.Capture;

public sealed class WindowsScreenCaptureService(
    ICaptureScopeGuard scopeGuard, Func<nint, int, bool> validateWindowIntegrity) : IScreenCaptureService
{
    public static readonly Guid GraphicsCaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    public static readonly Guid GraphicsCaptureItemInteropIid = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid DxgiDeviceIid = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private const uint BgraSupport = 0x20;
    private const uint MonitorDefaultToPrimary = 2;
    private const DirectXPixelFormat PixelFormat = DirectXPixelFormat.B8G8R8A8UIntNormalized;
    private readonly SemaphoreSlim _lifecycle = new(1);
    private CaptureRun? _current;
    private bool _disposed;

    public bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) && GraphicsCaptureSession.IsSupported();
    public bool IsCapturing => Volatile.Read(ref _current)?.IsCapturing == true;
    public long CapturedFrameCount => Volatile.Read(ref _current)?.CapturedFrameCount ?? 0;
    public CapturedFrameMetadata? LastFrameMetadata => Volatile.Read(ref _current)?.LastFrameMetadata;
    public event EventHandler<CapturedFrame>? FrameCaptured;
    public event EventHandler? TargetClosed;

    public async Task StartAsync(CaptureStartOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var scope = options.ValidateScope(scopeGuard);
            if (_current is not null)
            {
                throw new InvalidOperationException("Stop the current capture before selecting another source.");
            }

            if (!IsSupported)
            {
                throw new ScreenCaptureException(SessionFailureCode.SourceUnavailable, "Windows graphics capture is unavailable.");
            }

            var access = await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Programmatic)
                .AsTask(cancellationToken).ConfigureAwait(false);
#if DEBUG
            Debug.WriteLine($"DeskMate programmatic capture consent: {access}.");
#endif
            if (access != AppCapabilityAccessStatus.Allowed)
            {
                throw new ScreenCaptureException(SessionFailureCode.PermissionDenied,
                    "Windows did not grant graphics capture access.", (int)access);
            }

            cancellationToken.ThrowIfCancellationRequested();
            EnsureTarget(options, scope);
            var target = options.Source == CaptureSource.Window ? options.WindowHandle : MonitorFromPoint(default, MonitorDefaultToPrimary);
            var item = CreateCaptureItem(options.Source, target);
            EnsureTarget(options, scope);
            var run = new CaptureRun(this, options, scope, item);
            Volatile.Write(ref _current, run);
            try
            {
                run.Start();
                cancellationToken.ThrowIfCancellationRequested();
                EnsureTarget(options, scope);
                if (!run.IsCapturing)
                {
                    throw new ScreenCaptureException(SessionFailureCode.CaptureSourceLost, "The capture target closed.");
                }
            }
            catch
            {
                await StopCurrentAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Volatile.Read(ref _current)?.StopAccepting();
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCurrentAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Volatile.Read(ref _current)?.StopAccepting();
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            await StopCurrentAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private async Task StopCurrentAsync()
    {
        if (Interlocked.Exchange(ref _current, null) is { } run)
        {
            await run.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void EnsureTarget(CaptureStartOptions options, CaptureScopeLock? scope)
    {
        if (!IsCurrentScope(scope))
        {
            throw new CaptureScopeViolationException("The selected capture scope changed before capture started.");
        }

        if (options.Source == CaptureSource.Window)
        {
            scopeGuard.EnsureWindowAccessPermitted(options.WindowHandle, options.WindowProcessId, "Create window capture item");
            if (!validateWindowIntegrity(options.WindowHandle, options.WindowProcessId))
            {
                throw new ScreenCaptureException(SessionFailureCode.CaptureSourceLost, "The chosen window is unavailable.");
            }

            if (WindowsWindowPickerService.IsIconic(options.WindowHandle))
            {
                throw new ScreenCaptureException(SessionFailureCode.SourceUnavailable, "Restore the chosen window before capturing it.");
            }
        }
    }

    private bool IsCurrentScope(CaptureScopeLock? scope) => ReferenceEquals(scopeGuard.CurrentLock, scope);

    private static unsafe GraphicsCaptureItem CreateCaptureItem(CaptureSource source, nint target)
    {
        if (target == 0)
        {
            throw new ScreenCaptureException(SessionFailureCode.SourceUnavailable, "The capture target is unavailable.");
        }

        using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(factory.ThisPtr, in GraphicsCaptureItemInteropIid, out var interop));
        nint itemAbi = 0;
        try
        {
            // IGraphicsCaptureItemInterop inherits IUnknown. Window and monitor follow its three slots.
            var slot = source == CaptureSource.Window ? 3 : 4;
            var create = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)interop)[slot];
            var itemIid = GraphicsCaptureItemIid;
            Marshal.ThrowExceptionForHR(create(interop, target, &itemIid, &itemAbi));
            return MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemAbi);
        }
        finally
        {
            Release(itemAbi);
            Release(interop);
        }
    }

    private static IDirect3DDevice CreateDirect3DDevice()
    {
        const uint hardware = 1, warp = 5, d3d11SdkVersion = 7;
        nint device = 0, dxgi = 0, deviceAbi = 0;
        try
        {
            var result = D3D11CreateDevice(0, hardware, 0, BgraSupport, 0, 0, d3d11SdkVersion, out device, 0, 0);
            if (result < 0)
            {
                Release(device);
                device = 0;
                result = D3D11CreateDevice(0, warp, 0, BgraSupport, 0, 0, d3d11SdkVersion, out device, 0, 0);
            }

            Marshal.ThrowExceptionForHR(result);
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in DxgiDeviceIid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out deviceAbi));
            return MarshalInterface<IDirect3DDevice>.FromAbi(deviceAbi);
        }
        finally
        {
            Release(deviceAbi);
            Release(dxgi);
            Release(device);
        }
    }

    private static void Release(nint pointer)
    {
        if (pointer != 0)
        {
            Marshal.Release(pointer);
        }
    }

    public const uint WdaExcludeFromCapture = 0x00000011;

    public static bool HasUsableSize(int width, int height) => width > 0 && height > 0;

    public static bool TryExcludeOverlay(nint hwnd) => TryExcludeOverlay(hwnd, out _, out _);

    public static bool TryExcludeOverlay(nint hwnd, out int win32Error, out uint actualAffinity)
    {
        win32Error = 0;
        actualAffinity = 0;
        if (hwnd == nint.Zero || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return false;
        }

        if (!SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture))
        {
            win32Error = Marshal.GetLastWin32Error();
            return false;
        }

        if (!GetWindowDisplayAffinity(hwnd, out actualAffinity))
        {
            win32Error = Marshal.GetLastWin32Error();
            return false;
        }

        return actualAffinity == WdaExcludeFromCapture;
    }

    private sealed class CaptureRun(
        WindowsScreenCaptureService owner, CaptureStartOptions options, CaptureScopeLock? scope,
        GraphicsCaptureItem item) : IAsyncDisposable
    {
        private readonly object _frameGate = new();
        private readonly CancellationTokenSource _stopEncoding = new();
        private Direct3D11CaptureFramePool? _pool;
        private GraphicsCaptureSession? _session;
        private IDirect3DDevice? _device;
        private SizeInt32 _size;
        private bool _stopping;
        private bool _encoding;
        private bool _started;
        private TaskCompletionSource? _drained;
        private long _lastFrameTick;
        private long _frameCount;
        private CapturedFrameMetadata? _lastFrame;

        public bool IsCapturing
        {
            get { lock (_frameGate) { return _started && !_stopping; } }
        }

        public long CapturedFrameCount => Interlocked.Read(ref _frameCount);
        public CapturedFrameMetadata? LastFrameMetadata => Volatile.Read(ref _lastFrame);

        public void Start()
        {
            _size = item.Size;
            if (!HasUsableSize(_size.Width, _size.Height))
            {
                throw new ScreenCaptureException(SessionFailureCode.SourceUnavailable,
                    "The capture target has no usable size. Restore the window and try again.");
            }

            _device = CreateDirect3DDevice();
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, PixelFormat, 1, _size);
            _session = _pool.CreateCaptureSession(item);
            _session.IsCursorCaptureEnabled = true;
            _session.IsBorderRequired = true;
            item.Closed += OnClosed;
            _pool.FrameArrived += OnFrameArrived;
            _session.StartCapture();
            lock (_frameGate)
            {
                _started = true;
            }
        }

        private async void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            Direct3D11CaptureFrame? frame = null;
            var ownsEncode = false;
            try
            {
                lock (_frameGate)
                {
                    if (_stopping)
                    {
                        return;
                    }

                    frame = TakeFrameLocked(sender);
                    if (frame is null)
                    {
                        return;
                    }

                    _lastFrameTick = Stopwatch.GetTimestamp();
                    _encoding = ownsEncode = true;
                }

                var token = _stopEncoding.Token;
                var capturedAt = DateTimeOffset.UtcNow;
                using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface)
                    .AsTask(token).ConfigureAwait(false);
                frame.Dispose();
                frame = null;
                var encoded = await EncodeJpegAsync(bitmap, capturedAt, token).ConfigureAwait(false);
                lock (_frameGate)
                {
                    if (_stopping || !owner.IsCurrentScope(scope))
                    {
                        return;
                    }

                    Volatile.Write(ref _lastFrame, CapturedFrameMetadata.FromFrame(encoded));
                    var count = Interlocked.Increment(ref _frameCount);
#if DEBUG
                    if (count == 1 || count % 30 == 0)
                    {
                        Debug.WriteLine($"DeskMate captured {options.Source}, frame {count}, {encoded.Width}x{encoded.Height}, {encoded.EncodedBytes.Length} bytes.");
                    }
#endif
                    owner.FrameCaptured?.Invoke(owner, encoded);
                }
            }
            catch (OperationCanceledException) when (_stopEncoding.IsCancellationRequested)
            {
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
#if DEBUG
                Debug.WriteLine($"DeskMate frame pipeline failed: {options.Source}, HRESULT 0x{error.HResult:X8}.");
#endif
                SignalLoss();
            }
            finally
            {
                frame?.Dispose();
                if (ownsEncode)
                {
                    lock (_frameGate)
                    {
                        _encoding = false;
                        _drained?.TrySetResult();
                    }
                }
            }
        }

        private Direct3D11CaptureFrame? TakeFrameLocked(Direct3D11CaptureFramePool sender)
        {
            var frame = sender.TryGetNextFrame();
            if (frame is null)
            {
                return null;
            }

            var selected = false;
            try
            {
                if (!_started || _encoding)
                {
                    return null;
                }

                if (!owner.IsCurrentScope(scope))
                {
                    SignalLoss();
                    return null;
                }

                var size = frame.ContentSize;
                if (!HasUsableSize(size.Width, size.Height))
                {
                    return null;
                }

                if (size.Width != _size.Width || size.Height != _size.Height)
                {
                    // Return the old surface before resizing the pool. A later frame uses the new size.
                    frame.Dispose();
                    frame = null;
                    sender.Recreate(_device!, PixelFormat, 1, size);
                    _size = size;
                    return null;
                }

                selected = _lastFrameTick == 0 || Stopwatch.GetElapsedTime(_lastFrameTick) >= options.FrameInterval;
                return selected ? frame : null;
            }
            finally
            {
                if (!selected)
                {
                    frame?.Dispose();
                }
            }
        }

        private async Task<CapturedFrame> EncodeJpegAsync(SoftwareBitmap bitmap, DateTimeOffset capturedAt, CancellationToken token)
        {
            using var stream = new InMemoryRandomAccessStream();
            var properties = new BitmapPropertySet
            {
                { "ImageQuality", new BitmapTypedValue((float)options.JpegQuality, PropertyType.Single) }
            };
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream, properties)
                .AsTask(token).ConfigureAwait(false);
            encoder.SetSoftwareBitmap(bitmap);
            var (width, height) = options.ScaleFrame(bitmap.PixelWidth, bitmap.PixelHeight);
            if (width != bitmap.PixelWidth)
            {
                encoder.BitmapTransform.ScaledWidth = (uint)width;
                encoder.BitmapTransform.ScaledHeight = (uint)height;
                encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
            }

            await encoder.FlushAsync().AsTask(token).ConfigureAwait(false);
            using var input = stream.GetInputStreamAt(0);
            using var reader = new DataReader(input);
            var length = checked((uint)stream.Size);
            if (length == 0 || await reader.LoadAsync(length).AsTask(token).ConfigureAwait(false) != length)
            {
                throw new InvalidOperationException("Windows returned an incomplete JPEG frame.");
            }

            var bytes = new byte[length];
            reader.ReadBytes(bytes);
            return new CapturedFrame(bytes, "image/jpeg", width, height, capturedAt);
        }

        private void OnClosed(GraphicsCaptureItem sender, object args) => SignalLoss();

        private void SignalLoss()
        {
            lock (_frameGate)
            {
                if (_stopping)
                {
                    return;
                }

                _stopping = true;
                owner.TargetClosed?.Invoke(owner, EventArgs.Empty);
            }
        }

        public void StopAccepting()
        {
            lock (_frameGate)
            {
                _stopping = true;
                Volatile.Write(ref _lastFrame, null);
                Interlocked.Exchange(ref _frameCount, 0);
            }
        }

        public async ValueTask DisposeAsync()
        {
            StopAccepting();
            item.Closed -= OnClosed;
            if (_pool is not null)
            {
                _pool.FrameArrived -= OnFrameArrived;
            }

            _stopEncoding.Cancel();
            Task drained;
            lock (_frameGate)
            {
                drained = _encoding
                    ? (_drained ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task
                    : Task.CompletedTask;
            }

            try
            {
                await drained.ConfigureAwait(false);
            }
            finally
            {
                using var device = _device;
                using var pool = _pool;
                using var session = _session;
                _stopEncoding.Dispose();
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Point(int X, int Y);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromPoint(Point point, uint flags);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint device, out nint result);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(nint adapter, uint type, nint software, uint flags, nint featureLevels,
        uint count, uint sdkVersion, out nint device, nint featureLevel, nint immediateContext);
}
