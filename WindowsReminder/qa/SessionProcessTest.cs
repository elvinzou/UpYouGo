using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// Test-only entrypoint. The production coordinator and WebView are compiled unchanged;
// only Program's user-data paths and singleton name are isolated by the runner script.
internal static class SessionProcessTest
{
    private static int checks;
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static string Data { get { return Program.DataDirectory; } }
    private static string Result { get { return Path.Combine(Data, "probe.json"); } }
    private static string AppExe { get { return Assembly.GetExecutingAssembly().Location; } }
    private static T Field<T>(object o, string name) { return (T)o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o); }
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); checks++; Console.WriteLine("PASS: " + name); }
    private sealed class Observation
    {
        public bool Running, Pending, Quiet;
        public string Phase, Dom;
        public double Elapsed, Snooze, TotalStatistics;
        public int Reminders, Responses;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--suite"))
        {
            try { Suite(); return 0; }
            catch (Exception ex) { Console.Error.WriteLine("FAIL after " + checks + ": " + ex); return 1; }
        }
        Application.EnableVisualStyles();
        DesktopUpdates.Initialize(args);
        string command = Environment.GetEnvironmentVariable("UPYOUGO_QA_COMMAND") ?? "observe";
        if (command == "fail-before-ready")
        {
            // Real coordinator constructor executes, but no message pump can complete WebView initialization.
            var failed = new ReminderContext(true);
            File.WriteAllText(Path.Combine(Data, "failed-initialization.txt"), failed.SaveSession(true) ? "allowed" : "blocked");
            return 17;
        }
        int code = 1;
        ReminderContext app = null;
        var host = new Form { Size = new Size(1, 1), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000) };
        host.Shown += async (_, __) =>
        {
            try
            {
                app = new ReminderContext(true);
                var main = Field<MainForm>(app, "mainForm");
                var view = Field<WebView2>(main, "webView");
                main.FormClosed += (sender, closed) => { code = 0; host.Close(); };
                main.Show();
                bool ready = false;
                for (int i = 0; i < 200; i++)
                {
                    if (view.CoreWebView2 != null && await view.ExecuteScriptAsync("typeof window.setAppState==='function'") == "true") { ready = true; break; }
                    await Task.Delay(100);
                }
                if (!ready) throw new Exception("Real WebView did not load.");
                if (command == "fail-after-ready")
                {
                    File.WriteAllText(Path.Combine(Data, "failed-initialization.txt"), app.SaveSession(true) ? "allowed" : "blocked");
                    Environment.Exit(18);
                }
                if (command == "seed" || command == "crash")
                {
                    app.ConfirmStanding(); Field<SessionClock>(app, "sessionClock").Restore(120, true, DateTime.Now);
                    app.Snooze(5); app.SetQuiet(30);
                }
                if (command == "pause") app.Pause();
                if (command == "due") { app.Start(); Field<SessionClock>(app, "sessionClock").Restore(1900, true, DateTime.Now); app.SetQuiet(0); }
                if (command == "confirm") app.ConfirmStanding();
                if (command == "continue") await view.ExecuteScriptAsync("document.getElementById('toggleBtn').click()");
                if (command == "restart") await view.ExecuteScriptAsync("post({action:'restart'})");
                await Task.Delay(2400); // updater's survival check is one second; persistence gate is two.
                string dom = await view.ExecuteScriptAsync("JSON.stringify({status:document.getElementById('status').textContent,time:document.getElementById('time').textContent,caption:document.getElementById('caption').textContent,button:document.getElementById('toggleBtn').textContent,disabled:document.getElementById('toggleBtn').disabled,overflow:document.documentElement.scrollWidth>document.documentElement.clientWidth})");
                var statistics = Field<ActivityStatistics>(app, "statistics").Sum(DateTime.Today, DateTime.Today.AddDays(1));
                var summary = Field<BehaviorInsights>(app, "insights").Summarize(DateTime.Today, DateTime.Today.AddDays(1));
                var result = new Observation { Running = app.IsRunning, Pending = app.ReturnPending, Quiet = app.IsManualQuiet,
                    Phase = app.Phase.ToString(), Elapsed = Field<SessionClock>(app, "sessionClock").Elapsed(DateTime.Now),
                    Snooze = app.SnoozeRemainingSeconds, Dom = Json.Deserialize<string>(dom), TotalStatistics = statistics.Sum(), Reminders = summary.ReminderCount, Responses = summary.ResponseCount };
                File.WriteAllText(Result, Json.Serialize(result));
                using (var output = File.Create(Path.Combine(Data, "ui-" + command + "-" + (result.Pending ? "pending" : result.Phase) + "-" + L10n.Language + ".png")))
                    await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
                if (command == "hold" || command == "crash") return;
                app.ExitApp(); app = null;
                code = 0; host.Close();
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Data, "probe-error.txt"), ex.ToString());
                if (app != null) app.ExitApp();
                host.Close();
            }
        };
        Application.Run(host);
        return code;
    }

    private static Process Launch(string command, string arguments = "")
    {
        if (File.Exists(Result)) File.Delete(Result);
        var start = new ProcessStartInfo(AppExe, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(AppExe) };
        start.EnvironmentVariables["UPYOUGO_QA_COMMAND"] = command;
        return Process.Start(start);
    }
    private static Observation ReadResult() { return Json.Deserialize<Observation>(File.ReadAllText(Result)); }
    private static Observation Run(string command)
    {
        using (var child = Launch(command))
        {
            try
            {
                if (!child.WaitForExit(35000)) throw new Exception("Probe timed out: " + command);
                if (child.ExitCode != 0) throw new Exception("Probe failed: " + command + " " + File.ReadAllText(Path.Combine(Data, "probe-error.txt")));
                return ReadResult();
            }
            finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(5000); } }
        }
    }
    private static void WaitForResult(Process child)
    {
        for (int i = 0; i < 350; i++) { if (File.Exists(Result)) return; if (child.HasExited) break; Thread.Sleep(100); }
        throw new Exception("Probe did not report readiness.");
    }
    private static void Suite()
    {
        var store = new SessionStore(Data);
        var seed = Run("seed");
        Check(seed.Running && seed.Phase == "Standing" && seed.Snooze > 290, "real window seeds standing and snooze");
        var saved = store.Load();
        var resumed = Run("observe");
        Check(resumed.Running && resumed.Phase == "Standing" && resumed.Elapsed >= saved.ElapsedSeconds && resumed.Elapsed < saved.ElapsedSeconds + 10, "new process resumes standing countdown");
        Check(resumed.Snooze > saved.SnoozeSeconds - 10 && resumed.Quiet && resumed.Dom.Contains("Reminder snoozed"), "WebView shows resumed snooze and quiet");
        Check(!resumed.Dom.Contains("\"overflow\":true"), "English recovery panel fits window");
        Run("pause"); saved = store.Load();
        var paused = Run("observe");
        Check(!paused.Running && !paused.Pending && Math.Abs(paused.Elapsed - saved.ElapsedSeconds) < .01, "restart preserves exact manual pause despite auto-start");
        Check(Math.Abs(paused.Snooze - saved.SnoozeSeconds) < .01, "paused snooze remains frozen across processes");

        saved.Mode = "running"; saved.SavedUtc = SavedSession.Stamp(DateTime.UtcNow.AddMinutes(-6)); saved.SavedLocal = SavedSession.Stamp(DateTime.Now.AddMinutes(-6));
        store.Save(saved);
        var pending = Run("observe");
        Check(!pending.Running && pending.Pending && pending.Dom.Contains("Continue previous"), "long gap offers actual continue control");
        var again = Run("observe");
        Check(again.Pending && Math.Abs(again.TotalStatistics - pending.TotalStatistics) < .01, "repeated pending restart adds no statistics");
        var continued = Run("continue");
        Check(continued.Running && !continued.Pending && continued.Phase == "Standing", "real WebView continue action restores saved phase");

        saved = store.Load(); saved.Mode = "pending"; store.Save(saved);
        string settings = Path.Combine(Data, "settings.ini"), originalSettings = File.ReadAllText(settings);
        File.WriteAllText(settings, originalSettings.Replace("workDayMask=127", "workDayMask=" + (1 << (((int)DateTime.Now.DayOfWeek + 1) % 7))));
        var outside = Run("observe");
        Check(outside.Pending && !outside.Running && outside.Dom.Contains("\"disabled\":true"), "outside schedule retains progress and disables continue");
        File.WriteAllText(settings, originalSettings);
        var restarted = Run("restart");
        Check(restarted.Running && restarted.Phase == "Sitting" && restarted.Elapsed < 10, "real restart action starts fresh sitting period");

        using (var child = Launch("crash"))
        {
            try
            {
                WaitForResult(child); DateTime first = File.GetLastWriteTimeUtc(store.Path);
                for (int i = 0; i < 200 && File.GetLastWriteTimeUtc(store.Path) <= first; i++) Thread.Sleep(100);
                Check(File.GetLastWriteTimeUtc(store.Path) > first, "running process checkpoints within 15-second interval");
                child.Kill(); child.WaitForExit(5000);
            }
            finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(5000); } }
        }
        saved = store.Load(); resumed = Run("observe");
        Check(resumed.Phase == "Standing" && resumed.Elapsed >= saved.ElapsedSeconds && resumed.Elapsed < saved.ElapsedSeconds + 10, "forced termination recovers last committed progress");

