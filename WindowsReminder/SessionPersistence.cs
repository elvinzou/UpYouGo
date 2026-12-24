using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

// A process checkpoint, not portable user data. All durations exclude process downtime.
internal sealed class SavedSession
{
    public int Version { get; set; }
    public string Phase { get; set; }
    public string Mode { get; set; }
    public double ElapsedSeconds { get; set; }
    public int DurationSeconds { get; set; }
    public double SnoozeSeconds { get; set; }
    public string SavedUtc { get; set; }
    public string SavedLocal { get; set; }
    public string QuietUntilUtc { get; set; }
    public string Schedule { get; set; }
    public bool ReminderRecorded { get; set; }

    internal static string Stamp(DateTime time) { return time.ToString("O", CultureInfo.InvariantCulture); }
    internal static DateTime Parse(string value)
    {
        DateTime result;
        if (!DateTime.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out result))
            throw new InvalidDataException("Invalid session timestamp.");
        return result;
    }
    internal void Validate()
    {
        if (Version != 1 || (Phase != "sitting" && Phase != "standing") ||
            (Mode != "running" && Mode != "paused" && Mode != "pending") ||
            (DurationSeconds < 1 || DurationSeconds > 86400) || !Finite(ElapsedSeconds, 366 * 86400.0) || !Finite(SnoozeSeconds, 600) ||
            string.IsNullOrEmpty(Schedule) || Schedule.Length > 1024)
            throw new InvalidDataException("Invalid or unsupported session format.");
        if (Parse(SavedUtc).Kind != DateTimeKind.Utc) throw new InvalidDataException("UTC timestamp required.");
        Parse(SavedLocal);
        if (!string.IsNullOrEmpty(QuietUntilUtc) && Parse(QuietUntilUtc).Kind != DateTimeKind.Utc)
            throw new InvalidDataException("UTC quiet deadline required.");
    }
    private static bool Finite(double value, double max) { return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0 && value <= max; }
}

internal enum SessionRecovery { Running, Paused, Pending }

internal static class SessionRecoveryPolicy
{
    internal static SessionRecovery Decide(SavedSession saved, DateTime utcNow, DateTime localNow,
        int thresholdMinutes, string schedule, Func<DateTime, bool> inSchedule, bool lunchEnabled,
        int lunchEndMinutes, bool fromBackup)
    {
        saved.Validate();
        if (fromBackup) return SessionRecovery.Pending;
        if (saved.Mode == "paused") return SessionRecovery.Paused;
        if (saved.Mode == "pending") return SessionRecovery.Pending;
        DateTime beforeUtc = SavedSession.Parse(saved.SavedUtc), before = SavedSession.Parse(saved.SavedLocal);
        TimeSpan gap = utcNow - beforeUtc;
        bool sameClock = Math.Abs(((localNow - before) - gap).TotalSeconds) < 2;
        bool samePeriod = before.Date == localNow.Date && saved.Schedule == schedule && sameClock &&
            inSchedule(before) && inSchedule(localNow) &&
            !(lunchEnabled && before < localNow.Date.AddMinutes(lunchEndMinutes) && localNow >= localNow.Date.AddMinutes(lunchEndMinutes));
        return gap >= TimeSpan.Zero && gap < TimeSpan.FromMinutes(thresholdMinutes) && samePeriod
            ? SessionRecovery.Running : SessionRecovery.Pending;
    }
}

internal sealed class SessionStore
{
    internal readonly string Path;
    private bool preservePrimary, preserveBackup;
    internal bool UsedBackup { get; private set; }
    internal string LoadWarning { get; private set; }
    internal string Error { get; private set; }
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16384 };

    internal SessionStore(string directory) { Path = System.IO.Path.Combine(directory, "session-state.json"); }
    internal SavedSession Load()
    {
        UsedBackup = false; LoadWarning = null;
        if (!File.Exists(Path) && !File.Exists(Path + ".bak")) return null;
        try { return Read(Path); }
        catch { preservePrimary = File.Exists(Path); }
        try
        {
            SavedSession saved = Read(Path + ".bak");
            UsedBackup = true;
            LoadWarning = "已找到上一次保存的计时，请确认继续或重新开始。";
            return saved;
        }
        catch
        {
            preserveBackup = File.Exists(Path + ".bak");
            LoadWarning = "上次计时无法恢复，原文件已保留。可重新开始计时。";
            return null;
        }
    }
    private SavedSession Read(string file)
    {
        if (new FileInfo(file).Length > 16384) throw new InvalidDataException("Session file too large.");
        string text = File.ReadAllText(file);
        var fields = json.Deserialize<System.Collections.Generic.Dictionary<string, object>>(text);
        foreach (string key in new[] { "Version", "Phase", "Mode", "DurationSeconds", "ElapsedSeconds", "SnoozeSeconds", "SavedUtc", "SavedLocal", "Schedule", "ReminderRecorded" })
            if (fields == null || !fields.ContainsKey(key)) throw new InvalidDataException("Missing session field.");
        SavedSession saved = json.Deserialize<SavedSession>(text);
        if (saved == null) throw new InvalidDataException("Empty session.");
        saved.Validate(); return saved;
    }
    internal bool Save(SavedSession saved)
    {
        string temporary = Path + ".tmp";
        try
        {
            saved.Validate();
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            Preserve(Path, ref preservePrimary);
            Preserve(Path + ".bak", ref preserveBackup);
            byte[] bytes = Encoding.UTF8.GetBytes(json.Serialize(saved));
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
            if (File.Exists(Path)) File.Replace(temporary, Path, Path + ".bak");
            else File.Move(temporary, Path);
            Error = null; return true;
        }
        catch (Exception ex) { Error = ex.Message; return false; }
        finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
    }
    private static void Preserve(string file, ref bool preserve)
    {
        if (!preserve) return;
        if (File.Exists(file)) File.Move(file, file + ".unreadable-" + Guid.NewGuid().ToString("N"));
        preserve = false;
    }
}
