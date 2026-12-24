using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;

internal static class OfficeRhythmTest
{
    private static int checks;
    private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    private static void Set(object obj, string field, object value) { obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(obj, value); }
    private static T Get<T>(object obj, string field) { return (T)obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj); }
    private static object Call(object obj, string method, params object[] args) { return obj.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(obj, args); }
    private static ReminderContext Create(string dir, ISessionAvailability module)
    {
        var app = (ReminderContext)FormatterServices.GetUninitializedObject(typeof(ReminderContext));
        Set(app, "sessionClock", new SessionClock()); Set(app, "quiet", new QuietPeriod());
        Set(app, "statistics", new ActivityStatistics(Path.Combine(dir, Guid.NewGuid() + ".csv"), DateTime.Now));
        Set(app, "calendar", new ChinaWorkCalendar(dir)); Set(app, "lastCalendarSync", DateTime.Today);
        Set(app, "workDayMask", 127); Set(app, "workStartMinutes", 0); Set(app, "workEndMinutes", 1440);
        Set(app, "sittingSeconds", 1800); Set(app, "standingSeconds", 600); Set(app, "lastScheduleActive", true);
        Set(app, "availability", module);
        if (module != null) module.Changed += change => Call(app, "OnAvailabilityChanged", change);
        return app;
    }
    [STAThread]
    public static int Main()
    {
        try { Run(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine("FAIL after " + checks + ": " + ex.GetType().Name + " " + ex.Message); return 1; }
    }
    private static void Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "upyougo-rhythm-" + Guid.NewGuid().ToString("N"));
        DateTime now = DateTime.Now;
        var monitor = new WindowsSessionAvailability();
        int transitions = 0; AvailabilityChange last = null;
        monitor.Changed += change => { transitions++; last = change; };
        monitor.Update(false, true, now);
        monitor.Update(true, true, now.AddSeconds(1));
        monitor.Update(true, false, now.AddMinutes(6));
        Check(monitor.IsUnavailable && transitions == 1, "wake while locked must stay unavailable");
        monitor.Update(false, false, now.AddMinutes(7));
        Check(!monitor.IsUnavailable && transitions == 2 && last.LongAbsence && last.Since == now, "combined absence counted once from first signal");
        monitor.Update(false, false, now.AddMinutes(8));
        Check(transitions == 2, "duplicate return ignored");
        monitor.LongAbsenceMinutes = 10;
        monitor.Update(true, true, now); monitor.Update(true, false, now.AddMinutes(9));
        Check(!last.LongAbsence, "configured threshold respected");
        monitor.Update(true, true, now); monitor.Update(true, false, now.AddMinutes(10));
        Check(last.LongAbsence, "threshold is inclusive at exact minute");

        var module = new WindowsSessionAvailability();
        var app = Create(dir, module);
        app.ConfirmStanding();
        var clock = Get<SessionClock>(app, "sessionClock");
        clock.Restart(now.AddSeconds(-120));
        module.Update(false, true, now);
        Check(!app.IsRunning && clock.Elapsed(now.AddHours(1)) == 120, "absence freezes standing clock");
        module.Update(false, false, now.AddSeconds(1));
        Check(app.IsRunning && app.Phase == ReminderPhase.Standing && !app.ReturnPending, "short absence resumes same posture");
        module.Update(false, true, now);
        module.Update(false, false, now.AddMinutes(6));
        Check(!app.IsRunning && app.ReturnPending, "long absence waits for explicit choice");
        app.Resume();
        Check(app.IsRunning && app.Phase == ReminderPhase.Standing && !app.ReturnPending, "continue choice preserves posture");
        app.Pause();
        module.Update(true, true, now); module.Update(true, false, now.AddMinutes(6));
        Check(!app.IsRunning && !app.ReturnPending, "manual pause never auto resumes");
        app.Start(); module.Update(true, true, now); app.Pause(); module.Update(true, false, now.AddSeconds(1));
        Check(!app.IsRunning, "manual pause during absence cancels auto resume");
        app.Start(); module.Update(false, true, DateTime.Now);
        var absentStats = Get<ActivityStatistics>(app, "statistics");
        double beforeAbsence = absentStats.Sum(DateTime.Today, DateTime.Today.AddDays(1))[0];
        absentStats.ResetClock(DateTime.Now.AddSeconds(-2)); Call(app, "RecordStatistics");
        Check(absentStats.Sum(DateTime.Today, DateTime.Today.AddDays(1))[0] == beforeAbsence, "absence cannot add posture statistics");
        module.Update(false, false, DateTime.Now);

        app.Start();
        clock.Restart(now.AddSeconds(-1900));
        app.Snooze(10);
        Check(clock.Elapsed(DateTime.Now) >= 1900 && app.SnoozeRemainingSeconds > 599, "snooze keeps real posture duration");
        Check(!Get<ReminderSnapshot>(app, "latestSnapshot").Overdue && Get<ReminderSnapshot>(app, "latestSnapshot").State == ReminderProductState.Snoozed, "snooze suppresses overdue reminder");
        app.Pause(); double frozenSnooze = app.SnoozeRemainingSeconds;
        Check(frozenSnooze > 599, "manual pause freezes ten minute snooze");
        app.Resume(); Check(app.SnoozeRemainingSeconds > 598, "resume restores ten minute snooze");
        app.Snooze(5); Check(app.SnoozeRemainingSeconds > 299 && app.SnoozeRemainingSeconds <= 300, "five minute option");
        app.Snooze(2); Check(app.SnoozeRemainingSeconds > 119 && app.SnoozeRemainingSeconds <= 120, "two minute option");
        app.Snooze(42); Check(app.SnoozeRemainingSeconds <= 120, "invalid snooze ignored");
        module.Update(false, true, DateTime.Now); module.Update(false, false, DateTime.Now.AddSeconds(1));
        Check(app.SnoozeRemainingSeconds > 118, "short absence preserves snooze");
        module.Update(false, true, DateTime.Now); module.Update(false, false, DateTime.Now.AddMinutes(6));
        app.Start(); Check(app.Phase == ReminderPhase.Sitting && !app.ReturnPending && app.SnoozeRemainingSeconds == 0, "restart choice clears deferred reminder");

        // Portable core: no Windows availability module, ordinary counting still works.
        var plain = Create(dir, null);
        plain.Start(); Check(plain.IsRunning && !plain.HasAvailabilityModule, "module can be omitted");
        Check(plain.SetBreakOptions(true, 720, 810, 5), "valid lunch configuration");
        DateTime day = new DateTime(2026, 9, 21);
        Check((bool)Call(plain, "IsInWorkSchedule", day.AddMinutes(719)), "before lunch active");
        Check(!(bool)Call(plain, "IsInWorkSchedule", day.AddMinutes(720)), "exact lunch start inactive");
        Check(!(bool)Call(plain, "IsInWorkSchedule", day.AddMinutes(809)), "during lunch inactive");
        Check((bool)Call(plain, "IsInWorkSchedule", day.AddMinutes(810)), "exact lunch end active");
        Check(!plain.SetBreakOptions(true, 810, 720, 5) && plain.LunchStartMinutes == 720, "invalid lunch rejected without mutation");
        plain.ConfirmStanding(); Set(plain, "lastScheduleActive", false); Call(plain, "UpdateState");
        if ((bool)Call(plain, "IsInWorkSchedule", DateTime.Now)) Check(plain.Phase == ReminderPhase.Sitting, "new work segment restarts sitting");
        plain.SetBreakOptions(false, 720, 810, 5);
        Check((bool)Call(plain, "IsInWorkSchedule", day.AddMinutes(750)), "disabled lunch has no effect");

        app.SetQuiet(30);
        app.SetBreakOptions(true, 720, 810, 5); app.ConfirmStanding();
        module.Update(false, true, DateTime.Today.AddHours(11));
        module.Update(false, false, DateTime.Today.AddHours(14));
        Check(app.IsRunning && app.Phase == ReminderPhase.Sitting && !app.ReturnPending, "crossing lunch starts fresh sitting instead of overdue standing");
        app.Pause(); module.Update(false, true, DateTime.Today.AddHours(11)); module.Update(false, false, DateTime.Today.AddHours(14));
        Check(!app.IsRunning, "crossing lunch never overrides manual pause");
        app.Start(); module.Update(true, true, DateTime.Today.AddDays(-1).AddHours(17)); module.Update(true, false, DateTime.Now);
        Check(app.IsRunning && app.Phase == ReminderPhase.Sitting && !app.ReturnPending, "next day clears stale timer");

        var stats = new ActivityStatistics(Path.Combine(dir, "break.csv"), day);
        stats.BreakEnabled = true; stats.BreakStartMinutes = 720; stats.BreakEndMinutes = 810;
        stats.AddInterval(day.AddHours(11), day.AddHours(14), false, 540, 1080, 127);
        Check(stats.Sum(day, day.AddDays(1))[0] == 5400, "lunch excluded from historical interval splitting");
        var boundary = new ActivityStatistics(Path.Combine(dir, "boundary.csv"), day.AddHours(12).AddSeconds(-2));
        boundary.BreakEnabled = true; boundary.BreakStartMinutes = 720; boundary.BreakEndMinutes = 810;
        boundary.Track(day.AddHours(12).AddSeconds(2), true, false, 540, 1080, 127);
        Check(boundary.Sum(day, day.AddDays(1))[0] == 2, "sampling across lunch boundary only counts working seconds");

        Set(plain, "settingsPath", Path.Combine(dir, "settings.ini"));
        plain.SetBreakOptions(true, 735, 825, 12);
        var loaded = Create(dir, null); Set(loaded, "settingsPath", Path.Combine(dir, "settings.ini")); Call(loaded, "LoadSettings");
        Check(loaded.LunchEnabled && loaded.LunchStartMinutes == 735 && loaded.LunchEndMinutes == 825 && loaded.AwayThresholdMinutes == 12, "settings round trip");
        Console.WriteLine("PASS: " + checks + " office rhythm checks; no system lock, sleep, registry or user data changes.");
    }
}
