namespace MyLifeHub.Application.Common.Interfaces;

/// <summary>
/// NFR-GIZ-01: Harici AI servisine yalnızca izin verilen ve maskelenmiş alanların gönderilmesini sağlar.
/// </summary>
public interface IAiPrivacyFilter
{
    string SanitizeText(string input, bool maskEmails = true);

    IReadOnlyDictionary<string, string> FilterAllowedFields(
        IReadOnlyDictionary<string, string>? source,
        ISet<string> allowedKeys,
        ISet<string>? unmaskedEmailKeys = null);
}
