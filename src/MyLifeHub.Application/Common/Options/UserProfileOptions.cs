using System.Globalization;

namespace MyLifeHub.Application.Common.Options;

public sealed class UserProfileOptions
{
    public const string SectionName = "UserProfile";

    public string FirstName { get; set; } = "Cihat";
    public string LastName { get; set; } = "KAMA";
    public string? FullName { get; set; }
    public string? Initials { get; set; }
    public string TimeZoneId { get; set; } = "Europe/Istanbul";

    public string GetDisplayFullName()
    {
        if (!string.IsNullOrWhiteSpace(FullName))
        {
            return FullName.Trim();
        }

        return string.Join(' ', new[] { FirstName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
    }

    public string GetInitials()
    {
        if (!string.IsNullOrWhiteSpace(Initials))
        {
            return Initials.Trim().ToUpper(new CultureInfo("tr-TR"));
        }

        var parts = GetDisplayFullName().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return "MH";
        }

        var culture = new CultureInfo("tr-TR");
        if (parts.Length == 1)
        {
            return parts[0][..Math.Min(2, parts[0].Length)].ToUpper(culture);
        }

        return $"{char.ToUpper(parts[0][0], culture)}{char.ToUpper(parts[^1][0], culture)}";
    }

    /// <summary>
    /// NFR-YER-01: Varsayılan Europe/Istanbul saat diliminde Türkçe tarih/saat biçimi.
    /// </summary>
    public TimeZoneInfo ResolveTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");
            }
            catch
            {
                return TimeZoneInfo.Utc;
            }
        }
    }

    public string FormatLocalDateTime(DateTimeOffset utcDateTime, string format = "dd MMMM yyyy HH:mm")
    {
        var converted = TimeZoneInfo.ConvertTime(utcDateTime, ResolveTimeZone());
        return converted.ToString(format, new CultureInfo("tr-TR"));
    }
}
