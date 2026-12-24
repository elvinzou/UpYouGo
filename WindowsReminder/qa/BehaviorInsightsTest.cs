using System;
using System.IO;

internal static class BehaviorInsightsTest
{
    private static int checks;
    private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "upyougo-behavior-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "events.csv");
        DateTime day = new DateTime(2026, 9, 21), t = day.AddHours(9);
        var log = new BehaviorInsights(path, t);
        Check(File.Exists(path) && log.StartedAt == t, "coverage start persisted without inventing historical events");
        log.AddInterval(t, t.AddMinutes(20), false);
        log.AddInterval(t.AddMinutes(20), t.AddMinutes(30), false);
        log.ReminderDelivered(t.AddMinutes(30), false);
        log.ReminderDelivered(t.AddMinutes(31), false);
        log.Snooze(t.AddMinutes(31)); log.Snooze(t.AddMinutes(32));
        log.AddInterval(t.AddMinutes(30), t.AddMinutes(35), false);
        log.ConfirmStanding(t.AddMinutes(35));
        BehaviorSummary summary = log.Summarize(day, day.AddDays(1));
        Check(summary.LongestSittingSeconds == 2100, "contiguous sitting joins across samples");
        Check(summary.StandCount == 1 && summary.ReminderCount == 1, "one confirmation and one delivered reminder, no tick duplicates");
        Check(summary.ResponseCount == 1 && summary.ResponseSeconds == 300, "response starts at first delivered reminder and includes snoozes");
        Check(summary.SnoozeCount == 2 && summary.SnoozesByHour[9] == 2, "snooze distribution uses event hour");
        log.AddInterval(t.AddMinutes(35), t.AddMinutes(40), true);
        log.AddInterval(t.AddMinutes(40), t.AddMinutes(42), false);
        log.BreakContinuity();
        log.AddInterval(t.AddMinutes(42), t.AddMinutes(44), false);
        log.ConfirmStanding(t.AddMinutes(44));
        summary = log.Summarize(day, day.AddDays(1));
        Check(summary.StandCount == 2 && summary.ResponseCount == 1, "proactive standing counts without fabricated response");
        log.ReminderDelivered(t.AddHours(1), false); log.BreakContinuity(); log.ConfirmStanding(t.AddHours(2));
        Check(log.Summarize(day, day.AddDays(1)).ResponseCount == 1, "pause or absence invalidates response timing");
        log.ReminderDelivered(t.AddHours(3), true); log.ConfirmStanding(t.AddHours(3).AddMinutes(2));
        Check(log.Summarize(day, day.AddDays(1)).ResponseCount == 1, "sit-down prompt never becomes stand-up response");
        log.AddInterval(day.AddHours(23.5), day.AddDays(1).AddHours(1), false);
        Check(log.Summarize(day, day.AddDays(1)).LongestSittingSeconds == 2100, "daily longest clips cross-midnight interval");
        Check(log.Summarize(day.AddDays(1), day.AddDays(2)).LongestSittingSeconds == 3600, "next day clips interval at midnight");
        Check(log.Summarize(day.AddDays(-1), day).StandCount == 0, "previous history stays empty");
        log.Save();
        var reloaded = new BehaviorInsights(path, day.AddDays(2));
        Check(reloaded.StartedAt == t && reloaded.Summarize(day, day.AddDays(1)).StandCount == 4, "event journal round trip");
        reloaded.AddInterval(day.AddDays(1).AddHours(1), day.AddDays(1).AddHours(1.5), false);
        Check(reloaded.Summarize(day.AddDays(1), day.AddDays(2)).LongestSittingSeconds == 3600, "process restart does not join unknown continuity");
        reloaded.Save();
        File.WriteAllText(path, "broken");
        var recovered = new BehaviorInsights(path, t);
        Check(recovered.Error.Contains("备份") && recovered.Summarize(day, day.AddDays(1)).StandCount == 4, "corrupt primary recovers backup");
        File.WriteAllText(path + ".bak", "broken backup");
        var broken = new BehaviorInsights(path, t); broken.ConfirmStanding(t);
        Check(broken.Error.Contains("读取失败") && File.ReadAllText(path) == "broken", "unreadable history never overwritten");

        var intervals = new BehaviorInsights(Path.Combine(dir, "intervals.csv"), t);
        var stats = new ActivityStatistics(Path.Combine(dir, "hours.csv"), t);
        stats.IntervalRecorded = intervals.AddInterval; stats.SamplingInterrupted = intervals.BreakContinuity;
        stats.BreakEnabled = true; stats.BreakStartMinutes = 720; stats.BreakEndMinutes = 810;
        stats.AddInterval(day.AddHours(11), day.AddHours(14), false, 540, 1080, 127);
        Check(intervals.Summarize(day, day.AddDays(1)).LongestSittingSeconds == 3600, "lunch splits continuity in actual statistics pipeline");
        var gaps = new BehaviorInsights(Path.Combine(dir, "gaps.csv"), t);
        var sampled = new ActivityStatistics(Path.Combine(dir, "sampled.csv"), t);
        sampled.IntervalRecorded = gaps.AddInterval; sampled.SamplingInterrupted = gaps.BreakContinuity;
        sampled.Track(t.AddSeconds(3), true, false, 540, 1080, 127);
        sampled.Track(t.AddSeconds(20), true, false, 540, 1080, 127);
        sampled.Track(t.AddSeconds(22), true, false, 540, 1080, 127);
        Check(gaps.Summarize(day, day.AddDays(1)).LongestSittingSeconds == 3, "stalled sampling is not continuous sitting");
        Console.WriteLine("PASS: " + checks + " behavior event, interval, response and recovery checks.");
    }
}
