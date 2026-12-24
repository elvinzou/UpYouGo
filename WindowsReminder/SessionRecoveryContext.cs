using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

internal sealed partial class ReminderContext
{
    private SessionStore sessionStore;
    private int restoredDurationSeconds;
    private bool sessionInitialized, reminderRecorded, sessionErrorNotified;
    private DateTime sessionSavedAtUtc;
    private SavedSession demoSession, outsideSession;
    private DateTime? unavailableSince;
    private string sessionNotice;
    public string SessionNotice { get { return sessionNotice; } }

    private string ScheduleIdentity()
    {
        return string.Join("|", new[] { sittingSeconds.ToString(), standingSeconds.ToString(), workStartMinutes.ToString(),
            workEndMinutes.ToString(), workDayMask.ToString(), lunchEnabled.ToString(), lunchStartMinutes.ToString(),
            lunchEndMinutes.ToString(), calendar.Enabled.ToString(), calendar.OverrideDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), calendar.OverrideMode.ToString() });
    }

    private bool RestoreSession()
    {
        sessionStore = new SessionStore(Path.GetDirectoryName(settingsPath));
        SavedSession saved = sessionStore.Load();
        sessionNotice = sessionStore.LoadWarning;
        if (saved == null) return false;
        DateTime now = DateTime.Now, utc = DateTime.UtcNow;
        SessionRecovery decision = SessionRecoveryPolicy.Decide(saved, utc, now, awayThresholdMinutes,
            ScheduleIdentity(), IsInWorkSchedule, lunchEnabled, lunchEndMinutes, sessionStore.UsedBackup);
        phase = saved.Phase == "standing" ? ReminderPhase.Standing : ReminderPhase.Sitting;
        hasStarted = true;
        restoredDurationSeconds = saved.DurationSeconds;
        returnPending = decision == SessionRecovery.Pending;
        sessionClock.Restore(saved.ElapsedSeconds, decision == SessionRecovery.Running, now);
        pausedSnoozeSeconds = saved.SnoozeSeconds;
        if (sessionClock.Running && pausedSnoozeSeconds > 0)
        { snoozedUntil = now.AddSeconds(pausedSnoozeSeconds); pausedSnoozeSeconds = 0; }
        if (!string.IsNullOrEmpty(saved.QuietUntilUtc)) quiet.Restore(SavedSession.Parse(saved.QuietUntilUtc), utc);
        reminderRecorded = saved.ReminderRecorded;
        lastScheduleActive = IsInWorkSchedule(now);
        statistics.ResetClock(now);
        insights.BreakContinuity();
        if (returnPending && sessionNotice == null) sessionNotice = "已保留上次计时。继续上次，或重新开始一轮久坐。";
        return true;
    }

    private SavedSession CaptureSession(DateTime now, DateTime utc)
    {
        if (!hasStarted) return null;
        return new SavedSession {
            Version = 1, Phase = phase == ReminderPhase.Standing ? "standing" : "sitting",
            Mode = returnPending ? "pending" : (IsRunning || resumeAfterAway ? "running" : "paused"),
            ElapsedSeconds = sessionClock.Elapsed(now), DurationSeconds = CurrentDurationSeconds,
            SnoozeSeconds = snoozedUntil.HasValue ? Math.Max(0, (snoozedUntil.Value - now).TotalSeconds) : pausedSnoozeSeconds,
            SavedUtc = SavedSession.Stamp(unavailableSince.HasValue ? unavailableSince.Value.ToUniversalTime() : utc),
            SavedLocal = SavedSession.Stamp(DateTime.SpecifyKind(unavailableSince ?? now, DateTimeKind.Unspecified)), Schedule = ScheduleIdentity(),
            QuietUntilUtc = quiet.UntilUtc.HasValue ? SavedSession.Stamp(quiet.UntilUtc.Value) : null,
            ReminderRecorded = reminderRecorded
        };
    }

    // The timer calls this every second, commands force it immediately. UI previews never persist.
    internal bool SaveSession(bool force)
    {
        if (!sessionInitialized || sessionStore == null) return true;
        if (!DesktopUpdates.SessionWritesAllowed) return false;
        DateTime utc = DateTime.UtcNow;
        if (!force && utc >= sessionSavedAtUtc && (utc - sessionSavedAtUtc).TotalSeconds < 15) return true;
        SavedSession saved = demoBypassesSchedule ? demoSession : outsideSession ?? CaptureSession(DateTime.Now, utc);
        if (saved == null) return true;
        if (!demoBypassesSchedule && outsideSession != null)
        {
            saved.QuietUntilUtc = quiet.UntilUtc.HasValue ? SavedSession.Stamp(quiet.UntilUtc.Value) : null;
            saved.Schedule = ScheduleIdentity();
        }
        bool success = sessionStore.Save(saved);
        if (success) { sessionSavedAtUtc = utc; sessionErrorNotified = false; }
        else if (!sessionErrorNotified)
        {
            sessionErrorNotified = true;
            NotifySession("计时进度暂未保存，将自动重试。请检查数据目录是否可写。");
        }
        return success;
    }

    private void NotifySession(string message)
    {
        if (trayIcon == null) return;
        DesktopUpdates.ClearNotification();
        trayIcon.ShowBalloonTip(6000, L10n.T("起身啦 · 计时恢复"), L10n.T(message), ToolTipIcon.Info);
    }

    private void NewSessionPhase()
    {
        restoredDurationSeconds = 0; reminderRecorded = false; demoSession = null; outsideSession = null;
        sessionNotice = null; unavailableSince = null;
    }

    internal bool FlushForExit()
    {
        RecordStatistics(); statistics.Save(); if (insights != null) insights.Save();
        return SaveSession(true) && !statistics.HasUnsavedChanges && (insights == null || !insights.HasUnsavedChanges);
    }

    internal void SaveBeforeSystemShutdown()
    {
        RecordStatistics(); statistics.Save(); if (insights != null) insights.Save();
        SaveSession(true);
    }
}
