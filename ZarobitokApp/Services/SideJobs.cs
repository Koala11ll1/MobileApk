using System.Globalization;
using ZarobitokApp.Localization;
using ZarobitokApp.Models;

namespace ZarobitokApp.Services;

public sealed record SideJobMonth(decimal Total, decimal Hours, int Count);

/// <summary>Підробіток: перевірка введення й підсумки. Без залежностей від MAUI.</summary>
public static class SideJobs
{
    public const decimal MaxHours = 24;
    public const int MaxTitleLength = 60;

    /// <summary>Години: «4», «2.5», «2,5» або «2:30».</summary>
    public static bool TryParseHours(string? text, out decimal hours)
    {
        hours = 0;
        var t = (text ?? string.Empty).Trim();
        var colon = t.IndexOf(':');
        if (colon < 0) return Input.TryDecimal(t, out hours);

        if (!int.TryParse(t[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            || !int.TryParse(t[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            || m >= 60)
            return false;

        hours = h + m / 60m;
        return true;
    }

    /// <summary>Години для показу: «4», «2:30», «0:45».</summary>
    public static string FormatHours(decimal hours)
    {
        var minutes = (int)Math.Round(hours * 60, MidpointRounding.AwayFromZero);
        return minutes % 60 == 0
            ? (minutes / 60).ToString(CultureInfo.InvariantCulture)
            : $"{minutes / 60}:{minutes % 60:00}";
    }

    /// <summary>Текст помилки для користувача або null, якщо все гаразд.</summary>
    public static string? Validate(string? title, decimal hours, decimal rate)
    {
        if (string.IsNullOrWhiteSpace(title)) return L.T("Вкажіть назву підробітку");
        if (title.Trim().Length > MaxTitleLength) return L.F("Назва задовга (до {0} символів)", MaxTitleLength);
        if (hours <= 0 || hours > MaxHours) return L.F("Годин має бути більше 0 і не більше {0}", MaxHours);
        if (rate < 0 || rate > Limits.MaxRate) return L.T("Неправильна ставка");
        return null;
    }

    /// <summary>Сума для підказки під час введення; null, поки поля неповні або за межами дозволеного.</summary>
    public static decimal? Preview(string? hoursText, string? rateText)
        => TryParseHours(hoursText, out var h) && Input.TryDecimal(rateText, out var r)
           && h is > 0 and <= MaxHours && r is >= 0 and <= Limits.MaxRate
            ? Math.Round(h * r, 2, MidpointRounding.AwayFromZero)
            : null;

    public static bool IsValid(SideJob? j) => j is not null && Validate(j.Title, j.Hours, j.RatePerHour) is null;

    public static SideJobMonth ForMonth(IEnumerable<SideJob> jobs, int year, int month)
    {
        var list = jobs.Where(j => j.Date.Year == year && j.Date.Month == month).ToList();
        return new SideJobMonth(list.Sum(j => j.Earned), list.Sum(j => j.Hours), list.Count);
    }
}
