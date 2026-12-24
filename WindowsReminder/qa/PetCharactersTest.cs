using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;
using System.Linq;

internal static class PetCharactersTest
{
    private sealed class FullscreenStub : IFullscreenSource
    {
        internal bool Fullscreen;
        public bool IsFullscreenAt(int x, int y) { return Fullscreen; }
    }
    private static int checks;
    private static string temp;
    // Injected into DrawFrame only by the test runner, never into the shipping executable.
    internal static Exception RenderFailure;
    internal static int RenderAttempts;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetGuiResources(IntPtr process, int flags);
    private static void Check(bool condition, string label) { if (!condition) throw new Exception(label); checks++; }
    private static void Reject(Action action, string label) { bool rejected = false; try { action(); } catch (Exception ex) { if (!(ex is IOException) && !(ex is InvalidDataException) && !(ex is ArgumentException) && !(ex is UnauthorizedAccessException)) throw; rejected = true; } Check(rejected, label); }
    private static void Set(object target, string name, object value) { target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value); }
    private static T Get<T>(object target, string name) { return (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target); }
    private static object Call(object target, string name, params object[] args) { return target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args); }
    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        temp = Path.Combine(Path.GetTempPath(), "upyougo-characters-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        try { Packs(); Native(); Console.WriteLine("PASS: " + checks + " character, import, interaction, preview and docking checks. " + temp); return 0; }
        catch (Exception ex) { Console.Error.WriteLine("FAIL after " + checks + ": " + ex); return 1; }
        finally { L10n.Language = "zh-CN"; }
    }
    private static string Fixture(string id)
    {
        string root = Path.Combine(temp, "source-" + id); Directory.CreateDirectory(root);
        string asset = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "characters", "capybara");
        File.Copy(Path.Combine(asset, "atlas.png"), Path.Combine(root, "atlas.png"));
        File.WriteAllText(Path.Combine(root, "character.json"), File.ReadAllText(Path.Combine(asset, "character.json")).Replace("\"capybara\"", "\"" + id + "\""));
        return root;
    }
    private static void Packs()
    {
        var catalog = new PetCatalog(AppDomain.CurrentDomain.BaseDirectory, Path.Combine(temp, "characters"));
        Check(catalog.All.Count == 4 && catalog.Errors.Count == 0, "four built-in characters load, including photo dog");
        string folder = Fixture("folder-pet");
        var imported = catalog.Import(folder);
        Check(imported != null && imported.id == "folder-pet" && !imported.BuiltIn, "folder import commits a validated character");
        Reject(() => catalog.Import(folder), "duplicate import never overwrites");
        string zipFolder = Fixture("zip-pet"), zip = Path.Combine(temp, "pet.zip");
        ZipFile.CreateFromDirectory(zipFolder, zip, CompressionLevel.Optimal, true);
        Check(catalog.Import(zip).id == "zip-pet", "ZIP supports one enclosing folder");
        foreach (string path in new[] { "../escape.png", "a/../../escape.png", "C:/escape.png", "a.png:stream", "a/./b.png", "a./b.png", "a//b.png" }) Reject(() => PetCatalog.SafePath(temp, path), "reject path escape: " + path);
        string evil = Path.Combine(temp, "evil.zip");
        using (var archive = ZipFile.Open(evil, ZipArchiveMode.Create)) using (var writer = new StreamWriter(archive.CreateEntry("../outside.txt").Open())) writer.Write("invalid");
        Reject(() => catalog.Import(evil), "ZIP traversal rejected before extraction");
        Check(!File.Exists(Path.Combine(temp, "outside.txt")), "ZIP traversal cannot write outside staging");
        string duplicate = Path.Combine(temp, "duplicate.zip");
        using (var archive = ZipFile.Open(duplicate, ZipArchiveMode.Create)) { archive.CreateEntry("a.txt"); archive.CreateEntry("A.txt"); }
        Reject(() => catalog.Import(duplicate), "case-insensitive duplicate ZIP paths rejected");
        string link = Path.Combine(temp, "link.zip");
        using (var archive = ZipFile.Open(link, ZipArchiveMode.Create)) archive.CreateEntry("linked.png").ExternalAttributes = unchecked((int)0xA1FF0000);
        Reject(() => catalog.Import(link), "ZIP symbolic links rejected");
        string invalid = Fixture("invalid-pet"), manifest = Path.Combine(invalid, "character.json"), original = File.ReadAllText(manifest);
        File.WriteAllText(manifest, "{broken}"); Reject(() => catalog.Import(invalid), "invalid JSON rejected");
        File.WriteAllText(manifest, original.Replace("\"idle\"", "\"missing-idle\"")); Reject(() => catalog.Import(invalid), "missing idle rejected");
        File.WriteAllText(manifest, original.Replace("\"atlas.png\"", "\"missing.png\"")); Reject(() => catalog.Import(invalid), "missing image rejected");
        File.WriteAllText(manifest, original.Replace("2500", "1")); Reject(() => catalog.Import(invalid), "invalid frame duration rejected");
        File.WriteAllText(manifest, original.Replace("\"anchorY\": 376", "\"anchorY\": 999")); Reject(() => catalog.Import(invalid), "invalid anchor rejected");
        File.WriteAllText(manifest, original); File.WriteAllText(Path.Combine(invalid, "atlas.png"), "not a PNG"); Reject(() => catalog.Import(invalid), "corrupt PNG rejected");
        Check(catalog.Find("folder-pet") != null && !Directory.GetDirectories(catalog.UserRoot).Any(d => Path.GetFileName(d).StartsWith(".import-")), "failed imports preserve existing characters and clean staging");
        foreach (var p in catalog.All.Where(p => p.Adapter == null))
        {
            using (var animation = new PetAnimator(p))
            {
                animation.Configure(false, false, false, 1, 0);
                Check(animation.CurrentAction == "stand" && !animation.Play("feed", .1), "reminder preempts feeding: " + p.id);
                animation.Configure(false, false, true, 1, .2); Check(animation.CurrentAction == "drag", "drag takes temporary pose priority: " + p.id);
                animation.Configure(false, false, false, 1, .3); Check(animation.CurrentAction == "stand", "drop restores due reminder: " + p.id);
                animation.Configure(true, false, false, 0, 1); animation.Advance(100); Check(animation.CurrentAction == "idle", "reduced motion stops autonomous loop: " + p.id);
                animation.Play("feed", 101); animation.Advance(102); Check(animation.CurrentAction == "feed", "reduced motion retains explicit response: " + p.id);
                animation.Advance(105); Check(animation.CurrentAction == "idle", "interaction finishes without queue: " + p.id);
                animation.Configure(false, true, false, 0, 106); animation.Advance(200); Check(animation.CurrentAction == "rest", "quiet hours use rest pose: " + p.id);
                using (var image = new Bitmap(136, 112)) using (var g = Graphics.FromImage(image))
                {
                    animation.Draw(g, new Rectangle(0, 0, 136, 112), 200);
                    int count = 0; bool margins = true;
                    for (int y = 0; y < 112; y++) for (int x = 0; x < 136; x++) if (image.GetPixel(x, y).A >= 64) { count++; if (x < 2 || y < 2 || x >= 134 || y >= 110) margins = false; }
                    Check(margins && count > 1000, "native viewport keeps complete pose and transparency: " + p.id);
                    animation.Configure(false, false, false, 0, 201);
                    string[] actions = p.actions.Keys.ToArray();
                    for (int i = 0; i < 1200; i++)
                    {
                        double now = 202 + i * 60;
                        animation.Advance(now); animation.Play(actions[i % actions.Length], now);
                        animation.Draw(g, new Rectangle(0, 0, 136, 112), now);
                        animation.Draw(g, new Rectangle(0, 0, 136, 112), now + .07);
                    }
                    Check(true, "20 simulated hours of all poses and alpha transitions: " + p.id);
                }
            }
        }
    }
    private static void Native()
    {
        var app = (ReminderContext)FormatterServices.GetUninitializedObject(typeof(ReminderContext));
        Set(app, "sessionClock", new SessionClock()); Set(app, "quiet", new QuietPeriod()); Set(app, "fullscreenQuiet", new FullscreenQuiet());
        Set(app, "statistics", new ActivityStatistics(Path.Combine(temp, "hours.csv"), DateTime.Now)); Set(app, "calendar", new ChinaWorkCalendar(temp));
        Set(app, "settingsPath", Path.Combine(temp, "native", "settings.ini")); Set(app, "workDayMask", 127); Set(app, "workStartMinutes", 0); Set(app, "workEndMinutes", 1440);
        Set(app, "sittingSeconds", 1800); Set(app, "standingSeconds", 600); Set(app, "lastScheduleActive", true); Set(app, "companionEdgeDock", true);
        var tray = new NotifyIcon { ContextMenuStrip = new ContextMenuStrip() }; Set(app, "trayIcon", tray);
        using (var form = new CompanionForm(app))
        {
            Set(app, "companionForm", form); Get<Timer>(form, "animationTimer").Stop();
            form.Location = new Point(-5000, -5000); form.Show();
            var clock = Get<SessionClock>(app, "sessionClock"); clock.Restart(DateTime.Now.AddSeconds(-25)); object started = Get<object>(clock, "started");
            RenderRecovery(app, form, clock);
            using (var sheet = new Bitmap(640, 540)) using (var graphics = Graphics.FromImage(sheet))
            {
                graphics.Clear(Color.FromArgb(244, 247, 244)); int column = 0;
                foreach (var p in app.Pets.All)
                {
                    app.SetCompanionAppearance(p.id); form.Location = new Point(-5000, -5000);
                    Check(Equals(started, Get<object>(clock, "started")) && app.Phase == ReminderPhase.Sitting, "switch preserves timer and posture: " + p.id);
                    int row = 0;
                    foreach (string action in new[] { "pet", "feed", "play" })
                    {
                        form.Interact(action); Check(Equals(started, Get<object>(clock, "started")), "interaction cannot alter clock: " + p.id + "/" + action);
                        using (var preview = new PetPreview())
                        {
                            preview.Size = new Size(160, 145); preview.Select(p); preview.Play(action);
                            using (var image = new Bitmap(160, 145))
                            {
                                for (int sample = 0; sample < 4; sample++) { preview.DrawToBitmap(image, new Rectangle(0, 0, 160, 145)); System.Threading.Thread.Sleep(60); Application.DoEvents(); }
                                graphics.DrawImageUnscaled(image, column * 160, row * 180 + 28);
                            }
                        }
                        graphics.DrawString(p.DisplayName + " · " + action, SystemFonts.MessageBoxFont, Brushes.Black, column * 160 + 8, row * 180 + 6); row++;
                    }
                    column++;
                }
                sheet.Save(Path.Combine(temp, "four-pets.png"));
            }
            app.SetPetPreferences("reference-dog", "我的狗狗 = 旺财", 70, true);
            Check(form.Height == 78 && form.Width >= 78, "smaller dog uses a square logical viewport in native minimum-width window");
            Check(app.PetName("reference-dog") == "我的狗狗 = 旺财", "custom name retains Unicode and equals sign");
            Set(app, "companionNames", null); Call(app, "LoadSettings"); Check(app.PetName("reference-dog") == "我的狗狗 = 旺财" && app.CompanionScale == 70, "custom name and size survive reload");
            app.SetPetPreferences("capybara", "", 100, true);
            form.Interact("feed"); Check(Get<PetAnimator>(form, "character").CurrentAction == "feed", "native context feeds generic character");
            var speech = Get<PetSpeechForm>(form, "petSpeech");
            Check(speech != null && speech.Visible, "interaction displays a short speech response");
            Check((bool)typeof(PetSpeechForm).GetProperty("ShowWithoutActivation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(speech, null), "social speech never activates a window");
            var due = new ReminderSnapshot(ReminderProductState.StandDue, ReminderPhase.Sitting, true, true, true, 0, 5, 1800, 600, 0, 1440, 127, 0, 1, DateTime.UtcNow);
            form.UpdateDisplay(due); form.Interact("play"); Check(Get<PetAnimator>(form, "character").CurrentAction == "stand", "native due reminder interrupts play");
            Check(!speech.Visible, "due reminder clears social speech");
            form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.Sitting, ReminderPhase.Sitting, true, true, false, 100, 0, 1800, 600, 0, 1440, 127, 0, 2, DateTime.UtcNow));
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            form.Location = new Point(area.Left + 2, area.Top + 80); Call(form, "CompleteDrag");
            Point expanded = Get<Point>(form, "expandedLocation"); Set(form, "dockUntil", 0.0);
            form.DogPointerSource = () => new Point(-20000, -20000);
            Call(form, "UpdateDock", 100.0); Call(form, "UpdateDock", 100.25);
            Check(form.Left < area.Left && form.Right > area.Left + 24 && form.Region != null, "left docking retains a visible region clipped to its monitor");
            Check(app.CompanionDockSide == -1 && Get<int>(app, "companionX") == expanded.X, "dock persistence stores expanded anchor, not off-screen position");
            form.DogPointerSource = () => new Point(area.Left + 5, form.Top + form.Height / 2);
            Call(form, "UpdateDock", 101.0); Call(form, "UpdateDock", 101.25); Check(form.Left == expanded.X, "pointer arrival peeks from left edge");
            form.DogPointerSource = () => new Point(-20000, -20000); Call(form, "UpdateDock", 102.0); Call(form, "UpdateDock", 102.25);
            form.UpdateDisplay(due); Check(form.Location == expanded, "due reminder expands before bubble placement");
            app.SetPetPreferences("capybara", "", 100, false); Check(form.Left >= area.Left && form.Region == null && app.CompanionDockSide == 0, "disabling edge dock unfolds and clears clipping");
            form.Location = new Point(area.Right - form.Width - 2, area.Top + 80); Set(app, "companionEdgeDock", true); Call(form, "CompleteDrag"); Set(form, "overdue", false); Set(form, "dockUntil", 0.0);
            Call(form, "UpdateDock", 103.0); Call(form, "UpdateDock", 103.25); Check(form.Right > area.Right && form.Left < area.Right - 24, "right edge retracts correctly");
            app.HideCompanion(); Check(!form.Visible && app.CompanionUserHidden, "manual hiding persists");
            form.Interact("feed"); Check(!form.Visible, "interaction cannot reveal hidden pet");
            app.ShowCompanion(); Check(form.Visible && !app.CompanionUserHidden && form.Region == null && area.Contains(form.Bounds), "tray recovery returns pet to visible desktop");
            app.HideCompanion(); Get<FullscreenQuiet>(app, "fullscreenQuiet").Update(DateTime.UtcNow, true, true); app.ShowCompanion();
            Check(!form.Visible && app.IsAutoQuiet && !app.CompanionUserHidden, "find pet waits for fullscreen quiet to end");
            Get<FullscreenQuiet>(app, "fullscreenQuiet").Update(DateTime.UtcNow, false, false); Call(app, "RefreshFullscreenQuiet");
            Check(form.Visible, "deferred recovery appears after fullscreen quiet");
            app.HideCompanion(); Get<FullscreenQuiet>(app, "fullscreenQuiet").Update(DateTime.UtcNow, true, true); app.ShowCompanion(); app.HideCompanion();
            Get<FullscreenQuiet>(app, "fullscreenQuiet").Update(DateTime.UtcNow, false, false); Call(app, "RefreshFullscreenQuiet");
            Check(!form.Visible && app.CompanionUserHidden, "manual hide during fullscreen survives automatic restoration"); app.ShowCompanion();
            var full = new FullscreenStub { Fullscreen = true };
            Set(app, "fullscreenSource", full); Set(app, "autoFullscreenEnabled", true);
            Call(app, "RefreshFullscreenQuiet");
            Check(!form.Visible && app.IsAutoQuiet, "fullscreen still hides pet immediately");
            full.Fullscreen = false; Call(app, "RefreshFullscreenQuiet");
            Check(form.Visible && app.IsAutoQuiet, "pet returns immediately after fullscreen overlay closes while reminder grace remains");
            app.HideCompanion(); full.Fullscreen = true; Call(app, "RefreshFullscreenQuiet");
            full.Fullscreen = false; Call(app, "RefreshFullscreenQuiet");
            Check(!form.Visible && app.CompanionUserHidden, "immediate restoration respects manual hiding");
            Set(app, "autoFullscreenEnabled", false); Call(app, "RefreshFullscreenQuiet"); app.ShowCompanion();
            using (var settings = new PetSettingsForm(app))
            {
                settings.StartPosition = FormStartPosition.Manual; settings.Location = new Point(-5000, -5000); settings.Show(); Application.DoEvents();
                var preview = Get<PetPreview>(settings, "preview"); preview.Play("stand"); preview.Play("sit"); Check(Equals(started, Get<object>(clock, "started")), "settings preview cannot change real timer");
                var toggle = Get<CheckBox>(settings, "edge"); var scroll = toggle.Parent.Parent.Parent;
                Check(scroll.RectangleToScreen(scroll.ClientRectangle).Contains(toggle.RectangleToScreen(toggle.ClientRectangle)), "edge setting is visible without scrolling at default window size");
                using (var image = new Bitmap(settings.Width, settings.Height)) { settings.DrawToBitmap(image, new Rectangle(Point.Empty, settings.Size)); image.Save(Path.Combine(temp, "pet-settings-zh.png")); }
            }
            L10n.Language = "en";
            using (var settings = new PetSettingsForm(app))
            {
                Check(settings.Text == "Pet settings", "settings title localizes");
                settings.StartPosition = FormStartPosition.Manual; settings.Location = new Point(-5000, -5000); settings.Show(); Application.DoEvents();
                using (var image = new Bitmap(settings.Width, settings.Height)) { settings.DrawToBitmap(image, new Rectangle(Point.Empty, settings.Size)); image.Save(Path.Combine(temp, "pet-settings-en.png")); }
            }
            Rectangle negative = new Rectangle(-1920, -200, 1920, 1080); Size size = new Size(136, 112);
            Point anchor = PetDockGeometry.Expanded(new Point(-1918, -100), size, negative, -1); Point collapsed = PetDockGeometry.Collapsed(anchor, size, negative, -1);
            Check(anchor.X == -1920 && collapsed.X < -1920 && collapsed.X + size.Width > -1920, "negative monitor coordinates preserve edge geometry");
            form.RestorePosition(new Point(-30000, -30000)); Check(Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(form.Bounds)), "disconnected monitor position recovers");
            string settingsPath = Get<string>(app, "settingsPath"), petBackup = Path.Combine(Path.GetDirectoryName(settingsPath), "pet-preferences.ini");
            Check(File.Exists(petBackup), "separate pet preferences survive legacy version settings saves");
            string originalSettings = File.ReadAllText(settingsPath);
            File.Move(petBackup, petBackup + ".saved"); Directory.CreateDirectory(petBackup);
            Reject(() => app.SetPetPreferences("reference-dog", "changed", 150, false), "pet backup write failure rejects preference update");
            Check(app.CompanionAppearance == "capybara" && File.ReadAllText(settingsPath) == originalSettings, "failed backup commit restores main settings and active character");
            Directory.Delete(petBackup); File.Move(petBackup + ".saved", petBackup);
            File.WriteAllText(settingsPath, "sittingSeconds=1200\nchinaCalendarEnabled=0\n"); Call(app, "LoadSettings");
            Check(app.CompanionAppearance == "capybara" && app.PetName("reference-dog") == "我的狗狗 = 旺财" && app.CompanionScale == 100, "pet choice and custom names restore after a legacy save drops unknown INI fields");
            Check(app.SittingSeconds == 1200, "pet preference recovery preserves the legacy version timer settings");
        }
        tray.Dispose();
    }

    private static void RenderRecovery(ReminderContext app, CompanionForm form, SessionClock clock)
    {
        app.SetCompanionAppearance("capybara");
        int presented = 0;
        Action<double> observe = _ => presented++;
        form.FramePresented += observe;
        var snapshot = new ReminderSnapshot(ReminderProductState.NotStarted, ReminderPhase.Standing, true, true, false,
            100, 0, 1800, 600, 0, 1440, 127, 0, 1, DateTime.UtcNow);
        try
        {
            foreach (Exception fault in new Exception[] { new OutOfMemoryException("Injected GDI+ allocation failure"), new System.Runtime.InteropServices.ExternalException("Injected GDI+ native failure") })
            {
                int before = RenderAttempts, frames = presented;
                var buffer = Get<Bitmap>(form, "renderBuffer");
                RenderFailure = fault;
                form.UpdateDisplay(snapshot);
                Check(RenderAttempts == before + 1 && presented == frames, "failed frame is contained and never presented: " + fault.GetType().Name);
                for (int i = 0; i < 100; i++) form.UpdateDisplay(snapshot);
                Check(RenderAttempts == before + 1 && Get<double>(form, "renderRetryAfter") > 0, "failure backs off instead of retrying every timer tick");
                Check(clock.Running && Get<ReminderPhase>(form, "phase") == ReminderPhase.Standing, "timer and state updates continue during graphics failure");
                Set(form, "renderRetryAfter", -1d); form.UpdateDisplay(snapshot);
                Check(RenderAttempts == before + 2 && presented == frames, "persistent allocation failure remains contained on retry");
                RenderFailure = null; Set(form, "renderRetryAfter", -1d); form.UpdateDisplay(snapshot);
                Check(presented == frames + 1 && Get<double>(form, "renderRetryAfter") == 0, "presentation automatically resumes after resource recovery");
                Check(object.ReferenceEquals(buffer, Get<Bitmap>(form, "renderBuffer")), "recovery reuses the bounded native render surface");
            }
            string log = Path.Combine(Program.DataDirectory, "pet-render.log");
            Check(File.Exists(log) && File.ReadAllLines(log).Length < 60, "diagnostics record each failure streak without per-tick log spam");
            foreach (string id in new[] { "capybara", "neutral-person" })
            {
                app.SetCompanionAppearance(id);
                var buffer = Get<Bitmap>(form, "renderBuffer");
                int handles = GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, 0);
                for (int i = 0; i < 1000; i++) Call(form, "RenderLayeredWindow");
                Check(object.ReferenceEquals(buffer, Get<Bitmap>(form, "renderBuffer")) && Get<double>(form, "renderRetryAfter") == 0, "1000 real native presentations reuse one buffer: " + id);
                int delta = GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, 0) - handles;
                Check(delta <= 4, "native presentation GDI handles remain bounded: " + id + " delta=" + delta);
            }
            Size original = form.Size; var oldBuffer = Get<Bitmap>(form, "renderBuffer");
            form.Size = new Size(original.Width + 1, original.Height + 1); Call(form, "RenderLayeredWindow");
            Check(!object.ReferenceEquals(oldBuffer, Get<Bitmap>(form, "renderBuffer")) && Get<Bitmap>(form, "renderBuffer").Size == form.Size, "resize replaces the render buffer with correct dimensions");
            bool disposed = false; try { int width = oldBuffer.Width; } catch (ArgumentException) { disposed = true; }
            Check(disposed, "resize releases the previous native bitmap");
            form.Size = original; Call(form, "RenderLayeredWindow");
        }
        finally { RenderFailure = null; Set(form, "renderRetryAfter", 0d); form.FramePresented -= observe; }
        Console.WriteLine("PASS: rendering fault replay, retry recovery and 2000 native presentations");
    }
}
