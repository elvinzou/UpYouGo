using System;

// Optional host capability. The reminder core has no dependency on Windows events.
internal interface ISessionAvailability : IDisposable
{
    bool IsUnavailable { get; }
    int LongAbsenceMinutes { get; set; }
    event Action<AvailabilityChange> Changed;
    void Start(Action<Action> dispatch);
}

internal sealed class AvailabilityChange
{
    public bool Unavailable { get; set; }
    public bool LongAbsence { get; set; }
    public DateTime Since { get; set; }
    public DateTime At { get; set; }
}
