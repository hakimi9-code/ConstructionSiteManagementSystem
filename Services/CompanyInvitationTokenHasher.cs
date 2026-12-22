using System.Security.Cryptography;
using System.Text;

namespace ConstructionSite.Services;

public static class CompanyInvitationTokenHasher
{
    public const short CurrentVersion = 1;

    public static bool IsCanonicalToken(string? token)
    {
        if (token is null || token.Length != 43 ||
            token.Any(character => !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')))
            return false;

        try
        {
            var bytes = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "=");
            return bytes.Length == 32 &&
                   Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') == token;
        }
        catch (FormatException) { return false; }
    }

    public static byte[] Compute(string token, short version = CurrentVersion)
    {
        ArgumentNullException.ThrowIfNull(token);
        return version switch
        {
            1 => SHA256.HashData(Encoding.UTF8.GetBytes("v1:" + token)),
            _ => throw new ArgumentOutOfRangeException(nameof(version), "Unsupported invitation token hash version.")
        };
    }

    public static bool Verify(string token, ReadOnlySpan<byte> expectedHash, short version)
    {
        if (expectedHash.Length != 32 || version != CurrentVersion) return false;
        var actualHash = Compute(token, version);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }
}
