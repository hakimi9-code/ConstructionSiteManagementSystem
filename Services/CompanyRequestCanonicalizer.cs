using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ConstructionSite.Contracts.Companies;

namespace ConstructionSite.Services;

public sealed record NormalizedCompanyRequest(
    string Name,
    string ContactEmail,
    string? Address,
    string? PhoneNumber);

public static partial class CompanyRequestCanonicalizer
{
    private sealed record CanonicalRequest(
        string Version,
        string Name,
        string ContactEmail,
        string? Address,
        string? PhoneNumber);

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex CanonicalUuidV4Regex();

    public static bool IsCanonicalUuidV4(string? value) =>
        value is not null && CanonicalUuidV4Regex().IsMatch(value);

    public static bool TryNormalize(
        CreateCompanyRequest? request,
        out NormalizedCompanyRequest? normalized,
        out Dictionary<string, string[]> errors)
    {
        errors = new Dictionary<string, string[]>();
        normalized = null;

        var name = request?.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            errors[nameof(CreateCompanyRequest.Name)] = ["Company name is required."];
        else if (name.Length > 150)
            errors[nameof(CreateCompanyRequest.Name)] = ["Company name must be 150 characters or fewer."];

        var email = request?.ContactEmail?.Trim().ToLowerInvariant();
        if (!IsValidEmail(email, 150))
            errors[nameof(CreateCompanyRequest.ContactEmail)] = ["Enter a valid contact email of 150 characters or fewer."];

        var address = NormalizeOptional(request?.Address);
        if (address?.Length > 250)
            errors[nameof(CreateCompanyRequest.Address)] = ["Address must be 250 characters or fewer."];

        var phoneNumber = NormalizeOptional(request?.PhoneNumber);
        if (phoneNumber?.Length > 30)
            errors[nameof(CreateCompanyRequest.PhoneNumber)] = ["Phone number must be 30 characters or fewer."];

        if (errors.Count != 0) return false;
        normalized = new NormalizedCompanyRequest(name!, email!, address, phoneNumber);
        return true;
    }

    public static byte[] ComputeRequestHash(NormalizedCompanyRequest request)
    {
        var canonical = new CanonicalRequest(
            "company-create:v1",
            request.Name,
            request.ContactEmail,
            request.Address,
            request.PhoneNumber);
        return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical));
    }

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static bool IsValidEmail(string? email, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > maxLength) return false;
        try { return new MailAddress(email).Address.Equals(email, StringComparison.OrdinalIgnoreCase); }
        catch (FormatException) { return false; }
    }
}
