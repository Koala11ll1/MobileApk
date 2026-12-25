using ZarobitokApp.Localization;
using ZarobitokApp.Models;

#if ANDROID
using Android.Content;
using ZarobitokApp.Platforms.Android;
using Application = Android.App.Application;
#endif

namespace ZarobitokApp.Services;

/// <summary>
/// Фасад над ShiftStore: змінює стан і одразу штовхає віджет
/// та фоновий сервіс, щоб UI і домашній екран не розходились.
/// </summary>
public static class ShiftManager
{
    /// <summary>
    /// Дані змінились (старт/стоп, правка журналу, тік, відновлення з копії).
    /// Підписуються екрани, що тримають кеш, щоб оновитись, коли зміна
    /// прийшла не з них — наприклад, з ярлика чи автостопу.
    /// </summary>
    public static event Action? Changed;

    /// <summary>
    /// Лічильник змін даних. Екрани запам'ятовують, з якою версією вони останній раз
    /// перемалювались, і при появі пропускають роботу, якщо нічого не змінилось.
    /// </summary>
    public static int Version { get; private set; }

    public static ShiftState Current => ShiftStore.Load();

    public static string? StartShift() => StartShiftAt(DateTime.UtcNow);

    /// <summary>Почати зміну заднім числом — коли забув натиснути вчасно. Повертає текст помилки або null.</summary>
    public static string? StartShiftAt(DateTime startedAtUtc)
    {
        CheckAutoStop();   // попередня могла вичерпати план, поки апка спала, — вона не має блокувати нову

        var s = ShiftStore.Load();
        if (s.IsRunning) return null;

        var (start, error) = ShiftEditing.ResolveStart(ShiftStore.LoadLog(), startedAtUtc, DateTime.UtcNow);
        if (error is not null) return error;

        s.StartedAtUtc = start;
        ShiftStore.Save(s);

        SyncSchedule();
        PushWidget();
        return null;
    }

    /// <summary>Пересунути час початку вже запущеної зміни. Повертає текст помилки або null.</summary>
    public static string? SetShiftStart(DateTime startedAtUtc)
    {
        var s = ShiftStore.Load();
        if (!s.IsRunning) return null;

        var now = DateTime.UtcNow;
        var (start, error) = ShiftEditing.ResolveStart(ShiftStore.LoadLog(), startedAtUtc, now);
        if (error is not null) return error;

        // Допзаробіток, уже доданий у цій зміні, лишається з нею, навіть якщо початок пересунули пізніше.
        var ticks = MovedTicks(s.StartedAtUtc!.Value, now, start, now);

        s.StartedAtUtc = start;
        ShiftStore.SaveAll(state: s, ticks: ticks);

        SyncSchedule();   // разом із початком зсунувся й кінець — будильник сповіщення теж
        PushWidget();
        return null;
    }

    /// <summary>
    /// Якщо зміна триває довше за план — завершує її автоматично.
    /// Повертає true, якщо саме зараз зупинила (щоб викликач міг
    /// оновити свій кеш журналу). Викликається з таймера в апці
    /// (щосекунди, поки відкрита вкладка «Зміна»), з оновлення віджета
    /// (раз на хвилину, при розблокуванні й відкритті апки) і з одноразового
    /// будильника на кінець плану — так спрацьовує і коли апка згорнута,
    /// і коли віджета немає.
    /// </summary>
    public static bool CheckAutoStop()
    {
        var s = ShiftStore.Load();
        if (!s.IsRunning || s.PlannedHours <= 0) return false;

        if (EarningsCalculator.PaidElapsed(s, DateTime.UtcNow).TotalHours < s.PlannedHours)
            return false;

        // Кінець — момент, коли план вичерпано, а не "зараз": якщо телефон
        // спав, перевірка могла спрацювати години після плану.
        var end = EarningsCalculator.PlannedEnd(s);
        StopShift(end);

#if ANDROID
        // Сповіщаємо тут, а не в будильнику: зміну міг першим завершити екран чи віджет.
        if (s.NotifyShiftEnd) NotificationHelper.ShowShiftEnd(Application.Context, end);
#endif
        return true;
    }

    public static void StopShift(DateTime? endedAtUtc = null)
    {
        // План уже вичерпано, а перевірка ще не встигла спрацювати: зміна закінчилась тоді, а не зараз.
        if (endedAtUtc is null && CheckAutoStop()) return;

        var s = ShiftStore.Load();
        if (!s.IsRunning) return;

        var now = endedAtUtc ?? DateTime.UtcNow;

        // Earned — лише час-заробіток, БЕЗ допзаробітку. Допзаробіток
        // завжди рахується наживо з тіків по діапазону [StartedAtUtc, EndedAtUtc]
        // цього запису — так лишається можливість редагувати кількість тіків
        // для вже завершеної зміни заднім числом (з журналу).
        var earned = EarningsCalculator.EarnedThisShift(s, now);

        var log = ShiftStore.LoadLog();
        log.Insert(0, new ShiftLogEntry(
            s.StartedAtUtc!.Value, now, s.RatePerHour, earned, s.UnpaidBreakMinutes, RateRules.Of(s)));

        s.StartedAtUtc = null;
        ShiftStore.SaveAll(state: s, log: log);

        SyncSchedule();
        PushWidget();
    }

