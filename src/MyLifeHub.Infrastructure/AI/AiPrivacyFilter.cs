using System.Text.RegularExpressions;
using MyLifeHub.Application.Common.Interfaces;

namespace MyLifeHub.Infrastructure.AI;

public sealed partial class AiPrivacyFilter : IAiPrivacyFilter
{
    private static readonly HashSet<string> BlockedKeyFragments = new(StringComparer.OrdinalIgnoreCase)
    {
        "cv", "iban", "card", "statement", "ekstre", "privatenote", "address", "phone", "tckn", "password"
    };

    public string SanitizeText(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var sanitized = IbanRegex().Replace(input, "[MASKELENMİŞ-IBAN]");
        sanitized = EmailRegex().Replace(sanitized, "[MASKELENMİŞ-EPOSTA]");
        return sanitized;
    }

    public IReadOnlyDictionary<string, string> FilterAllowedFields(
        IReadOnlyDictionary<string, string>? source,
        ISet<string> allowedKeys)
    {
        if (source is null || source.Count == 0)
            return new Dictionary<string, string>();

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            if (!allowedKeys.Contains(key))
                continue;

            if (BlockedKeyFragments.Any(b => key.Contains(b, StringComparison.OrdinalIgnoreCase)))
                continue;

            result[key] = SanitizeText(value);
        }

        return result;
    }

    [GeneratedRegex(@"\bTR\d{2}\s?(?:\d{4}\s?){5}\d{2}\b", RegexOptions.IgnoreCase)]
    private static partial Regex IbanRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b")]
    private static partial Regex EmailRegex();
}
