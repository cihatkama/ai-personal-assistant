namespace MyLifeHub.Application.Common.Interfaces;

/// <summary>
/// NFR-GIZ-01: Harici yapay zekâ sağlayıcısına yalnızca izin verilen ve maskelenmiş alanların
/// gönderilmesini sağlar. Tam CV, finans ekstresi ve özel aile notları dışarı aktarılmaz.
/// </summary>
public interface IAiPrivacyFilter
{
    string SanitizeText(string input);
    IReadOnlyDictionary<string, string> FilterAllowedFields(
        IReadOnlyDictionary<string, string>? source,
        ISet<string> allowedKeys);
}
