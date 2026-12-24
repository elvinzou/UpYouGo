using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Web.Script.Serialization;

internal static class SessionRecoveryTest
{
    private static int checks;
    private static void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; }
    private static void Set(object o, string name, object value) { o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(o, value); }
    private static T Get<T>(object o, string name) { return (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o); }
    private static object Call(object o, string name, params object[] args) { return o.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(o, args); }
    private static readonly DateTime Local = new DateTime(2026, 10, 22, 10, 0, 0);
    private static readonly DateTime Utc = new DateTime(2026, 10, 22, 2, 0, 0, DateTimeKind.Utc);
    private static SavedSession Sample(string mode)
    {
        return new SavedSession { Version = 1, Phase = "standing", Mode = mode, DurationSeconds = 600, ElapsedSeconds = 123.25,
            SnoozeSeconds = 91, SavedUtc = SavedSession.Stamp(Utc), SavedLocal = SavedSession.Stamp(Local),
            QuietUntilUtc = SavedSession.Stamp(Utc.AddMinutes(30)), Schedule = "schedule", ReminderRecorded = true };
    }
    private static SessionRecovery Decide(SavedSession s, double minutes, bool backup = false)
    {
        return SessionRecoveryPolicy.Decide(s, Utc.AddMinutes(minutes), Local.AddMinutes(minutes), 5, "schedule",
            d => d.Hour >= 9 && d.Hour < 18 && !(d.Hour == 12), true, 13 * 60, backup);
    }
    private static ReminderContext Context(string directory)
    {
        Directory.CreateDirectory(directory);
        var app = (ReminderContext)FormatterServices.GetUninitializedObject(typeof(ReminderContext));
        Set(app, "sessionClock", new SessionClock()); Set(app, "quiet", new QuietPeriod());
        Set(app, "settingsPath", Path.Combine(directory, "settings.ini"));
        Set(app, "statistics", new ActivityStatistics(Path.Combine(directory, "hours.csv"), DateTime.Now));
        Set(app, "insights", new BehaviorInsights(Path.Combine(directory, "events.csv"), DateTime.Now));
        var calendar = new ChinaWorkCalendar(directory); calendar.Enabled = false;
        Set(app, "calendar", calendar); Set(app, "lastCalendarSync", DateTime.Today);
        Set(app, "workDayMask", 127); Set(app, "workStartMinutes", 0); Set(app, "workEndMinutes", 1440);
        Set(app, "sittingSeconds", 1800); Set(app, "standingSeconds", 600); Set(app, "awayThresholdMinutes", 5);
        Set(app, "lastScheduleActive", true);
        Call(app, "RestoreSession"); Set(app, "sessionInitialized", true);
        return app;
    }
    [STAThread]
    public static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "upyougo-session-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var s = Sample("running");
            Check(Decide(s, 0) == SessionRecovery.Running, "zero gap resumes");
            Check(Decide(s, 4.99) == SessionRecovery.Running, "under threshold resumes");
            Check(Decide(s, 5) == SessionRecovery.Pending, "exact threshold waits");
            Check(Decide(s, 6) == SessionRecovery.Pending, "long gap waits");
            Check(Decide(s, -1) == SessionRecovery.Pending, "clock rollback waits");
            Check(Decide(s, 1440) == SessionRecovery.Pending, "next day waits");
            Check(Decide(s, 1, true) == SessionRecovery.Pending, "backup requires confirmation");
            Check(Decide(Sample("paused"), 1440) == SessionRecovery.Paused, "manual pause persists across days");
            Check(Decide(Sample("pending"), 0) == SessionRecovery.Pending, "repeated launch never bypasses confirmation");
            Check(SessionRecoveryPolicy.Decide(s, Utc.AddSeconds(10), Local.AddSeconds(10), 5, "changed", d => true, false, 0, false) == SessionRecovery.Pending, "changed settings wait");
            Check(SessionRecoveryPolicy.Decide(s, Utc.AddSeconds(10), Local.AddSeconds(10), 5, "schedule", d => false, false, 0, false) == SessionRecovery.Pending, "holiday waits");
            Check(SessionRecoveryPolicy.Decide(s, Utc.AddSeconds(10), Local.AddHours(1), 5, "schedule", d => true, false, 0, false) == SessionRecovery.Pending, "timezone or local clock change waits");
            s.SavedLocal = SavedSession.Stamp(Local.Date.AddHours(11).AddMinutes(59));
            s.SavedUtc = SavedSession.Stamp(Utc.Date.AddHours(3).AddMinutes(59));
            Check(SessionRecoveryPolicy.Decide(s, Utc.Date.AddHours(5).AddMinutes(1), Local.Date.AddHours(13).AddMinutes(1), 180, "schedule", d => true, true, 780, false) == SessionRecovery.Pending, "cross lunch waits even with long threshold");
            var cal = new ChinaWorkCalendar(root);
            var holiday = new DateTime(2026, 10, 1, 10, 0, 0);
            s = Sample("running"); s.SavedLocal = SavedSession.Stamp(holiday); s.SavedUtc = SavedSession.Stamp(holiday.ToUniversalTime());
            Check(SessionRecoveryPolicy.Decide(s, holiday.ToUniversalTime().AddSeconds(1), holiday.AddSeconds(1), 5, "schedule", d => cal.IsWorkDay(d, 127), false, 0, false) == SessionRecovery.Pending, "Chinese holiday resolver is used");
            var workingSaturday = new DateTime(2026, 10, 10, 10, 0, 0);
            s.SavedLocal = SavedSession.Stamp(workingSaturday); s.SavedUtc = SavedSession.Stamp(workingSaturday.ToUniversalTime());
            Check(SessionRecoveryPolicy.Decide(s, workingSaturday.ToUniversalTime().AddSeconds(1), workingSaturday.AddSeconds(1), 5, "schedule", d => cal.IsWorkDay(d, 62), false, 0, false) == SessionRecovery.Running, "make-up working day resumes");

            string installation = Path.Combine(root, "activation");
            Directory.CreateDirectory(installation);
            string executable = Path.Combine(installation, "versions", "1.4.1", "UpYouGo.exe");
            string transaction = Path.Combine(installation, "installation.json");
            Check(!DesktopUpdates.IsActivationCommitted(executable), "missing installed transaction cannot release checkpoint protection");
            File.WriteAllText(transaction, "{\"Current\":\"1.4.1\",\"Pending\":true}");
            Check(!DesktopUpdates.IsActivationCommitted(executable), "pending activation cannot persist even after startup survival delay");
            File.WriteAllText(transaction, "{\"Current\":\"1.4.1\",\"Pending\":false}");
            Check(DesktopUpdates.IsActivationCommitted(executable), "committed matching activation permits checkpoint");
            File.WriteAllText(transaction, "{\"Current\":\"1.4.0\",\"Pending\":false}");
            Check(!DesktopUpdates.IsActivationCommitted(executable), "rolled-back activation cannot persist failed candidate state");
            File.WriteAllText(transaction, "broken");
            Check(!DesktopUpdates.IsActivationCommitted(executable), "unreadable activation cannot overwrite checkpoint");

            var clock = new SessionClock();
            clock.Restore(123, true, Local); Check(clock.Elapsed(Local.AddSeconds(2)) == 125, "running clock starts from saved elapsed");
            clock.Restore(123, false, Local); Check(clock.Elapsed(Local.AddDays(1)) == 123, "paused clock never charges downtime");
            var quiet = new QuietPeriod(); quiet.Restore(Utc.AddMinutes(3), Utc);
            Check(quiet.IsActive(Utc.AddMinutes(2)) && !quiet.IsActive(Utc.AddMinutes(3)), "quiet uses original absolute deadline");

            var store = new SessionStore(Path.Combine(root, "disk"));
            Check(store.Load() == null && store.LoadWarning == null, "first install has no session");
            foreach (string mode in new[] { "running", "paused", "pending" })
            {
                Check(store.Save(Sample(mode)), "save " + mode);
                var copy = new SessionStore(Path.Combine(root, "disk")).Load();
                Check(copy.Mode == mode && copy.Phase == "standing" && copy.ElapsedSeconds == 123.25 && copy.SnoozeSeconds == 91 && copy.ReminderRecorded, "round trip " + mode);
            }
            string valid = File.ReadAllText(store.Path);
            File.WriteAllText(store.Path, "{broken");
            store = new SessionStore(Path.Combine(root, "disk"));
            Check(store.Load() != null && store.UsedBackup, "corrupt primary uses backup");
            Check(store.Save(Sample("running")) && Directory.GetFiles(Path.GetDirectoryName(store.Path), "*.unreadable-*").Length == 1, "corrupt source archived before new checkpoint");
            File.WriteAllText(store.Path, "{\"Version\":99}"); File.WriteAllText(store.Path + ".bak", "broken");
            store = new SessionStore(Path.Combine(root, "disk"));
            Check(store.Load() == null && store.LoadWarning != null, "unsupported and corrupt backup do not restore");
            Check(File.ReadAllText(store.Path).Contains("99"), "unknown version preserved while loading");
            Check(store.Save(Sample("running")), "fresh session can replace archived invalid files");
            File.WriteAllText(store.Path, valid);
            using (var locked = new FileStream(store.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Check(!store.Save(Sample("paused")) && store.Error != null, "write failure is reported");
            Check(File.ReadAllText(store.Path) == valid && !File.Exists(store.Path + ".tmp"), "failed replacement preserves original and cleans temp");
            s = Sample("running"); s.ElapsedSeconds = double.NaN; Check(!store.Save(s), "NaN is rejected");
            s = Sample("running"); s.SnoozeSeconds = 601; Check(!store.Save(s), "invalid snooze is rejected");
            File.WriteAllText(store.Path, new JavaScriptSerializer().Serialize(Sample("running")).Replace("\"ElapsedSeconds\":123.25,", ""));
            File.Delete(store.Path + ".bak");
            Check(new SessionStore(Path.GetDirectoryName(store.Path)).Load() == null, "missing fields cannot silently reset progress");

            string contextDir = Path.Combine(root, "context");
            var app = Context(contextDir);
            app.ConfirmStanding(); Get<SessionClock>(app, "sessionClock").Restore(120, true, DateTime.Now);
            app.Snooze(5); app.SetQuiet(30); Check(app.SaveSession(true), "context checkpoint saved");
            var resumed = Context(contextDir);
            Check(resumed.IsRunning && resumed.Phase == ReminderPhase.Standing && Get<SessionClock>(resumed, "sessionClock").Elapsed(DateTime.Now) < 122, "context restores standing progress");
            Check(resumed.SnoozeRemainingSeconds > 298 && resumed.IsManualQuiet, "context restores snooze and quiet");
            Set(resumed, "standingSeconds", 180);
            Call(resumed, "RestoreSession");
            Check(resumed.ReturnPending && resumed.CurrentDurationSeconds == 600, "changed settings ask confirmation and preserve original phase duration");
            Set(resumed, "standingSeconds", 600); resumed.Resume();
            resumed.Pause(); var paused = Context(contextDir);
            Check(!paused.IsRunning && !paused.ReturnPending && paused.SnoozeRemainingSeconds > 298, "manual pause beats automatic startup");
            paused.Resume(); paused.SaveSession(true);
            var contextStore = new SessionStore(contextDir); var previous = contextStore.Load();
            previous.SavedUtc = SavedSession.Stamp(DateTime.UtcNow.AddMinutes(-6)); previous.SavedLocal = SavedSession.Stamp(DateTime.Now.AddMinutes(-6));
            contextStore.Save(previous);
            var pending = Context(contextDir);
            Check(!pending.IsRunning && pending.ReturnPending, "long interruption restores pending");
            pending.SaveSession(true); Check(Context(contextDir).ReturnPending, "restarting pending keeps pending");
            Set(pending, "workDayMask", 0); pending.Resume(); Check(!pending.IsRunning && pending.ReturnPending, "continue outside schedule is blocked");
            Set(pending, "workDayMask", 127); pending.Resume(); Check(pending.IsRunning && !pending.ReturnPending, "explicit continue resumes");
            pending.Start(); pending.SaveSession(true);
            string beforeDemo = File.ReadAllText(contextStore.Path);
            pending.DemoOverdue(); pending.SaveSession(true);
            Check(contextStore.Load().ElapsedSeconds < 5, "demo does not persist simulated overdue time");
            pending.ConfirmStanding(); Check(contextStore.Load().Phase == "standing", "explicit real action leaves demo");
            var overdue = pending;
            using (var locked = new FileStream(contextStore.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Check(!overdue.FlushForExit() && overdue.IsRunning, "update save failure leaves running session alive");
            Check(overdue.FlushForExit(), "update can retry after write error clears");
            var liveClock = Get<SessionClock>(overdue, "sessionClock");
            liveClock.Restore(480, true, DateTime.Now);
            var left = DateTime.Now.AddMinutes(-6);
            Call(overdue, "OnAvailabilityChanged", new AvailabilityChange { Unavailable = true, Since = left, At = left });
            overdue.SaveSession(true);
            Check(Context(contextDir).ReturnPending, "checkpoint during prolonged lock retains original absence time");
            Console.WriteLine("PASS: " + checks + " session policy, persistence and coordinator checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL after " + checks + ": " + ex); return 1; }
        finally { Directory.Delete(root, true); }
    }
}