    /// <summary>Створити новий тип допзаробітку, або повернути вже існуючий з такою назвою.</summary>
    public static ExtraItem AddOrGetExtraItem(string label, decimal unitPrice)
    {
        var items = ShiftStore.LoadExtraItems();
        var existing = items.FirstOrDefault(i => string.Equals(i.Label, label, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;

        var item = new ExtraItem(Guid.NewGuid(), label, unitPrice);
        items.Insert(0, item);
        ShiftStore.SaveExtraItems(items);
        return item;
    }

    /// <summary>
    /// Змінити назву й/або ціну типу. Спершу фіксуємо стару ціну в тіках, що
    /// її ще не мають, — тоді минулі суми не переписуються новою ціною.
    /// </summary>
    public static void UpdateExtraItem(Guid id, string label, decimal unitPrice)
    {
        var items = ShiftStore.LoadExtraItems();
        var i = items.FindIndex(x => x.Id == id);
        if (i < 0) return;

        var ticks = unitPrice != items[i].UnitPrice ? FrozenTicks(id, items[i].UnitPrice) : null;
        items[i] = items[i] with { Label = label, UnitPrice = unitPrice };
        ShiftStore.SaveAll(items: items, ticks: ticks);
        PushWidget();
    }

    /// <summary>
    /// «Видалити» тип: ховаємо з вибору, але лишаємо в каталозі —
    /// історичні тіки зберігають назву й ціну.
    /// </summary>
    public static void ArchiveExtraItem(Guid id) => SetArchived(id, true, null);

    /// <summary>Повернути прихований тип (опційно з новою ціною).</summary>
    public static void RestoreExtraItem(Guid id, decimal? newPrice = null) => SetArchived(id, false, newPrice);

    private static void SetArchived(Guid id, bool archived, decimal? newPrice)
    {
        var items = ShiftStore.LoadExtraItems();
        var i = items.FindIndex(x => x.Id == id);
        if (i < 0) return;

        var ticks = newPrice is { } p && p != items[i].UnitPrice ? FrozenTicks(id, items[i].UnitPrice) : null;
        items[i] = items[i] with { Archived = archived, UnitPrice = newPrice ?? items[i].UnitPrice };
        ShiftStore.SaveAll(items: items, ticks: ticks);
        PushWidget();
    }

    /// <summary>Тіки типу зі старою ціною, записаною в кожен; null — вона вже скрізь записана.</summary>
    private static List<ExtraTick>? FrozenTicks(Guid itemId, decimal price)
    {
        var ticks = ShiftStore.LoadExtraTicks();
        return ticks.Any(t => t.ItemId == itemId && t.UnitPrice is null)
            ? ticks.Select(t => t.ItemId == itemId && t.UnitPrice is null ? t with { UnitPrice = price } : t).ToList()
            : null;
    }

    /// <summary>Тіки, перенесені слідом за межами зміни; null — жоден не зрушив, переписувати нема чого.</summary>
    private static List<ExtraTick>? MovedTicks(DateTime oldStart, DateTime oldEnd, DateTime newStart, DateTime newEnd)
    {
        var ticks = ShiftStore.LoadExtraTicks();
        var moved = ShiftEditing.MoveTicks(ticks, oldStart, oldEnd, newStart, newEnd);
        return moved.SequenceEqual(ticks) ? null : moved;
    }

    /// <summary>+1/-1 по типу допзаробітку в ПОТОЧНІЙ зміні.</summary>
    public static void Tick(Guid itemId, int delta)
    {
        var s = ShiftStore.Load();
        if (!s.IsRunning) return;

        var now = DateTime.UtcNow;
        AddTick(itemId, delta, now, s.StartedAtUtc!.Value, now);
    }

    /// <summary>+1/-1 по типу допзаробітку заднім числом, для вже завершеної зміни [startUtc, endUtc].</summary>
    public static void TickInShift(Guid itemId, int delta, DateTime startUtc, DateTime endUtc)
        => AddTick(itemId, delta, ShiftEditing.LastMomentOf(endUtc), startUtc, endUtc);

    private static void AddTick(Guid itemId, int delta, DateTime atUtc, DateTime shiftStartUtc, DateTime shiftEndUtc)
    {
        var price = ShiftStore.LoadExtraItems().FirstOrDefault(i => i.Id == itemId)?.UnitPrice;

        var ticks = ShiftStore.LoadExtraTicks();

        // «−1» знімає одиницю за тією ціною, за якою її додали, а не за нинішньою.
        if (delta < 0 && price is { } current)
            price = EarningsCalculator.PriceForRemoval(ticks, itemId, shiftStartUtc, shiftEndUtc, current);

        ticks.Insert(0, new ExtraTick(Guid.NewGuid(), itemId, atUtc, delta, price));
        ShiftStore.SaveExtraTicks(ticks);
        PushWidget();
    }

    // ---- Редагування журналу ----

    /// <summary>Змінити початок/кінець запису. Повертає текст помилки або null.</summary>
    public static string? EditLogEntry(ShiftLogEntry old, DateTime startUtc, DateTime endUtc)
    {
        var s = ShiftStore.Load();
        var log = ShiftStore.LoadLog();
        var i = log.FindIndex(e => e.StartedAtUtc == old.StartedAtUtc && e.EndedAtUtc == old.EndedAtUtc);
        if (i < 0) return L.T("Запис не знайдено — можливо, його вже видалено.");

        var others = log.Where((_, idx) => idx != i);
        var error = ShiftEditing.Validate(others, startUtc, endUtc, DateTime.UtcNow, s.StartedAtUtc);
        if (error is not null) return error;

        var breakMinutes = ShiftEditing.BreakOf(old);
        var rates = ShiftEditing.RatesFor(s, old);
        var earned = EarningsCalculator.EarnedForRange(rates, startUtc, endUtc, breakMinutes);

        log[i] = old with
        {
            StartedAtUtc = startUtc, EndedAtUtc = endUtc, Earned = earned,
            BreakMinutes = breakMinutes, Rules = RateRules.Of(rates)
        };
        ShiftStore.SaveAll(
            log: log.OrderByDescending(e => e.EndedAtUtc).ToList(),
            ticks: MovedTicks(old.StartedAtUtc, old.EndedAtUtc, startUtc, endUtc));

        PushWidget();
        return null;
    }

    /// <summary>Додати завершену зміну вручну (за поточною ставкою й перервою). Повертає помилку або null.</summary>
    public static string? AddManualShift(DateTime startUtc, DateTime endUtc)
    {
        var s = ShiftStore.Load();
        var log = ShiftStore.LoadLog();

        var error = ShiftEditing.Validate(log, startUtc, endUtc, DateTime.UtcNow, s.StartedAtUtc);
        if (error is not null) return error;

        var earned = EarningsCalculator.EarnedForRange(s, startUtc, endUtc, s.UnpaidBreakMinutes);
        log.Add(new ShiftLogEntry(startUtc, endUtc, s.RatePerHour, earned, s.UnpaidBreakMinutes, RateRules.Of(s)));
        ShiftStore.SaveLog(log.OrderByDescending(e => e.EndedAtUtc).ToList());

        PushWidget();
        return null;
    }

    /// <summary>
    /// Викинути помилково створену зміну з журналу. Шукаємо за часом, а не за
    /// номером: автостоп може вставити новий запис і зсунути всі номери.
    /// </summary>
    public static void DeleteLogEntry(ShiftLogEntry entry)
    {
        var log = ShiftStore.LoadLog();
        if (log.RemoveAll(e => e.StartedAtUtc == entry.StartedAtUtc && e.EndedAtUtc == entry.EndedAtUtc) == 0) return;

        ShiftStore.SaveLog(log);
        PushWidget();
    }

    /// <summary>Розводить тіки, які старі версії лишили рівно на межі змін.</summary>
    public static void SettleTicks()
    {
        if (ShiftEditing.SettleTicks(ShiftStore.LoadExtraTicks(), ShiftStore.LoadLog()) is { } settled)
            ShiftStore.SaveExtraTicks(settled);
    }

    // ---- Підробіток ----

    public static void AddSideJob(SideJob job)
    {
        var jobs = ShiftStore.LoadSideJobs();
        jobs.Add(job);
        ShiftStore.SaveSideJobs(jobs);
        PushWidget();   // віджет він не чіпає, але екрани статистики й журналу оновляться
    }

    public static void DeleteSideJob(Guid id)
    {
        var jobs = ShiftStore.LoadSideJobs();
        if (jobs.RemoveAll(j => j.Id == id) == 0) return;
        ShiftStore.SaveSideJobs(jobs);
        PushWidget();
    }

    // ---- Резервна копія ----

    public static void RestoreAll(BackupData data)
    {
        ShiftStore.SaveAll(
            data.State, data.Log, data.Items,
            ShiftEditing.SettleTicks(data.Ticks, data.Log) ?? data.Ticks,
            data.SideJobs ?? new List<SideJob>());   // у старих копіях підробітку ще не було

        SyncSchedule();
        PushWidget();
    }

    public static void UpdateSettings(Action<ShiftState> mutate)
    {
        var s = ShiftStore.Load();
        mutate(s);
        if (!ShiftStore.Save(s)) return;   // поле лише втратило фокус — ні диск, ні будильники, ні екрани не чіпаємо

        // Планові години чи перерва змінили момент автостопу, а час нагадувань —
        // моменти сповіщень, тож розклад переставляємо.
        SyncSchedule();
        PushWidget();
    }

    /// <summary>Примусово перемалювати всі екземпляри віджета.</summary>
    public static void PushWidget()
    {
        Version++;
        Changed?.Invoke();
#if ANDROID
        EarningsWidget.RefreshAll(Application.Context);
#endif
    }

    /// <summary>
    /// Вмикає або гасить хвилинний будильник оновлення суми
    /// залежно від того, чи йде зміна.
    /// </summary>
    private static void SyncSchedule()
    {
#if ANDROID
        WidgetScheduler.Sync(Application.Context);
#endif
    }
}