#if !STORE_EDITION
        // Real named update signal; no installed/user process is enumerated or stopped.
        using (var child = Launch("hold"))
        {
            try
            {
                WaitForResult(child);
                using (var stop = EventWaitHandle.OpenExisting(@"Local\UpYouGo.Stop." + child.Id)) stop.Set();
                if (!child.WaitForExit(15000)) { child.Kill(); throw new Exception("Update stop timed out."); }
                Check(store.Load().Mode == "running", "named update exit flushes running session");
            }
            finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(5000); } }
        }
        string checkpoint = File.ReadAllText(store.Path);
        var installation = new InstallStore(Path.Combine(Data, "test-installation"));
        Directory.CreateDirectory(installation.Root);
        installation.Write(new InstalledState { Current = "1.4.1", Previous = null, Pending = false });
        string candidate = Path.GetDirectoryName(installation.App("1.4.2"));
        Directory.CreateDirectory(candidate);
        var files = new System.Collections.Generic.Dictionary<string, string>();
        foreach (string name in new[] { "UpYouGo.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll" })
        {
            string from = name == "UpYouGo.exe" ? AppExe : Path.Combine(Path.GetDirectoryName(AppExe), name);
            string to = Path.Combine(candidate, name); File.Copy(from, to);
            files.Add(name, InstallPaths.Hash(to));
        }
        string assetRoot = Path.Combine(Path.GetDirectoryName(AppExe), "Assets");
        foreach (string from in Directory.GetFiles(assetRoot, "*", SearchOption.AllDirectories))
        {
            string relative = "Assets/" + from.Substring(assetRoot.Length + 1).Replace('\\', '/');
            string to = Path.Combine(candidate, relative); Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to); files.Add(relative, InstallPaths.Hash(to));
        }
        File.WriteAllText(Path.Combine(candidate, "update-manifest.json"), Json.Serialize(new PackageManifest { Product = "UpYouGo", Version = "1.4.2", Files = files }));
        string oldCommand = Environment.GetEnvironmentVariable("UPYOUGO_QA_COMMAND");
        try
        {
            Environment.SetEnvironmentVariable("UPYOUGO_QA_COMMAND", "fail-before-ready");
            bool rejected = false;
            try { installation.Activate("1.4.2", exe => InstallRuntime.StartAndCheck(exe, 10000)); }
            catch (IOException) { rejected = true; }
            Check(rejected, "real candidate failing before WebView readiness is rejected");
            Check(installation.Read().Current == "1.4.1" && !installation.Read().Pending, "failed candidate rolls installation pointer back");
            Check(File.ReadAllText(Path.Combine(Data, "failed-initialization.txt")) == "blocked", "candidate constructed real coordinator but cannot overwrite checkpoint");
            Environment.SetEnvironmentVariable("UPYOUGO_QA_COMMAND", "fail-after-ready");
            rejected = false;
            try { installation.Activate("1.4.2", exe => InstallRuntime.StartAndCheck(exe, 10000)); }
            catch (IOException) { rejected = true; }
            Check(rejected && File.ReadAllText(Path.Combine(Data, "failed-initialization.txt")) == "blocked", "candidate failing during survival check cannot persist or activate");
        }
        finally { Environment.SetEnvironmentVariable("UPYOUGO_QA_COMMAND", oldCommand); }
        Check(File.ReadAllText(store.Path) == checkpoint, "failed candidate leaves pre-update checkpoint byte-identical");
        resumed = Run("observe");
        Check(resumed.Running && resumed.Phase == "Standing", "previous compatible executable resumes after failed candidate");
