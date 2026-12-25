using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZarobitokApp.Models;

/// <summary>
/// Стан поточної зміни. Зберігаємо ЧАС СТАРТУ, а не накопичену суму —
/// тоді після перезавантаження телефона або вбивства процесу
/// сума перерахується правильно.
/// </summary>
public sealed class ShiftState
{
    /// <summary>Ставка за годину (у валюті користувача).</summary>
    public decimal RatePerHour { get; set; } = 100m;

    /// <summary>Символ валюти для відображення.</summary>
    public string Currency { get; set; } = "₴";

    /// <summary>UTC-час початку зміни. Null — зміна не запущена.</summary>
    public DateTime? StartedAtUtc { get; set; }

    /// <summary>Неоплачувана перерва в хвилинах (віднімається від часу зміни).</summary>
    public int UnpaidBreakMinutes { get; set; }

    /// <summary>
    /// Планова тривалість зміни в годинах. Використовується і для
    /// прогрес-бару, і як момент автостопу — по досягненню цього часу
    /// зміна завершується сама.
    /// </summary>
    public double PlannedHours { get; set; } = 8;

    // ---- Ставки за розкладом ----

    /// <summary>Ставка у вихідні (сб/нд за місцевим часом). Null — така сама, як звичайна.</summary>
    public decimal? WeekendRate { get; set; }

    /// <summary>Нічна ставка. Null — не використовується. Перекриває вихідну в нічні години.</summary>
    public decimal? NightRate { get; set; }

    /// <summary>Година початку ночі (0..23, місцевий час).</summary>
    public int NightStartHour { get; set; } = 22;

    /// <summary>Година кінця ночі (0..23). Менша за початок — ніч переходить через північ.</summary>
    public int NightEndHour { get; set; } = 6;

    // ---- Цілі й податки ----

    /// <summary>Місячна ціль заробітку. 0 — без цілі.</summary>
    public decimal MonthlyGoal { get; set; }

    /// <summary>Відсоток податку/відрахувань для показу «чистої» суми.</summary>
    public decimal TaxPercent { get; set; }

    // ---- Сповіщення ----

    /// <summary>Сповістити, коли планова тривалість вичерпана і зміна завершилась.</summary>
    public bool NotifyShiftEnd { get; set; }

    /// <summary>Щоденне нагадування почати зміну.</summary>
    public bool ReminderEnabled { get; set; }

    /// <summary>Час нагадування у хвилинах від півночі (місцевий час).</summary>
    public int ReminderMinutes { get; set; } = 9 * 60;

    // ---- Формати ----

    public bool WeekStartsOnSunday { get; set; }

    public bool Use12Hour { get; set; }

    /// <summary>Показувати у віджеті "••••" замість суми (щоб її не видно було на головному екрані).</summary>
    public bool HideWidgetAmount { get; set; }

    /// <summary>Тема: "dark" (за замовчуванням), "light" або "system".</summary>
    public string Theme { get; set; } = "dark";

    /// <summary>Мова інтерфейсу: "uk" (за замовчуванням), "en" або "system".</summary>
    public string Language { get; set; } = "uk";

    [JsonIgnore]
    public bool IsRunning => StartedAtUtc.HasValue;

    [JsonIgnore]
    public bool HasRateSchedule => WeekendRate.HasValue || NightRate.HasValue;

    /// <summary>Незалежна копія (усі поля — прості значення).</summary>
    public ShiftState Clone() => (ShiftState)MemberwiseClone();
}

/// <summary>
/// Запис у журналі завершених змін. BreakMinutes — перерва, яку було віднято
/// (null у старих записів; тоді її можна вивести з Earned). Rules — розклад ставок на момент зміни,
/// щоб правка заднім числом не рахувала її за сьогоднішніми ставками (null у старих записів).
/// </summary>
public sealed record ShiftLogEntry(
    DateTime StartedAtUtc,
    DateTime EndedAtUtc,
    decimal RatePerHour,
    decimal Earned,
    int? BreakMinutes = null,
    RateRules? Rules = null)
{
    [JsonIgnore]   // виводиться з двох інших полів — у сховищі це була зайва п'ята частина журналу
    public TimeSpan Duration => EndedAtUtc - StartedAtUtc;
}

/// <summary>Знімок розкладу ставок (вихідна й нічна), за яким пораховано зміну.</summary>
public sealed record RateRules(decimal? WeekendRate, decimal? NightRate, int NightStartHour, int NightEndHour)
{
    public static RateRules Of(ShiftState s) => new(s.WeekendRate, s.NightRate, s.NightStartHour, s.NightEndHour);
}

/// <summary>
/// Тип допзаробітку (наприклад "Продав ред бул") — визначається один раз
/// і живе постійно, незалежно від змін. Archived — прихований з вибору, але
/// лишається в каталозі, щоб історія не втратила назву і ціну.
/// Лічильник по ньому рахується
/// окремо для кожної зміни чи дня, з тіків (див. ExtraTick).
/// </summary>
public sealed record ExtraItem(
    Guid Id,
    string Label,
    decimal UnitPrice,
    bool Archived = false);

/// <summary>
/// Одна дія +1 або -1 по типу допзаробітку. Приналежність до зміни чи дня
/// визначається порівнянням AtUtc з часовим проміжком — так само, як і решта
/// математики в апці, без явного зв'язку в даних. Тому один і той самий тип
/// можна "тикати" як під час поточної зміни, так і заднім числом, редагуючи
/// вже завершену зміну в журналі.
/// UnitPrice — знімок ціни на момент дії: зміна ціни типу не чіпає минулі
/// суми. Null лише у старих записів — для них береться поточна ціна типу.
/// </summary>
public sealed record ExtraTick(
    Guid Id,
    Guid ItemId,
    DateTime AtUtc,
    int Delta,
    decimal? UnitPrice = null);

/// <summary>
/// Підробіток — окрема робота поза основною (інше місце, інша ставка). Записується вручну
/// одним рядком на день: скільки годин і скільки платять за годину. Основну зміну, її лічильник,
/// ставку й віджет не чіпає, а в статистиці йде окремим рядком.
/// Date — календарний день (місцевий, без часу).
/// </summary>
public sealed record SideJob(
    Guid Id,
    [property: JsonConverter(typeof(CalendarDayConverter))] DateTime Date,
    string Title,
    decimal Hours,
    decimal RatePerHour)
{
    [JsonIgnore]
    public decimal Earned => Math.Round(Hours * RatePerHour, 2, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Календарний день без часу й поясу: "2026-12-01". Старі записи мають вигляд "2026-12-01T00:00:00+02:00";
/// беремо з них саме написану дату, інакше в іншому часовому поясі вона з'їхала б на сусідній день.
/// </summary>
public sealed class CalendarDayConverter : JsonConverter<DateTime>
{
    private const string Format = "yyyy-MM-dd";

    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        if (text is { Length: >= 10 } && DateTime.TryParseExact(
                text[..10], Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return day;

        throw new JsonException("Expected a calendar day.");
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString(Format, CultureInfo.InvariantCulture));
}
