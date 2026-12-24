using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

// Windows host adapter. Mobile hosts can omit this file and its composition hooks.
internal static class DesktopUpdates
{
    static EventWaitHandle stop;
    static string readyName;
    static AvailableRelease available;
    static bool notified, updateBalloon;
    static DateTime checkedAt;
    private static bool updateLaunch;
    private static System.Diagnostics.Stopwatch readyAge;
    private static bool activationCommitted;
    public static bool SessionWritesAllowed
    {
        get
        {
            if (!updateLaunch) return true;
            if (readyAge == null || readyAge.Elapsed.TotalSeconds < 2) return false;
            // Read the actual installation transaction, not an assumed updater scheduling delay.
            return activationCommitted || (activationCommitted = IsActivationCommitted(Application.ExecutablePath));
        }
    }
    internal static bool IsActivationCommitted(string executable)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(executable));
        if (directory.Parent == null || directory.Parent.Name != "versions" || directory.Parent.Parent == null) return true;
        try
        {
            string path = Path.Combine(directory.Parent.Parent.FullName, "installation.json");
            var state = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, object>>(File.ReadAllText(path));
            object pending, current;
            return state != null && state.TryGetValue("Pending", out pending) && pending is bool && !(bool)pending &&
                state.TryGetValue("Current", out current) && string.Equals(current as string, directory.Name, StringComparison.Ordinal);
        }
        catch { return false; }
    }
    public static string Root { get { return ReleaseUpdates.DiscoverRoot(Application.ExecutablePath); } }
    public static string StartupExecutable
    {
        get { string entry = Path.Combine(Root, "UpYouGo.exe"); return Application.ExecutablePath.StartsWith(Path.Combine(Root, "versions") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(entry) ? entry : Application.ExecutablePath; }
    }
    public static void Initialize(string[] args)
    {
        stop = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\UpYouGo.Stop." + Process.GetCurrentProcess().Id);
        int index = Array.IndexOf(args, "--update-ready-event");
        if (index >= 0 && index + 1 < args.Length && args[index + 1].StartsWith(@"Local\UpYouGo.Ready.", StringComparison.Ordinal)) { readyName = args[index + 1]; updateLaunch = true; }
    }
    public static void CheckAutomatically()
    {
        checkedAt = DateTime.UtcNow;
        if (!File.Exists(Path.Combine(Root,"installation.json"))) return;
        System.Threading.Tasks.Task.Run(() => { try { available = ReleaseUpdates.Check(ReleaseUpdates.Repository(Root), AppRelease.Version); } catch { } });
    }
    public static void Notify(NotifyIcon tray)
    {
        if ((DateTime.UtcNow - checkedAt).TotalHours >= 6) CheckAutomatically();
        if (available == null || notified || tray == null) return;
        notified = true; updateBalloon = true;
        tray.ShowBalloonTip(8000,L10n.T("起身啦有新版本 ") + available.Version,L10n.T("点击查看版本说明并更新。"),ToolTipIcon.Info);
    }
    public static void ClearNotification() { updateBalloon = false; }
    public static bool OpenNotification() { if (!updateBalloon) return false; updateBalloon = false; Show(); return true; }
    public static bool StopRequested { get { return stop != null && stop.WaitOne(0); } }
    public static void Ready()
    {
        if (readyName == null) return;
        try { using (var signal = EventWaitHandle.OpenExisting(readyName)) signal.Set(); } catch (WaitHandleCannotBeOpenedException) { }
        readyAge = System.Diagnostics.Stopwatch.StartNew();
        readyName = null;
    }
    public static void Show()
    {
        string manager = Path.Combine(Root, "Maintenance.exe");
        if (File.Exists(manager))
        {
            string failure = LaunchMaintenance(() => Process.Start(manager, "--check"));
            if (failure != null)
                MessageBox.Show(L10n.T("更新窗口未打开：") + failure + "\n\n"
                    + L10n.T("可从公开发布页下载安装包：\n") + "https://github.com/elvinzou/upyougo-releases/releases/latest",
                    L10n.T("起身啦 · 版本与更新"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else MessageBox.Show(L10n.T("当前版本 ") + AppRelease.Version + L10n.T("（便携运行）\n\n运行 UpYouGo-Setup.exe 可安装到固定位置，之后在这里选择本地更新包或回退上一版。\n\n设置和统计会保留。"), L10n.T("起身啦 · 版本与更新"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    internal static string LaunchMaintenance(Func<Process> launch)
    {
        try
        {
            using (var process = launch())
                if (process == null) return L10n.T("Windows 未能启动更新窗口。");
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
