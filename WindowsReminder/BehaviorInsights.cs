using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

internal sealed class BehaviorSummary
{
    public int StandCount, ReminderCount, ResponseCount, SnoozeCount;
    public double LongestSittingSeconds, ResponseSeconds;
    public readonly int[] SnoozesByHour = new int[24];
}

// Local event/interval journal, independent of desktop APIs and UI frameworks.
internal sealed class BehaviorInsights
{
    private sealed class Entry
    {
        public string Kind;
        public DateTime From, To;
        public double Value;
    }
    private readonly string path;
    private readonly List<Entry> entries = new List<Entry>();
    private Entry currentSitting;
    private DateTime? deliveredAt;
    private bool deliveredStanding;
    private bool dirty, unreadable;
    private DateTime saved;
    public DateTime StartedAt { get; private set; }
    public string Error { get; private set; }

    public BehaviorInsights(string path, DateTime now)
    {
        this.path = path; saved = now; StartedAt = now; Error = "";
        if (!File.Exists(path) && !File.Exists(path + ".bak")) { dirty = true; Save(); return; }
        try { Load(path); }
        catch
        {
            try { Load(path + ".bak"); Error = "行为记录已从备份恢复。"; }
            catch { entries.Clear(); unreadable = true; Error = "行为记录读取失败，原文件已保留。"; }
        }
    }

    private void Load(string file)
    {
        string[] lines = File.ReadAllLines(file);
        DateTime started;
        if (lines.Length == 0 || !lines[0].StartsWith("v1,") || !DateTime.TryParseExact(lines[0].Substring(3), "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out started))
            throw new IOException("Invalid journal header");
        var parsed = new List<Entry>();
        foreach (string line in lines.Skip(1))
        {
            string[] p = line.Split(','); DateTime from, to; double value;
            if (p.Length != 4 || !new[] { "sitting", "stood", "reminder", "snooze" }.Contains(p[0]) ||
                !DateTime.TryParseExact(p[1], "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out from) ||
                !DateTime.TryParseExact(p[2], "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out to) ||
                !double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                double.IsNaN(value) || double.IsInfinity(value) || value < -1 || to < from)
                throw new IOException("Invalid journal record");
            parsed.Add(new Entry { Kind = p[0], From = from, To = to, Value = value });
        }
        entries.Clear(); entries.AddRange(parsed); StartedAt = started;
    }

    public void AddInterval(DateTime from, DateTime to, bool standing)
    {
        if (standing || to <= from) { currentSitting = null; return; }
        if (currentSitting == null || currentSitting.To != from)
        {
            currentSitting = new Entry { Kind = "sitting", From = from, To = to };
            entries.Add(currentSitting);
        }
        else currentSitting.To = to;
        dirty = true;
    }

    public void BreakContinuity() { currentSitting = null; deliveredAt = null; }

    public void ReminderDelivered(DateTime now, bool standing)
    {
        if (deliveredAt.HasValue && deliveredStanding == standing) return;
        deliveredAt = now; deliveredStanding = standing;
        Add("reminder", now, standing ? 1 : 0);
    }

    public void ConfirmStanding(DateTime now)
    {
        double response = deliveredAt.HasValue && !deliveredStanding && now >= deliveredAt.Value ? (now - deliveredAt.Value).TotalSeconds : -1;
        Add("stood", now, response);
        BreakContinuity();
    }

    public void Snooze(DateTime now) { Add("snooze", now, 0); }

    private void Add(string kind, DateTime now, double value)
    {
        entries.Add(new Entry { Kind = kind, From = now, To = now, Value = value });
        dirty = true; Save();
    }

    public BehaviorSummary Summarize(DateTime from, DateTime to)
    {
        var result = new BehaviorSummary();
        foreach (Entry e in entries)
        {
            if (e.Kind == "sitting")
            {
                DateTime a = e.From > from ? e.From : from, b = e.To < to ? e.To : to;
                if (b > a) result.LongestSittingSeconds = Math.Max(result.LongestSittingSeconds, (b - a).TotalSeconds);
            }
            else if (e.From >= from && e.From < to)
            {
                if (e.Kind == "stood") { result.StandCount++; if (e.Value >= 0) { result.ResponseCount++; result.ResponseSeconds += e.Value; } }
                else if (e.Kind == "reminder" && e.Value == 0) result.ReminderCount++;
                else if (e.Kind == "snooze") { result.SnoozeCount++; result.SnoozesByHour[e.From.Hour]++; }
            }
        }
        return result;
    }

    public void Checkpoint(DateTime now)
    {
        if (now < saved || (now - saved).TotalSeconds >= 15) { Save(); saved = now; }
    }

    public bool HasUnsavedChanges { get { return dirty; } }
    public bool IsReadable { get { return !unreadable; } }

    public void Save()
    {
        if (!dirty || unreadable) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string> { "v1," + StartedAt.ToString("O", CultureInfo.InvariantCulture) };
            lines.AddRange(entries.Select(e => e.Kind + "," + e.From.ToString("O", CultureInfo.InvariantCulture) + "," + e.To.ToString("O", CultureInfo.InvariantCulture) + "," + e.Value.ToString("R", CultureInfo.InvariantCulture)));
            File.WriteAllLines(path + ".tmp", lines.ToArray());
            if (File.Exists(path)) File.Replace(path + ".tmp", path, path + ".bak"); else File.Move(path + ".tmp", path);
            dirty = false; Error = "";
        }
        catch (Exception ex) { Error = "行为记录暂未保存，将重试：" + ex.Message; }
    }
}
