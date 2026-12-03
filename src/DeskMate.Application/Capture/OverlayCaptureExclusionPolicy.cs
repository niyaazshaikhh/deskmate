using System.Runtime.InteropServices;

namespace DeskMate.Application.Capture;

/// <summary>
/// Evaluated zero-flash visibility transition once an overlay <c>HWND</c> exists.
/// Keeps top-level <see cref="WindowOpacity"/> at the configured opacity and toggles the
/// root visual container (<see cref="RootIsVisible"/> / <see cref="RootOpacity"/>) so Win32
/// transparent composition never stalls at <c>Window.Opacity = 0</c>.
/// </summary>
public readonly record struct OverlayExclusionTransitionResult(
    bool IsCaptureExclusionVerified,
    bool IsPolicyAllowed,
    bool ShouldReveal,
    bool ShouldCloseFailClosed,
    double WindowOpacity,
    bool RootIsVisible,
    double RootOpacity,
    bool Topmost);

/// <summary>
/// Fail-closed policy governing whether <c>SessionOverlayWindow</c> may remain visible
/// during live screen capture based on verified display affinity and CPU architecture.
/// </summary>
public static class OverlayCaptureExclusionPolicy
{
    public const string DebugArm64OverrideEnvVar = "DESKMATE_DEBUG_VERIFY_OVERLAY_EXCLUSION";

    /// <summary>
    /// Verified on interactive Windows 11 x64 (`WinSta0\Default`) for both <c>CreateForMonitor</c>
    /// and <c>CreateForWindow</c> WGC frames (`OverlayCaptureExclusionTests`, 15/15 passed).
    /// <see cref="Architecture.Arm64"/> remains fail-closed until ARM64 hardware verification runs.
    /// </summary>
    public static bool IsX64Verified { get; } = true;

    public static bool ShouldAllowLiveCapturePlatform(
        Architecture processArchitecture,
        bool isDebugPreview,
        bool allowUnverifiedArm64DebugOverride = false) =>
        ShouldAllowLiveCaptureOverlay(
            processArchitecture,
            isExclusionVerified: true,
            isDebugPreview,
            allowUnverifiedArm64DebugOverride);

    public static OverlayExclusionTransitionResult EvaluateOpenedVerification(
        Architecture processArchitecture,
        bool requireCaptureExclusion,
        bool exclusionSucceeded,
        bool isDebugPreview,
        double configuredOpacity) =>
        EvaluateOpenedVerificationCore(
            processArchitecture,
            requireCaptureExclusion,
            exclusionSucceeded,
            isDebugPreview,
            configuredOpacity,
            IsX64Verified,
            IsDebugArm64OverrideEnabled());

    internal static OverlayExclusionTransitionResult EvaluateOpenedVerificationCore(
        Architecture processArchitecture,
        bool requireCaptureExclusion,
        bool exclusionSucceeded,
        bool isDebugPreview,
        double configuredOpacity,
        bool isX64Verified,
        bool allowUnverifiedArm64DebugOverride)
    {
        var clampedOpacity = Math.Clamp(double.IsFinite(configuredOpacity) ? configuredOpacity : 1d, 0d, 1d);
        if (!requireCaptureExclusion)
        {
            return new OverlayExclusionTransitionResult(
                IsCaptureExclusionVerified: exclusionSucceeded,
                IsPolicyAllowed: true,
                ShouldReveal: true,
                ShouldCloseFailClosed: false,
                WindowOpacity: clampedOpacity,
                RootIsVisible: true,
                RootOpacity: 1d,
                Topmost: true);
        }

        var policyAllowed = ShouldAllowLiveCaptureOverlayCore(
            processArchitecture,
            exclusionSucceeded,
            isDebugPreview,
            isX64Verified,
            allowUnverifiedArm64DebugOverride);
        var shouldReveal = exclusionSucceeded && policyAllowed;

        return new OverlayExclusionTransitionResult(
            IsCaptureExclusionVerified: exclusionSucceeded,
            IsPolicyAllowed: policyAllowed,
            ShouldReveal: shouldReveal,
            ShouldCloseFailClosed: !shouldReveal,
            WindowOpacity: clampedOpacity,
            RootIsVisible: shouldReveal,
            RootOpacity: shouldReveal ? 1d : 0d,
            Topmost: shouldReveal);
    }

    public static bool ShouldAllowLiveCaptureOverlay(
        Architecture processArchitecture,
        bool isExclusionVerified,
        bool isDebugPreview,
        bool allowUnverifiedArm64DebugOverride = false) =>
        ShouldAllowLiveCaptureOverlayCore(
            processArchitecture,
            isExclusionVerified,
            isDebugPreview,
            IsX64Verified,
            allowUnverifiedArm64DebugOverride);

    private static bool ShouldAllowLiveCaptureOverlayCore(
        Architecture processArchitecture,
        bool isExclusionVerified,
        bool isDebugPreview,
        bool isX64Verified,
        bool allowUnverifiedArm64DebugOverride)
    {
        if (isDebugPreview)
        {
            return true;
        }

        if (!isExclusionVerified)
        {
            return false;
        }

        if (processArchitecture == Architecture.X64)
        {
            return isX64Verified;
        }

        if (processArchitecture == Architecture.Arm64)
        {
#if DEBUG
            return allowUnverifiedArm64DebugOverride;
#else
            return false;
#endif
        }

        return false;
    }

    public static bool IsDebugArm64OverrideEnabled()
    {
#if DEBUG
        return string.Equals(
            Environment.GetEnvironmentVariable(DebugArm64OverrideEnvVar)?.Trim(),
            "1",
            StringComparison.Ordinal);
#else
        return false;
#endif
    }
}
