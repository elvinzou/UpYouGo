using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: System.Reflection.AssemblyTitle("起身啦 · UpYouGo")]
[assembly: System.Reflection.AssemblyProduct("UpYouGo")]
[assembly: System.Reflection.AssemblyDescription("坐站提醒、桌宠陪伴与时间统计")]

internal sealed class SessionClock
{
    private DateTime? started;
    private double frozenSeconds;
    public bool Running { get { return started.HasValue; } }
    public double Elapsed(DateTime now) { return started.HasValue ? Math.Max(0, (now - started.Value).TotalSeconds) : frozenSeconds; }
    public void Restart(DateTime now) { frozenSeconds = 0; started = now; }
    public void Restore(double elapsed, bool running, DateTime now) { frozenSeconds = elapsed; started = running ? (DateTime?)now.AddSeconds(-elapsed) : null; }
    public void Pause(DateTime now) { if (!Running) return; frozenSeconds = Elapsed(now); started = null; }
    public void Resume(DateTime now) { if (!Running) started = now.AddSeconds(-frozenSeconds); }
}

internal sealed class QuietPeriod
{
    private DateTime? until;
    public DateTime? UntilUtc { get { return until; } }
    public void Restore(DateTime deadline, DateTime utcNow) { until = deadline > utcNow ? (DateTime?)deadline : null; }
    public bool IsActive(DateTime utcNow) { return until.HasValue && utcNow < until.Value; }
    public double RemainingMinutes(DateTime utcNow) { return IsActive(utcNow) ? (until.Value - utcNow).TotalMinutes : 0; }
    public void Set(DateTime utcNow, int minutes) { until = minutes > 0 ? (DateTime?)utcNow.AddMinutes(Math.Min(minutes, 60)) : null; }
    public bool Expire(DateTime utcNow) { if (!until.HasValue || utcNow < until.Value) return false; until = null; return true; }
}

