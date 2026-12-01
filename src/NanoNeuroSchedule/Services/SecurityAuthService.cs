using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Services;

public sealed record AuthOperationResult(bool Success, string Message);

/// <summary>
/// Provides Forced Fullscreen unlock authentication via:
/// 1) Windows native WebAuthn Passkey API (webauthn.dll)
/// 2) 6-digit custom PIN fallback (salted SHA-256)
/// </summary>
public sealed class SecurityAuthService
{
    private readonly DataService _dataService;

    public SecurityAuthService(DataService dataService)
    {
        _dataService = dataService;
    }

    // -------------------------------------------------------------------------
    // 6-Digit PIN Management & Verification
    // -------------------------------------------------------------------------

    public static bool IsValidSixDigitPin(string? pin) =>
        !string.IsNullOrEmpty(pin) && pin.Length == 6 && pin.All(char.IsDigit);

    public static void ApplyPin(FocusSettings settings, string sixDigitPin, bool isDefault)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = ComputePinHash(sixDigitPin, salt);
        settings.PinSaltBase64 = Convert.ToBase64String(salt);
        settings.PinHashBase64 = Convert.ToBase64String(hash);
        settings.IsDefaultPin = isDefault;
    }

    public AuthOperationResult SetCustomPin(string newPin)
    {
        if (!IsValidSixDigitPin(newPin))
        {
            return new AuthOperationResult(false, "密码必须为 6 位纯数字。");
        }

        ApplyPin(_dataService.Store.FocusSettings, newPin, isDefault: false);
        _dataService.Save();
        return new AuthOperationResult(true, "6 位自定义密码已更新。");
    }

    public bool VerifyPin(string candidatePin)
    {
        if (!IsValidSixDigitPin(candidatePin)) return false;

        var settings = _dataService.Store.FocusSettings;
        if (string.IsNullOrWhiteSpace(settings.PinSaltBase64) ||
            string.IsNullOrWhiteSpace(settings.PinHashBase64))
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(settings.PinSaltBase64);
            var expected = Convert.FromBase64String(settings.PinHashBase64);
            var actual = ComputePinHash(candidatePin, salt);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }

    private static byte[] ComputePinHash(string pin, byte[] salt)
    {
        var pinBytes = Encoding.UTF8.GetBytes(pin);
        var combined = new byte[salt.Length + pinBytes.Length];
        Buffer.BlockCopy(salt, 0, combined, 0, salt.Length);
        Buffer.BlockCopy(pinBytes, 0, combined, salt.Length, pinBytes.Length);
        return SHA256.HashData(combined);
    }

    // -------------------------------------------------------------------------
    // Windows WebAuthn Passkey (webauthn.dll)
    // -------------------------------------------------------------------------

    public bool HasRegisteredPasskey =>
        !string.IsNullOrWhiteSpace(_dataService.Store.FocusSettings.PasskeyCredentialIdBase64);

    public (bool ApiAvailable, bool PlatformAuthenticatorAvailable, uint ApiVersion) GetWebAuthnCapabilities()
    {
        try
        {
            var version = WebAuthNGetApiVersionNumber();
            var hr = WebAuthNIsUserVerifyingPlatformAuthenticatorAvailable(out var platformAvailable);
            return (version > 0, hr == 0 && platformAvailable, version);
        }
        catch
        {
            return (false, false, 0);
        }
    }

    public Task<AuthOperationResult> RegisterPasskeyAsync(IntPtr hwnd)
    {
        return Task.Run(() => RegisterPasskeyInternal(hwnd));
    }

    public Task<AuthOperationResult> VerifyPasskeyAsync(IntPtr hwnd)
    {
        return Task.Run(() => VerifyPasskeyInternal(hwnd));
    }

    public void ClearPasskey()
    {
        var settings = _dataService.Store.FocusSettings;
        settings.PasskeyCredentialIdBase64 = null;
        settings.PasskeyRegisteredAt = null;
        _dataService.Save();
    }

    private unsafe AuthOperationResult RegisterPasskeyInternal(IntPtr hwnd)
    {
        var (apiAvailable, _, _) = GetWebAuthnCapabilities();
        if (!apiAvailable)
        {
            return new AuthOperationResult(false, "当前系统不支持 Windows WebAuthn API，请使用 6 位数字密码。");
        }

        var settings = _dataService.Store.FocusSettings;
        var rpId = string.IsNullOrWhiteSpace(settings.PasskeyRpId) ? "nanoneuroschedule.local" : settings.PasskeyRpId;
        var userId = string.IsNullOrWhiteSpace(settings.PasskeyUserIdBase64)
            ? RandomNumberGenerator.GetBytes(16)
            : Convert.FromBase64String(settings.PasskeyUserIdBase64);

        var challenge = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var clientDataJson = JsonSerializer.Serialize(new
        {
            type = "webauthn.create",
            challenge,
            origin = $"https://{rpId}",
            crossOrigin = false
        });
        var clientDataBytes = Encoding.UTF8.GetBytes(clientDataJson);

        IntPtr attestationPtr = IntPtr.Zero;
        IntPtr rpIdPtr = IntPtr.Zero;
        IntPtr rpNamePtr = IntPtr.Zero;
        IntPtr userNamePtr = IntPtr.Zero;
        IntPtr userDisplayPtr = IntPtr.Zero;
        IntPtr credTypePtr = IntPtr.Zero;
        IntPtr hashAlgPtr = IntPtr.Zero;

        try
        {
            rpIdPtr = Marshal.StringToHGlobalUni(rpId);
            rpNamePtr = Marshal.StringToHGlobalUni("NanoNeuro WorkBench");
            userNamePtr = Marshal.StringToHGlobalUni(Environment.UserName);
            userDisplayPtr = Marshal.StringToHGlobalUni($"NanoNeuro WorkBench ({Environment.UserName})");
            credTypePtr = Marshal.StringToHGlobalUni("public-key");
            hashAlgPtr = Marshal.StringToHGlobalUni("SHA-256");

            var rpInfo = new WEBAUTHN_RP_ENTITY_INFORMATION
            {
                dwVersion = 1,
                pwszId = rpIdPtr,
                pwszName = rpNamePtr,
                pwszIcon = IntPtr.Zero
            };

            fixed (byte* pUserId = userId)
            fixed (byte* pClientData = clientDataBytes)
            {
                var userInfo = new WEBAUTHN_USER_ENTITY_INFORMATION
                {
                    dwVersion = 1,
                    cbId = (uint)userId.Length,
                    pbId = (IntPtr)pUserId,
                    pwszName = userNamePtr,
                    pwszIcon = IntPtr.Zero,
                    pwszDisplayName = userDisplayPtr
                };

                var algParams = new WEBAUTHN_COSE_CREDENTIAL_PARAMETER[2];
                algParams[0] = new WEBAUTHN_COSE_CREDENTIAL_PARAMETER
                {
                    dwVersion = 1,
                    pwszCredentialType = credTypePtr,
                    lAlg = -7 // ES256
                };
                algParams[1] = new WEBAUTHN_COSE_CREDENTIAL_PARAMETER
                {
                    dwVersion = 1,
                    pwszCredentialType = credTypePtr,
                    lAlg = -257 // RS256
                };

                fixed (WEBAUTHN_COSE_CREDENTIAL_PARAMETER* pAlgParams = algParams)
                {
                    var coseParams = new WEBAUTHN_COSE_CREDENTIAL_PARAMETERS
                    {
                        cCredentialParameters = (uint)algParams.Length,
                        pCredentialParameters = (IntPtr)pAlgParams
                    };

                    var clientData = new WEBAUTHN_CLIENT_DATA
                    {
                        dwVersion = 1,
                        cbClientDataJSON = (uint)clientDataBytes.Length,
                        pbClientDataJSON = (IntPtr)pClientData,
                        pwszHashAlgId = hashAlgPtr
                    };

                    var options = new WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS
                    {
                        dwVersion = 3,
                        dwTimeoutMilliseconds = 60000,
                        dwAuthenticatorAttachment = 0, // Any (Windows Hello or Security Key)
                        bRequireResidentKey = false,
                        dwUserVerificationRequirement = 1, // Required
                        dwAttestationConveyancePreference = 1 // None
                    };

                    var hr = WebAuthNAuthenticatorMakeCredential(
                        hwnd,
                        ref rpInfo,
                        ref userInfo,
                        ref coseParams,
                        ref clientData,
                        ref options,
                        out attestationPtr);

                    if (hr != 0 || attestationPtr == IntPtr.Zero)
                    {
                        return new AuthOperationResult(false, $"Passkey 注册未完成 (HRESULT: 0x{hr:X8})。");
                    }

                    var attestation = Marshal.PtrToStructure<WEBAUTHN_CREDENTIAL_ATTESTATION>(attestationPtr);
                    if (attestation.cbCredentialId == 0 || attestation.pbCredentialId == IntPtr.Zero)
                    {
                        return new AuthOperationResult(false, "Passkey 注册返回了空的凭证 ID。");
                    }

                    var credIdBytes = new byte[attestation.cbCredentialId];
                    Marshal.Copy(attestation.pbCredentialId, credIdBytes, 0, credIdBytes.Length);

                    settings.PasskeyRpId = rpId;
                    settings.PasskeyUserIdBase64 = Convert.ToBase64String(userId);
                    settings.PasskeyCredentialIdBase64 = Convert.ToBase64String(credIdBytes);
                    settings.PasskeyRegisteredAt = DateTimeOffset.Now;
                    _dataService.Save();

                    return new AuthOperationResult(true, "Windows WebAuthn Passkey 注册成功！");
                }
            }
        }
        catch (Exception ex)
        {
            return new AuthOperationResult(false, $"Passkey 注册异常：{ex.Message}");
        }
        finally
        {
            if (attestationPtr != IntPtr.Zero) WebAuthNFreeCredentialAttestation(attestationPtr);
            if (rpIdPtr != IntPtr.Zero) Marshal.FreeHGlobal(rpIdPtr);
            if (rpNamePtr != IntPtr.Zero) Marshal.FreeHGlobal(rpNamePtr);
            if (userNamePtr != IntPtr.Zero) Marshal.FreeHGlobal(userNamePtr);
            if (userDisplayPtr != IntPtr.Zero) Marshal.FreeHGlobal(userDisplayPtr);
            if (credTypePtr != IntPtr.Zero) Marshal.FreeHGlobal(credTypePtr);
            if (hashAlgPtr != IntPtr.Zero) Marshal.FreeHGlobal(hashAlgPtr);
        }
    }

    private unsafe AuthOperationResult VerifyPasskeyInternal(IntPtr hwnd)
    {
        var settings = _dataService.Store.FocusSettings;
        if (string.IsNullOrWhiteSpace(settings.PasskeyCredentialIdBase64))
        {
            return new AuthOperationResult(false, "尚未注册 Passkey，请先在设置中注册，或使用 6 位数字密码解锁。");
        }

        var rpId = string.IsNullOrWhiteSpace(settings.PasskeyRpId) ? "nanoneuroschedule.local" : settings.PasskeyRpId;
        var credentialId = Convert.FromBase64String(settings.PasskeyCredentialIdBase64);

        var challenge = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var clientDataJson = JsonSerializer.Serialize(new
        {
            type = "webauthn.get",
            challenge,
            origin = $"https://{rpId}",
            crossOrigin = false
        });
        var clientDataBytes = Encoding.UTF8.GetBytes(clientDataJson);

        IntPtr assertionPtr = IntPtr.Zero;
        IntPtr credTypePtr = IntPtr.Zero;
        IntPtr hashAlgPtr = IntPtr.Zero;

        try
        {
            credTypePtr = Marshal.StringToHGlobalUni("public-key");
            hashAlgPtr = Marshal.StringToHGlobalUni("SHA-256");

            fixed (byte* pCredId = credentialId)
            fixed (byte* pClientData = clientDataBytes)
            {
                var allowCred = new WEBAUTHN_CREDENTIAL
                {
                    dwVersion = 1,
                    cbId = (uint)credentialId.Length,
                    pbId = (IntPtr)pCredId,
                    pwszCredentialType = credTypePtr
                };

                var clientData = new WEBAUTHN_CLIENT_DATA
                {
                    dwVersion = 1,
                    cbClientDataJSON = (uint)clientDataBytes.Length,
                    pbClientDataJSON = (IntPtr)pClientData,
                    pwszHashAlgId = hashAlgPtr
                };

                var options = new WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS
                {
                    dwVersion = 4,
                    dwTimeoutMilliseconds = 60000,
                    CredentialList = new WEBAUTHN_CREDENTIALS
                    {
                        cCredentials = 1,
                        pCredentials = (IntPtr)(&allowCred)
                    },
                    dwAuthenticatorAttachment = 0,
                    dwUserVerificationRequirement = 1 // Required
                };

                var hr = WebAuthNAuthenticatorGetAssertion(
                    hwnd,
                    rpId,
                    ref clientData,
                    ref options,
                    out assertionPtr);

                if (hr != 0 || assertionPtr == IntPtr.Zero)
                {
                    return new AuthOperationResult(false, $"Passkey 验证未通过或已取消 (HRESULT: 0x{hr:X8})。");
                }

                return new AuthOperationResult(true, "Passkey 验证成功。");
            }
        }
        catch (Exception ex)
        {
            return new AuthOperationResult(false, $"Passkey 验证异常：{ex.Message}");
        }
        finally
        {
            if (assertionPtr != IntPtr.Zero) WebAuthNFreeAssertion(assertionPtr);
            if (credTypePtr != IntPtr.Zero) Marshal.FreeHGlobal(credTypePtr);
            if (hashAlgPtr != IntPtr.Zero) Marshal.FreeHGlobal(hashAlgPtr);
        }
    }

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // -------------------------------------------------------------------------
    // Native webauthn.dll P/Invoke declarations
    // -------------------------------------------------------------------------

    [DllImport("webauthn.dll", ExactSpelling = true)]
    private static extern uint WebAuthNGetApiVersionNumber();

    [DllImport("webauthn.dll", ExactSpelling = true)]
    private static extern int WebAuthNIsUserVerifyingPlatformAuthenticatorAvailable(
        [MarshalAs(UnmanagedType.Bool)] out bool isUserVerifyingPlatformAuthenticatorAvailable);

    [DllImport("webauthn.dll", ExactSpelling = true)]
    private static extern int WebAuthNAuthenticatorMakeCredential(
        IntPtr hWnd,
        ref WEBAUTHN_RP_ENTITY_INFORMATION pRpInformation,
        ref WEBAUTHN_USER_ENTITY_INFORMATION pUserInformation,
        ref WEBAUTHN_COSE_CREDENTIAL_PARAMETERS pPubKeyCredParams,
        ref WEBAUTHN_CLIENT_DATA pWebAuthNClientData,
        ref WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS pWebAuthNMakeCredentialOptions,
        out IntPtr ppWebAuthNCredentialAttestation);

    [DllImport("webauthn.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WebAuthNAuthenticatorGetAssertion(
        IntPtr hWnd,
        string pwszRpId,
        ref WEBAUTHN_CLIENT_DATA pWebAuthNClientData,
        ref WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS pWebAuthNGetAssertionOptions,
        out IntPtr ppWebAuthNAssertion);

    [DllImport("webauthn.dll", ExactSpelling = true)]
    private static extern void WebAuthNFreeCredentialAttestation(IntPtr pWebAuthNCredentialAttestation);

    [DllImport("webauthn.dll", ExactSpelling = true)]
    private static extern void WebAuthNFreeAssertion(IntPtr pWebAuthNAssertion);

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_RP_ENTITY_INFORMATION
    {
        public uint dwVersion;
        public IntPtr pwszId;
        public IntPtr pwszName;
        public IntPtr pwszIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_USER_ENTITY_INFORMATION
    {
        public uint dwVersion;
        public uint cbId;
        public IntPtr pbId;
        public IntPtr pwszName;
        public IntPtr pwszIcon;
        public IntPtr pwszDisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_COSE_CREDENTIAL_PARAMETER
    {
        public uint dwVersion;
        public IntPtr pwszCredentialType;
        public int lAlg;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_COSE_CREDENTIAL_PARAMETERS
    {
        public uint cCredentialParameters;
        public IntPtr pCredentialParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_CLIENT_DATA
    {
        public uint dwVersion;
        public uint cbClientDataJSON;
        public IntPtr pbClientDataJSON;
        public IntPtr pwszHashAlgId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_CREDENTIAL
    {
        public uint dwVersion;
        public uint cbId;
        public IntPtr pbId;
        public IntPtr pwszCredentialType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_CREDENTIALS
    {
        public uint cCredentials;
        public IntPtr pCredentials;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_EXTENSIONS
    {
        public uint cExtensions;
        public IntPtr pExtensions;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS
    {
        public uint dwVersion;
        public uint dwTimeoutMilliseconds;
        public WEBAUTHN_CREDENTIALS CredentialList;
        public WEBAUTHN_EXTENSIONS Extensions;
        public uint dwAuthenticatorAttachment;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRequireResidentKey;
        public uint dwUserVerificationRequirement;
        public uint dwAttestationConveyancePreference;
        public uint dwFlags;
        public IntPtr pCancellationId;
        public IntPtr pExcludeCredentialList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS
    {
        public uint dwVersion;
        public uint dwTimeoutMilliseconds;
        public WEBAUTHN_CREDENTIALS CredentialList;
        public WEBAUTHN_EXTENSIONS Extensions;
        public uint dwAuthenticatorAttachment;
        public uint dwUserVerificationRequirement;
        public uint dwFlags;
        public IntPtr pwszU2fAppId;
        public IntPtr pbU2fAppId;
        public IntPtr pCancellationId;
        public IntPtr pAllowCredentialList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WEBAUTHN_CREDENTIAL_ATTESTATION
    {
        public uint dwVersion;
        public IntPtr pwszFormatType;
        public uint cbAuthenticatorData;
        public IntPtr pbAuthenticatorData;
        public uint cbAttestation;
        public IntPtr pbAttestation;
        public uint dwAttestationDecodeType;
        public IntPtr pvAttestationDecode;
        public uint cbAttestationObject;
        public IntPtr pbAttestationObject;
        public uint cbCredentialId;
        public IntPtr pbCredentialId;
    }
}
