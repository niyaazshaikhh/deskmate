using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using DeskMate.Application.Storage;
using DeskMate.Application.Updates;

namespace DeskMate.App.Updates;

/// <summary>
/// Verifies Windows PE Authenticode signatures via native <c>wintrust.dll</c>
/// (<c>WinVerifyTrust</c> with <c>WINTRUST_ACTION_GENERIC_VERIFY_V2</c>) and checks
/// the verified leaf signer certificate thumbprint against pinned maintainer thumbprints.
/// </summary>
public sealed class WindowsAuthenticodeVerifier : IAuthenticodeVerifier
{
    private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;

    public bool VerifySignedFile(
        string filePath,
        IReadOnlyCollection<string> allowedPublisherThumbprints,
        out string? errorMessage)
    {
        errorMessage = null;
        if (!OperatingSystem.IsWindows())
        {
            errorMessage = "Windows Authenticode verification is supported only on Windows.";
            return false;
        }

        if (allowedPublisherThumbprints is null || allowedPublisherThumbprints.Count == 0)
        {
            errorMessage = "No approved installer publisher thumbprints are configured.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            errorMessage = "Installer file path is required.";
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
            LocalStoragePaths.EnsureRegularDirectories(Path.GetDirectoryName(fullPath)!);
            LocalStoragePaths.EnsureRegularFileIfPresent(fullPath);
            if (!File.Exists(fullPath))
            {
                errorMessage = "Installer file does not exist.";
                return false;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            errorMessage = "Installer file path is invalid or uses a reparse point.";
            return false;
        }

        var normalizedAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in allowedPublisherThumbprints)
        {
            var normalized = NormalizeThumbprint(raw);
            if (!string.IsNullOrEmpty(normalized))
            {
                normalizedAllowed.Add(normalized);
            }
        }

        if (normalizedAllowed.Count == 0)
        {
            errorMessage = "No valid approved installer publisher thumbprints are configured.";
            return false;
        }

        return VerifyWinTrustAndThumbprint(fullPath, normalizedAllowed, out errorMessage);
    }

    private static bool VerifyWinTrustAndThumbprint(
        string filePath,
        HashSet<string> allowedThumbprints,
        out string? errorMessage)
    {
        errorMessage = null;
        var actionGuid = WinTrustActionGenericVerifyV2;
        var filePtr = Marshal.StringToCoTaskMemUni(filePath);
        var fileInfoPtr = nint.Zero;

        var winTrustData = new WinTrustData
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
            dwUIChoice = WtdUiNone,
            fdwRevocationChecks = WtdRevokeWholeChain,
            dwUnionChoice = WtdChoiceFile,
            dwStateAction = WtdStateActionVerify
        };

        try
        {
            var fileInfo = new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = filePtr
            };
            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);
            winTrustData.pFile = fileInfoPtr;

            var status = WinVerifyTrust(nint.Zero, ref actionGuid, ref winTrustData);
            if (status != 0)
            {
                errorMessage = $"Windows Authenticode signature verification failed (0x{status:X8}).";
                return false;
            }

            if (winTrustData.hWVTStateData == nint.Zero)
            {
                errorMessage = "Windows trust state data was unavailable.";
                return false;
            }

            var provData = WTHelperProvDataFromStateData(winTrustData.hWVTStateData);
            if (provData == nint.Zero)
            {
                errorMessage = "Could not inspect verified Authenticode provider data.";
                return false;
            }

            var signer = WTHelperGetProvSignerFromChain(provData, 0, fCounterSigner: false, 0);
            if (signer == nint.Zero)
            {
                errorMessage = "No Authenticode signer was found in the verified chain.";
                return false;
            }

            var provCertPtr = WTHelperGetProvCertFromChain(signer, 0);
            if (provCertPtr == nint.Zero)
            {
                errorMessage = "No leaf signer certificate was found in the verified chain.";
                return false;
            }

            var provCert = Marshal.PtrToStructure<CryptProviderCert>(provCertPtr);
            if (provCert.pCert == nint.Zero)
            {
                errorMessage = "Signer certificate context pointer was null.";
                return false;
            }

            var certContext = Marshal.PtrToStructure<CertContext>(provCert.pCert);
            if (certContext.pbCertEncoded == nint.Zero || certContext.cbCertEncoded == 0)
            {
                errorMessage = "Signer certificate bytes were empty.";
                return false;
            }

            var rawCert = new byte[certContext.cbCertEncoded];
            Marshal.Copy(certContext.pbCertEncoded, rawCert, 0, rawCert.Length);
            using var certificate = X509CertificateLoader.LoadCertificate(rawCert);
            var thumbprint = NormalizeThumbprint(certificate.Thumbprint);
            if (!allowedThumbprints.Contains(thumbprint))
            {
                errorMessage = "Installer signer certificate thumbprint is not on the approved publisher allowlist.";
                return false;
            }

            return true;
        }
        finally
        {
            if (winTrustData.hWVTStateData != nint.Zero)
            {
                winTrustData.dwStateAction = WtdStateActionClose;
                _ = WinVerifyTrust(nint.Zero, ref actionGuid, ref winTrustData);
            }

            if (fileInfoPtr != nint.Zero)
            {
                Marshal.FreeHGlobal(fileInfoPtr);
            }

            if (filePtr != nint.Zero)
            {
                Marshal.FreeCoTaskMem(filePtr);
            }
        }
    }

    private static string NormalizeThumbprint(string? thumbprint)
    {
        if (string.IsNullOrWhiteSpace(thumbprint))
        {
            return string.Empty;
        }

        return string.Concat(thumbprint.Where(Uri.IsHexDigit)).ToUpperInvariant();
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid pgActionId, ref WinTrustData pWvtData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint hStateData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(
        nint pProvData,
        uint idxSigner,
        [MarshalAs(UnmanagedType.Bool)] bool fCounterSigner,
        uint idxCounterSigner);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint pSgnr, uint idxCert);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public nint pcwszFilePath;
        public nint hFile;
        public nint pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public nint pPolicyCallbackData;
        public nint pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public nint pFile;
        public uint dwStateAction;
        public nint hWVTStateData;
        public nint pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public nint pSignatureSettings;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CryptProviderCert
    {
        public uint cbStruct;
        public nint pCert;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CertContext
    {
        public uint dwCertEncodingType;
        public nint pbCertEncoded;
        public uint cbCertEncoded;
        public nint pCertInfo;
        public nint hCertStore;
    }
}