#endif
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("language=en", "language=zh-CN"));
        saved = store.Load(); saved.Mode = "pending"; store.Save(saved);
        var chinese = Run("observe");
        Check(chinese.Pending && chinese.Dom.Contains("继续上次") && !chinese.Dom.Contains("\"overflow\":true"), "Chinese recovery panel and action fit window");
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("language=zh-CN", "language=en"));
        var due = Run("due");
        Check(due.Reminders > 0 && due.Dom.Contains("Time to stand up"), "real overdue reminder is delivered and recorded");
        var dueAgain = Run("observe");
        Check(dueAgain.Reminders == due.Reminders && dueAgain.Dom.Contains("Time to stand up"), "restored due UI does not duplicate reminder record");
        var confirmed = Run("confirm");
        Check(confirmed.Phase == "Standing" && confirmed.Responses == due.Responses, "confirmation after restart never counts downtime as response time");
        File.WriteAllText(store.Path, "{broken"); File.WriteAllText(store.Path + ".bak", "{broken-backup");
        var invalid = Run("observe");
        Check(invalid.Running && invalid.Phase == "Sitting" && invalid.Dom.Contains("could not be restored") && Directory.GetFiles(Data, "*.unreadable-*").Length >= 2, "invalid-session warning remains visible with automatic startup and originals preserved");
#if STORE_EDITION
        Console.WriteLine("PASS: " + checks + " Store process, WebView and crash recovery checks. Artifacts: " + Data);
#else
        Console.WriteLine("PASS: " + checks + " real process, WebView, crash and update recovery checks. Artifacts: " + Data);
#endif
    }
}