internal static class StartupRegistration
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static string Command(string executable) { return "\"" + executable + "\" --startup"; }
    public static bool IsEnabled(string executable)
    {
        try { using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key)) return key != null && string.Equals(key.GetValue("UpYouGo") as string, Command(executable), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
    public static void Set(string executable, bool enabled)
    {
        using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key))
        {
            if (enabled) key.SetValue("UpYouGo", Command(executable), Microsoft.Win32.RegistryValueKind.String);
            else key.DeleteValue("UpYouGo", false);
        }
    }
}

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\LumbarReminder.Native.SingleInstance";
    private static readonly Icon loadedIcon = LoadAppIcon();
    internal static string DataDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LumbarReminder"); } }

    public static Icon AppIcon
    {
        get { return loadedIcon; }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool createdNew;
        using (var mutex = new System.Threading.Mutex(true, SingleInstanceMutexName, out createdNew))
        {
            if (!createdNew)
            {
                MessageBox.Show(
                    L10n.T("起身啦 · UpYouGo 已经在运行。\n\n请在任务栏托盘或桌面右下角找到小猫。"),
                    L10n.T("起身啦"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }
            DesktopUpdates.Initialize(args ?? new string[0]);
            ApplyPendingBackup();
            // Single composition point; mobile/other hosts omit the Windows module.
#if DISABLE_DESKTOP_AVAILABILITY
            ISessionAvailability availability = null;
            IFullscreenSource fullscreen = null;
#else
            ISessionAvailability availability = new WindowsSessionAvailability();
            IFullscreenSource fullscreen = new WindowsFullscreenSource();
#endif
            bool startup = args != null && Array.IndexOf(args, "--startup") >= 0;
            while (true)
            {
                Application.Run(new ReminderContext(startup, availability, fullscreen));
                if (!UserDataBackup.HasPending(DataDirectory)) break;
                ApplyPendingBackup();
#if DISABLE_DESKTOP_AVAILABILITY
                availability = null;
                fullscreen = null;
#else
                availability = new WindowsSessionAvailability();
                fullscreen = new WindowsFullscreenSource();
#endif
                startup = false;
            }
            GC.KeepAlive(mutex);
        }
    }

    private static void ApplyPendingBackup()
    {
        if (!UserDataBackup.HasPending(DataDirectory)) return;
        try
        {
            string saved = UserDataBackup.ApplyPending(DataDirectory);
            MessageBox.Show(L10n.T("数据已恢复，原有数据已备份到：\n") + saved,
                L10n.T("起身啦 · 数据备份"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(L10n.T("恢复失败，原有数据已保留：\n") + ex.Message,
                L10n.T("起身啦 · 数据备份"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static Icon LoadAppIcon()
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(path))
        {
            return new Icon(path);
        }
        return SystemIcons.Application;
    }
}

internal enum ReminderPhase
{
    Sitting,
    Standing
}

internal enum ReminderProductState
{
    NotStarted,
    Sitting,
    StandDue,
    Standing,
    SitDue,
    Snoozed,
    Paused,
    OutOfSchedule
}

internal sealed class ReminderSnapshot
{
    public ReminderProductState State { get; private set; }
    public ReminderPhase Phase { get; private set; }
    public bool Running { get; private set; }
    public bool ScheduleActive { get; private set; }
    public bool Overdue { get; private set; }
    public double RemainingSeconds { get; private set; }
    public double OverdueSeconds { get; private set; }
    public int SittingSeconds { get; private set; }
    public int StandingSeconds { get; private set; }
    public int WorkStartMinutes { get; private set; }
    public int WorkEndMinutes { get; private set; }
    public int WorkDayMask { get; private set; }
    public int AnimationTick { get; private set; }
    public long Sequence { get; private set; }
    public DateTime SentAtUtc { get; private set; }

    public ReminderSnapshot(
        ReminderProductState state,
        ReminderPhase phase,
        bool running,
        bool scheduleActive,
        bool overdue,
        double remainingSeconds,
        double overdueSeconds,
        int sittingSeconds,
        int standingSeconds,
        int workStartMinutes,
        int workEndMinutes,
        int workDayMask,
        int animationTick,
        long sequence,
        DateTime sentAtUtc)
    {
        State = state;
        Phase = phase;
        Running = running;
        ScheduleActive = scheduleActive;
        Overdue = overdue;
        RemainingSeconds = remainingSeconds;
        OverdueSeconds = overdueSeconds;
        SittingSeconds = sittingSeconds;
        StandingSeconds = standingSeconds;
        WorkStartMinutes = workStartMinutes;
        WorkEndMinutes = workEndMinutes;
        WorkDayMask = workDayMask;
        AnimationTick = animationTick;
        Sequence = sequence;
        SentAtUtc = sentAtUtc;
    }
}

internal sealed partial class ReminderContext : ApplicationContext
{
    private readonly MainForm mainForm;
    private readonly CompanionForm companionForm;
    private readonly Timer timer;
    private readonly NotifyIcon trayIcon;
    private readonly string settingsPath;
    private readonly ActivityStatistics statistics;
    private readonly ChinaWorkCalendar calendar;
    private DateTime lastCalendarSync;
    private bool calendarSyncing;
    private bool exiting;
    private StatisticsForm statisticsForm;
    private readonly ISessionAvailability availability;
    private readonly IFullscreenSource fullscreenSource;
    private readonly FullscreenQuiet fullscreenQuiet = new FullscreenQuiet();
    private readonly BehaviorInsights insights;
    private bool autoFullscreenEnabled = true;
    private bool companionHiddenForFullscreen;
    public bool HasFullscreenModule { get { return fullscreenSource != null; } }
    public bool AutoFullscreenEnabled { get { return autoFullscreenEnabled; } }
    public bool IsAutoQuiet { get { return fullscreenQuiet != null && fullscreenQuiet.Active; } }
    public bool IsManualQuiet { get { return quiet != null && quiet.IsActive(DateTime.UtcNow); } }
    public void SetAutoFullscreen(bool enabled)
    {
        autoFullscreenEnabled = enabled;
        SaveSettings();
        UpdateState();
    }

    private void RefreshFullscreenQuiet()
    {
        if (fullscreenQuiet == null) return;
        bool full = false;
        if (autoFullscreenEnabled && fullscreenSource != null && companionForm != null)
        {
            Rectangle bounds = companionForm.Bounds;
            full = fullscreenSource.IsFullscreenAt(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        }
        bool previous = fullscreenQuiet.Active;
        fullscreenQuiet.Update(DateTime.UtcNow, autoFullscreenEnabled && fullscreenSource != null, full);
        if (previous && !fullscreenQuiet.Active) alertSoundPlayed = false;
        if (companionForm != null && !companionForm.IsDisposed)
        {
            // The exit grace suppresses reminders, not the companion itself.
            // In particular, a temporary capture overlay must not hide it for ten more seconds.
            if (fullscreenQuiet.Fullscreen && companionForm.Visible) { companionForm.Hide(); companionHiddenForFullscreen = true; }
            else if (!fullscreenQuiet.Fullscreen && companionHiddenForFullscreen) { if (!companionUserHidden) companionForm.Show(); companionHiddenForFullscreen = false; }
        }
    }

    private void BreakBehavior()
    {
        if (insights != null) { insights.BreakContinuity(); insights.Save(); }
    }
    private bool resumeAfterAway;
    private bool returnPending;
    private int awayThresholdMinutes = 5;
    private bool lunchEnabled;
    private int lunchStartMinutes = 12 * 60;
    private int lunchEndMinutes = 13 * 60 + 30;
    public bool ReturnPending { get { return returnPending; } }
    public int AwayThresholdMinutes { get { return awayThresholdMinutes; } }
    public bool LunchEnabled { get { return lunchEnabled; } }
    public int LunchStartMinutes { get { return lunchStartMinutes; } }
    public int LunchEndMinutes { get { return lunchEndMinutes; } }
    public double SnoozeRemainingSeconds { get { return snoozedUntil.HasValue ? Math.Max(0, (snoozedUntil.Value - DateTime.Now).TotalSeconds) : pausedSnoozeSeconds; } }
    public bool HasAvailabilityModule { get { return availability != null; } }
    private bool IsAway { get { return availability != null && availability.IsUnavailable; } }
    private OverlayForm overlayForm;
    private ReminderSnapshot latestSnapshot;
    private event Action<ReminderSnapshot> StatePublished;

    private int sittingSeconds = 30 * 60;
    private int standingSeconds = 10 * 60;
    private int workStartMinutes = 9 * 60;
    private int workEndMinutes = 18 * 60 + 30;
    private int workDayMask = 62;
    private ReminderPhase phase = ReminderPhase.Sitting;
    private readonly SessionClock sessionClock = new SessionClock();
    private readonly QuietPeriod quiet = new QuietPeriod();
    private double pausedSnoozeSeconds;
    private bool autoStartTimer;
    private bool alertSoundPlayed;
    private bool lastScheduleActive;
    private bool demoBypassesSchedule;
    private bool hasStarted;
    private DateTime? snoozedUntil;
    private bool hasCompanionPosition;
    private int companionX;
    private int companionY;
    private string companionAppearance = "pixel-cat";
    public string CompanionAppearance { get { return companionAppearance ?? "pixel-cat"; } }
    private PetCatalog petCatalog;
    private PetSettingsForm petSettingsForm;
    private int companionScale = 100;
    private bool companionEdgeDock = true;
    private int companionDockSide;
    private bool companionUserHidden;
    private System.Collections.Generic.Dictionary<string, string> companionNames = new System.Collections.Generic.Dictionary<string, string>();
    public PetCatalog Pets { get { return petCatalog ?? (petCatalog = new PetCatalog(AppDomain.CurrentDomain.BaseDirectory, Path.Combine(string.IsNullOrEmpty(settingsPath) ? Path.GetTempPath() : Path.GetDirectoryName(settingsPath), "characters"))); } }
    public int CompanionScale { get { return companionScale < 70 || companionScale > 150 ? 100 : companionScale; } }
    public bool CompanionEdgeDock { get { return companionEdgeDock; } }
    public int CompanionDockSide { get { return companionDockSide; } }
    public bool CompanionUserHidden { get { return companionUserHidden; } }
    public string PetName(string id) { string name; return companionNames != null && companionNames.TryGetValue(id, out name) ? name : (Pets.Find(id) ?? Pets.Find("pixel-cat")).DisplayName; }
    private int tick;
    private long sequence;

    public ReminderContext(bool startup = false, ISessionAvailability availability = null, IFullscreenSource fullscreenSource = null)
    {
        this.availability = availability;
        this.fullscreenSource = fullscreenSource;
        settingsPath = Path.Combine(Program.DataDirectory, "settings.ini");
        calendar = new ChinaWorkCalendar(Path.Combine(Path.GetDirectoryName(settingsPath), "calendar"));
        LoadSettings();
        if (Pets.Find(CompanionAppearance) == null) companionAppearance = "pixel-cat";
        statistics = new ActivityStatistics(Path.Combine(Path.GetDirectoryName(settingsPath), "activity-hours.csv"), DateTime.Now);
        statistics.WorkDayResolver = day => calendar.IsWorkDay(day, workDayMask);
        ConfigureStatisticsBreak();
        insights = new BehaviorInsights(Path.Combine(Path.GetDirectoryName(settingsPath), "behavior-events.csv"), DateTime.Now);
        statistics.IntervalRecorded = insights.AddInterval;
        statistics.SamplingInterrupted = insights.BreakContinuity;
        bool restoredSession = RestoreSession();



        mainForm = new MainForm(this);
        companionForm = new CompanionForm(this);
        if (availability != null)
        {
            availability.LongAbsenceMinutes = awayThresholdMinutes;
            availability.Changed += OnAvailabilityChanged;
            IntPtr handle = mainForm.Handle;
            availability.Start(action => {
                if (exiting || mainForm.IsDisposed) return;
                if (mainForm.InvokeRequired) mainForm.BeginInvoke(action); else action();
            });
        }
        StatePublished += mainForm.UpdateDisplay;
        StatePublished += companionForm.UpdateDisplay;
        if (hasCompanionPosition)
        {
            companionForm.RestorePosition(new Point(companionX, companionY));
        }

        trayIcon = new NotifyIcon
        {
            Text = L10n.T("起身啦 · UpYouGo"),
            Icon = Program.AppIcon,
            Visible = true,
            ContextMenuStrip = BuildTrayMenu()
        };
        trayIcon.DoubleClick += (_, __) => ShowMain();
        trayIcon.BalloonTipClicked += (_, __) => { if (!DesktopUpdates.OpenNotification()) ShowMain(); };
        DesktopUpdates.CheckAutomatically();

        timer = new Timer { Interval = 1000 };
        timer.Tick += (_, __) =>
        {
            DesktopUpdates.Notify(trayIcon);
            if (DesktopUpdates.StopRequested)
            {
                if (TryExitApp(true)) return;
            }
            UpdateStateTick();
        };
        timer.Start();

        if (!startup) mainForm.Show();
        else { IntPtr handle = mainForm.Handle; }
        if (!companionUserHidden) companionForm.Show();
        sessionInitialized = true;
        string loadNotice = sessionNotice;
        if (!restoredSession && autoStartTimer) Start();
        else UpdateState();
        if (loadNotice != null)
        {
            sessionNotice = loadNotice;
            if (!restoredSession) UpdateState();
            NotifySession(loadNotice);
        }
    }

    public int SittingSeconds
    {
        get { return sittingSeconds; }
        set
        {
            if (sittingSeconds != value && phase == ReminderPhase.Sitting) restoredDurationSeconds = 0;
            sittingSeconds = value;
            SaveSettings();
            UpdateState();
        }
    }

    public int StandingSeconds
    {
        get { return standingSeconds; }
        set
        {
            if (standingSeconds != value && phase == ReminderPhase.Standing) restoredDurationSeconds = 0;
            standingSeconds = value;
            SaveSettings();
            UpdateState();
        }
    }

    public int WorkStartMinutes
    {
        get { return workStartMinutes; }
    }

    public int WorkEndMinutes
    {
        get { return workEndMinutes; }
    }

    public int WorkDayMask
    {
        get { return workDayMask; }
    }

    public ReminderPhase Phase
    {
        get { return phase; }
    }

    public int CurrentDurationSeconds
    {
        get { return restoredDurationSeconds > 0 ? restoredDurationSeconds : (phase == ReminderPhase.Sitting ? sittingSeconds : standingSeconds); }
    }

    public bool IsRunning { get { return sessionClock.Running; } }

    public Rectangle CompanionBounds
    {
        get { return companionForm.Bounds; }
    }

    public void Start()
    {
        if (IsAway) return;
        NewSessionPhase();
        returnPending = false;
        pausedSnoozeSeconds = 0;
        RecordStatistics();
        statistics.Save();
        BreakBehavior();
        phase = ReminderPhase.Sitting;
        sessionClock.Restart(DateTime.Now);
        hasStarted = true;
        snoozedUntil = null;
        alertSoundPlayed = false;
        demoBypassesSchedule = false;
        HideOverlay();
        UpdateState();
    }

    public void Pause()
    {
        resumeAfterAway = false;
        returnPending = false;
        outsideSession = null;
        RecordStatistics();
        statistics.Save();
        BreakBehavior();
        if (!IsRunning) { SaveSession(true); return; }
        if (!lastScheduleActive) sessionClock.Restart(DateTime.Now);
        sessionClock.Pause(DateTime.Now);
        pausedSnoozeSeconds = snoozedUntil.HasValue ? Math.Max(0, (snoozedUntil.Value - DateTime.Now).TotalSeconds) : 0;
        snoozedUntil = null;
        alertSoundPlayed = false;
        HideOverlay();
        UpdateState();
    }

    public void Toggle()
    {
        if (IsRunning) Pause();
        else Resume();
    }

    public void Resume()
    {
        if (IsAway || IsRunning || (returnPending && !IsInWorkSchedule(DateTime.Now))) return;
        sessionNotice = null;
        outsideSession = null;
        returnPending = false;
        if (!hasStarted) { Start(); return; }
        RecordStatistics();
        sessionClock.Resume(DateTime.Now);
        snoozedUntil = pausedSnoozeSeconds > 0 ? (DateTime?)DateTime.Now.AddSeconds(pausedSnoozeSeconds) : null;
        pausedSnoozeSeconds = 0;
        lastScheduleActive = demoBypassesSchedule || IsInWorkSchedule(DateTime.Now);
        alertSoundPlayed = false;
        UpdateState();
    }

    public bool AutoStartTimer { get { return autoStartTimer; } }
    public bool StartupEnabled { get { return StartupRegistration.IsEnabled(DesktopUpdates.StartupExecutable); } }
    public string QuietText { get { return IsManualQuiet ? L10n.T("手动免打扰 · 剩余 ") + Math.Ceiling(quiet.RemainingMinutes(DateTime.UtcNow)) + L10n.T(" 分钟") + (IsAutoQuiet ? L10n.T(" · 全屏") : "")
        : IsAutoQuiet ? (fullscreenQuiet.Fullscreen ? L10n.T("全屏免打扰 · 点击延长30分钟") : L10n.T("即将恢复提醒 · 点击免打扰30分钟")) : L10n.T("免打扰 30 分钟"); } }
    public bool IsQuiet { get { return IsManualQuiet || IsAutoQuiet; } }

    public void SetQuiet(int minutes)
    {
        quiet.Set(DateTime.UtcNow, minutes);
        alertSoundPlayed = false;
        HideOverlay();
        UpdateState();
    }

    public void SetStartupOptions(bool enabled, bool autoTimer)
    {
        try
        {
            StartupRegistration.Set(DesktopUpdates.StartupExecutable, enabled);
            autoStartTimer = autoTimer;
            SaveSettings();
        }
        catch (Exception ex) { MessageBox.Show(L10n.T("启动设置保存失败：") + ex.Message, L10n.T("起身啦 · UpYouGo")); }
        UpdateState();
    }

    public void ConfirmStanding()
    {
        if (IsAway) return;
        NewSessionPhase();
        returnPending = false;
        pausedSnoozeSeconds = 0;
        RecordStatistics();
        statistics.Save();
        if (insights != null && IsRunning && phase == ReminderPhase.Sitting && !demoBypassesSchedule && IsInWorkSchedule(DateTime.Now))
            insights.ConfirmStanding(DateTime.Now);
        BreakBehavior();
        phase = ReminderPhase.Standing;
        sessionClock.Restart(DateTime.Now);
        hasStarted = true;
        snoozedUntil = null;
        alertSoundPlayed = false;
        demoBypassesSchedule = false;
        HideOverlay();
        UpdateState();
        if (companionForm != null) companionForm.ConfirmReaction();
    }

    public void ConfirmSitting()
    {
        if (IsAway) return;
        NewSessionPhase();
        returnPending = false;
        pausedSnoozeSeconds = 0;
        RecordStatistics();
        statistics.Save();
        BreakBehavior();
        phase = ReminderPhase.Sitting;
        sessionClock.Restart(DateTime.Now);
        hasStarted = true;
        snoozedUntil = null;
        alertSoundPlayed = false;
        demoBypassesSchedule = false;
        HideOverlay();
        UpdateState();
        if (companionForm != null) companionForm.ConfirmReaction();
    }

    public void ConfirmCurrentPhaseAction()
    {
        if (phase == ReminderPhase.Sitting) ConfirmStanding();
        else ConfirmSitting();
    }

    public void SnoozeTwoMinutes() { Snooze(2); }

    public void Snooze(int minutes)
    {
        if (IsAway || !IsRunning || (!demoBypassesSchedule && !IsInWorkSchedule(DateTime.Now))) return;
        if (minutes != 2 && minutes != 5 && minutes != 10) return;
        RecordStatistics();
        statistics.Save();
        if (insights != null && !demoBypassesSchedule && phase == ReminderPhase.Sitting && GetElapsedSeconds() >= CurrentDurationSeconds)
            insights.Snooze(DateTime.Now);
        snoozedUntil = DateTime.Now.AddMinutes(minutes);
        alertSoundPlayed = false;
        HideOverlay();
        UpdateState();
    }

    public void AddSnoozeMenu(ContextMenuStrip menu)
    {
        var item = new ToolStripMenuItem(L10n.T("稍后提醒"));
        foreach (int value in new[] { 2, 5, 10 })
        {
            int minutes = value;
            item.DropDownItems.Add(minutes + L10n.T(" 分钟"), null, (_, __) => Snooze(minutes));
        }
        menu.Items.Add(item);
    }

    public bool SetBreakOptions(bool enabled, int start, int end, int threshold)
    {
        if (start < 0 || end > 1439 || start >= end || threshold < 1 || threshold > 60) return false;
        RecordStatistics();
        statistics.Save();
        lunchEnabled = enabled;
        lunchStartMinutes = start;
        lunchEndMinutes = end;
        awayThresholdMinutes = threshold;
        if (availability != null) availability.LongAbsenceMinutes = threshold;
        ConfigureStatisticsBreak();
        SaveSettings();
        UpdateState();
        return true;
    }

    private void ConfigureStatisticsBreak()
    {
        statistics.BreakEnabled = lunchEnabled;
        statistics.BreakStartMinutes = lunchStartMinutes;
        statistics.BreakEndMinutes = lunchEndMinutes;
    }

    public void DemoOverdue()
    {
        if (IsAway) return;
        if (!demoBypassesSchedule) { demoSession = outsideSession ?? CaptureSession(DateTime.Now, DateTime.UtcNow); SaveSession(true); }
        returnPending = false;
        pausedSnoozeSeconds = 0;
        RecordStatistics();
        statistics.Save();
        BreakBehavior();
        sessionClock.Restart(DateTime.Now.AddSeconds(-(CurrentDurationSeconds + 8 * 60)));
        hasStarted = true;
        snoozedUntil = null;
        demoBypassesSchedule = true;
        UpdateState();
    }

    public void SetWorkSchedule(int startMinutes, int endMinutes, int dayMask)
    {
        RecordStatistics();
        statistics.Save();
        workStartMinutes = Math.Max(0, Math.Min(23 * 60 + 59, startMinutes));
        workEndMinutes = Math.Max(0, Math.Min(23 * 60 + 59, endMinutes));
        if (workEndMinutes <= workStartMinutes)
        {
            workEndMinutes = Math.Min(23 * 60 + 59, workStartMinutes + 60);
        }
        workDayMask = dayMask <= 0 ? 62 : dayMask & 127;
        alertSoundPlayed = false;
        demoBypassesSchedule = false;
        SaveSettings();
        HideOverlay();
        UpdateState();
    }

    public void ShowMain()
    {
        if (mainForm.IsDisposed) return;
        mainForm.Show();
        mainForm.WindowState = FormWindowState.Normal;
        mainForm.Activate();
    }

    public bool ChinaCalendarEnabled { get { return calendar.Enabled; } }
    public int TodayOverride { get { return calendar.OverrideDate.Date == DateTime.Today ? calendar.OverrideMode : 0; } }
    public string CalendarDescription { get { return calendar.Describe(DateTime.Today, workDayMask); } }
    public string CalendarSyncStatus { get { return calendar.SyncStatus; } }

    public void SetCalendarOptions(bool enabled, int todayMode)
    {
        RecordStatistics();
        statistics.Save();
        calendar.Enabled = enabled;
        calendar.OverrideDate = DateTime.Today;
        calendar.OverrideMode = Math.Max(0, Math.Min(2, todayMode));
        SaveSettings();
        UpdateState();
    }

    public async void RefreshCalendar()
    {
        if (calendarSyncing || exiting) return;
        calendarSyncing = true;
        lastCalendarSync = DateTime.Today;
        calendar.SyncStatus = "正在同步中国调休日历…";
        int year = DateTime.Today.Year;
        bool currentSuccess = false;
        bool cacheFailed = false;
        try
        {
            foreach (int target in new[] { year, year + 1 })
            {
                try
                {
                    CalendarYear result = await System.Threading.Tasks.Task.Run(() => ChinaWorkCalendar.Download(target));
                    if (exiting) return;
                    RecordStatistics();
                    calendar.Apply(result);
                    try { calendar.SaveCache(result); } catch { cacheFailed = true; }
                    if (target == year) currentSuccess = true;
                }
                catch { /* Keep the existing offline calendar on failure or unpublished next year. */ }
            }
            calendar.SyncStatus = currentSuccess ? (cacheFailed ? "日历已更新，但本机缓存保存失败" : "日历已同步 · " + DateTime.Now.ToString("MM-dd HH:mm"))
                : "联网更新未成功，继续使用已有日历；未覆盖年份按星期设置";
        }
        finally
        {
            calendarSyncing = false;
            if (!exiting) UpdateState();
        }
    }

    private void RecordStatistics()
    {
        statistics.Track(DateTime.Now, IsRunning && !demoBypassesSchedule && !IsAway,
            phase == ReminderPhase.Standing, workStartMinutes, workEndMinutes, workDayMask);
        if (insights != null) insights.Checkpoint(DateTime.Now);
    }

    private void OnAvailabilityChanged(AvailabilityChange change)
    {
        DateTime now = change.At;
        if (change.Unavailable)
        {
            unavailableSince = change.Since;
            // The host is already unavailable; close the sampling interval without assigning absence to a posture.
            statistics.ResetClock(now);
            BreakBehavior();
            resumeAfterAway = IsRunning;
            if (IsRunning)
            {
                sessionClock.Pause(now);
                pausedSnoozeSeconds = snoozedUntil.HasValue ? Math.Max(0, (snoozedUntil.Value - now).TotalSeconds) : 0;
                snoozedUntil = null;
            }
            statistics.Save();
            HideOverlay();
        }
        else
        {
            unavailableSince = null;
            statistics.ResetClock(now);
            bool restartForSchedule = change.Since.Date != now.Date || !IsInWorkSchedule(change.Since) || !IsInWorkSchedule(now) ||
                (lunchEnabled && change.Since < now.Date.AddMinutes(lunchEndMinutes) && now >= now.Date.AddMinutes(lunchEndMinutes));
            if (resumeAfterAway)
            {
                if (restartForSchedule)
                {
                    NewSessionPhase();
                    phase = ReminderPhase.Sitting;
                    sessionClock.Restart(now);
                    pausedSnoozeSeconds = 0;
                    snoozedUntil = null;
                }
                else if (change.LongAbsence)
                {
                    returnPending = true;
                    if (trayIcon != null)
                    {
                        trayIcon.BalloonTipTitle = L10n.T("欢迎回来，计时已暂停");
                        trayIcon.BalloonTipText = L10n.T("打开小猫面板，选择继续原计时或重新开始一轮。");
                        DesktopUpdates.ClearNotification();
                        trayIcon.ShowBalloonTip(6000);
                    }
                }
                else
                {
                    sessionClock.Resume(now);
                    snoozedUntil = pausedSnoozeSeconds > 0 ? (DateTime?)now.AddSeconds(pausedSnoozeSeconds) : null;
                    pausedSnoozeSeconds = 0;
                }
            }
            resumeAfterAway = false;
            alertSoundPlayed = false;
            lastScheduleActive = IsInWorkSchedule(now);
        }
        UpdateState();
    }

    public void SetLanguage(string language)
    {
        language = L10n.Normalize(language);
        if (language == L10n.Language) return;
        string previous = L10n.Language;
        L10n.Language = language;
        try { SaveSettings(); }
        catch { L10n.Language = previous; throw; }
        mainForm.RefreshLanguage();
        companionForm.RefreshLanguage();
        companionForm.Text = L10n.T("起身啦 · UpYouGo ") + AppRelease.Version;
        var oldMenu = trayIcon.ContextMenuStrip;
        trayIcon.ContextMenuStrip = BuildTrayMenu();
        oldMenu.Dispose();
        trayIcon.Text = L10n.T("起身啦 · UpYouGo");
        if (statisticsForm != null && !statisticsForm.IsDisposed) statisticsForm.RefreshLanguage();
        if (petSettingsForm != null && !petSettingsForm.IsDisposed) { bool visible = petSettingsForm.Visible; petSettingsForm.Close(); petSettingsForm = null; if (visible) ShowPetSettings(); }
        if (overlayForm != null) { overlayForm.Dispose(); overlayForm = null; }
        UpdateState();
    }

    public void ShowStatistics()
    {
        RecordStatistics();
        if (statisticsForm == null || statisticsForm.IsDisposed) statisticsForm = new StatisticsForm(statistics, insights);
        statisticsForm.Show();
        statisticsForm.WindowState = FormWindowState.Normal;
        statisticsForm.Activate();
    }

    public void ExportUserData()
    {
        using (var dialog = new SaveFileDialog())
        {
            dialog.Title = L10n.T("导出个人数据");
            dialog.Filter = L10n.T("起身啦备份 (*.upyougo)|*.upyougo");
            dialog.FileName = "UpYouGo-backup-" + DateTime.Now.ToString("yyyyMMdd") + ".upyougo";
            dialog.OverwritePrompt = true;
            if (dialog.ShowDialog() != DialogResult.OK) return;
            try
            {
                RecordStatistics();
                statistics.Save();
                insights.Save();
                if (!statistics.IsReadable || !insights.IsReadable) throw new IOException(L10n.T("现有统计文件无法读取，请先处理读取错误。"));
                if (statistics.HasUnsavedChanges || insights.HasUnsavedChanges) throw new IOException(L10n.T("统计尚未保存，无法制作完整备份。"));
                SaveSettings();
                UserDataBackup.Export(Program.DataDirectory, dialog.FileName);
                MessageBox.Show(L10n.T("备份已保存到：\n") + dialog.FileName,
                    L10n.T("起身啦 · 数据备份"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(L10n.T("导出失败：\n") + ex.Message,
                    L10n.T("起身啦 · 数据备份"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    public void RestoreUserData()
    {
        using (var dialog = new OpenFileDialog())
        {
            dialog.Title = L10n.T("从备份恢复");
            dialog.Filter = L10n.T("起身啦备份 (*.upyougo)|*.upyougo");
            if (dialog.ShowDialog() != DialogResult.OK) return;
            if (MessageBox.Show(L10n.T("将用所选备份替换当前设置与统计。程序会重新加载，原有数据会先保存副本。继续吗？"),
                L10n.T("起身啦 · 数据备份"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                RecordStatistics(); statistics.Save(); insights.Save();
                if (statistics.HasUnsavedChanges || insights.HasUnsavedChanges) throw new IOException(L10n.T("统计尚未保存，恢复已取消。"));
                if (!SaveSession(true)) throw new IOException(L10n.T("计时进度尚未保存，恢复已取消。"));
                UserDataBackup.StageRestore(Program.DataDirectory, dialog.FileName);
                CloseApplication();
            }
            catch (Exception ex)
            {
                MessageBox.Show(L10n.T("恢复准备失败：\n") + ex.Message,
                    L10n.T("起身啦 · 数据备份"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    public void SaveCompanionPosition(Point location)
    {
        hasCompanionPosition = true;
        companionX = location.X;
        companionY = location.Y;
        SaveSettings();
    }

    public void SetCompanionAppearance(string appearance)
    {
        if (appearance == CompanionAppearance) return;
        PetDefinition definition = Pets.Find(appearance);
        if (definition == null) throw new InvalidDataException(L10n.T("找不到这个角色。"));
        companionForm.ValidateAppearance(appearance);
        using (var validation = new PetAnimator(definition)) { }
        string previous = CompanionAppearance;
        companionAppearance = appearance;
        try { SaveSettings(); }
        catch { companionAppearance = previous; throw; }
        companionForm.ApplyAppearance();
        var oldMenu = trayIcon.ContextMenuStrip;
        trayIcon.ContextMenuStrip = BuildTrayMenu();
        oldMenu.Dispose();
        UpdateState();
    }

    public void ShowPetSettings()
    {
        if (petSettingsForm == null || petSettingsForm.IsDisposed) petSettingsForm = new PetSettingsForm(this);
        petSettingsForm.Show(); petSettingsForm.Activate();
    }

    public void SetPetPreferences(string id, string name, int scale, bool edge)
    {
        if (scale < 70 || scale > 150 || name == null || name.Length > 32 || System.Linq.Enumerable.Any(name, c => char.IsControl(c))) throw new InvalidDataException(L10n.T("名字最多 32 个字，大小须为 70%–150%。"));
        var definition = Pets.Find(id);
        if (definition == null) throw new InvalidDataException(L10n.T("找不到这个角色。"));
        companionForm.ValidateAppearance(id);
        using (var validation = new PetAnimator(definition)) { }
        string oldId = CompanionAppearance; int oldScale = companionScale, oldSide = companionDockSide; bool oldEdge = companionEdgeDock;
        var oldNames = companionNames;
        companionNames = new System.Collections.Generic.Dictionary<string, string>(oldNames ?? new System.Collections.Generic.Dictionary<string, string>());
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == definition.DisplayName) companionNames.Remove(id); else companionNames[id] = name.Trim();
        companionAppearance = id; companionScale = scale; companionEdgeDock = edge;
        if (!edge) companionDockSide = 0;
        try { SaveSettings(); }
        catch { companionAppearance = oldId; companionScale = oldScale; companionEdgeDock = oldEdge; companionDockSide = oldSide; companionNames = oldNames; throw; }
        companionForm.ApplyAppearance();
        var oldMenu = trayIcon.ContextMenuStrip; trayIcon.ContextMenuStrip = BuildTrayMenu(); oldMenu.Dispose();
        UpdateState();
    }

    public void SaveCompanionDock(Point expanded, int side)
    {
        companionDockSide = companionEdgeDock ? Math.Sign(side) : 0;
        SaveCompanionPosition(expanded);
    }
    internal void UseFallbackCompanion() { companionAppearance = "pixel-cat"; }

    public void ShowCompanion()
    {
        companionUserHidden = false; SaveSettings();
        if (fullscreenQuiet.Fullscreen) { companionHiddenForFullscreen = true; return; }
        companionForm.Recover(); companionForm.Show();
    }
    public void HideCompanion()
    {
        companionUserHidden = true; SaveSettings(); companionForm.Hide();
    }

    public void ExitApp() { TryExitApp(false); }

    private bool TryExitApp(bool forUpdate)
    {
        bool sessionSaved = FlushForExit();
        if (forUpdate && !sessionSaved)
        {
            MessageBox.Show(L10n.T("计时或记录尚未成功保存，更新已暂停。请检查数据目录后重试。"), L10n.T("起身啦 · 更新"));
            return false;
        }
        if (!sessionSaved && !forUpdate && MessageBox.Show(L10n.T("计时进度保存失败。仍要退出并使用上次保存的进度吗？"),
            L10n.T("起身啦 · 计时恢复"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
        CloseApplication();
        return true;
    }

    private void CloseApplication()
    {
        exiting = true;
        if (availability != null) { availability.Changed -= OnAvailabilityChanged; availability.Dispose(); }
        if (statisticsForm != null) statisticsForm.Close();
        if (petSettingsForm != null) petSettingsForm.Close();
        timer.Stop();
        trayIcon.Visible = false;
        trayIcon.Dispose();
        HideOverlay();
        companionForm.AllowClose = true;
        mainForm.AllowClose = true;
        companionForm.Close();
        mainForm.Close();
        ExitThread();
    }

    private void UpdateState() { UpdateStateCore(false); }
    private void UpdateStateTick() { UpdateStateCore(true); }
    private void UpdateStateCore(bool checkpointOnly)
    {
        RefreshFullscreenQuiet();
        RecordStatistics();
        tick++;
        if (calendar.Enabled && lastCalendarSync != DateTime.Today && !calendarSyncing) RefreshCalendar();
        DateTime now = DateTime.Now;
        bool scheduleActive = demoBypassesSchedule || IsInWorkSchedule(now);

        if (snoozedUntil.HasValue && now >= snoozedUntil.Value)
        {
            snoozedUntil = null;
        }

        if (!scheduleActive && lastScheduleActive) BreakBehavior();
        if (IsRunning && scheduleActive && !lastScheduleActive && !demoBypassesSchedule)
        {
            BreakBehavior();
            NewSessionPhase();
            phase = ReminderPhase.Sitting;
            sessionClock.Restart(now);
            snoozedUntil = null;
            alertSoundPlayed = false;
        }

        if (!demoBypassesSchedule && IsRunning && !scheduleActive && outsideSession == null)
        {
            outsideSession = CaptureSession(now, DateTime.UtcNow);
            if (outsideSession != null) outsideSession.Mode = "pending";
        }
        if (scheduleActive) outsideSession = null;
        lastScheduleActive = scheduleActive;
        double elapsed = GetElapsedSeconds();
        double remaining = Math.Max(0, CurrentDurationSeconds - elapsed);
        double overdue = Math.Max(0, elapsed - CurrentDurationSeconds);
        bool isOverdue = IsRunning && !IsAway && scheduleActive && overdue > 0 && !(snoozedUntil.HasValue && now < snoozedUntil.Value);

        if (IsRunning && !scheduleActive)
        {
            remaining = CurrentDurationSeconds;
            overdue = 0;
            isOverdue = false;
        }

        ReminderProductState productState = ResolveProductState(now, scheduleActive, isOverdue);
        latestSnapshot = new ReminderSnapshot(
            productState,
            phase,
            IsRunning,
            scheduleActive,
            isOverdue,
            remaining,
            overdue,
            sittingSeconds,
            standingSeconds,
            workStartMinutes,
            workEndMinutes,
            workDayMask,
            tick,
            ++sequence,
            DateTime.UtcNow);
        if (StatePublished != null)
        {
            StatePublished(latestSnapshot);
        }

        if (quiet.Expire(DateTime.UtcNow)) alertSoundPlayed = false;
        if (isOverdue && !IsQuiet)
        {
            if (!alertSoundPlayed)
            {
                System.Media.SystemSounds.Exclamation.Play();
                alertSoundPlayed = true;
            }

            ShowOverlay(overdue);
            if (insights != null && !demoBypassesSchedule && !reminderRecorded)
            { insights.ReminderDelivered(now, phase == ReminderPhase.Standing); reminderRecorded = true; checkpointOnly = false; }
        }
        else
        {
            HideOverlay();
        }
        SaveSession(!checkpointOnly);
    }

    private ReminderProductState ResolveProductState(DateTime now, bool scheduleActive, bool isOverdue)
    {
        if (!IsRunning) return hasStarted ? ReminderProductState.Paused : ReminderProductState.NotStarted;
        if (!scheduleActive) return ReminderProductState.OutOfSchedule;
        if (snoozedUntil.HasValue && now < snoozedUntil.Value) return ReminderProductState.Snoozed;
        if (isOverdue) return phase == ReminderPhase.Sitting ? ReminderProductState.StandDue : ReminderProductState.SitDue;
        return phase == ReminderPhase.Sitting ? ReminderProductState.Sitting : ReminderProductState.Standing;
    }

    private double GetElapsedSeconds()
    {
        return sessionClock.Elapsed(DateTime.Now);
    }

    private bool IsInWorkSchedule(DateTime time)
    {
        if (!calendar.IsWorkDay(time, workDayMask)) return false;
        int minute = time.Hour * 60 + time.Minute;
        return minute >= workStartMinutes && minute < workEndMinutes
            && !(lunchEnabled && minute >= lunchStartMinutes && minute < lunchEndMinutes);
    }

    private void LoadSettings()
    {
        if (string.IsNullOrEmpty(settingsPath) || !File.Exists(settingsPath)) return;
        string[] settingsLines = File.ReadAllLines(settingsPath);
        string petBackup = Path.Combine(Path.GetDirectoryName(settingsPath), "pet-preferences.ini");
        if (!System.Linq.Enumerable.Any(settingsLines, line => line.StartsWith("companionAppearance=")) && File.Exists(petBackup))
        {
            try { settingsLines = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(settingsLines, System.Linq.Enumerable.Where(File.ReadAllLines(petBackup), line => line.StartsWith("companion")))); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        foreach (string line in settingsLines)
        {
            string[] parts = line.Split(new[] { '=' }, 2);
            if (parts.Length != 2) continue;
            if (parts[0] == "language") { L10n.Language = L10n.Normalize(parts[1]); continue; }
            if (parts[0] == "companionAppearance") { companionAppearance = Regex.IsMatch(parts[1], "^[a-z0-9][a-z0-9-]{1,63}$") ? parts[1] : "pixel-cat"; continue; }
            if (parts[0] == "companionNames")
            {
                try { var names = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, string>>(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]))); if (names != null && names.Count <= 256 && System.Linq.Enumerable.All(names, n => Regex.IsMatch(n.Key, "^[a-z0-9][a-z0-9-]{1,63}$") && n.Value != null && n.Value.Length <= 32 && !System.Linq.Enumerable.Any(n.Value, c => char.IsControl(c)))) companionNames = names; } catch { }
                continue;
            }
            if (parts[0] == "calendarOverrideDate")
            {
                DateTime date;
                if (DateTime.TryParseExact(parts[1], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date)) calendar.OverrideDate = date;
                continue;
            }
            int value;
            if (!int.TryParse(parts[1], out value)) continue;
            if (parts[0] == "companionScale") companionScale = Math.Max(70, Math.Min(150, value));
            else if (parts[0] == "companionEdgeDock") companionEdgeDock = value == 1;
            else if (parts[0] == "companionDockSide") companionDockSide = Math.Sign(value);
            else if (parts[0] == "companionUserHidden") companionUserHidden = value == 1;
            if (parts[0] == "chinaCalendarEnabled") calendar.Enabled = value != 0;
            else if (parts[0] == "calendarOverrideMode") calendar.OverrideMode = Math.Max(0, Math.Min(2, value));
            if (parts[0] == "autoFullscreenEnabled") autoFullscreenEnabled = value == 1;
            if (parts[0] == "lunchEnabled") lunchEnabled = value == 1;
            else if (parts[0] == "lunchStartMinutes") lunchStartMinutes = Math.Max(0, Math.Min(1439, value));
            else if (parts[0] == "lunchEndMinutes") lunchEndMinutes = Math.Max(0, Math.Min(1439, value));
            else if (parts[0] == "awayThresholdMinutes") awayThresholdMinutes = Math.Max(1, Math.Min(60, value));
            if (parts[0] == "autoStartTimer") autoStartTimer = value == 1;
            else if (parts[0] == "sittingSeconds" && value > 0) sittingSeconds = value;
            else if (parts[0] == "standingSeconds" && value > 0) standingSeconds = value;
            else if (parts[0] == "workStartMinutes") workStartMinutes = Math.Max(0, Math.Min(23 * 60 + 59, value));
            else if (parts[0] == "workEndMinutes") workEndMinutes = Math.Max(0, Math.Min(23 * 60 + 59, value));
            else if (parts[0] == "workDayMask" && value > 0) workDayMask = value & 127;
            else if (parts[0] == "hasCompanionPosition") hasCompanionPosition = value == 1;
            else if (parts[0] == "companionX") companionX = value;
            else if (parts[0] == "companionY") companionY = value;
        }
        if (lunchEndMinutes <= lunchStartMinutes) { lunchStartMinutes = 720; lunchEndMinutes = 810; }
        if (workEndMinutes <= workStartMinutes) workEndMinutes = Math.Min(23 * 60 + 59, workStartMinutes + 60);
    }

    private void SaveSettings()
    {
        if (string.IsNullOrEmpty(settingsPath)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
        string transaction = Guid.NewGuid().ToString("N");
        string pendingPath = settingsPath + ".tmp-" + transaction;
        string petPath = Path.Combine(Path.GetDirectoryName(settingsPath), "pet-preferences.ini");
        string petPendingPath = petPath + ".tmp-" + transaction;
        string rollbackPath = settingsPath + ".rollback-" + transaction;
        bool existed = File.Exists(settingsPath), iniCommitted = false, finished = false;
        try
        {
            string[] lines = new[]
            {
                "language=" + L10n.Language,
                "companionAppearance=" + CompanionAppearance,
                "companionScale=" + CompanionScale,
                "companionEdgeDock=" + (companionEdgeDock ? 1 : 0),
                "companionDockSide=" + companionDockSide,
                "companionUserHidden=" + (companionUserHidden ? 1 : 0),
                "companionNames=" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(companionNames ?? new System.Collections.Generic.Dictionary<string, string>()))),
                "autoFullscreenEnabled=" + (autoFullscreenEnabled ? 1 : 0),
                "lunchEnabled=" + (lunchEnabled ? 1 : 0),
                "lunchStartMinutes=" + lunchStartMinutes,
                "lunchEndMinutes=" + lunchEndMinutes,
                "awayThresholdMinutes=" + awayThresholdMinutes,
                "autoStartTimer=" + (autoStartTimer ? 1 : 0),
                "chinaCalendarEnabled=" + (calendar.Enabled ? 1 : 0),
                "calendarOverrideDate=" + calendar.OverrideDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                "calendarOverrideMode=" + calendar.OverrideMode,
                "sittingSeconds=" + sittingSeconds,
                "standingSeconds=" + standingSeconds,
                "workStartMinutes=" + workStartMinutes,
                "workEndMinutes=" + workEndMinutes,
                "workDayMask=" + workDayMask,
                "hasCompanionPosition=" + (hasCompanionPosition ? 1 : 0),
                "companionX=" + companionX,
                "companionY=" + companionY
            };
            File.WriteAllLines(pendingPath, lines);
            File.WriteAllLines(petPendingPath, System.Linq.Enumerable.Where(lines, line => line.StartsWith("companion")));
            if (existed) File.Replace(pendingPath, settingsPath, rollbackPath);
            else File.Move(pendingPath, settingsPath);
            iniCommitted = true;
            try
            {
                if (File.Exists(petPath)) File.Replace(petPendingPath, petPath, null);
                else File.Move(petPendingPath, petPath);
                finished = true;
            }
            catch
            {
                if (existed) File.Replace(rollbackPath, settingsPath, null);
                else File.Delete(settingsPath);
                finished = true;
                throw;
            }
        }
        finally
        {
            if (File.Exists(pendingPath)) File.Delete(pendingPath);
            if (File.Exists(petPendingPath)) File.Delete(petPendingPath);
            // Retain recovery data if rolling back an IO failure itself failed.
            if ((!iniCommitted || finished) && File.Exists(rollbackPath)) File.Delete(rollbackPath);
        }
    }

    private void ShowOverlay(double overdue)
    {
        if (overlayForm == null || overlayForm.IsDisposed)
        {
            overlayForm = new OverlayForm(this);
        }

        overlayForm.UpdateDisplay(latestSnapshot);
        overlayForm.PlaceNear(CompanionBounds);
        if (!overlayForm.Visible) overlayForm.Show();
    }

    private void HideOverlay()
    {
        if (overlayForm != null && !overlayForm.IsDisposed)
        {
            overlayForm.Hide();
        }
    }

    public void AddQuietMenu(ContextMenuStrip menu)
    {
        var item = new ToolStripMenuItem(L10n.T("免打扰"));
        item.DropDownItems.Add(L10n.T("30 分钟"), null, (_, __) => SetQuiet(30));
        item.DropDownItems.Add(L10n.T("1 小时"), null, (_, __) => SetQuiet(60));
        item.DropDownItems.Add(L10n.T("结束免打扰"), null, (_, __) => SetQuiet(0));
        menu.Items.Add(item);
    }

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(L10n.T("显示面板"), null, (_, __) => ShowMain());
        menu.Items.Add(companionForm.BuildAppearanceMenu());
        menu.Items.Add(L10n.T("桌宠设置"), null, (_, __) => ShowPetSettings());
        menu.Items.Add(L10n.T("找回桌宠"), null, (_, __) => ShowCompanion());
        menu.Items.Add(L10n.T("时间统计"), null, (_, __) => ShowStatistics());
        menu.Items.Add(L10n.T("导出个人数据…"), null, (_, __) => ExportUserData());
        menu.Items.Add(L10n.T("从备份恢复…"), null, (_, __) => RestoreUserData());
        menu.Items.Add(L10n.T("开始 / 暂停 / 继续"), null, (_, __) => Toggle());
        menu.Items.Add(L10n.T("重新开始久坐计时"), null, (_, __) => Start());
        AddQuietMenu(menu);
        menu.Items.Add(L10n.T("我站起来了"), null, (_, __) => ConfirmStanding());
        menu.Items.Add(L10n.T("我坐下了"), null, (_, __) => ConfirmSitting());
        AddSnoozeMenu(menu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L10n.T("版本与更新 · ") + AppRelease.Version, null, (_, __) => DesktopUpdates.Show());
        menu.Items.Add(L10n.T("退出"), null, (_, __) => ExitApp());
        return menu;
    }

    public static string FormatClock(double seconds)
    {
        int safe = Math.Max(0, (int)Math.Floor(seconds));
        return string.Format("{0:00}:{1:00}", safe / 60, safe % 60);
    }
}

internal sealed class MainForm : Form
{
    private readonly ReminderContext app;
    private readonly WebView2 webView;
    private bool webReady;
    private bool pendingRunning;
    private bool pendingOverdue;
    private ReminderProductState pendingProductState = ReminderProductState.NotStarted;
    private ReminderPhase pendingPhase = ReminderPhase.Sitting;
    private double pendingRemaining;
    private double pendingOverdueSeconds;
    private int pendingSittingSeconds = 30 * 60;
    private int pendingStandingSeconds = 10 * 60;
    private bool pendingScheduleActive = true;
    private int pendingWorkStartMinutes = 9 * 60;
    private int pendingWorkEndMinutes = 18 * 60 + 30;
    private int pendingWorkDayMask = 62;
    public bool AllowClose { get; set; }


    public MainForm(ReminderContext app)
    {
        this.app = app;
        Text = L10n.T("起身啦 · UpYouGo ") + AppRelease.Version;
        Icon = Program.AppIcon;
        Width = 442;
        Height = 830;
        MinimumSize = new Size(442, 830);
        MaximumSize = new Size(442, 830);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(247, 247, 248);

        webView = new WebView2();
        webView.Dock = DockStyle.Fill;
        webView.DefaultBackgroundColor = Color.FromArgb(247, 247, 248);
        Controls.Add(webView);
        InitializeWebView();

        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.WindowsShutDown) { app.SaveBeforeSystemShutdown(); return; }
            if (!AllowClose)
            {
                e.Cancel = true;
                WindowState = FormWindowState.Minimized;
            }
        };
    }

    private async void InitializeWebView()
    {
        try
        {
            string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UpYouGo", "WebView2Data");
            var env = await CoreWebView2Environment.CreateAsync(null, dataDir);
            await webView.EnsureCoreWebView2Async(env);
            webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            webView.CoreWebView2.WebMessageReceived += (_, e) => HandleWebMessage(e.WebMessageAsJson);
            webView.CoreWebView2.NavigationCompleted += (_, e) => { if (e.IsSuccess) { webReady = true; PushState(); DesktopUpdates.Ready(); } };
            webView.NavigateToString(BuildMainHtml());

        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L10n.T("主面板初始化失败。请确认已安装 Microsoft Edge WebView2 Runtime，并将压缩包完整解压后运行。\n\n") + ex.Message,
                L10n.T("起身啦 · UpYouGo"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public void RefreshLanguage()
    {
        Text = L10n.T("起身啦 · UpYouGo ") + AppRelease.Version;
        if (webView.CoreWebView2 == null) return;
        webReady = false;
        webView.NavigateToString(BuildMainHtml());
    }

    private void HandleWebMessage(string json)
    {
        string action = ExtractJsonString(json, "action");
        if (action == "setLanguage")
        {
            try { app.SetLanguage(ExtractJsonString(json, "language")); }
            catch (Exception ex) { RefreshLanguage(); MessageBox.Show(this, L10n.T("语言设置保存失败：") + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
        else if (action == "toggle") app.Toggle();
        else if (action == "restart") app.Start();
        else if (action == "quiet") app.SetQuiet(app.IsManualQuiet ? 0 : 30);
        else if (action == "startupOptions") app.SetStartupOptions(ExtractJsonInt(json, "enabled") == 1, ExtractJsonInt(json, "autoTimer") == 1);
        else if (action == "phaseAction") app.ConfirmCurrentPhaseAction();
        else if (action == "demo") app.DemoOverdue();
        else if (action == "showStatistics") app.ShowStatistics();
        else if (action == "showPetSettings") app.ShowPetSettings();
        else if (action == "refreshCalendar") app.RefreshCalendar();
        else if (action == "calendarOptions") app.SetCalendarOptions(ExtractJsonInt(json, "enabled") == 1, ExtractJsonInt(json, "today"));
        else if (action == "setSitting")
        {
            int minutes = ExtractJsonInt(json, "minutes");
            if (minutes > 0) app.SittingSeconds = minutes * 60;
        }
        else if (action == "setStanding")
        {
            int minutes = ExtractJsonInt(json, "minutes");
            if (minutes > 0) app.StandingSeconds = minutes * 60;
        }
        else if (action == "snooze") app.Snooze(ExtractJsonInt(json, "minutes"));
        else if (action == "setSchedule")
        {
            int start = ExtractJsonInt(json, "start");
            int end = ExtractJsonInt(json, "end");
            int days = ExtractJsonInt(json, "days");
            if (!app.SetBreakOptions(ExtractJsonInt(json, "lunchEnabled") == 1,
                ExtractJsonInt(json, "lunchStart"), ExtractJsonInt(json, "lunchEnd"), ExtractJsonInt(json, "awayThreshold"))) return;
            app.SetAutoFullscreen(ExtractJsonInt(json, "autoFullscreen") == 1);
            app.SetWorkSchedule(start, end, days);
        }
    }

    private static string ExtractJsonString(string json, string key)
    {
        if (string.IsNullOrEmpty(json)) return "";
        var match = Regex.Match(json, "\\\"" + Regex.Escape(key) + "\\\"\\s*:\\s*\\\"([^\\\"]*)\\\"");
        return match.Success ? match.Groups[1].Value : "";
    }

    private static int ExtractJsonInt(string json, string key)
    {
        if (string.IsNullOrEmpty(json)) return 0;
        var match = Regex.Match(json, "\\\"" + Regex.Escape(key) + "\\\"\\s*:\\s*(\\d+)");
        if (!match.Success) return 0;
        int value;
        return int.TryParse(match.Groups[1].Value, out value) ? value : 0;
    }

    public void UpdateDisplay(ReminderSnapshot snapshot)
    {
        if (snapshot == null) return;
        pendingProductState = snapshot.State;
        pendingRunning = snapshot.Running;
        pendingOverdue = snapshot.Overdue;
        pendingPhase = snapshot.Phase;
        pendingRemaining = snapshot.RemainingSeconds;
        pendingOverdueSeconds = snapshot.OverdueSeconds;
        pendingSittingSeconds = snapshot.SittingSeconds;
        pendingStandingSeconds = snapshot.StandingSeconds;
        pendingScheduleActive = snapshot.ScheduleActive;
        pendingWorkStartMinutes = snapshot.WorkStartMinutes;
        pendingWorkEndMinutes = snapshot.WorkEndMinutes;
        pendingWorkDayMask = snapshot.WorkDayMask;
        PushState();
    }

    private void PushState()
    {
        if (!webReady || webView.CoreWebView2 == null) return;
        double duration = app.CurrentDurationSeconds;
        bool displayOverdue = pendingOverdue || (pendingProductState == ReminderProductState.Paused && pendingOverdueSeconds > 0);
        double activeSeconds = displayOverdue ? pendingOverdueSeconds : pendingRemaining;
        double progress = duration > 0 && !displayOverdue && (pendingRunning || pendingProductState == ReminderProductState.Paused) ? Math.Max(0, Math.Min(1, pendingRemaining / duration)) : (displayOverdue ? 1 : 0);
        string status;
        string sub;
        string caption;
        if (pendingProductState == ReminderProductState.NotStarted)
        {
            status = L10n.T("尚未开始");
            sub = L10n.T("准备开始");
            caption = L10n.T("设置久坐时间、站立时间和提醒时段后点击开始");
        }
        else if (pendingProductState == ReminderProductState.Paused)
        {
            status = L10n.T("计时已暂停");
            sub = L10n.T("暂停中");
            caption = L10n.T("已保留当前姿势和计时进度，点击继续计时恢复");
            sub = pendingPhase == ReminderPhase.Sitting ? L10n.T("久坐已暂停") : L10n.T("站立已暂停");
        }
        else if (pendingProductState == ReminderProductState.OutOfSchedule)
        {
            status = L10n.T("非提醒时段");
            sub = L10n.T("等待中");
            caption = L10n.T("当前不在提醒时段内，不累计统计；到工作时段重新开始久坐计时");
        }
        else if (pendingProductState == ReminderProductState.Snoozed)
        {
            status = L10n.T("稍后再提醒");
            sub = L10n.T("已延后");
            caption = L10n.T("距离下次提醒还有 ") + ReminderContext.FormatClock(app.SnoozeRemainingSeconds);
            activeSeconds = app.SnoozeRemainingSeconds;
            displayOverdue = false;
        }
        else if (pendingOverdue)
        {
            status = pendingPhase == ReminderPhase.Sitting ? L10n.T("该站起来了") : L10n.T("该坐下了");
            sub = L10n.T("已经到点");
            caption = L10n.T("桌宠正在提醒你");
        }
        else
        {
            status = pendingPhase == ReminderPhase.Sitting ? L10n.T("距离起身还有") : L10n.T("距离坐下还有");
            sub = pendingPhase == ReminderPhase.Sitting ? L10n.T("久坐中") : L10n.T("站立中");
            caption = pendingPhase == ReminderPhase.Sitting ? L10n.T("可以最小化继续工作，到点后会自动提醒") : L10n.T("站一会儿，时间到后会提醒你坐下");
        }
        if (app.ReturnPending) { status = L10n.T("欢迎回来"); sub = L10n.T("等待选择"); caption = L10n.T(pendingScheduleActive ? "关闭或离开期间未计入统计。继续上次，或重新开始一轮久坐。" : "当前不在提醒时段，已保留上次计时。进入工作时段后可选择继续或重新开始。"); }
        else if (!string.IsNullOrEmpty(app.SessionNotice)) caption = L10n.T(app.SessionNotice);
        string time = !pendingScheduleActive && pendingRunning ? FormatMinutes(app.LunchEnabled && DateTime.Now.TimeOfDay.TotalMinutes >= app.LunchStartMinutes && DateTime.Now.TimeOfDay.TotalMinutes < app.LunchEndMinutes ? app.LunchEndMinutes : pendingWorkStartMinutes) : (displayOverdue ? "+" + ReminderContext.FormatClock(pendingOverdueSeconds) : ReminderContext.FormatClock(activeSeconds));
        string toggleText = app.ReturnPending ? L10n.T("继续上次") : pendingRunning ? L10n.T("暂停计时") : pendingProductState == ReminderProductState.Paused ? L10n.T("继续计时") : L10n.T("开始计时");
        string phaseText = pendingPhase == ReminderPhase.Sitting ? L10n.T("我站起来了") : L10n.T("我坐下了");
        string script = string.Format(
            "window.setAppState({{running:{0},overdue:{1},phase:{2},status:{3},sub:{4},caption:{5},time:{6},toggleText:{7},phaseText:{8},sitting:{9},standing:{10},progress:{11},scheduleActive:{12},workStart:{13},workEnd:{14},workDays:{15},chinaCalendar:{16},todayOverride:{17},calendarInfo:{18},calendarSync:{19},startupEnabled:{20},autoTimer:{21},quietText:{22},lunchEnabled:{23},lunchStart:{24},lunchEnd:{25},awayThreshold:{26},returnPending:{27},hasAvailability:{28},hasFullscreen:{29},autoFullscreen:{30}}});",
            pendingRunning ? "true" : "false",
            pendingOverdue ? "true" : "false",
            Js(pendingPhase == ReminderPhase.Sitting ? "sitting" : "standing"),
            Js(status),
            Js(sub),
            Js(caption),
            Js(time),
            Js(toggleText),
            Js(phaseText),
            pendingSittingSeconds / 60,
            pendingStandingSeconds / 60,
            progress.ToString(System.Globalization.CultureInfo.InvariantCulture),
            pendingScheduleActive ? "true" : "false",
            pendingWorkStartMinutes,
            pendingWorkEndMinutes,
            pendingWorkDayMask,
            app.ChinaCalendarEnabled ? "true" : "false",
            app.TodayOverride,
            Js(L10n.Composed(app.CalendarDescription)),
            Js(L10n.Composed(app.CalendarSyncStatus)),
            app.StartupEnabled ? "true" : "false",
            app.AutoStartTimer ? "true" : "false",
            Js(app.QuietText), app.LunchEnabled ? "true" : "false", app.LunchStartMinutes,
            app.LunchEndMinutes, app.AwayThresholdMinutes, app.ReturnPending ? "true" : "false", app.HasAvailabilityModule ? "true" : "false", app.HasFullscreenModule ? "true" : "false", app.AutoFullscreenEnabled ? "true" : "false");
        webView.ExecuteScriptAsync(script);
    }

    private static string FormatMinutes(int minutes)
    {
        minutes = Math.Max(0, Math.Min(23 * 60 + 59, minutes));
        return string.Format("{0:00}:{1:00}", minutes / 60, minutes % 60);
    }

    private static string Js(string value)
    {
        if (value == null) return "null";
        return "'" + value.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\r", "").Replace("\n", "\\n") + "'";
    }

    private static string BuildMainHtml()
    {
        string html = @"<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'><style>
:root{--bg-app:#eef0f1;--window-bg:#f7f7f8;--card:#fff;--primary:#218577;--primary-dark:#176e63;--primary-tint:#e6f4f1;--alert:#ff5a4e;--text-primary:#1d1d1f;--text-secondary:#62666b;--text-tertiary:#71767d;--ease-out:cubic-bezier(.23,1,.32,1);--divider:#e7e7ea;--track:#eceeef}
*{box-sizing:border-box}html,body{margin:0;width:100%;height:100%;background:var(--window-bg);font-family:system-ui,-apple-system,BlinkMacSystemFont,'Segoe UI','Microsoft YaHei',sans-serif;font-optical-sizing:auto;overflow-x:hidden;overflow-y:auto}
html{overflow:hidden}.content{position:relative;padding:24px 26px 14px}.app-title{font-size:25px;font-weight:650;color:var(--text-primary);letter-spacing:-.3px;margin:2px 2px 20px}
.schedule-entry,.statistics-entry{position:absolute;top:22px;width:40px;height:40px;border:none;border-radius:12px;background:transparent;color:var(--primary);display:grid;place-items:center;cursor:pointer;transition:transform 140ms var(--ease-out)}.schedule-entry{right:25px}.statistics-entry{right:71px}.clock-icon{position:relative;width:20px;height:20px;border:2px solid currentColor;border-radius:50%;display:block}.clock-icon:before,.clock-icon:after{content:'';position:absolute;left:8px;top:3px;width:2px;background:currentColor;border-radius:2px;transform-origin:50% 7px}.clock-icon:before{height:7px}.clock-icon:after{height:6px;transform:rotate(125deg)}
.timer-card{background:var(--card);border:1px solid rgba(0,0,0,.035);border-radius:24px;padding:18px 20px 16px;display:flex;flex-direction:column;align-items:center;box-shadow:0 2px 4px rgba(0,0,0,.02),0 8px 28px rgba(0,0,0,.035);margin-bottom:16px}
.timer-label{font-size:13px;font-weight:700;color:var(--text-secondary);letter-spacing:.5px;margin-bottom:14px}.ring-wrap{position:relative;width:190px;height:190px;margin-bottom:12px}.ring-wrap svg{transform:rotate(-90deg)}.ring-track{fill:none;stroke:var(--track);stroke-width:10}.ring-progress{fill:none;stroke:url(#ringGradient);stroke-width:10;stroke-linecap:round;stroke-dasharray:534;stroke-dashoffset:534;transition:stroke-dashoffset .25s ease,stroke .2s ease}.overdue .ring-progress{stroke:#ff5a4e}.ring-center{position:absolute;inset:0;display:flex;flex-direction:column;align-items:center;justify-content:center}.ring-time{font-size:48px;line-height:1.1;font-weight:600;letter-spacing:-.04em;color:var(--text-primary);font-variant-numeric:tabular-nums}.ring-sub{font-size:12px;color:var(--primary-dark);font-weight:600;margin-top:10px;background:var(--primary-tint);padding:3px 10px;border-radius:20px}.overdue .ring-sub{color:#ae332c;background:#fff0ed}
.timer-caption{font-size:12.5px;color:var(--text-tertiary);text-align:center;line-height:1.5;max-width:280px}
.section{margin-bottom:14px}.section-label{font-size:13px;font-weight:700;color:var(--text-secondary);margin:0 2px 10px}.segmented{position:relative;isolation:isolate;display:grid;grid-template-columns:repeat(var(--count),minmax(0,1fr));background:var(--track);border-radius:12px;padding:3px;gap:0}.seg{flex:1;text-align:center;padding:9px 0;font-size:13px;font-weight:600;color:var(--text-secondary);border-radius:9px;cursor:pointer;transition:transform 140ms var(--ease-out);border:0;background:transparent;font-family:inherit;user-select:none}.seg.active{color:var(--primary-dark);font-weight:650}.segmented:before{content:'';position:absolute;z-index:-1;top:3px;bottom:3px;left:3px;width:calc((100% - 6px)/var(--count));border-radius:9px;background:var(--card);box-shadow:0 1px 3px rgba(0,0,0,.1);transform:translateX(calc(var(--index,0)*100%))}.segmented[data-ready]:before{transition:transform 240ms var(--ease-out)}
.actions{display:flex;flex-direction:column;gap:8px;margin-top:16px}.btn{border:none;border-radius:12px;padding:13px 0;font-size:15px;font-weight:600;cursor:pointer;transition:transform 140ms var(--ease-out);letter-spacing:.2px}.btn-primary{background:var(--primary);color:#fff;box-shadow:0 2px 5px rgba(33,133,119,.12)}.btn-primary:disabled{background:var(--track);color:var(--text-secondary);box-shadow:none;cursor:not-allowed}.btn-alert{background:var(--primary-tint);color:var(--primary-dark)}body[data-overdue=true] .btn-alert:not(:disabled){background:#c94035;color:#fff}body[data-overdue=true] .btn-primary{background:var(--track);color:var(--text-secondary);box-shadow:none}.btn-ghost{background:transparent;color:var(--text-secondary);font-weight:600;padding:10px 0}footer.hint{text-align:center;margin-top:8px;font-size:11.5px;line-height:1.6;color:var(--text-tertiary)}
.modal-mask{position:fixed;inset:0;background:rgba(24,30,34,.2);display:flex;align-items:flex-start;justify-content:center;padding:60px 16px 16px;z-index:20;opacity:1;visibility:visible;transition:opacity 220ms var(--ease-out),visibility 0s}
.modal-mask.hidden{opacity:0;visibility:hidden;pointer-events:none;transition:opacity 140ms var(--ease-out),visibility 0s 140ms}
.modal{width:348px;max-width:100%;max-height:100%;overflow-y:auto;overscroll-behavior:contain;background:rgba(250,251,252,.94);backdrop-filter:blur(20px) saturate(130%);border:1px solid rgba(255,255,255,.8);border-radius:24px;padding:20px;box-shadow:0 18px 44px rgba(0,0,0,.18);transform:scale(1);transform-origin:center;transition:transform 220ms var(--ease-out)}
[hidden]{display:none!important}
.modal{scrollbar-gutter:stable}
.modal::-webkit-scrollbar{width:10px;background:transparent}
.modal::-webkit-scrollbar-track{background:transparent;margin-block:20px}
.modal::-webkit-scrollbar-thumb{background:rgba(68,85,83,.24);border:3px solid transparent;background-clip:padding-box;border-radius:999px;min-height:40px}
.modal::-webkit-scrollbar-thumb:hover{background-color:rgba(68,85,83,.42)}
.modal::-webkit-scrollbar-thumb:active{background-color:rgba(68,85,83,.58)}
.modal::-webkit-scrollbar-button{display:none;width:0;height:0}
.modal::-webkit-scrollbar-corner{background:transparent}
@media(forced-colors:active){.modal::-webkit-scrollbar-thumb{background-color:ButtonText}}
.hidden .modal{transform:scale(.97);transition-duration:140ms}.modal-title{font-size:21px;line-height:1.2;letter-spacing:-.02em;font-weight:650;color:var(--text-primary);margin-bottom:4px}.modal-desc{font-size:12px;color:var(--text-tertiary);line-height:1.5;margin-bottom:16px}.time-row{display:grid;grid-template-columns:1fr 1fr;gap:12px;margin-bottom:16px}.field label,.days-label{display:block;font-size:12px;font-weight:600;color:var(--text-secondary);margin-bottom:8px}.field input{width:100%;height:40px;border:1px solid var(--divider);border-radius:12px;padding:0 12px;font-size:15px;font-weight:600;color:var(--text-primary);outline:none}.field input:focus{border-color:var(--primary);box-shadow:0 0 0 3px var(--primary-tint)}.days{display:grid;grid-template-columns:repeat(7,1fr);gap:6px;margin-bottom:18px}.day{height:34px;border-radius:11px;background:var(--track);color:var(--text-secondary);font-size:13px;font-weight:800;display:flex;align-items:center;justify-content:center;cursor:pointer;user-select:none}.day{position:relative}.day input{position:absolute;width:1px;height:1px;opacity:0;clip-path:inset(50%)}.day.active{background:var(--primary);color:#fff}.modal-actions{display:grid;grid-template-columns:1fr 1fr;gap:10px}.modal-actions button{height:42px;border:none;border-radius:13px;font-size:14px;font-weight:600;cursor:pointer}.cancel{background:var(--track);color:var(--text-secondary)}.save{background:var(--primary);color:#fff}
.calendar-options{font-size:12px;line-height:1.8;margin-bottom:12px;color:var(--text-secondary)}.calendar-options input{accent-color:var(--primary);vertical-align:middle}.calendar-options select{font:inherit;margin:6px 0 6px 8px;padding:5px 10px;border:1px solid var(--divider);border-radius:8px;background:white;color:var(--text-primary)}#refreshCalendar{font:inherit;border:0;border-radius:8px;padding:5px 10px;margin-top:5px;background:var(--primary-tint);color:var(--primary);cursor:pointer}

/* Keep frequent controls quiet; animate only press feedback and transient surfaces. */
button{font-family:inherit;touch-action:manipulation}
button:not(:disabled),.day{transition:transform 140ms var(--ease-out)}
button:disabled{cursor:not-allowed;box-shadow:none}
html:not([data-input=keyboard]) button:not(:disabled):active,html:not([data-input=keyboard]) .day:active{transform:scale(.97)}
button:focus-visible,input:focus-visible,.day:has(input:focus-visible){outline:2px solid var(--primary-dark);outline-offset:3px}
input[type=checkbox]{accent-color:var(--primary);width:15px;height:15px;vertical-align:middle}
.day input{width:1px;height:1px}
#demoBtn,.actions .btn-ghost{min-height:32px}
.calendar-options{color:var(--text-secondary)}
.today-row{display:flex;align-items:center;gap:10px;margin:8px 0}
.today-picker{position:relative;flex:1;min-width:0}
.today-trigger{width:100%;min-height:36px;padding:7px 12px;border:1px solid var(--divider);border-radius:10px;background:#fff;color:var(--text-primary);font-size:13px;text-align:left;display:flex;align-items:center;justify-content:space-between;cursor:pointer}
.today-trigger:after{content:'';width:7px;height:7px;border-right:1.5px solid currentColor;border-bottom:1.5px solid currentColor;transform:rotate(45deg) translateY(-2px);transition:transform 160ms var(--ease-out)}
.today-trigger[aria-expanded=true]{border-color:var(--primary)}
.today-trigger[aria-expanded=true]:after{transform:rotate(225deg) translate(-2px,-1px)}
.today-menu{position:absolute;top:calc(100% + 5px);left:0;right:0;z-index:2;padding:4px;border:1px solid var(--divider);border-radius:12px;background:#fff;box-shadow:0 8px 24px rgba(20,24,28,.12);opacity:1;visibility:visible;transform:scale(1);transform-origin:top center;transition:opacity 180ms var(--ease-out),transform 180ms var(--ease-out),visibility 0s}
.today-menu.hidden{opacity:0;visibility:hidden;pointer-events:none;transform:translateY(-3px) scale(.97);transition:opacity 120ms var(--ease-out),transform 120ms var(--ease-out),visibility 0s 120ms}
.today-option{padding:8px 10px;border-radius:8px;font-size:13px;line-height:1.5;color:var(--text-primary);cursor:pointer;display:flex;justify-content:space-between}
.today-option.highlighted{background:var(--primary-tint)}
.today-option[aria-selected=true]{color:var(--primary-dark);font-weight:700}
.today-option[aria-selected=true]:after{content:'✓'}
@media(hover:hover) and (pointer:fine){.schedule-entry:hover,.statistics-entry:hover{background:var(--primary-tint)}.seg:not(.active):hover{color:var(--text-primary);background:rgba(255,255,255,.5)}.btn-ghost:hover{color:var(--text-primary);background:rgba(0,0,0,.03)}.cancel:hover{background:#e2e6e7}.save:hover{background:var(--primary-dark)}.today-trigger:hover{border-color:var(--primary)}.day:not(.active):hover{background:#dfe5e5}}
@media(max-height:680px){.modal-mask{padding-top:16px}}
@media(prefers-reduced-motion:reduce){button:not(:disabled),.day,.modal,.today-trigger:after{transition:none!important}html button:not(:disabled):active,html .day:active,.hidden .modal,.today-menu.hidden{transform:none!important}.modal-mask,.today-menu{transition:opacity 100ms ease,visibility 0s}.modal-mask.hidden,.today-menu.hidden{transition:opacity 100ms ease,visibility 0s 100ms}.ring-progress{transition:none}}
html[data-input=keyboard] *,html[data-input=keyboard] *:before,html[data-input=keyboard] *:after{transition:none!important}

/* A calm system hierarchy: solid content, one material layer, anchored controls. */
.timer-label,.section-label{font-weight:600;letter-spacing:.02em}
.timer-caption,footer.hint{line-height:1.65}
.clock-icon{border-width:1.5px}
.modal-desc{margin-top:8px;line-height:1.65}
.calendar-options,.startup-options{padding:0 12px 12px;border-radius:14px;background:#fff;border:1px solid var(--divider);margin-bottom:16px}
.switch-row{display:flex;align-items:center;justify-content:space-between;gap:12px;min-height:44px;padding:10px 0;color:var(--text-primary);font-size:.8125rem;line-height:1.4;cursor:pointer}
.setting-caption{display:block;font-size:.6875rem;line-height:1.5;color:var(--text-secondary);margin-top:3px}
.startup-options{padding-bottom:0}
.startup-options .switch-row+.switch-row{border-top:1px solid var(--divider)}
.switch-row input[type=checkbox]{appearance:none;position:relative;flex:none;width:34px;height:20px;margin:0;border:1px solid #b9c0c4;border-radius:20px;background:#d8dde0;cursor:pointer}
.switch-row input:before{content:'';position:absolute;left:2px;top:2px;width:14px;height:14px;border-radius:50%;background:#fff;box-shadow:0 1px 2px rgba(0,0,0,.18);transform:translateX(0);transition:transform 180ms var(--ease-out)}
.switch-row input:checked{background:var(--primary);border-color:var(--primary)}
.switch-row input:checked:before{transform:translateX(14px)}
#refreshCalendar{min-height:32px;background:transparent;color:var(--primary-dark);padding:4px 0}
#calendarSync{font-size:11px;line-height:1.5;color:var(--text-secondary);margin-top:6px}
.today-row{padding-top:10px;border-top:1px solid var(--divider);margin-top:0}
.today-trigger{background:#f8f9fa}
.day{font-weight:600}
.field input{background:#fff;min-width:0;font-variant-numeric:tabular-nums}
@media(hover:hover) and (pointer:fine){.btn-primary:not(:disabled):hover{background:var(--primary-dark)}body[data-overdue=true] .btn-primary:hover{background:#e1e5e7}.btn-alert:not(:disabled):hover{background:#d6ede7}body[data-overdue=true] .btn-alert:not(:disabled):hover{background:#b7372d}}
@media(prefers-reduced-motion:reduce){.segmented[data-ready]:before,.switch-row input:before{transition:none}}
@media(prefers-reduced-transparency:reduce){.modal{background:#f7f8fa;backdrop-filter:none}.modal-mask{background:rgba(24,30,34,.3)}}
@media(prefers-contrast:more){:root{--text-secondary:#363b40;--text-tertiary:#444a50;--divider:#7c8489;--track:#e4e7ea}.modal,.today-menu{background:#fff;backdrop-filter:none;border-color:#545b61}.timer-card,.segmented,.btn,.day,.switch-row input{border:1px solid #545b61}.segmented:before{outline:1px solid var(--primary-dark)}}
@media(forced-colors:active){.modal,.today-menu,.timer-card{background:Canvas;border:1px solid CanvasText;backdrop-filter:none}.segmented:before{background:Highlight;box-shadow:none}.seg.active{color:HighlightText}.switch-row input:checked{background:Highlight}.switch-row input:before{background:ButtonText;box-shadow:none}.switch-row input:checked:before{background:HighlightText}.day.active{outline:2px solid Highlight}.btn-primary,.btn-alert{border:1px solid ButtonText}}
</style></head><body><div class='content'><div class='app-title'>起身啦</div><select id='languageSelect' aria-label='语言 / Language' style='position:absolute;right:121px;top:30px;max-width:94px;padding:4px;border:1px solid var(--divider);border-radius:6px;background:white;color:var(--text-primary)'><option value='zh-CN'>中文</option><option value='en'>English</option></select><button class='statistics-entry' style='font-size:12px;font-weight:700' onclick=""post({action:'showStatistics'})"" title='查看时间统计' aria-label='查看时间统计'>统计</button><button class='schedule-entry' id='scheduleBtn' title='提醒时间设置' aria-label='提醒时间设置'><span class='clock-icon'></span></button><div id='timerCard' class='timer-card'><div id='status' class='timer-label'>尚未开始</div><div class='ring-wrap'><svg width='190' height='190' viewBox='0 0 190 190'><defs><linearGradient id='ringGradient' x1='0%' y1='0%' x2='100%' y2='100%'><stop offset='0%' stop-color='#3fc2af'/><stop offset='100%' stop-color='#2f9e8f'/></linearGradient></defs><circle class='ring-track' cx='95' cy='95' r='85'/><circle id='progress' class='ring-progress' cx='95' cy='95' r='85'/></svg><div class='ring-center'><div id='time' class='ring-time'>30:00</div><div id='sub' class='ring-sub'>准备开始</div></div></div><div id='caption' class='timer-caption'>设置久坐时间和站立时间后点击开始</div></div><div class='section'><div class='section-label'>久坐时间</div><div id='sitSegs' class='segmented accent'></div></div><div class='section'><div class='section-label'>站立时间</div><div id='standSegs' class='segmented'></div></div><div class='actions'><button class='btn btn-primary' id='toggleBtn'>开始计时</button><button class='btn btn-alert' id='phaseBtn'>我站起来了</button><button class='btn btn-ghost' id='quietBtn' onclick=""post({action:'quiet'})"">免打扰 30 分钟</button><div style='display:flex;gap:12px;justify-content:center'><button class='btn btn-ghost' style='font-size:12px;padding:0' onclick=""post({action:'restart'})"">重新开始</button><button class='btn btn-ghost' style='font-size:12px;padding:0' id='demoBtn'>测试提醒</button></div></div><footer class='hint'><button class='btn btn-ghost' id='petSettingsBtn' style='padding:0 2px;font-size:inherit;line-height:inherit;color:var(--primary)' onclick=""post({action:'showPetSettings'})"">桌宠设置</button> · <span id='calendarInfo'></span><br>窗口可最小化，计时会在后台继续运行</footer></div><div class='modal-mask hidden' id='scheduleModal' inert><div class='modal' role='dialog' aria-modal='true' aria-labelledby='scheduleTitle' aria-describedby='scheduleDescription' tabindex='-1'><div class='modal-title' id='scheduleTitle'>提醒时间</div><div class='modal-desc' id='scheduleDescription'>默认按中国节假日调休安排提醒。上班日期仍遵守下方的每日提醒时段。</div><div class='calendar-options'><label class='switch-row'><span>节假日与调休<span class='setting-caption'>自动遵循中国工作日历</span></span><input type='checkbox' role='switch' id='chinaCalendar'></label><div class='today-row'><span id='todayLabel'>今天安排</span><select id='todayMode' hidden aria-hidden='true' tabindex='-1'><option value='0'>跟随日历</option><option value='1'>今天上班</option><option value='2'>今天休息</option></select><div class='today-picker' id='todayPicker'><button type='button' class='today-trigger' id='todayTrigger' role='combobox' aria-haspopup='listbox' aria-expanded='false' aria-controls='todayMenu' aria-labelledby='todayLabel todayValue'><span id='todayValue'>跟随日历</span></button><div class='today-menu hidden' id='todayMenu' role='listbox' aria-labelledby='todayLabel' inert></div></div></div><div id='calendarSync'></div><button type='button' id='refreshCalendar'>更新调休日历</button></div><div class='time-row'><div class='field'><label for='startTime'>开始时间</label><input id='startTime' type='time' step='60'></div><div class='field'><label for='endTime'>结束时间</label><input id='endTime' type='time' step='60'></div></div><label class='switch-row'><span>午休期间不提醒<span class='setting-caption'>午休不计入统计，结束后重新开始久坐计时</span></span><input type='checkbox' role='switch' id='lunchEnabled'></label><div class='time-row' id='lunchFields'><div class='field'><label for='lunchStart'>午休开始</label><input id='lunchStart' type='time' step='60'></div><div class='field'><label for='lunchEnd'>午休结束</label><input id='lunchEnd' type='time' step='60'></div></div><label class='switch-row' id='fullscreenOptions' hidden><span>全屏时自动免打扰<span class='setting-caption'>隐藏小猫与提醒，退出全屏 10 秒后恢复</span></span><input type='checkbox' role='switch' id='autoFullscreen'></label><div id='availabilityOptions' hidden><div class='field'><label for='awayThreshold'>电脑离开与返回</label><span class='setting-caption'>锁屏或睡眠达到以下分钟数，返回时选择继续或重新开始</span><input id='awayThreshold' type='number' min='1' max='60' step='1' aria-label='离开确认阈值（分钟）'></div></div><p id='scheduleError' role='alert' style='color:#b34c32;font-size:12px'></p><div class='days-label'>常规工作日（调休与放假优先）</div><div class='days' id='days'></div><div class='startup-options'><label class='switch-row'><span>登录后自动运行<span class='setting-caption'>在后台启动，不弹出主面板</span></span><input type='checkbox' role='switch' id='startupEnabled'></label><label class='switch-row'><span>启动后开始计时</span><input type='checkbox' role='switch' id='autoTimer'></label></div><div class='modal-actions'><button class='cancel' id='cancelSchedule'>取消</button><button class='save' id='saveSchedule'>保存</button></div></div></div><script>
const post=o=>chrome.webview.postMessage(o);const languageSelect=document.getElementById('languageSelect');languageSelect.value=document.documentElement.lang==='en'?'en':'zh-CN';languageSelect.onchange=()=>post({action:'setLanguage',language:languageSelect.value});const sitVals=[2,20,30,45,60],standVals=[2,5,10,20];const dayVals=[['日',1],['一',2],['二',4],['三',8],['四',16],['五',32],['六',64]];let schedule={start:540,end:1110,days:62};const statusEl=document.getElementById('status');const subEl=document.getElementById('sub');const captionEl=document.getElementById('caption');const timeEl=document.getElementById('time');const timerCardEl=document.getElementById('timerCard');const toggleBtnEl=document.getElementById('toggleBtn');const phaseBtnEl=document.getElementById('phaseBtn');const demoBtnEl=document.getElementById('demoBtn');const progressEl=document.getElementById('progress');const scheduleBtnEl=document.getElementById('scheduleBtn');const modalEl=document.getElementById('scheduleModal');const startTimeEl=document.getElementById('startTime');const endTimeEl=document.getElementById('endTime');const daysEl=document.getElementById('days');function makeSegs(id,vals,action){const el=document.getElementById(id);el.style.setProperty('--count',vals.length);el.setAttribute('role','group');el.setAttribute('aria-label',id==='sitSegs'?'久坐时间':'站立时间');el.innerHTML='';vals.forEach(v=>{const s=document.createElement('button');s.type='button';s.className='seg';s.setAttribute('aria-pressed','false');s.textContent=v+' 分钟';s.dataset.value=v;s.onclick=()=>post({action,minutes:v});el.appendChild(s);});}function makeDays(){daysEl.innerHTML='';dayVals.forEach(d=>{const label=document.createElement('label');label.className='day';label.dataset.bit=d[1];label.innerHTML='<input type=checkbox>'+d[0];label.querySelector('input').setAttribute('aria-label','星期'+d[0]);label.onchange=syncDayStyle;daysEl.appendChild(label);});}function syncDayStyle(){document.querySelectorAll('.day').forEach(d=>d.classList.toggle('active',d.querySelector('input').checked));}function minToTime(m){m=Math.max(0,Math.min(1439,Number(m)||0));return String(Math.floor(m/60)).padStart(2,'0')+':'+String(m%60).padStart(2,'0');}function timeToMin(v){const p=(v||'').split(':').map(Number);return (p[0]||0)*60+(p[1]||0);}function syncLunch(){document.getElementById('lunchStart').disabled=!document.getElementById('lunchEnabled').checked;document.getElementById('lunchEnd').disabled=!document.getElementById('lunchEnabled').checked;}document.getElementById('lunchEnabled').onchange=syncLunch;function openSchedule(){document.getElementById('fullscreenOptions').hidden=!schedule.hasFullscreen;document.getElementById('autoFullscreen').checked=!!schedule.autoFullscreen;document.getElementById('scheduleError').textContent='';document.getElementById('lunchEnabled').checked=!!schedule.lunchEnabled;document.getElementById('lunchStart').value=minToTime(schedule.lunchStart??720);document.getElementById('lunchEnd').value=minToTime(schedule.lunchEnd??810);document.getElementById('awayThreshold').value=schedule.awayThreshold||5;document.getElementById('availabilityOptions').hidden=!schedule.hasAvailability;syncLunch();document.getElementById('startupEnabled').checked=!!schedule.startup;document.getElementById('autoTimer').checked=!!schedule.autoTimer;document.getElementById('chinaCalendar').checked=schedule.china;document.getElementById('todayMode').value=schedule.today||0;startTimeEl.value=minToTime(schedule.start);endTimeEl.value=minToTime(schedule.end);document.querySelectorAll('.day').forEach(d=>{d.querySelector('input').checked=(schedule.days&Number(d.dataset.bit))!==0;});syncDayStyle();syncToday();modalEl.inert=false;modalEl.classList.remove('hidden');document.querySelector('.content').inert=true;document.getElementById('chinaCalendar').focus({preventScroll:true});}function closeSchedule(){closeToday();document.querySelector('.content').inert=false;scheduleBtnEl.focus({preventScroll:true});modalEl.inert=true;modalEl.classList.add('hidden');}makeSegs('sitSegs',sitVals,'setSitting');makeSegs('standSegs',standVals,'setStanding');makeDays();toggleBtnEl.onclick=()=>post({action:'toggle'});phaseBtnEl.onclick=()=>post({action:'phaseAction'});demoBtnEl.onclick=()=>post({action:'demo'});scheduleBtnEl.onclick=openSchedule;document.getElementById('cancelSchedule').onclick=closeSchedule;document.getElementById('saveSchedule').onclick=()=>{let days=0;document.querySelectorAll('.day').forEach(d=>{if(d.querySelector('input').checked)days|=Number(d.dataset.bit);});if(!days)days=62;let start=timeToMin(startTimeEl.value),end=timeToMin(endTimeEl.value);if(end<=start)end=Math.min(1439,start+60);const lunchEnabled=document.getElementById('lunchEnabled').checked?1:0,lunchStart=timeToMin(document.getElementById('lunchStart').value),lunchEnd=timeToMin(document.getElementById('lunchEnd').value),awayThreshold=Number(document.getElementById('awayThreshold').value);if(lunchStart>=lunchEnd||!Number.isInteger(awayThreshold)||awayThreshold<1||awayThreshold>60){document.getElementById('scheduleError').textContent='午休结束须晚于开始，离开阈值须为 1–60 分钟的整数。';return;}post({action:'setSchedule',start,end,days,lunchEnabled,lunchStart,lunchEnd,awayThreshold,autoFullscreen:document.getElementById('autoFullscreen').checked?1:0});post({action:'calendarOptions',enabled:document.getElementById('chinaCalendar').checked?1:0,today:Number(document.getElementById('todayMode').value)});post({action:'startupOptions',enabled:document.getElementById('startupEnabled').checked?1:0,autoTimer:document.getElementById('autoTimer').checked?1:0});closeSchedule();};function active(id,v){const group=document.getElementById(id);group.querySelectorAll('.seg').forEach((s,index)=>{const selected=Number(s.dataset.value)===v;s.classList.toggle('active',selected);s.setAttribute('aria-pressed',String(selected));if(selected&&group.style.getPropertyValue('--index')!==String(index))group.style.setProperty('--index',index);});if(!group.hasAttribute('data-ready'))requestAnimationFrame(()=>group.setAttribute('data-ready',''));}

// Input modality makes keyboard commands immediate, including Escape during entry.
document.addEventListener('keydown',()=>document.documentElement.dataset.input='keyboard',true);
document.addEventListener('pointerdown',()=>document.documentElement.dataset.input='pointer',true);
const todaySelect=document.getElementById('todayMode'),todayTrigger=document.getElementById('todayTrigger'),todayMenu=document.getElementById('todayMenu');
let todayIndex=0;
Array.from(todaySelect.options).forEach((option,index)=>{const item=document.createElement('div');item.id='todayOption'+index;item.className='today-option';item.setAttribute('role','option');item.textContent=option.text;item.onpointermove=()=>highlightToday(index);item.onpointerdown=e=>e.preventDefault();item.onclick=()=>chooseToday(index);todayMenu.appendChild(item);});
function syncToday(){document.getElementById('todayValue').textContent=todaySelect.options[todaySelect.selectedIndex].text;Array.from(todayMenu.children).forEach((item,i)=>item.setAttribute('aria-selected',String(i===todaySelect.selectedIndex)));}
function highlightToday(index){todayIndex=index;Array.from(todayMenu.children).forEach((item,i)=>item.classList.toggle('highlighted',i===index));todayTrigger.setAttribute('aria-activedescendant','todayOption'+index);}
function openToday(){syncToday();todayMenu.inert=false;todayMenu.classList.remove('hidden');todayTrigger.setAttribute('aria-expanded','true');highlightToday(todaySelect.selectedIndex);}
function closeToday(){todayMenu.inert=true;todayMenu.classList.add('hidden');todayTrigger.setAttribute('aria-expanded','false');todayTrigger.removeAttribute('aria-activedescendant');}
function chooseToday(index){todaySelect.selectedIndex=index;todaySelect.dispatchEvent(new Event('change',{bubbles:true}));syncToday();closeToday();todayTrigger.focus({preventScroll:true});}
todayTrigger.onclick=()=>todayTrigger.getAttribute('aria-expanded')==='true'?closeToday():openToday();
todayTrigger.onkeydown=e=>{const opened=todayTrigger.getAttribute('aria-expanded')==='true';if(e.key==='ArrowDown'||e.key==='ArrowUp'){e.preventDefault();if(!opened)openToday();else highlightToday((todayIndex+(e.key==='ArrowDown'?1:-1)+3)%3);}else if(e.key==='Home'||e.key==='End'){e.preventDefault();if(!opened)openToday();highlightToday(e.key==='Home'?0:2);}else if((e.key==='Enter'||e.key===' ')&&opened){e.preventDefault();chooseToday(todayIndex);}else if(e.key==='Escape'&&opened){e.preventDefault();e.stopPropagation();closeToday();}else if(e.key==='Tab')closeToday();else if(e.key==='跟'||e.key==='今'){e.preventDefault();if(!opened)openToday();for(let step=1;step<=3;step++){const i=(todayIndex+step)%3;if(todaySelect.options[i].text.startsWith(e.key)){highlightToday(i);break;}}}};
document.addEventListener('pointerdown',e=>{if(!document.getElementById('todayPicker').contains(e.target))closeToday();});
modalEl.addEventListener('click',e=>{if(e.target===modalEl)closeSchedule();});
modalEl.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();closeSchedule();}else if(e.key==='Tab'){const controls=Array.from(modalEl.querySelectorAll('button:not(:disabled),input:not(:disabled)')).filter(el=>!el.closest('[inert]'));const first=controls[0],last=controls[controls.length-1];if(e.shiftKey&&document.activeElement===first){e.preventDefault();last.focus();}else if(!e.shiftKey&&document.activeElement===last){e.preventDefault();first.focus();}}});
document.getElementById('refreshCalendar').onclick=()=>post({action:'refreshCalendar'});window.setAppState=s=>{schedule={start:s.workStart,end:s.workEnd,days:s.workDays,china:s.chinaCalendar,today:s.todayOverride,startup:s.startupEnabled,autoTimer:s.autoTimer,lunchEnabled:s.lunchEnabled,lunchStart:s.lunchStart,lunchEnd:s.lunchEnd,awayThreshold:s.awayThreshold,hasAvailability:s.hasAvailability,hasFullscreen:s.hasFullscreen,autoFullscreen:s.autoFullscreen};document.getElementById('quietBtn').textContent=s.quietText||'免打扰 30 分钟';document.getElementById('calendarInfo').textContent=s.calendarInfo;document.getElementById('calendarSync').textContent=s.calendarSync;timerCardEl.classList.toggle('overdue',s.overdue);document.body.dataset.overdue=String(!!s.overdue);statusEl.textContent=s.status;subEl.textContent=s.sub;captionEl.textContent=s.caption;timeEl.textContent=s.time;toggleBtnEl.textContent=s.toggleText;toggleBtnEl.disabled=!!s.returnPending&&!s.scheduleActive;phaseBtnEl.textContent=s.phaseText;phaseBtnEl.disabled=!s.running||!s.scheduleActive;phaseBtnEl.style.opacity=(s.running&&s.scheduleActive)?'1':'.55';active('sitSegs',s.sitting);active('standSegs',s.standing);const c=534;progressEl.style.strokeDashoffset=String(c-(c*s.progress));};
</script></body></html>";
        return L10n.Html(html);
    }
}

internal sealed class SmoothPanel : Panel
{
    public SmoothPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        UpdateStyles();
    }
}

internal sealed class CompanionForm : Form
{
    private const int CompanionWidth = 128;
    private const int CompanionHeight = 100;

    private struct MotionStep
    {
        public readonly int FrameIndex;
        public readonly int DurationMilliseconds;

        public MotionStep(int frameIndex, int durationMilliseconds)
        {
            FrameIndex = frameIndex;
            DurationMilliseconds = durationMilliseconds;
        }
    }

    private const int FrameRest = 0;
    private const int FrameBlink = 1;
    private const int FrameEar = 2;
    private const int FrameTail = 3;
    private const int FramePaw = 4;
    private const int FrameTouch = 5;
    private const int FrameStandReminder = 6;
    private const int FrameSitReminder = 7;

    private const int BehaviorBlink = 0;
    private const int BehaviorDoubleBlink = 1;
    private const int BehaviorEar = 2;
    private const int BehaviorTail = 3;
    private const int BehaviorPaw = 4;

    private readonly ReminderContext app;
    private readonly Panel robotPanel;
    private readonly Label statusLabel;
    private readonly Timer animationTimer;
    private readonly Image[] petFrames;
    private readonly PixelCatAtlas pixelCat;
    private readonly ReferenceDogSprites referenceDog;
    private PetAnimator character;
    private Bitmap renderBuffer;
    private double renderRetryAfter;
    private bool rendering;
    private PetSpeechForm petSpeech;
    private bool doubleClickPending;
    private int dockSide;
    private Point expandedLocation, dockFrom, dockTarget;
    private double dockStarted, dockUntil;
    private bool dockMoving;
    private string catInteraction;
    private double catInteractionStarted;
    private bool CustomSelected { get { return character != null; } }
    private PixelCatMotion pixelMotion = new PixelCatMotion(Environment.TickCount);
    private bool DogSelected { get { return referenceDog != null && app.CompanionAppearance == "reference-dog"; } }
    private bool HasAnimatedPet { get { return CustomSelected || DogSelected || pixelCat != null; } }
    private readonly System.Diagnostics.Stopwatch pixelClock = System.Diagnostics.Stopwatch.StartNew();
    private readonly Random random = new Random();
    private ReminderPhase phase = ReminderPhase.Sitting;
    private ReminderProductState productState = ReminderProductState.NotStarted;
    private bool overdue;
    private double overdueSeconds;
    private int animationTick;
    private int currentFrameIndex = FrameRest;
    private int lastBehavior = -1;
    private MotionStep[] activeMotion;
    private int activeMotionIndex;
    private DateTime activeMotionEndsUtc;
    private DateTime nextMotionUtc;
    private DateTime doubleBlinkAvailableUtc;
    private DateTime earAvailableUtc;
    private DateTime tailAvailableUtc;
    private DateTime pawAvailableUtc;
    private bool dragging;
    private bool didDrag;
    private Point dragMouse;
    private Point dragLocation;
    public bool AllowClose { get; set; }
    // Test hook fires only after the actual layered-window presentation succeeds.
    internal event Action<double> FramePresented;
    internal Func<Point> DogPointerSource { get; set; }

    private const byte AC_SRC_OVER = 0;
    private const byte AC_SRC_ALPHA = 1;
    private const int ULW_ALPHA = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinSize
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref WinPoint pptDst, ref WinSize psize, IntPtr hdcSrc, ref WinPoint pptSrc, int crKey, ref BlendFunction pblend, int dwFlags);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_LAYERED = 0x00080000;
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED;
            return cp;
        }
    }

    public CompanionForm(ReminderContext app)
    {
        this.app = app;
        Text = L10n.T("起身啦 · UpYouGo ") + AppRelease.Version;
        FormBorderStyle = FormBorderStyle.None;
        ControlBox = false;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        Size = new Size(CompanionWidth, CompanionHeight);
        TopMost = true;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        var screen = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(screen.Right - Width - 24, screen.Bottom - Height - 24);
        BackColor = Color.Black;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        pixelCat = PixelCatAtlas.TryLoad(AppDomain.CurrentDomain.BaseDirectory);
        referenceDog = ReferenceDogSprites.TryLoad(AppDomain.CurrentDomain.BaseDirectory);
        if (app.CompanionAppearance == "reference-dog" && referenceDog == null) app.UseFallbackCompanion();
        try { ConfigureAppearance(); }
        catch (Exception ex)
        {
            if (!(ex is IOException) && !(ex is InvalidDataException) && !(ex is ArgumentException)) throw;
            app.UseFallbackCompanion(); ConfigureAppearance();
        }
        petFrames = pixelCat == null ? LoadPetFrames() : null;
        ScheduleNextMotion(DateTime.UtcNow, true);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 0, Visible = false };
        var panelButton = new Button { Text = L10n.T("面板"), Width = 48, Height = 25, Font = new Font("Microsoft YaHei UI", 8, FontStyle.Bold) };
        panelButton.Click += (_, __) => app.ShowMain();
        var actionButton = new Button { Text = L10n.T("确认"), Width = 48, Height = 25, Font = new Font("Microsoft YaHei UI", 8, FontStyle.Bold) };
        actionButton.Click += (_, __) => app.ConfirmCurrentPhaseAction();
        var exitButton = new Button { Text = L10n.T("退出"), Width = 48, Height = 25, Font = new Font("Microsoft YaHei UI", 8, FontStyle.Bold) };
        exitButton.Click += (_, __) => app.ExitApp();
        buttons.Controls.Add(panelButton);
        buttons.Controls.Add(actionButton);
        buttons.Controls.Add(exitButton);

        statusLabel = new Label { Dock = DockStyle.Top, Height = 0, Visible = false, Text = "", TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Microsoft YaHei UI", 8, FontStyle.Bold), ForeColor = Color.FromArgb(20, 39, 91) };
        robotPanel = new SmoothPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Cursor = Cursors.SizeAll, Visible = false };
        MouseDown += RobotMouseDown;
        MouseMove += RobotMouseMove;
        MouseUp += RobotMouseUp;
        MouseEnter += (_, __) => { if (HasAnimatedPet && !dragging) { pixelMotion.LookToward(PointToClient(Control.MousePosition).X - Width / 2.0, pixelClock.Elapsed.TotalSeconds); RenderLayeredWindow(); } };
        MouseLeave += (_, __) => { if (HasAnimatedPet) { pixelMotion.SetAttention(false); RenderLayeredWindow(); } };
        MouseCaptureChanged += (_, __) =>
        {
            if (Capture || !dragging) return;
            dragging = false;
            if (HasAnimatedPet && didDrag) pixelMotion.SetDragging(false, pixelClock.Elapsed.TotalSeconds);
            if (didDrag) CompleteDrag();
            ScheduleNextMotion(DateTime.UtcNow, true);
            RenderLayeredWindow();
        };
        // The first release responds immediately. Windows identifies the second
        // click; consume it for the panel without enqueueing another pet action.
        MouseDoubleClick += (_, __) => { doubleClickPending = true; app.ShowMain(); };

        RefreshLanguage();

        Cursor = Cursors.SizeAll;

        animationTimer = new Timer { Interval = DogSelected || CustomSelected ? 15 : HasAnimatedPet ? 33 : 50 };
        animationTimer.Tick += (_, __) =>
        {
            if (!Visible) return;
            UpdateDock(pixelClock.Elapsed.TotalSeconds);
            if (HasAnimatedPet)
            {
                double now = pixelClock.Elapsed.TotalSeconds;
                if (CustomSelected) { character.Configure(PixelCatPreferences.ReducedMotion, IsLowActivityState(productState) || app.IsQuiet, didDrag && dragging, overdue && !app.IsQuiet ? (phase == ReminderPhase.Sitting ? 1 : 2) : 0, now); character.Advance(now); }
                if (DogSelected) UpdateDogPointer();
                bool changed = !CustomSelected && pixelMotion.Advance(now);
                if (changed || (CustomSelected && character.HasVisualChange(now)) || catInteraction != null || dockMoving || (DogSelected && !dragging && !PixelCatPreferences.ReducedMotion)) RenderLayeredWindow();
                return;
            }
            animationTick++;
            bool frameChanged = AdvanceNormalMotion(DateTime.UtcNow);
            if (frameChanged || overdue)
            {
                RenderLayeredWindow();
            }
        };
        animationTimer.Start();
        Shown += (_, __) => RenderLayeredWindow();
        VisibleChanged += (_, __) => { if (!Visible && petSpeech != null) petSpeech.Hide(); };
        LocationChanged += (_, __) => { if (petSpeech != null && petSpeech.Visible) petSpeech.Place(Bounds); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;

        FormClosing += (_, e) =>
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
            }
        };
        Disposed += (_, __) =>
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
            animationTimer.Dispose();
            if (renderBuffer != null) { renderBuffer.Dispose(); renderBuffer = null; }
            if (character != null) character.Dispose();
            if (petSpeech != null) petSpeech.Dispose();
            DisposePetFrames();
            if (pixelCat != null) pixelCat.Dispose();
            if (referenceDog != null) referenceDog.Dispose();
        };
    }

    private void ConfigureAppearance()
    {
        PetDefinition definition = app.Pets.Find(app.CompanionAppearance);
        PetAnimator next = definition != null && definition.Adapter == null ? new PetAnimator(definition) : null;
        if (character != null) character.Dispose();
        character = next;
        pixelMotion.Expressive = !DogSelected && pixelCat != null && pixelCat.HasExpressive;
        pixelMotion.Canine = DogSelected;
        pixelMotion.Preview(PixelCatMotion.Action.Rest, pixelClock.Elapsed.TotalSeconds);
        Size = DogSelected ? new Size(Math.Max(112, SystemInformation.MinimumWindowSize.Width), 112) : new Size(CompanionWidth, CompanionHeight);
        if (CustomSelected) Size = new Size(Math.Max(112, SystemInformation.MinimumWindowSize.Width), 112);
        if (app.CompanionScale != 100) Size = new Size(Math.Max(SystemInformation.MinimumWindowSize.Width, (int)Math.Round((DogSelected || CustomSelected ? 112 : CompanionWidth) * app.CompanionScale / 100.0)), (int)Math.Round((DogSelected || CustomSelected ? 112 : CompanionHeight) * app.CompanionScale / 100.0));
        if (referenceDog != null) referenceDog.ResetLive();
    }
    internal void ValidateAppearance(string id)
    {
        if (id == "reference-dog" && referenceDog == null) throw new InvalidDataException(L10n.T("缺少角色图片：") + "Assets/dog_reference/dog-atlas.png");
    }

    private void UpdateDogPointer()
    {
        Point pointer = DogPointerSource == null ? Control.MousePosition : DogPointerSource();
        double size = Math.Max(1, Math.Min(Width, Height));
        double x = (pointer.X - Left - Width * .5) / (size * .5);
        double y = (pointer.Y - Top - Height * .4) / (size * .5);
        double near = Math.Max(0, Math.Min(1, (2.7 - Math.Sqrt(x * x + y * y)) / 1.7));
        referenceDog.PointAt(x, y, near);
    }

    public void ApplyAppearance()
    {
        Point keep = dockSide == 0 ? Location : expandedLocation;
        pixelMotion = new PixelCatMotion(Environment.TickCount);
        ConfigureAppearance();
        CancelNormalMotion();
        double now = pixelClock.Elapsed.TotalSeconds;
        pixelMotion.Configure(PixelCatPreferences.ReducedMotion, IsLowActivityState(productState) || app.IsQuiet, now);
        pixelMotion.SetReminder(overdue && !app.IsQuiet ? (phase == ReminderPhase.Sitting ? 1 : 2) : 0, now);
        if (!HasAnimatedPet) ScheduleNextMotion(DateTime.UtcNow, true);
        animationTimer.Interval = DogSelected || CustomSelected ? 15 : HasAnimatedPet ? 33 : 50;
        catInteraction = null;
        if (petSpeech != null) petSpeech.Hide();
        RestorePosition(keep);
        RefreshLanguage();
        RenderLayeredWindow();
    }

    public void RestorePosition(Point savedLocation)
    {
        ClearDockClip();
        var desired = new Rectangle(savedLocation, Size);
        foreach (Screen screen in Screen.AllScreens)
        {
            if (screen.WorkingArea.IntersectsWith(desired))
            {
                Rectangle area = screen.WorkingArea;
                int x = Math.Max(area.Left, Math.Min(area.Right - Width, savedLocation.X));
                int y = Math.Max(area.Top, Math.Min(area.Bottom - Height, savedLocation.Y));
                Location = new Point(x, y);
                expandedLocation = Location; dockSide = app.CompanionEdgeDock ? app.CompanionDockSide : 0; dockMoving = false;
                if (dockSide != 0) { expandedLocation = PetDockGeometry.Expanded(Location, Size, area, dockSide); Location = PetDockGeometry.Collapsed(expandedLocation, Size, area, dockSide); UpdateDockClip(area); }
                return;
            }
        }

        Rectangle fallback = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(fallback.Right - Width - 24, fallback.Bottom - Height - 24);
        expandedLocation = Location; dockSide = 0; dockMoving = false; ClearDockClip();
    }

    private void CompleteDrag()
    {
        Rectangle area = Screen.FromRectangle(Bounds).WorkingArea;
        dockSide = app.CompanionEdgeDock ? PetDockGeometry.Side(Bounds, area, 28) : 0;
        expandedLocation = PetDockGeometry.Expanded(Location, Size, area, dockSide);
        Location = expandedLocation; dockMoving = false; dockUntil = pixelClock.Elapsed.TotalSeconds + .8;
        ClearDockClip(); app.SaveCompanionDock(expandedLocation, dockSide);
    }

    public void Recover()
    {
        Point position = dockSide == 0 ? Location : expandedLocation;
        dockSide = 0; dockMoving = false; ClearDockClip();
        Rectangle area = Screen.FromPoint(new Point(position.X + Width / 2, position.Y + Height / 2)).WorkingArea;
        Location = PetDockGeometry.Expanded(position, Size, area, 0); expandedLocation = Location;
        app.SaveCompanionDock(Location, 0); RenderLayeredWindow();
    }

    private void DisplaySettingsChanged(object sender, EventArgs args)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke((Action)(() => { if (!IsDisposed) { Recover(); app.SaveCompanionPosition(Location); } })); } catch (InvalidOperationException) { }
    }

    private void ClearDockClip() { var old = Region; Region = null; if (old != null) old.Dispose(); }
    private void UpdateDockClip(Rectangle area)
    {
        Rectangle visible = Rectangle.Intersect(Bounds, area); visible.Offset(-Left, -Top);
        var old = Region; Region = new Region(visible); if (old != null) old.Dispose();
    }
    private void UpdateDock(double now)
    {
        if (dockSide == 0 || dragging) return;
        Rectangle area = Screen.FromPoint(new Point(expandedLocation.X + Width / 2, expandedLocation.Y + Height / 2)).WorkingArea;
        Point pointer = DogPointerSource == null ? Control.MousePosition : DogPointerSource();
        bool expand = (overdue && !app.IsQuiet) || Bounds.Contains(pointer) || (ContextMenuStrip != null && ContextMenuStrip.Visible) || now < dockUntil;
        Point target = expand ? expandedLocation : PetDockGeometry.Collapsed(expandedLocation, Size, area, dockSide);
        if (target != dockTarget || (!dockMoving && Location != target)) { dockFrom = Location; dockTarget = target; dockStarted = now; dockMoving = true; }
        if (dockMoving)
        {
            double t = PixelCatPreferences.ReducedMotion ? 1 : Math.Min(1, (now - dockStarted) / .2);
            double ease = t >= 1 ? 1 : PetDockGeometry.EaseOut(t);
            Location = new Point((int)Math.Round(dockFrom.X + (target.X - dockFrom.X) * ease), (int)Math.Round(dockFrom.Y + (target.Y - dockFrom.Y) * ease));
            dockMoving = t < 1; UpdateDockClip(area); RenderLayeredWindow();
        }
    }

    public void RefreshLanguage()
    {
        L10n.Controls(this);
        var previous = ContextMenuStrip;
        var menu = new ContextMenuStrip();
        menu.Items.Add(L10n.T("显示面板"), null, (_, __) => app.ShowMain());
        menu.Items.Add(BuildAppearanceMenu());
        menu.Items.Add(L10n.T("桌宠设置"), null, (_, __) => app.ShowPetSettings());
        menu.Items.Add(L10n.T("摸摸"), null, (_, __) => TriggerTouchReaction());
        if (HasAnimatedPet)
        {
            var treat = new ToolStripMenuItem(L10n.T("给零食")) { Tag = DogInteraction.Treat };
            var play = new ToolStripMenuItem(L10n.T("玩一会儿")) { Tag = DogInteraction.Play };
            treat.Click += (_, __) => Interact("feed");
            play.Click += (_, __) => Interact("play");
            menu.Items.Add(treat); menu.Items.Add(play);
            menu.Opening += (_, __) => { treat.Enabled = play.Enabled = !overdue && !dragging && !app.IsQuiet; };
        }
        menu.Items.Add(L10n.T("隐藏桌宠"), null, (_, __) => app.HideCompanion());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L10n.T("时间统计"), null, (_, __) => app.ShowStatistics());
        menu.Items.Add(L10n.T("开始 / 暂停 / 继续"), null, (_, __) => app.Toggle());
        app.AddQuietMenu(menu);
        menu.Items.Add(L10n.T("我站起来了"), null, (_, __) => app.ConfirmStanding());
        menu.Items.Add(L10n.T("我坐下了"), null, (_, __) => app.ConfirmSitting());
        app.AddSnoozeMenu(menu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L10n.T("退出程序"), null, (_, __) => app.ExitApp());
        ContextMenuStrip = menu;
        if (previous != null) previous.Dispose();
    }

    public ToolStripMenuItem BuildAppearanceMenu()
    {
        var appearance = new ToolStripMenuItem(L10n.T("桌宠外观"));
        AddAppearanceItem(appearance, "像素猫咪", "pixel-cat", true);
        AddAppearanceItem(appearance, "九千岁", "reference-dog", referenceDog != null);
        foreach (var definition in app.Pets.All) if (definition.Adapter == null) AddAppearanceItem(appearance, definition.DisplayName, definition.id, true);
        return appearance;
    }

    private void AddAppearanceItem(ToolStripMenuItem parent, string label, string id, bool available)
    {
        var item = new ToolStripMenuItem(app.PetName(id)) { Checked = id == app.CompanionAppearance, Enabled = available };
        item.Click += (_, __) =>
        {
            try { app.SetCompanionAppearance(id); }
            catch (Exception error) { MessageBox.Show(L10n.T("桌宠外观保存失败：") + error.Message, L10n.T("起身啦 · UpYouGo")); }
        };
        parent.DropDownItems.Add(item);
    }

    public void UpdateDisplay(ReminderSnapshot snapshot)
    {
        if (snapshot == null) return;
        ReminderPhase phase = snapshot.Phase;
        bool isOverdue = snapshot.Overdue;
        double overdueSeconds = snapshot.OverdueSeconds;
        bool overdueChanged = overdue != isOverdue;
        bool behaviorProfileChanged = IsLowActivityState(productState) != IsLowActivityState(snapshot.State);
        this.phase = phase;
        productState = snapshot.State;
        overdue = isOverdue;
        this.overdueSeconds = overdueSeconds;
        if ((isOverdue || app.IsQuiet) && petSpeech != null) petSpeech.Hide();
        double characterNow = pixelClock.Elapsed.TotalSeconds;
        if (CustomSelected) character.Configure(PixelCatPreferences.ReducedMotion, IsLowActivityState(productState) || app.IsQuiet, didDrag && dragging, isOverdue && !app.IsQuiet ? (phase == ReminderPhase.Sitting ? 1 : 2) : 0, characterNow);
        if (isOverdue) catInteraction = null;
        if (dockSide != 0 && isOverdue && !app.IsQuiet)
        {
            Location = expandedLocation; dockTarget = expandedLocation; dockMoving = false;
            UpdateDockClip(Screen.FromRectangle(new Rectangle(expandedLocation, Size)).WorkingArea);
        }
        if (HasAnimatedPet)
        {
            double now = pixelClock.Elapsed.TotalSeconds;
            pixelMotion.Configure(PixelCatPreferences.ReducedMotion, IsLowActivityState(productState) || app.IsQuiet, now);
            pixelMotion.SetReminder(isOverdue && !app.IsQuiet ? (phase == ReminderPhase.Sitting ? 1 : 2) : 0, now);
        }
        if (overdueChanged || behaviorProfileChanged)
        {
            CancelNormalMotion();
            if (!isOverdue)
            {
                ScheduleNextMotion(DateTime.UtcNow, true);
            }
        }
        statusLabel.Text = isOverdue ? (phase == ReminderPhase.Sitting ? L10n.T("站起来 +") : L10n.T("坐下 +")) + ReminderContext.FormatClock(overdueSeconds) : "";
        statusLabel.ForeColor = isOverdue ? Color.FromArgb(144, 45, 38) : Color.FromArgb(20, 39, 91);
        RenderLayeredWindow();
    }

    private void RenderLayeredWindow()
    {
        if (IsDisposed || !IsHandleCreated || Width <= 0 || Height <= 0 || rendering) return;
        double now = pixelClock.Elapsed.TotalSeconds;
        if (now < renderRetryAfter) return;
        rendering = true;
        try
        {
            // Keep one small surface instead of allocating a native bitmap every tick.
            if (renderBuffer == null || renderBuffer.Size != Size)
            {
                if (renderBuffer != null) { renderBuffer.Dispose(); renderBuffer = null; }
                renderBuffer = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            }
            using (Graphics g = Graphics.FromImage(renderBuffer))
            {
                g.Clear(Color.Transparent);
                DrawCat(g, new Rectangle(0, 0, Width, Height));
            }
            // Only publish a complete frame. A failed draw leaves the desktop's last frame intact.
            UpdateLayeredBitmap(renderBuffer);
            renderRetryAfter = 0;
        }
        catch (OutOfMemoryException ex) { DeferPetRender(now, ex); }
        catch (ExternalException ex) { DeferPetRender(now, ex); }
        finally { rendering = false; }
    }

    private void DeferPetRender(double now, Exception error)
    {
        bool firstFailure = renderRetryAfter == 0;
        renderRetryAfter = now + 5;
        if (!firstFailure) return;
        // Bounded diagnostics, once per failure streak; logging must also tolerate low memory.
        try
        {
            string path = Path.Combine(Program.DataDirectory, "pet-render.log");
            string line = DateTime.UtcNow.ToString("o") + " " + app.CompanionAppearance + " " + Size + " " + error + Environment.NewLine;
            if (File.Exists(path) && new FileInfo(path).Length > 65536) File.WriteAllText(path, line);
            else File.AppendAllText(path, line);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (OutOfMemoryException) { }
    }

    private void UpdateLayeredBitmap(Bitmap bitmap)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            if (screenDc == IntPtr.Zero || memDc == IntPtr.Zero) throw new ExternalException("Cannot create pet presentation DC.", Marshal.GetLastWin32Error());
            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            oldBitmap = SelectObject(memDc, hBitmap);
            if (oldBitmap == IntPtr.Zero || oldBitmap == new IntPtr(-1)) { oldBitmap = IntPtr.Zero; throw new ExternalException("Cannot select pet presentation bitmap.", Marshal.GetLastWin32Error()); }

            var size = new WinSize { cx = bitmap.Width, cy = bitmap.Height };
            var source = new WinPoint { x = 0, y = 0 };
            var top = new WinPoint { x = Left, y = Top };
            var blend = new BlendFunction
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AC_SRC_ALPHA
            };

            bool presented = UpdateLayeredWindow(Handle, screenDc, ref top, ref size, memDc, ref source, 0, ref blend, ULW_ALPHA);
            if (!presented) throw new ExternalException("Cannot present pet frame.", Marshal.GetLastWin32Error());
            if (presented && FramePresented != null) FramePresented(pixelClock.Elapsed.TotalSeconds);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void RobotMouseDown(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (e.Clicks < 2) doubleClickPending = false;
        if (dockSide != 0) { dockUntil = pixelClock.Elapsed.TotalSeconds + 3.5; Location = expandedLocation; dockMoving = false; ClearDockClip(); }
        dragging = true;
        if (petSpeech != null) petSpeech.Hide();
        Capture = true;
        didDrag = false;
        dragMouse = Control.MousePosition;
        dragLocation = Location;
        CancelNormalMotion();
        RenderLayeredWindow();
    }

    private void RobotMouseMove(object sender, MouseEventArgs e)
    {
        if (!dragging || e.Button != MouseButtons.Left)
        {
            if (CustomSelected && !app.IsQuiet) character.LookToward(e.X - Width / 2.0, pixelClock.Elapsed.TotalSeconds);
            if (HasAnimatedPet && pixelMotion.LookToward(e.X - Width / 2.0, pixelClock.Elapsed.TotalSeconds)) RenderLayeredWindow();
            return;
        }
        var current = Control.MousePosition;
        if (!didDrag && (Math.Abs(current.X - dragMouse.X) > 4 || Math.Abs(current.Y - dragMouse.Y) > 4))
        {
            didDrag = true;
            ClearDockClip();
            if (HasAnimatedPet) pixelMotion.SetDragging(true, pixelClock.Elapsed.TotalSeconds);
        }
        if (didDrag) Location = new Point(dragLocation.X + current.X - dragMouse.X, dragLocation.Y + current.Y - dragMouse.Y);
    }

    private void RobotMouseUp(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        bool shouldReact = dragging && !didDrag;
        dragging = false;
        Capture = false;
        if (HasAnimatedPet && didDrag) pixelMotion.SetDragging(false, pixelClock.Elapsed.TotalSeconds);
        if (didDrag)
        {
            CompleteDrag();
            if (CustomSelected) { character.Configure(PixelCatPreferences.ReducedMotion, IsLowActivityState(productState), false, overdue ? (phase == ReminderPhase.Sitting ? 1 : 2) : 0, pixelClock.Elapsed.TotalSeconds); if (!overdue) character.Play("drop", pixelClock.Elapsed.TotalSeconds); }
        }
        if (shouldReact)
        {
            if (!doubleClickPending && e.Clicks < 2) TriggerTouchReaction();
        }
        else if (!overdue)
        {
            ScheduleNextMotion(DateTime.UtcNow, true);
        }
    }

    private bool AdvanceNormalMotion(DateTime nowUtc)
    {
        if (overdue || dragging) return false;

        bool changed = false;
        while (activeMotion != null && nowUtc >= activeMotionEndsUtc)
        {
            activeMotionIndex++;
            if (activeMotionIndex >= activeMotion.Length)
            {
                activeMotion = null;
                currentFrameIndex = FrameRest;
                changed = true;
                ScheduleNextMotion(nowUtc, false);
                break;
            }

            MotionStep step = activeMotion[activeMotionIndex];
            currentFrameIndex = step.FrameIndex;
            activeMotionEndsUtc = activeMotionEndsUtc.AddMilliseconds(step.DurationMilliseconds);
            changed = true;
        }

        if (activeMotion == null && nowUtc >= nextMotionUtc)
        {
            StartRandomMotion(nowUtc);
            changed = true;
        }

        return changed;
    }

    private void StartRandomMotion(DateTime nowUtc)
    {
        int[] weighted =
        {
            BehaviorBlink, BehaviorBlink, BehaviorBlink, BehaviorBlink,
            BehaviorDoubleBlink,
            BehaviorEar, BehaviorEar,
            BehaviorTail,
            BehaviorPaw
        };
        int[] available = new int[weighted.Length];
        int availableCount = 0;

        for (int i = 0; i < weighted.Length; i++)
        {
            int behavior = weighted[i];
            if (behavior == lastBehavior) continue;
            if (!IsBehaviorAvailable(behavior, nowUtc)) continue;
            available[availableCount++] = behavior;
        }

        int selected = availableCount > 0
            ? available[random.Next(availableCount)]
            : BehaviorBlink;
        lastBehavior = selected;
        SetBehaviorCooldown(selected, nowUtc);

        if (selected == BehaviorBlink)
        {
            StartMotion(new[]
            {
                new MotionStep(FrameBlink, 110),
                new MotionStep(FrameRest, 90)
            }, nowUtc);
        }
        else if (selected == BehaviorDoubleBlink)
        {
            StartMotion(new[]
            {
                new MotionStep(FrameBlink, 95),
                new MotionStep(FrameRest, 105),
                new MotionStep(FrameBlink, 90),
                new MotionStep(FrameRest, 110)
            }, nowUtc);
        }
        else if (selected == BehaviorEar)
        {
            StartMotion(new[]
            {
                new MotionStep(FrameEar, 150),
                new MotionStep(FrameRest, 85),
                new MotionStep(FrameEar, 110),
                new MotionStep(FrameRest, 150)
            }, nowUtc);
        }
        else if (selected == BehaviorTail)
        {
            StartMotion(new[]
            {
                new MotionStep(FrameTail, 480),
                new MotionStep(FrameRest, 170)
            }, nowUtc);
        }
        else
        {
            StartMotion(new[]
            {
                new MotionStep(FramePaw, 560),
                new MotionStep(FrameRest, 190)
            }, nowUtc);
        }
    }

    private bool IsBehaviorAvailable(int behavior, DateTime nowUtc)
    {
        if (behavior == BehaviorDoubleBlink) return nowUtc >= doubleBlinkAvailableUtc;
        if (behavior == BehaviorEar) return nowUtc >= earAvailableUtc;
        if (behavior == BehaviorTail) return nowUtc >= tailAvailableUtc;
        if (behavior == BehaviorPaw) return nowUtc >= pawAvailableUtc;
        return true;
    }

    private void SetBehaviorCooldown(int behavior, DateTime nowUtc)
    {
        if (behavior == BehaviorDoubleBlink) doubleBlinkAvailableUtc = nowUtc.AddSeconds(7);
        else if (behavior == BehaviorEar) earAvailableUtc = nowUtc.AddSeconds(9);
        else if (behavior == BehaviorTail) tailAvailableUtc = nowUtc.AddSeconds(10);
        else if (behavior == BehaviorPaw) pawAvailableUtc = nowUtc.AddSeconds(12);
    }

    private void StartMotion(MotionStep[] steps, DateTime nowUtc)
    {
        if (steps == null || steps.Length == 0) return;
        activeMotion = steps;
        activeMotionIndex = 0;
        currentFrameIndex = steps[0].FrameIndex;
        activeMotionEndsUtc = nowUtc.AddMilliseconds(steps[0].DurationMilliseconds);
    }

    private void TriggerTouchReaction()
    {
        if (overdue || dragging || app.IsQuiet) return;
        dockUntil = pixelClock.Elapsed.TotalSeconds + 3;
        Say("pet");
        if (CustomSelected) { character.Play("pet", pixelClock.Elapsed.TotalSeconds); RenderLayeredWindow(); return; }
        if (HasAnimatedPet)
        {
            if (DogSelected) referenceDog.Interact(DogInteraction.Pet, pixelClock.Elapsed.TotalSeconds);
            pixelMotion.TouchAt(pixelClock.Elapsed.TotalSeconds);
            RenderLayeredWindow();
            return;
        }
        StartMotion(new[]
        {
            new MotionStep(FrameTouch, 720),
            new MotionStep(FrameRest, 180)
        }, DateTime.UtcNow);
        RenderLayeredWindow();
    }

    private void TriggerDogInteraction(DogInteraction value)
    {
        if (!DogSelected || overdue || dragging || app.IsQuiet) return;
        referenceDog.Interact(value, pixelClock.Elapsed.TotalSeconds);
        RenderLayeredWindow();
    }

    public void Interact(string action)
    {
        if (overdue || dragging || app.IsQuiet || !Visible || app.CompanionUserHidden) return;
        double now = pixelClock.Elapsed.TotalSeconds; dockUntil = now + 4;
        if (action == "pet") { TriggerTouchReaction(); return; }
        Say(action);
        if (CustomSelected) character.Play(action, now);
        else if (DogSelected) TriggerDogInteraction(action == "feed" ? DogInteraction.Treat : DogInteraction.Play);
        else
        {
            if (catInteraction != action || now - catInteractionStarted > 2.5) { catInteractionStarted = now; pixelMotion.Preview(action == "feed" ? PixelCatMotion.Action.Touch : PixelCatMotion.Action.Greet, now); }
            catInteraction = action;
        }
        RenderLayeredWindow();
    }

    public void ConfirmReaction()
    {
        if (!Visible || app.IsQuiet) return;
        double now = pixelClock.Elapsed.TotalSeconds; dockUntil = now + 1.5;
        Say("confirm");
        if (CustomSelected) character.Play("confirm", now);
        else if (DogSelected) referenceDog.Interact(DogInteraction.Greeting, now);
        else pixelMotion.Preview(PixelCatMotion.Action.Greet, now);
        RenderLayeredWindow();
    }

    private void Say(string action)
    {
        if (!Visible || app.IsQuiet || app.CompanionUserHidden || overdue) return;
        PetDefinition definition = app.Pets.Find(app.CompanionAppearance);
        string text = null; string[] lines;
        if (definition != null && definition.lines != null && (definition.lines.TryGetValue(action + (L10n.English ? "-en" : ""), out lines) || definition.lines.TryGetValue(action, out lines)) && lines.Length > 0) text = lines[random.Next(lines.Length)];
        if (text == null)
        {
            if (action == "confirm") text = L10n.T("换个姿势，舒服一点。");
            else if (DogSelected) text = L10n.T(action == "pet" ? "好开心！再陪我一会儿。" : action == "feed" ? "是给我的零食吗？" : "一起玩！");
            else text = L10n.T(action == "pet" ? "呼噜……再摸一下。" : action == "feed" ? "小鱼收下啦！" : "球球，别跑！");
        }
        if (petSpeech == null) petSpeech = new PetSpeechForm();
        petSpeech.Say(text, Bounds);
    }

    private void CancelNormalMotion()
    {
        activeMotion = null;
        activeMotionIndex = 0;
        currentFrameIndex = FrameRest;
        nextMotionUtc = DateTime.MaxValue;
    }

    private void ScheduleNextMotion(DateTime nowUtc, bool initial)
    {
        double minimumSeconds;
        double spreadSeconds;
        if (IsLowActivityState(productState))
        {
            minimumSeconds = initial ? 4.5 : 6.0;
            spreadSeconds = initial ? 3.5 : 6.0;
        }
        else if (initial)
        {
            minimumSeconds = 1.4;
            spreadSeconds = 2.2;
        }
        else if (lastBehavior == BehaviorBlink || lastBehavior == BehaviorDoubleBlink)
        {
            minimumSeconds = 1.3;
            spreadSeconds = 3.0;
        }
        else
        {
            minimumSeconds = 2.5;
            spreadSeconds = 3.4;
        }

        nextMotionUtc = nowUtc.AddSeconds(minimumSeconds + random.NextDouble() * spreadSeconds);
    }

    private static bool IsLowActivityState(ReminderProductState state)
    {
        return state == ReminderProductState.Snoozed
            || state == ReminderProductState.Paused
            || state == ReminderProductState.OutOfSchedule;
    }

    private static Image[] LoadPetFrames()
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string frameDir = Path.Combine(baseDir, "Assets", "cat_pet");
        string[] names =
        {
            "cat_rest.png",
            "cat_blink.png",
            "cat_ear.png",
            "cat_tail.png",
            "cat_paw.png",
            "cat_touch.png",
            "cat_stand_reminder.png",
            "cat_sit_reminder.png"
        };
        var frames = new Image[names.Length];

        for (int i = 0; i < names.Length; i++)
        {
            string path = Path.Combine(frameDir, names[i]);
            if (!File.Exists(path))
            {
                for (int j = 0; j < frames.Length; j++)
                {
                    if (frames[j] != null) frames[j].Dispose();
                }
                return null;
            }

            using (var loaded = Image.FromFile(path))
            {
                frames[i] = new Bitmap(loaded);
            }
        }

        return frames;
    }

    private void DisposePetFrames()
    {
        if (petFrames == null) return;
        for (int i = 0; i < petFrames.Length; i++)
        {
            if (petFrames[i] != null) petFrames[i].Dispose();
        }
    }

    private void DrawSpriteCat(Graphics g, Rectangle bounds)
    {
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.CompositingQuality = CompositingQuality.HighQuality;

        int frameIndex = overdue
            ? (phase == ReminderPhase.Sitting ? FrameStandReminder : FrameSitReminder)
            : currentFrameIndex;
        Image frame = petFrames[frameIndex];

        float scale = 1f;
        float yOffset = 0f;
        float rotate = 0f;
        if (overdue)
        {
            float pulse = (float)Math.Sin(animationTick * 0.12f);
            if (phase == ReminderPhase.Sitting)
            {
                scale = 1f + Math.Abs(pulse) * 0.025f;
                yOffset = -1.2f - Math.Abs(pulse) * 1.6f;
                rotate = pulse * 1.4f;
            }
            else
            {
                scale = 1f + Math.Abs(pulse) * 0.012f;
                yOffset = -0.4f - Math.Abs(pulse) * 0.8f;
                rotate = pulse * 0.6f;
            }
        }

        int availableWidth = bounds.Width - 20;
        int availableHeight = bounds.Height - (overdue ? 11 : 6);
        double aspect = frame.Width / (double)frame.Height;
        int targetWidth = availableWidth;
        int targetHeight = (int)Math.Round(targetWidth / aspect);
        if (targetHeight > availableHeight)
        {
            targetHeight = availableHeight;
            targetWidth = (int)Math.Round(targetHeight * aspect);
        }

        targetWidth = Math.Max(1, (int)Math.Round(targetWidth * scale));
        targetHeight = Math.Max(1, (int)Math.Round(targetHeight * scale));
        int x = bounds.Left + (bounds.Width - targetWidth) / 2;
        int y = bounds.Bottom - targetHeight - 2 + (int)Math.Round(yOffset);
        var dest = new Rectangle(x, y, targetWidth, targetHeight);

        var state = g.Save();
        g.TranslateTransform(dest.Left + dest.Width / 2f, dest.Top + dest.Height * 0.68f);
        g.RotateTransform(rotate);
        g.TranslateTransform(-(dest.Left + dest.Width / 2f), -(dest.Top + dest.Height * 0.68f));
        g.DrawImage(frame, dest);
        g.Restore(state);
    }

    private void DrawCat(Graphics g, Rectangle bounds)
    {
        if (CustomSelected) { character.Draw(g, bounds, pixelClock.Elapsed.TotalSeconds); return; }
        if (DogSelected)
        {
            referenceDog.DrawLive(g, bounds, pixelClock.Elapsed.TotalSeconds, pixelMotion.CurrentAction,
                PixelCatPreferences.ReducedMotion, dragging, IsLowActivityState(productState) || app.IsQuiet, overdue && !app.IsQuiet, pixelMotion.ActionSequence,
                overdue && !app.IsQuiet ? (phase == ReminderPhase.Sitting ? 1 : 2) : 0);
            return;
        }
        if (pixelCat != null)
        {
            var state = g.Save();
            float catScale = Math.Min(bounds.Width / 128f, bounds.Height / 100f);
            g.TranslateTransform(bounds.Left + (bounds.Width - 128 * catScale) / 2, bounds.Top + (bounds.Height - 100 * catScale) / 2);
            g.ScaleTransform(catScale, catScale);
            pixelCat.Draw(g, new Rectangle(0, 0, 128, 100), pixelMotion.Frame, 1);
            if (catInteraction != null)
            {
                double age = pixelClock.Elapsed.TotalSeconds - catInteractionStarted;
                if (age >= 2.5 || overdue) catInteraction = null;
                else PetProps.DrawCat(g, catInteraction, age, PixelCatPreferences.ReducedMotion);
            }
            g.Restore(state);
            return;
        }
        if (petFrames != null)
        {
            DrawSpriteCat(g, bounds);
            return;
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float fallbackScale = Math.Min(bounds.Width / 320f, bounds.Height / 250f);
        g.ScaleTransform(fallbackScale, fallbackScale);
        float pulse = overdue ? (float)Math.Sin(animationTick * 0.12) : 0f;
        float walk = phase == ReminderPhase.Standing && !overdue ? (float)Math.Sin(animationTick * 0.10) : 0f;
        float baseScale = 1.0f;
        float scale = overdue ? (float)(baseScale + Math.Min(overdueSeconds / 900.0, 1.0) * 0.28 + pulse * 0.03) : baseScale;

        g.TranslateTransform(160f, 82 + (overdue ? pulse * 2f : walk * 2f));
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(-75, -92);

        var outline = new Pen(Color.FromArgb(7, 8, 10), 3);
        var cat = new SolidBrush(Color.FromArgb(14, 15, 17));
        var catLight = new SolidBrush(Color.FromArgb(26, 27, 30));
        var white = new SolidBrush(Color.FromArgb(250, 250, 242));
        var yellow = new SolidBrush(Color.FromArgb(245, 204, 52));
        var red = new SolidBrush(Color.FromArgb(218, 50, 45));
        var innerEar = new SolidBrush(Color.FromArgb(245, 78, 67));
        var line = new Pen(Color.FromArgb(245, 245, 235), 2);

        float tailLift = overdue ? 8f * (float)Math.Sin(animationTick * 0.14) : 5f * (float)Math.Sin(animationTick * 0.055);
        DrawTail(g, cat, outline, 106, 110, tailLift);

        g.FillEllipse(cat, 39, 63, 72, 83);
        g.DrawEllipse(outline, 39, 63, 72, 83);

        float armWave = overdue ? 20f * (float)Math.Sin(animationTick * 0.16) : 0f;
        if (overdue && phase == ReminderPhase.Sitting)
        {
            DrawCatArm(g, cat, outline, 32, 80, 20, 50, -42 - armWave);
            DrawCatArm(g, cat, outline, 100, 80, 20, 50, 42 + armWave);
            DrawMotionLine(g, 23, 59, -18);
            DrawMotionLine(g, 124, 59, 18);
        }
        else if (overdue && phase == ReminderPhase.Standing)
        {
            DrawCatArm(g, cat, outline, 31, 70, 19, 58, -68 - armWave * 0.25f);
            DrawCatArm(g, cat, outline, 101, 70, 19, 58, 68 + armWave * 0.25f);
            DrawMotionLine(g, 26, 52, -22);
            DrawMotionLine(g, 122, 52, 22);
        }
        else
        {
            DrawCatArm(g, cat, outline, 29, 86, 18, 47, -10 + walk * 5);
            DrawCatArm(g, cat, outline, 103, 86, 18, 47, 10 - walk * 5);
        }

        DrawCatFoot(g, cat, outline, 46, 133, -walk * 5);
        DrawCatFoot(g, cat, outline, 79, 133, walk * 5);

        Point[] leftEar = { new Point(40, 33), new Point(49, 10), new Point(64, 35) };
        Point[] rightEar = { new Point(87, 35), new Point(102, 10), new Point(111, 33) };
        g.FillPolygon(cat, leftEar);
        g.FillPolygon(cat, rightEar);
        g.DrawPolygon(outline, leftEar);
        g.DrawPolygon(outline, rightEar);
        g.FillPolygon(innerEar, new Point[] { new Point(47, 29), new Point(51, 18), new Point(58, 31) });
        g.FillPolygon(innerEar, new Point[] { new Point(92, 31), new Point(100, 18), new Point(104, 29) });

        g.FillEllipse(cat, 31, 23, 88, 66);
        g.DrawEllipse(outline, 31, 23, 88, 66);
        g.FillEllipse(catLight, 40, 26, 25, 14);

        DrawCatFace(g, overdue, phase, animationTick, yellow, white, line);

        g.FillRectangle(red, 43, 81, 64, 5);
        g.FillEllipse(red, 41, 78, 10, 10);
        g.FillEllipse(red, 99, 78, 10, 10);
        g.FillEllipse(yellow, 69, 86, 13, 13);
        g.DrawEllipse(new Pen(Color.FromArgb(136, 91, 20), 1), 69, 86, 13, 13);
        g.DrawLine(new Pen(Color.FromArgb(136, 91, 20), 1), 75, 90, 75, 96);

        g.ResetTransform();
    }

    private static void DrawCatFace(Graphics g, bool overdue, ReminderPhase phase, int tick, Brush yellow, Brush white, Pen whisker)
    {
        bool blink = !overdue && tick % 145 < 5;
        var blackPen = new Pen(Color.FromArgb(8, 8, 8), 2);
        if (blink)
        {
            g.DrawLine(new Pen(Color.FromArgb(244, 198, 42), 3), 51, 53, 63, 54);
            g.DrawLine(new Pen(Color.FromArgb(244, 198, 42), 3), 88, 54, 100, 53);
        }
        else
        {
            g.FillEllipse(yellow, 50, 48, 15, 10);
            g.FillEllipse(yellow, 87, 48, 15, 10);
            g.FillEllipse(Brushes.Black, 56, 48, 5, 9);
            g.FillEllipse(Brushes.Black, 93, 48, 5, 9);
        }

        Point[] muzzle = { new Point(65, 61), new Point(86, 61), new Point(76, 79) };
        g.FillPolygon(white, muzzle);
        g.DrawPolygon(blackPen, muzzle);
        g.FillEllipse(Brushes.OrangeRed, 72, 58, 7, 5);

        if (overdue && phase == ReminderPhase.Standing)
        {
            g.FillEllipse(Brushes.White, 68, 64, 16, 22);
            g.FillEllipse(Brushes.Black, 72, 67, 8, 15);
        }
        else if (overdue)
        {
            g.DrawLine(blackPen, 69, 70, 76, 74);
            g.DrawLine(blackPen, 83, 70, 76, 74);
        }
        else
        {
            g.DrawArc(blackPen, 68, 64, 16, 10, 20, 140);
        }

        g.DrawLine(whisker, 43, 61, 23, 56);
        g.DrawLine(whisker, 43, 66, 22, 66);
        g.DrawLine(whisker, 107, 61, 127, 56);
        g.DrawLine(whisker, 107, 66, 128, 66);
    }

    private static void DrawTail(Graphics g, Brush brush, Pen outline, int x, int y, float lift)
    {
        var tailPath = new GraphicsPath();
        tailPath.AddBezier(x, y + 26, x + 40, y + 24, x + 38, y - 30 - lift, x + 15, y - 16 - lift);
        var tailPen = new Pen(((SolidBrush)brush).Color, 15);
        tailPen.StartCap = LineCap.Round;
        tailPen.EndCap = LineCap.Round;
        var tailOutline = new Pen(outline.Color, 19);
        tailOutline.StartCap = LineCap.Round;
        tailOutline.EndCap = LineCap.Round;
        g.DrawPath(tailOutline, tailPath);
        g.DrawPath(tailPen, tailPath);
    }

    private static void DrawCatArm(Graphics g, Brush brush, Pen outline, int x, int y, int w, int h, float angle)
    {
        DrawLimb(g, brush, outline, x, y, w, h, angle);
    }

    private static void DrawCatFoot(Graphics g, Brush brush, Pen outline, int x, int y, float angle)
    {
        var state = g.Save();
        g.TranslateTransform(x + 11, y + 7);
        g.RotateTransform(angle);
        DrawRoundRect(g, brush, outline, new Rectangle(-11, -7, 23, 18), 8);
        g.Restore(state);
    }

    private static void DrawMotionLine(Graphics g, int x, int y, float angle)
    {
        var state = g.Save();
        g.TranslateTransform(x, y);
        g.RotateTransform(angle);
        var pen = new Pen(Color.FromArgb(85, 60, 60, 60), 2);
        g.DrawArc(pen, -8, -8, 18, 28, 210, 80);
        g.DrawArc(pen, -15, -13, 28, 39, 210, 80);
        g.Restore(state);
    }

    private static void DrawRoundRect(Graphics g, Brush brush, Pen pen, Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int diameter = radius * 2;
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        g.FillPath(brush, path);
        if (pen != null) g.DrawPath(pen, path);
    }

    private static void DrawLimb(Graphics g, Brush brush, Pen pen, int x, int y, int w, int h, float angle)
    {
        var state = g.Save();
        g.TranslateTransform(x + w / 2f, y + 4);
        g.RotateTransform(angle);
        DrawRoundRect(g, brush, pen, new Rectangle(-w / 2, 0, w, h), 11);
        g.Restore(state);
    }
}
