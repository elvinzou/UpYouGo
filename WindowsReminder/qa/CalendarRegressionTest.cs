using System;
using System.IO;
using System.Web.Script.Serialization;

internal static class CalendarRegressionTest
{
    private static int checks;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        checks++;
    }

    public static void Main(string[] args)
    {
        string directory = Path.Combine(Path.GetTempPath(), "lumbar-calendar-test-" + Guid.NewGuid().ToString("N"));
        var calendar = new ChinaWorkCalendar(directory);
        DateTime today = new DateTime(2026, 9, 20);
        foreach (string date in new[] { "2026-01-04", "2026-02-14", "2026-02-28", "2026-05-09", "2026-09-20", "2026-10-10" })
            Check(calendar.IsWorkDay(DateTime.Parse(date), 62), "makeup workday " + date);
        foreach (string date in new[] { "2026-01-01", "2026-02-16", "2026-04-06", "2026-05-05", "2026-06-19", "2026-09-25", "2026-10-01", "2026-10-07" })
            Check(!calendar.IsWorkDay(DateTime.Parse(date), 127), "holiday takes precedence " + date);
        Check(!calendar.IsWorkDay(today.AddDays(-1), 62), "ordinary Saturday remains rest");
        Check(calendar.IsWorkDay(today.AddDays(1), 62), "ordinary Monday remains work");
        calendar.Enabled = false;
        Check(!calendar.IsWorkDay(today, 62), "calendar disabled respects weekday mask");
        calendar.Enabled = true;
        calendar.OverrideDate = today;
        calendar.OverrideMode = 2;
        Check(!calendar.IsWorkDay(today, 62), "manual rest overrides makeup work");
        Check(calendar.IsWorkDay(today.AddDays(1), 62), "override expires next day");
        calendar.OverrideDate = new DateTime(2026, 10, 1);
        calendar.OverrideMode = 1;
        Check(calendar.IsWorkDay(calendar.OverrideDate, 62), "manual work overrides holiday");
        calendar.OverrideMode = 0;
        Check(!calendar.IsWorkDay(calendar.OverrideDate, 62), "return to automatic");
        Check(calendar.Describe(new DateTime(2099, 1, 1), 62).Contains("未获取"), "unknown year is visible");

        var data = new ActivityStatistics(Path.Combine(directory, "statistics.csv"), today.AddHours(9));
        data.WorkDayResolver = day => calendar.IsWorkDay(day, 62);
        data.Track(today.AddHours(9).AddSeconds(2), true, false, 540, 1110, 62);
        data.Track(today.AddHours(9).AddSeconds(4), true, true, 540, 1110, 62);
        double[] total = data.Sum(today, today.AddDays(1));
        Check(total[0] == 2 && total[1] == 2, "makeup Sunday counts both postures");
        DateTime holiday = new DateTime(2026, 10, 1, 9, 0, 0);
        data.ResetClock(holiday);
        data.Track(holiday.AddSeconds(2), true, false, 540, 1110, 62);
        Check(data.Sum(holiday.Date, holiday.Date.AddDays(1))[0] == 0, "holiday excluded from statistics");
        data.ResetClock(today.AddHours(18).AddMinutes(30).AddSeconds(-1));
        data.Track(today.AddHours(18).AddMinutes(30).AddSeconds(1), true, false, 540, 1110, 62);
        Check(data.Sum(today, today.AddDays(1))[0] == 3, "makeup day still obeys work hours");

        string valid = "{\"year\":2027,\"papers\":[\"https://www.gov.cn/test\"],\"days\":[{\"name\":\"test\",\"date\":\"2026-12-31\",\"isOffDay\":true}]}";
        CalendarYear parsed = ChinaWorkCalendar.Parse(valid, 2027);
        calendar.Apply(parsed);
        Check(!calendar.IsWorkDay(new DateTime(2026, 12, 31), 127), "next year notice can affect December");
        foreach (string bad in new[] { "{}", valid.Replace("2027", "2028"), valid.Replace("gov.cn", "example.com"), valid.Replace(",\"isOffDay\":true", ""), valid.Replace("2026-12-31", "2026-11-30") })
        {
            bool rejected = false;
            try { ChinaWorkCalendar.Parse(bad, 2027); } catch { rejected = true; }
            Check(rejected, "reject malformed or unannounced calendar");
        }
        calendar.SaveCache(parsed);
        var reloaded = new ChinaWorkCalendar(directory);
        Check(!reloaded.IsWorkDay(new DateTime(2026, 12, 31), 127), "cache reload");
        File.WriteAllText(Path.Combine(directory, "2026.json"), "corrupt");
        Check(new ChinaWorkCalendar(directory).IsWorkDay(today, 62), "corrupt cache preserves offline 2026");
        if (Array.IndexOf(args, "--online") >= 0)
        {
            CalendarYear online = ChinaWorkCalendar.Download(2026);
            var downloaded = new ChinaWorkCalendar(Path.Combine(directory, "online"));
            downloaded.Apply(online);
            var builtin = new ChinaWorkCalendar(Path.Combine(directory, "builtin"));
            for (DateTime day = new DateTime(2026, 1, 1); day.Year == 2026; day = day.AddDays(1))
                Check(downloaded.IsWorkDay(day, 62) == builtin.IsWorkDay(day, 62), "online/offline agreement " + day);
            Console.WriteLine("2026 live calendar matches all 365 dates.");
        }
        Console.WriteLine("PASS: " + checks + " calendar checks. " + directory);
    }
}
