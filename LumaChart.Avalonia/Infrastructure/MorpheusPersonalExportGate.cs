using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

#if !LUMACHART_SHARED
using System.Security.Principal;
using Microsoft.Win32;
#endif

namespace LumaChart.Avalonia.Infrastructure;

/// <summary>
/// Personal gate for the MorpheusStudio MCZ export. The shipped client carries
/// only an ECDSA public key; the matching private key stays outside the source
/// tree and is used to issue a license bound to one Windows SID and one machine.
/// </summary>
public static class MorpheusPersonalExportGate
{
    public const string LicenseFileName = "morpheus-personal-export.license";

#if !LUMACHART_SHARED
    private const string PayloadPrefix = "LumaMorpheusPersonalExport/v1";
    private const string PublicKeySpkiBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEqnkSimQcSFxFh+RIgPsxdxWiMJQC4fFPJ88WGFuQebr45KCGu8OP9X5wgINjfVmLghHAkzhe/+ettLo5GmPJdA==";

    public static string LicensePath => Path.Combine(AvaloniaAppPaths.LocalDataRoot, LicenseFileName);

    public static bool IsAuthorized => TryAuthorize(out _);

    public static void EnsureAuthorized()
    {
        if (!TryAuthorize(out var reason))
            throw new UnauthorizedAccessException(reason);
    }

    public static bool TryAuthorize(out string reason)
    {
        reason = "未检测到本人授权";
        try
        {
            var path = LicensePath;
            if (!File.Exists(path))
            {
                reason = "未检测到本人授权文件。";
                return false;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("v", out var versionNode) ||
                versionNode.ValueKind != JsonValueKind.Number ||
                versionNode.GetInt32() != 1)
            {
                reason = "本人授权文件格式无效。";
                return false;
            }

            var invokedSid = root.TryGetProperty("sid", out var sidNode) ? sidNode.GetString() ?? string.Empty : string.Empty;
            var invokedMachine = root.TryGetProperty("machine", out var machineNode) ? machineNode.GetString() ?? string.Empty : string.Empty;
            var notBeforeText = root.TryGetProperty("notBefore", out var notBeforeNode) ? notBeforeNode.GetString() ?? string.Empty : string.Empty;
            var notAfterText = root.TryGetProperty("notAfter", out var notAfterNode) ? notAfterNode.GetString() ?? string.Empty : string.Empty;
            var signatureText = root.TryGetProperty("sig", out var signatureNode) ? signatureNode.GetString() ?? string.Empty : string.Empty;

            var currentSid = GetCurrentUserSid();
            if (!string.Equals(invokedSid, currentSid, StringComparison.Ordinal))
            {
                reason = "本人授权与当前 Windows 用户不匹配。";
                return false;
            }

            var currentMachine = ComputeMachineFingerprint(currentSid);
            if (!string.Equals(invokedMachine, currentMachine, StringComparison.Ordinal))
            {
                reason = "本人授权与当前设备不匹配。";
                return false;
            }

            if (!DateTimeOffset.TryParse(
                    notBeforeText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var notBefore) ||
                !DateTimeOffset.TryParse(
                    notAfterText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var notAfter))
            {
                reason = "本人授权有效期无效。";
                return false;
            }

            var now = DateTimeOffset.UtcNow;
            if (now < notBefore || now > notAfter)
            {
                reason = "本人授权不在有效期内。";
                return false;
            }

            var payload = string.Join('\n', PayloadPrefix, invokedSid, invokedMachine, notBeforeText, notAfterText);
            var signature = Convert.FromBase64String(signatureText);
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKeySpkiBase64), out _);
            if (!ecdsa.VerifyData(
                    Encoding.UTF8.GetBytes(payload),
                    signature,
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.Rfc3279DerSequence))
            {
                reason = "本人授权签名无效。";
                return false;
            }

            reason = string.Empty;
            return true;
        }
        catch
        {
            reason = "本人授权校验未通过。";
            return false;
        }
    }

    private static string GetCurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value;
        if (string.IsNullOrWhiteSpace(sid))
            throw new InvalidOperationException("无法识别当前 Windows 用户。");
        return sid;
    }

    private static string ComputeMachineFingerprint(string sid)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography", writable: false);
        var machineGuid = key?.GetValue("MachineGuid") as string;
        if (string.IsNullOrWhiteSpace(machineGuid))
            throw new InvalidOperationException("无法读取当前设备标识。");
        var material = $"{PayloadPrefix}\n{sid}\n{machineGuid.Trim().ToLowerInvariant()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material))).ToLowerInvariant();
    }
#else
    public static bool IsAuthorized => false;

    public static void EnsureAuthorized()
    {
        throw new UnauthorizedAccessException("Morpheus 个人导出仅在本人 Windows 客户端启用。");
    }

    public static bool TryAuthorize(out string reason)
    {
        reason = "Morpheus 个人导出仅在本人 Windows 客户端启用。";
        return false;
    }
#endif
}
