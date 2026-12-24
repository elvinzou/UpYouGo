using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;

internal static class ProductivityTest
{
    private static int checks;
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
    private static void Set(object target, string field, object value) { target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value); }
    private static T Get<T>(object target, string field) { return (T)target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target); }
    public static void Main()
    {
        DateTime t = new DateTime(2026, 9, 20, 10, 0, 0);
        var clock = new SessionClock();
        clock.Restart(t);
        clock.Pause(t.AddSeconds(75));
        clock.Pause(t.AddHours(1));
        Check(clock.Elapsed(t.AddHours(2)) == 75, "pause freezes elapsed and is idempotent");
        clock.Resume(t.AddHours(2));
        Check(clock.Elapsed(t.AddHours(2).AddSeconds(5)) == 80, "resume keeps remaining time");
        clock.Restart(t);
        Check(clock.Elapsed(t) == 0, "explicit restart resets");
        var quiet = new QuietPeriod();
        quiet.Set(t, 30);
        Check(quiet.IsActive(t.AddMinutes(29)) && !quiet.IsActive(t.AddMinutes(30)), "quiet exact expiry");
        Check(quiet.Expire(t.AddMinutes(30)) && !quiet.Expire(t.AddMinutes(31)), "expiry fires once");
        quiet.Set(t, 60);
        quiet.Set(t, 0);
        Check(!quiet.IsActive(t), "manual quiet cancellation");
        Check(StartupRegistration.Command(@"C:\Some Folder\UpYouGo.exe") == "\"C:\\Some Folder\\UpYouGo.exe\" --startup", "startup path quoting");

        // Exercise real context actions without constructing windows, changing user settings,
        // registering startup, or downloading calendars.
        var app = (ReminderContext)FormatterServices.GetUninitializedObject(typeof(ReminderContext));
        string dir = Path.Combine(Path.GetTempPath(), "upyougo-productivity-" + Guid.NewGuid().ToString("N"));
        var data = new ActivityStatistics(Path.Combine(dir, "activity.csv"), DateTime.Now);
        Set(app, "sessionClock", new SessionClock());
        Set(app, "quiet", new QuietPeriod());
        Set(app, "statistics", data);
        Set(app, "calendar", new ChinaWorkCalendar(dir));
        Set(app, "lastCalendarSync", DateTime.Today);
        Set(app, "workDayMask", 127);
        Set(app, "workStartMinutes", 0);
        Set(app, "workEndMinutes", 1440);
        Set(app, "sittingSeconds", 1800);
        Set(app, "standingSeconds", 600);
        Set(app, "lastScheduleActive", true);
        app.ConfirmStanding();
        Get<SessionClock>(app, "sessionClock").Restart(DateTime.Now.AddSeconds(-125));
        app.Pause();
        var paused = Get<ReminderSnapshot>(app, "latestSnapshot");
        Check(!app.IsRunning && app.Phase == ReminderPhase.Standing && Math.Abs(paused.RemainingSeconds - 475) < 1, "standing pause preserves phase and remaining");
        double frozen = Get<SessionClock>(app, "sessionClock").Elapsed(DateTime.Now);
        Check(Get<SessionClock>(app, "sessionClock").Elapsed(DateTime.Now.AddHours(1)) == frozen, "context clock frozen");
        app.Resume();
        Check(app.IsRunning && app.Phase == ReminderPhase.Standing && Math.Abs(Get<ReminderSnapshot>(app, "latestSnapshot").RemainingSeconds - 475) < 1, "context resumes standing");
        app.SnoozeTwoMinutes();
        app.Pause();
        Check(Get<double>(app, "pausedSnoozeSeconds") > 119, "snooze frozen");
        app.Resume();
        Check((Get<DateTime?>(app, "snoozedUntil").Value - DateTime.Now).TotalSeconds > 119, "snooze restored");
        app.Start();
        Check(app.Phase == ReminderPhase.Sitting && Get<ReminderSnapshot>(app, "latestSnapshot").RemainingSeconds > 1799, "restart starts fresh sitting");
        app.SetQuiet(30);
        Get<SessionClock>(app, "sessionClock").Restart(DateTime.Now.AddHours(-1));
        data.ResetClock(DateTime.Now.AddSeconds(-2));
        typeof(ReminderContext).GetMethod("UpdateState", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(app, null);
        Check(app.IsQuiet && app.IsRunning && Get<ReminderSnapshot>(app, "latestSnapshot").Overdue, "quiet keeps overdue countdown running");
        Check(Get<object>(app, "overlayForm") == null, "quiet suppresses overdue overlay");
        Check(data.Sum(DateTime.Today, DateTime.Today.AddDays(1))[0] >= 2, "quiet still accumulates statistics");
        app.Pause();
        double before = data.Sum(DateTime.Today, DateTime.Today.AddDays(1))[0];
        data.ResetClock(DateTime.Now.AddSeconds(-2));
        app.SetQuiet(0);
        Check(data.Sum(DateTime.Today, DateTime.Today.AddDays(1))[0] == before, "pause excludes statistics");
        Console.WriteLine("PASS: " + checks + " productivity checks; user startup registry untouched.");
    }
}
