using System;
using Microsoft.Win32;

// Windows-only optional module: omit this file and pass null to ReminderContext on another host.
internal sealed class WindowsSessionAvailability : ISessionAvailability
{
    private bool locked, sleeping, subscribed;
    private DateTime since;
    private Action<Action> dispatch;
    public bool IsUnavailable { get { return locked || sleeping; } }
    public int LongAbsenceMinutes { get; set; }
    public event Action<AvailabilityChange> Changed;
    public WindowsSessionAvailability() { LongAbsenceMinutes = 5; }
    public void Start(Action<Action> dispatcher)
    {
        if (subscribed) return;
        dispatch = dispatcher;
        SystemEvents.SessionSwitch += SessionChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        subscribed = true;
    }
    internal void Update(bool power, bool suspended, DateTime now)
    {
        bool previous = IsUnavailable;
        if (power) sleeping = suspended; else locked = suspended;
        if (previous == IsUnavailable) return;
        if (IsUnavailable) since = now;
        var change = new AvailabilityChange { Unavailable = IsUnavailable, Since = since, At = now,
            LongAbsence = !IsUnavailable && now - since >= TimeSpan.FromMinutes(LongAbsenceMinutes) };
        if (Changed != null) Changed(change);
    }
    private void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionLogoff)
            Dispatch(false, true);
        else if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.SessionLogon)
            Dispatch(false, false);
    }
    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Dispatch(true, true);
        else if (e.Mode == PowerModes.Resume) Dispatch(true, false);
    }
    private void Dispatch(bool power, bool suspended)
    {
        DateTime now = DateTime.Now;
        if (dispatch != null) dispatch(() => { if (subscribed) Update(power, suspended, now); });
    }
    public void Dispose()
    {
        if (!subscribed) return;
        subscribed = false;
        SystemEvents.SessionSwitch -= SessionChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        dispatch = null;
    }
}
