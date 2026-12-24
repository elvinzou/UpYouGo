using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;

internal static class RemainingFeaturesTest
{
    private sealed class Source : IFullscreenSource
    {
        public bool Fullscreen;
        public int Calls;
        public bool IsFullscreenAt(int x, int y) { Calls++; return Fullscreen; }
    }
    private static int checks;
    private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    private static void Set(object obj, string field, object value) { obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(obj, value); }
    private static T Get<T>(object obj, string field) { return (T)obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj); }
    private static void Tick(ReminderContext app) { typeof(ReminderContext).GetMethod("UpdateState", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(app, null); }
    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        try { Run(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine("FAIL after " + checks + ": " + ex); return 1; }
    }
    private static void Run()
    {
        string launchFailure = DesktopUpdates.LaunchMaintenance(() => { throw new System.ComponentModel.Win32Exception(1223); });
        Check(!string.IsNullOrEmpty(launchFailure), "cancelled maintenance launch is handled without an unhandled WinForms exception");
        string dir = Path.Combine(Path.GetTempPath(), "upyougo-remaining-" + Guid.NewGuid().ToString("N"));
        var app = (ReminderContext)FormatterServices.GetUninitializedObject(typeof(ReminderContext));
        var log = new BehaviorInsights(Path.Combine(dir, "events.csv"), DateTime.Now);
        var data = new ActivityStatistics(Path.Combine(dir, "hours.csv"), DateTime.Now);
        data.IntervalRecorded = log.AddInterval; data.SamplingInterrupted = log.BreakContinuity;
        Set(app, "sessionClock", new SessionClock()); Set(app, "quiet", new QuietPeriod());
        Set(app, "fullscreenQuiet", new FullscreenQuiet()); Set(app, "insights", log); Set(app, "statistics", data);
        Set(app, "calendar", new ChinaWorkCalendar(dir)); Set(app, "lastCalendarSync", DateTime.Today);
        Set(app, "workDayMask", 127); Set(app, "workStartMinutes", 0); Set(app, "workEndMinutes", 1440);
        Set(app, "sittingSeconds", 1800); Set(app, "standingSeconds", 600); Set(app, "lastScheduleActive", true);
        var source = new Source { Fullscreen = true };
        Set(app, "fullscreenSource", source); Set(app, "autoFullscreenEnabled", true);
        using (var companion = new CompanionForm(app))
        {
            Set(app, "companionForm", companion);
            companion.Location = new Point(-4000, -4000);
            companion.Show();
            app.Start();
            Check(!companion.Visible, "fullscreen hides visible companion");
            Check((bool)typeof(CompanionForm).GetProperty("ShowWithoutActivation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(companion, null), "automatic companion restoration cannot activate window");
            Check(app.IsAutoQuiet && app.IsQuiet && !app.IsManualQuiet && source.Calls > 0, "optional detector drives core quiet state");
            Get<SessionClock>(app, "sessionClock").Restart(DateTime.Now.AddHours(-1));
            data.ResetClock(DateTime.Now.AddSeconds(-2)); Tick(app);
            Check(Get<ReminderSnapshot>(app, "latestSnapshot").Overdue && app.IsRunning, "fullscreen does not stop timer");
            Check(data.Sum(DateTime.Today, DateTime.Today.AddDays(1))[0] >= 2, "fullscreen keeps posture statistics");
            Check(Get<object>(app, "overlayForm") == null && log.Summarize(DateTime.Today, DateTime.Today.AddDays(1)).ReminderCount == 0, "suppressed reminders neither open bubble nor create delivered event");
            app.SetQuiet(30); app.SetQuiet(0);
            Check(!app.IsManualQuiet && app.IsAutoQuiet, "manual cancel cannot override active full screen");
            app.SetQuiet(30); source.Fullscreen = false; Tick(app);
            Check(app.IsAutoQuiet && app.IsManualQuiet, "exit grace overlaps manual quiet");
            Get<FullscreenQuiet>(app, "fullscreenQuiet").Update(DateTime.UtcNow.AddSeconds(11), true, false); Tick(app);
            Check(companion.Visible, "companion restored after fullscreen grace");
            Check(!app.IsAutoQuiet && app.IsManualQuiet && app.IsQuiet, "auto expiry cannot cancel manual quiet");
            app.ConfirmStanding(); app.ConfirmStanding();
            Check(log.Summarize(DateTime.Today, DateTime.Today.AddDays(1)).StandCount == 1, "duplicate standing actions cannot inflate confirmations");
            app.Pause(); app.ConfirmSitting(); app.ConfirmStanding();
            Check(log.Summarize(DateTime.Today, DateTime.Today.AddDays(1)).StandCount == 2, "new sitting cycle can contribute a new confirmation");
            app.DemoOverdue(); app.ConfirmStanding();
            Check(log.Summarize(DateTime.Today, DateTime.Today.AddDays(1)).StandCount == 2, "demo never contributes fake confirmations");
            app.Start(); source.Fullscreen = true; Tick(app); app.SetAutoFullscreen(false);
            Check(!app.IsAutoQuiet && app.IsManualQuiet, "disabling automatic setting preserves manual choice");
            Set(app, "settingsPath", Path.Combine(dir, "settings.ini")); app.SetAutoFullscreen(true);
            Check(File.ReadAllText(Path.Combine(dir, "settings.ini")).Contains("autoFullscreenEnabled=1"), "automatic setting saved");
        }
        // Render actual statistics window from controlled data, using no user settings or foreground window.
        DateTime t = DateTime.Today.AddHours(9);
        var displayLog = new BehaviorInsights(Path.Combine(dir, "display-events.csv"), t);
        var displayData = new ActivityStatistics(Path.Combine(dir, "display-hours.csv"), t);
        displayData.IntervalRecorded = displayLog.AddInterval;
        displayData.AddInterval(t, t.AddMinutes(35), false, 0, 1440, 127);
        displayLog.ReminderDelivered(t.AddMinutes(30), false);
        displayLog.Snooze(t.AddMinutes(31)); displayLog.ConfirmStanding(t.AddMinutes(35));
        displayData.AddInterval(t.AddMinutes(35), t.AddMinutes(45), true, 0, 1440, 127);
        using (var form = new StatisticsForm(displayData, displayLog))
        {
            form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-4000, -4000);
            form.Show(); Application.DoEvents();
            Label panel = Get<Label>(form, "behavior");
            Check(panel.Text.Contains("确认起身  1 次") && panel.Text.Contains("5.0 分钟") && panel.Text.Contains("09:00"), "statistics displays computed feedback");
            Check(panel.GetPreferredSize(new Size(panel.Width, 0)).Height <= panel.Height, "feedback fits actual panel");
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(dir, "behavior-feedback.png"));
            }
            form.Close();
        }
        Console.WriteLine("PASS: " + checks + " core integration, settings and feedback UI checks. " + dir);
    }
}
