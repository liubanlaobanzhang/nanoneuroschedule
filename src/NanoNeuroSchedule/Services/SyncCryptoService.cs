using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Services;

public static class SyncCryptoService
{
    public const string PairingPrefix = "nnwb1:";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public static string GenerateRoomId() => $"room_{Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()}";

    public static string GenerateAuthToken() => Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public static string GenerateMasterKeyBase64() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static EncryptedEnvelope EncryptJson<T>(T value, string masterKeyBase64, string aad)
    {
        var key = Convert.FromBase64String(masterKeyBase64);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
        return EncryptBytes(plaintext, key, aad);
    }

    public static T? DecryptJson<T>(EncryptedEnvelope envelope, string masterKeyBase64, string expectedAad)
    {
        var key = Convert.FromBase64String(masterKeyBase64);
        var plaintext = DecryptBytes(envelope, key, expectedAad);
        return JsonSerializer.Deserialize<T>(plaintext, JsonOptions);
    }

    public static EncryptedEnvelope EncryptBytes(byte[] plaintext, byte[] key, string aad)
    {
        if (key.Length != 32)
        {
            throw new ArgumentException("AES-256-GCM key must be 32 bytes.", nameof(key));
        }

        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];
        var aadBytes = Encoding.UTF8.GetBytes(aad ?? string.Empty);

        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plaintext, cipher, tag, aadBytes);

        var combined = new byte[cipher.Length + tag.Length];
        Buffer.BlockCopy(cipher, 0, combined, 0, cipher.Length);
        Buffer.BlockCopy(tag, 0, combined, cipher.Length, tag.Length);

        return new EncryptedEnvelope
        {
            V = 1,
            Alg = "AES-256-GCM",
            Nonce = Convert.ToBase64String(nonce),
            Ciphertext = Convert.ToBase64String(combined),
            Aad = aad ?? string.Empty
        };
    }

    public static byte[] DecryptBytes(EncryptedEnvelope envelope, byte[] key, string? expectedAad = null)
    {
        if (key.Length != 32)
        {
            throw new ArgumentException("AES-256-GCM key must be 32 bytes.", nameof(key));
        }
        if (envelope.V != 1 || !string.Equals(envelope.Alg, "AES-256-GCM", StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptographicException("Unsupported encrypted envelope version or algorithm.");
        }
        if (expectedAad is not null && !string.Equals(envelope.Aad, expectedAad, StringComparison.Ordinal))
        {
            throw new CryptographicException("AAD mismatch.");
        }

        var nonce = Convert.FromBase64String(envelope.Nonce);
        var combined = Convert.FromBase64String(envelope.Ciphertext);
        if (nonce.Length != 12 || combined.Length < 16)
        {
            throw new CryptographicException("Invalid AES-256-GCM payload.");
        }

        int cipherLen = combined.Length - 16;
        var cipher = new byte[cipherLen];
        var tag = new byte[16];
        Buffer.BlockCopy(combined, 0, cipher, 0, cipherLen);
        Buffer.BlockCopy(combined, cipherLen, tag, 0, 16);

        var plaintext = new byte[cipherLen];
        var aadBytes = Encoding.UTF8.GetBytes(envelope.Aad ?? string.Empty);

        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, cipher, tag, plaintext, aadBytes);
        return plaintext;
    }

    public static string EncodePairingCode(PairingConfig config)
    {
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(config, JsonOptions);
        return PairingPrefix + Base64UrlEncode(jsonBytes);
    }

    public static bool TryDecodePairingCode(string raw, out PairingConfig? config)
    {
        config = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var trimmed = raw.Trim();
        if (!trimmed.StartsWith(PairingPrefix, StringComparison.OrdinalIgnoreCase)) return false;

        try
        {
            var payloadPart = trimmed[PairingPrefix.Length..];
            var bytes = Base64UrlDecode(payloadPart);
            var parsed = JsonSerializer.Deserialize<PairingConfig>(bytes, JsonOptions);
            if (parsed is null ||
                string.IsNullOrWhiteSpace(parsed.ServerUrl) ||
                string.IsNullOrWhiteSpace(parsed.RoomId) ||
                string.IsNullOrWhiteSpace(parsed.AuthToken) ||
                string.IsNullOrWhiteSpace(parsed.MasterKey))
            {
                return false;
            }

            var keyBytes = Convert.FromBase64String(parsed.MasterKey);
            if (keyBytes.Length != 32) return false;

            config = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static EncryptedFileExportWrapper ExportPayload(SyncPayloadV1 payload, string? roomMasterKeyBase64, string? passphrase = null)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        const string aad = "export:v1";

        if (!string.IsNullOrEmpty(passphrase))
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            var key = DeriveKeyFromPassphrase(passphrase, salt, 100_000);
            return new EncryptedFileExportWrapper
            {
                V = 1,
                Kind = "nanoneuro_workcenter_export",
                KeyMode = "passphrase",
                KdfSaltBase64 = Convert.ToBase64String(salt),
                KdfIterations = 100_000,
                Envelope = EncryptBytes(plaintext, key, aad)
            };
        }

        if (string.IsNullOrWhiteSpace(roomMasterKeyBase64))
        {
            throw new InvalidOperationException("未配置同步主密钥，请先初始化同步空间或使用口令导出。");
        }

        var masterKey = Convert.FromBase64String(roomMasterKeyBase64);
        return new EncryptedFileExportWrapper
        {
            V = 1,
            Kind = "nanoneuro_workcenter_export",
            KeyMode = "room_key",
            Envelope = EncryptBytes(plaintext, masterKey, aad)
        };
    }

    public static SyncPayloadV1 ImportPayload(EncryptedFileExportWrapper wrapper, string? roomMasterKeyBase64, string? passphrase = null)
    {
        if (wrapper.V != 1 || !string.Equals(wrapper.Kind, "nanoneuro_workcenter_export", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("不是有效的 NanoNeuro 加密导出文件。");
        }

        byte[] key;
        if (string.Equals(wrapper.KeyMode, "passphrase", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(passphrase) || string.IsNullOrWhiteSpace(wrapper.KdfSaltBase64))
            {
                throw new InvalidOperationException("该文件需要口令才能解密。");
            }
            var salt = Convert.FromBase64String(wrapper.KdfSaltBase64);
            key = DeriveKeyFromPassphrase(passphrase, salt, wrapper.KdfIterations > 0 ? wrapper.KdfIterations : 100_000);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(roomMasterKeyBase64))
            {
                throw new InvalidOperationException("当前设备未配置同步主密钥，无法解密房间密钥导出文件。");
            }
            key = Convert.FromBase64String(roomMasterKeyBase64);
        }

        var plaintext = DecryptBytes(wrapper.Envelope, key, "export:v1");
        return JsonSerializer.Deserialize<SyncPayloadV1>(plaintext, JsonOptions)
            ?? throw new InvalidOperationException("解密后的同步数据为空。");
    }

    private static byte[] DeriveKeyFromPassphrase(string passphrase, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, 32);

    public static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Base64UrlDecode(string raw)
    {
        var s = raw.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }
}
