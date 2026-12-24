using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

internal static class InstallRuntime
{
    public const string UpdateMutex = @"Local\UpYouGo.Installation";
    // File.Copy also carries a downloaded Setup.exe's Zone.Identifier into the
    // installed maintenance tool. Install its executable content as a new file.
    internal static void ReplaceMaintenanceExecutable(string source, string destination)
    {
        string staged = destination + ".new-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                input.CopyTo(output);

            if (!File.Exists(destination)) { File.Move(staged, destination); return; }
            string backup = destination + ".bak";
            if (File.Exists(backup)) File.Delete(backup);
            File.Move(destination, backup);
            try { File.Move(staged, destination); }
            catch { File.Move(backup, destination); throw; }
        }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }

    public static void StopRunning()
    {
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.SessionId != Process.GetCurrentProcess().SessionId) continue;
                    using (var signal = EventWaitHandle.OpenExisting(@"Local\UpYouGo.Stop." + process.Id)) signal.Set();
                    if (!process.WaitForExit(15000)) throw new IOException("程序尚未保存并退出。请检查保存提示后重试，当前版本保持不变。");
                }
                catch (WaitHandleCannotBeOpenedException) { }
                catch (InvalidOperationException) { }
            }
        }
        bool created;
        using (var mutex = new Mutex(true, @"Local\LumbarReminder.Native.SingleInstance", out created))
        {
            if (!created) throw new IOException("旧版仍在运行。请右键托盘小猫选择“退出”，再点击安装或更新。首次迁移后即可自动保存退出。");
            mutex.ReleaseMutex();
        }
    }
    public static bool StartAndCheck(string executable) { return StartAndCheck(executable, 30000); }
    internal static bool StartAndCheck(string executable, int timeoutMilliseconds)
    {
        string name = @"Local\UpYouGo.Ready." + Guid.NewGuid().ToString("N");
        using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name))
        using (var process = Process.Start(new ProcessStartInfo(executable, "--update-ready-event " + InstallPaths.Quote(name)) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable) }))
        {
            try
            {
                for (int i = 0; i < Math.Max(1, timeoutMilliseconds / 100); i++)
                {
                    if (process.HasExited) return false;
                    if (ready.WaitOne(100)) { Thread.Sleep(1000); return !process.HasExited; }
                }
                return false;
            }
            finally
            {
                if (!ready.WaitOne(0) && !process.HasExited) { process.Kill(); process.WaitForExit(5000); }
            }
        }
    }
    public static void Restart(InstallStore store)
    {
        string version = store.Read().Current;
        if (version != null && File.Exists(store.App(version))) Process.Start(store.App(version));
    }
}
internal static class Launcher
{
    [STAThread] public static void Main(string[] args)
    {
        try
        {
            using (var mutex = new Mutex(false, InstallRuntime.UpdateMutex))
            {
                bool held;
                try { held = mutex.WaitOne(0); } catch (AbandonedMutexException) { held = true; }
                if (!held) throw new IOException("安装或更新正在进行，请稍后再打开。");
                try
                {
                    var store = new InstallStore(AppDomain.CurrentDomain.BaseDirectory);
                    if (store.Read().Pending) InstallRuntime.StopRunning();
                    string version = store.RecoverInterrupted();
                    if (version == null) throw new IOException("尚未安装可用版本，请重新运行安装包。");
                    Process.Start(new ProcessStartInfo(store.App(version), string.Join(" ", args.Select(InstallPaths.Quote))) { WorkingDirectory = Path.GetDirectoryName(store.App(version)) });
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
        catch (Exception ex) { System.Windows.Forms.MessageBox.Show(ex.Message, "起身啦 · 启动", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Information); }
    }
}
