using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class SetupProgram
{
    [STAThread] public static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        try
        {
            // Installed maintenance runs from an owned temporary copy so it can replace itself.
            string origin = AppDomain.CurrentDomain.BaseDirectory;
            string installed = Path.Combine(origin, "Maintenance.exe");
            if (string.Equals(Application.ExecutablePath, installed, StringComparison.OrdinalIgnoreCase))
            {
                string copy = Path.Combine(Path.GetTempPath(), "UpYouGo-maintenance-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(installed, copy); Process.Start(copy, "--install-root " + InstallPaths.Quote(origin) + (Array.IndexOf(args,"--check") >= 0 ? " --check" : "")); return;
            }
            int rootIndex = Array.IndexOf(args, "--install-root");
            Application.Run(new SetupForm(rootIndex >= 0 && rootIndex + 1 < args.Length ? args[rootIndex + 1] : null, Array.IndexOf(args,"--check") >= 0));
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "起身啦 · 安装与更新"); }
    }
}
internal sealed class SetupForm : Form
{
    readonly Label status = new Label();
    readonly Button install = new Button(), local = new Button(), rollback = new Button();
    InstallStore store;
    readonly TextBox location = new TextBox(), repository = new TextBox(), notes = new TextBox();
    readonly Button browse = new Button(), check = new Button(), download = new Button();
    AvailableRelease available;
    bool busy;
    public SetupForm(string initialRoot = null, bool checkOnOpen = false)
    {
        store = new InstallStore(initialRoot ?? ReleaseUpdates.DefaultInstallRoot);
        Text = "起身啦 · 安装与更新"; ClientSize = new Size(600, 575);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(247,247,248); Font = new Font("Microsoft YaHei UI", 10);
        var title = new Label { Text = "安装与更新", Font = new Font(Font.FontFamily, 20, FontStyle.Bold), AutoSize = true, Location = new Point(28,24) };
        var pathLabel = new Label { Text = "安装位置", Location = new Point(30,80), AutoSize = true };
        location.Text = store.Root; location.SetBounds(30,106,440,28);
        browse.Text = "选择目录"; browse.SetBounds(480,103,90,34);
        var repoLabel = new Label { Text = "GitHub 发布仓库", Location = new Point(30,154), AutoSize = true };
        repository.Text = ReleaseUpdates.Repository(store.Root); repository.SetBounds(30,180,390,28);
        check.Text = "检查新版本"; check.SetBounds(430,177,140,34);
        notes.Multiline = true; notes.ReadOnly = true; notes.ScrollBars = ScrollBars.Vertical; notes.BackColor = Color.White;
        notes.SetBounds(30,225,540,145); notes.Text = "检查后可查看版本说明并直接更新。设置与统计会保留。";
        download.Text = "下载并更新"; download.SetBounds(30,385,180,42); download.Enabled = false;
        status.SetBounds(30,438,540,65);
        install.Text = "安装内置版本 " + AppRelease.Version; install.SetBounds(30,515,190,38);
        local.Text = "本地更新包"; local.SetBounds(230,515,160,38);
        rollback.Text = "回退上一版"; rollback.SetBounds(400,515,170,38);
        foreach (var button in new[] { install, local, rollback, browse, check, download })
        {
            button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = Color.FromArgb(220,223,226);
            button.BackColor = Color.White; button.Cursor = Cursors.Hand;
        }
        download.BackColor = Color.FromArgb(33,133,119); download.ForeColor = Color.White; download.FlatAppearance.BorderSize = 0;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Controls.AddRange(new Control[] { title,pathLabel,location,browse,repoLabel,repository,check,notes,download,status,install,local,rollback });
        browse.Click += (_,__) => { using (var dialog = new FolderBrowserDialog { Description = "选择安装文件夹（建议使用独立的 UpYouGo 文件夹）", SelectedPath = location.Text }) if (dialog.ShowDialog(this) == DialogResult.OK) location.Text = dialog.SelectedPath; };
        location.TextChanged += (_,__) => { available = null; download.Enabled = false; try { store = new InstallStore(location.Text); RefreshState(); } catch { rollback.Enabled = false; } };
        repository.TextChanged += (_,__) => { available = null; download.Enabled = false; };
        check.Click += async (_,__) => await CheckOnline();
        download.Click += async (_,__) => await DownloadOnline();
        install.Click += async (_,__) => await Run(null, false);
        local.Click += async (_,__) => { using (var dialog = new OpenFileDialog { Filter = "UpYouGo 更新包 (*.zip)|*.zip", CheckFileExists = true }) if (dialog.ShowDialog(this) == DialogResult.OK) await Run(dialog.FileName, false); };
        rollback.Click += async (_,__) => await Run(null, true);
        FormClosing += (_,e) => { if (busy) e.Cancel = true; };
        RefreshState();
        if (checkOnOpen) Shown += async (_,__) => await CheckOnline();
    }
    void SetBusy(bool value)
    {
        busy = value;
        install.Enabled = local.Enabled = browse.Enabled = check.Enabled = location.Enabled = repository.Enabled = !value;
        try { rollback.Enabled = !value && store.Read().Previous != null; } catch { rollback.Enabled = false; }
        download.Enabled = !value && available != null;
    }
    void Prepare()
    {
        string root = Path.GetFullPath(location.Text.Trim());
        if (!Path.IsPathRooted(location.Text.Trim()) || root.TrimEnd('\\') == Path.GetPathRoot(root).TrimEnd('\\')) throw new IOException("请选择完整的独立安装文件夹，不能直接安装到磁盘根目录。");
        if (root.StartsWith(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"LumbarReminder"),StringComparison.OrdinalIgnoreCase)) throw new IOException("请选择个人数据目录之外的安装位置。");
        if (!File.Exists(Path.Combine(root,"installation.json")) && (File.Exists(Path.Combine(root,"UpYouGo.exe")) || File.Exists(Path.Combine(root,"Maintenance.exe")))) throw new IOException("此目录已有其他程序或便携版，请选择新的独立文件夹。");
        store = new InstallStore(root);
        ReleaseUpdates.NormalizeRepository(repository.Text);
    }
    async Task CheckOnline()
    {
        try
        {
            Prepare(); SetBusy(true); status.Text = "正在检查 GitHub 正式版本…";
            string repo = ReleaseUpdates.NormalizeRepository(repository.Text), current = store.Read().Current;
            available = await Task.Run(() => ReleaseUpdates.Check(repo,current));
            notes.Text = available == null ? "当前已是最新版本。" : "新版本 " + available.Version + Environment.NewLine + Environment.NewLine + available.Notes;
            status.Text = available == null ? "检查完成，暂无更新。" : "新版已就绪，点击“下载并更新”。";
        }
        catch (Exception ex) { available = null; status.Text = ex.Message; }
        finally { SetBusy(false); }
    }
    async Task DownloadOnline()
    {
        if (available == null) return;
        string package = null;
        try
        {
            Prepare(); SetBusy(true); status.Text = "正在下载更新包…";
            AvailableRelease chosen = available;
            package = await Task.Run(() => ReleaseUpdates.Download(chosen, percent => Progress(percent < 0 ? "正在下载…" : "正在下载… " + percent + "%")));
            if (InstallStore.Inspect(package).Version != chosen.Version) throw new IOException("更新包版本与发布版本不一致，已停止安装。");
            SetBusy(false);
            await Run(package,false);
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { if (package != null && File.Exists(package)) File.Delete(package); SetBusy(false); }
    }
    void RefreshState()
    {
        try { var state = store.Read(); status.Text = state.Current == null ? "尚未安装 · 安装后自动启动" : "当前安装：" + state.Current + (state.Previous == null ? "" : "    可回退：" + state.Previous); rollback.Enabled = state.Previous != null; }
        catch (Exception ex) { status.Text = ex.Message; rollback.Enabled = false; }
    }
    void Progress(string message) { BeginInvoke((Action)(() => status.Text = message)); }
    static void Resource(string name, string destination)
    {
        using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            if (input == null) throw new IOException("安装资源缺失。");
            using (var output = File.Create(destination)) input.CopyTo(output);
        }
    }
    async Task Run(string package, bool revert)
    {
        try { Prepare(); } catch (Exception ex) { status.Text = ex.Message; return; }
        string selectedRepository = ReleaseUpdates.NormalizeRepository(repository.Text);
        SetBusy(true);
        string result;
        try { await Task.Run(() => Execute(package, revert, selectedRepository)); result = revert ? "已回退并启动。设置和统计已保留。" : "安装完成，程序已启动。下次可从托盘打开“版本与更新”。"; }
        catch (Exception ex) { result = ex.Message; }
        SetBusy(false); available = null; download.Enabled = false; RefreshState(); status.Text = result;
    }
    void Execute(string package, bool revert, string selectedRepository)
    {
        using (var mutex = new Mutex(false, InstallRuntime.UpdateMutex))
        {
            bool held; try { held = mutex.WaitOne(0); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("另一个安装或更新正在进行。");
            string embedded = null;
            try
            {
                if (store.Read().Pending) { InstallRuntime.StopRunning(); store.RecoverInterrupted(); }
                var old = store.Read(); string version;
                if (revert) { version = old.Previous; if (version == null) throw new IOException("暂无可回退版本。"); }
                else
                {
                    if (package == null) { embedded = Path.Combine(Path.GetTempPath(), "UpYouGo-payload-" + Guid.NewGuid().ToString("N") + ".zip"); Resource("payload.zip", embedded); package = embedded; }
                    Progress("正在验证更新包，个人数据保持原位…");
                    version = store.Stage(package).Version;
                    if (old.Current != null && new Version(version) < new Version(old.Current)) throw new IOException("更新包版本早于当前版本。请使用“回退上一版”。");
                }
                store.VerifyVersion(version);
                Progress("正在保存记录并退出，随后验证新版本…");
                InstallRuntime.StopRunning();
                try
                {
                    // Stable entry is installed once. Future payload updates cannot replace a running launcher.
                    Directory.CreateDirectory(store.Root);
                    string launcher = InstallPaths.Child(store.Root, "UpYouGo.exe");
                    if (!File.Exists(launcher)) { string temporary = launcher + ".new"; Resource("launcher.exe", temporary); File.Move(temporary, launcher); }
                    string maintenance = InstallPaths.Child(store.Root, "Maintenance.exe");
                    InstallRuntime.ReplaceMaintenanceExecutable(Application.ExecutablePath, maintenance);
                    File.WriteAllText(InstallPaths.Child(store.Root,"update-repository.txt"),selectedRepository);
                    store.Activate(version, InstallRuntime.StartAndCheck);
                }
                catch { InstallRuntime.Restart(store); throw; }
                Progress("程序已正常启动，正在创建固定入口…");
                try { ReleaseUpdates.Register(store.Root); CreateShortcuts(); }
                catch (Exception ex) { throw new IOException("版本已成功启用，但快捷方式创建失败：" + ex.Message); }
            }
            finally { if (embedded != null && File.Exists(embedded)) File.Delete(embedded); mutex.ReleaseMutex(); }
        }
    }
    void CreateShortcuts()
    {
        string launcher = InstallPaths.Child(store.Root, "UpYouGo.exe");
        Type type = Type.GetTypeFromProgID("WScript.Shell"); object shell = Activator.CreateInstance(type);
        try
        {
            foreach (string folder in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Programs), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
            {
                object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Path.Combine(folder, "起身啦 · UpYouGo.lnk") });
                try
                {
                    Type lt = link.GetType(); lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { launcher });
                    lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { store.Root });
                    lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
                }
                finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link); }
            }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            if (key != null && key.GetValue("UpYouGo") != null) key.SetValue("UpYouGo", InstallPaths.Quote(launcher) + " --startup");
    }
}
