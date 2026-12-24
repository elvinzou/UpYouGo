using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class CalendarDay
{
    public string name { get; set; }
    public string date { get; set; }
    public bool? isOffDay { get; set; }
}

internal sealed class CalendarYear
{
    public int year { get; set; }
    public string[] papers { get; set; }
    public CalendarDay[] days { get; set; }
}

internal sealed class ChinaWorkCalendar
{
    private readonly Dictionary<int, Dictionary<DateTime, CalendarDay>> years = new Dictionary<int, Dictionary<DateTime, CalendarDay>>();
    private readonly string directory;
    public bool Enabled = true;
    public DateTime OverrideDate;
    // 0 = automatic, 1 = work, 2 = rest. Applies only to this exact date.
    public int OverrideMode;
    public string SyncStatus = "2026 年日历已内置，可离线使用";

    public ChinaWorkCalendar(string directory)
    {
        this.directory = directory;
        var days = new List<CalendarDay>();
        AddHoliday(days, "元旦", "2026-01-01", 3);
        AddHoliday(days, "春节", "2026-02-15", 9);
        AddHoliday(days, "清明节", "2026-04-04", 3);
        AddHoliday(days, "劳动节", "2026-05-01", 5);
        AddHoliday(days, "端午节", "2026-06-19", 3);
        AddHoliday(days, "中秋节", "2026-09-25", 3);
        AddHoliday(days, "国庆节", "2026-10-01", 7);
        foreach (string date in new[] { "2026-01-04", "2026-02-14", "2026-02-28", "2026-05-09", "2026-09-20", "2026-10-10" })
            days.Add(new CalendarDay { date = date, name = "调休", isOffDay = false });
        Apply(new CalendarYear { year = 2026, days = days.ToArray(), papers = new[] { "https://www.gov.cn/zhengce/zhengceku/202511/content_7047091.htm" } });
        LoadCache(DateTime.Today.Year);
        LoadCache(DateTime.Today.Year + 1);
    }

    private static void AddHoliday(List<CalendarDay> days, string name, string first, int count)
    {
        DateTime start = DateTime.ParseExact(first, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        for (int i = 0; i < count; i++) days.Add(new CalendarDay { name = name, date = start.AddDays(i).ToString("yyyy-MM-dd"), isOffDay = true });
    }

    private CalendarDay Find(DateTime date)
    {
        Dictionary<DateTime, CalendarDay> days;
        CalendarDay day;
        // Next year's notice can adjust the preceding December.
        if (years.TryGetValue(date.Year + 1, out days) && days.TryGetValue(date.Date, out day)) return day;
        return years.TryGetValue(date.Year, out days) && days.TryGetValue(date.Date, out day) ? day : null;
    }

    public bool IsWorkDay(DateTime date, int weekdayMask)
    {
        if (OverrideDate.Date == date.Date && OverrideMode != 0) return OverrideMode == 1;
        CalendarDay day = Enabled ? Find(date) : null;
        return day != null ? !day.isOffDay.Value : (weekdayMask & (1 << (int)date.DayOfWeek)) != 0;
    }

    public string Describe(DateTime date, int weekdayMask)
    {
        string prefix = date.ToString("yyyy-MM-dd") + " · ";
        if (OverrideDate.Date == date.Date && OverrideMode != 0) return prefix + (OverrideMode == 1 ? "今天上班（手动）" : "今天休息（手动）");
        CalendarDay day = Enabled ? Find(date) : null;
        if (day != null) return prefix + (day.isOffDay.Value ? day.name + "放假" : "调休上班");
        string result = IsWorkDay(date, weekdayMask) ? "常规工作日" : "常规休息日";
        if (Enabled && !years.ContainsKey(date.Year)) result += "；该年日历未获取，暂按星期设置";
        return prefix + result;
    }

    internal static CalendarYear Parse(string json, int year)
    {
        if (json == null || json.Length > 200000) throw new InvalidDataException("日历大小异常");
        var result = new JavaScriptSerializer().Deserialize<CalendarYear>(json);
        if (result == null || result.year != year || result.days == null || result.days.Length == 0 || result.days.Length > 100
            || result.papers == null || result.papers.Length == 0) throw new InvalidDataException("日历未发布或数据不完整");
        foreach (string paper in result.papers)
        {
            Uri uri;
            if (!Uri.TryCreate(paper, UriKind.Absolute, out uri) || (uri.Scheme != "https" && uri.Scheme != "http")
                || !(uri.Host == "gov.cn" || uri.Host.EndsWith(".gov.cn", StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("日历缺少政府公告来源");
        }
        var seen = new HashSet<DateTime>();
        foreach (CalendarDay day in result.days)
        {
            DateTime date;
            if (day == null || !day.isOffDay.HasValue || string.IsNullOrWhiteSpace(day.name) || day.name.Length > 40
                || !DateTime.TryParseExact(day.date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                || !(date.Year == year || (date.Year == year - 1 && date.Month == 12)) || !seen.Add(date))
                throw new InvalidDataException("日历日期数据无效");
        }
        return result;
    }

    public void Apply(CalendarYear year)
    {
        var map = new Dictionary<DateTime, CalendarDay>();
        foreach (CalendarDay day in year.days) map.Add(DateTime.ParseExact(day.date, "yyyy-MM-dd", CultureInfo.InvariantCulture), day);
        years[year.year] = map;
    }

    private void LoadCache(int year)
    {
        string path = Path.Combine(directory, year + ".json");
        try { if (File.Exists(path)) Apply(Parse(File.ReadAllText(path), year)); }
        catch { SyncStatus = "缓存无法读取，使用内置日历或星期设置"; }
    }

    public void SaveCache(CalendarYear year)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, year.year + ".json");
        File.WriteAllText(path + ".tmp", new JavaScriptSerializer().Serialize(year), Encoding.UTF8);
        if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
        else File.Move(path + ".tmp", path);
    }

    public static CalendarYear Download(int year)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create("https://raw.githubusercontent.com/NateScarlet/holiday-cn/master/" + year + ".json");
        request.Timeout = 8000;
        request.ReadWriteTimeout = 8000;
        request.UserAgent = "LumbarReminder/Calendar";
        using (var response = request.GetResponse())
        using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
        {
            var text = new StringBuilder();
            char[] buffer = new char[4096];
            int count;
            while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                text.Append(buffer, 0, count);
                if (text.Length > 200000) throw new InvalidDataException("日历大小异常");
            }
            return Parse(text.ToString(), year);
        }
    }
}
