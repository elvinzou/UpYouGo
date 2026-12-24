using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

// Hourly local-calendar buckets; no inferred history across process restarts.
internal sealed class ActivityStatistics
{
    private readonly string path;
    private readonly Dictionary<DateTime, double[]> hours = new Dictionary<DateTime, double[]>();
    private DateTime last;
    private DateTime saved;
    private bool dirty;
    private bool unreadable;
    public string Error { get; private set; }
    public Func<DateTime, bool> WorkDayResolver;
    public Action<DateTime, DateTime, bool> IntervalRecorded;
    public Action SamplingInterrupted;
    public bool BreakEnabled;
    public int BreakStartMinutes;
    public int BreakEndMinutes;

    public ActivityStatistics(string path, DateTime now)
    {
        this.path = path;
        last = saved = now;
        Error = "";
        try { Load(path); }
        catch (Exception ex)
        {
            hours.Clear();
            try { Load(path + ".bak"); Error = "已从备份恢复统计。"; }
            catch { hours.Clear(); unreadable = true; Error = "统计文件读取失败，原文件已保留：" + ex.Message; }
        }
    }

    private void Load(string file)
    {
        if (!File.Exists(file))
        {
            if (file.EndsWith(".bak")) throw new IOException("备份不存在");
            return;
        }
        foreach (string line in File.ReadAllLines(file))
        {
            string[] p = line.Split(',');
            DateTime hour;
            double sit, stand;
            if (p.Length != 3 || !DateTime.TryParseExact(p[0], "yyyy-MM-dd HH", CultureInfo.InvariantCulture, DateTimeStyles.None, out hour)
                || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out sit)
                || !double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out stand)
                || double.IsNaN(sit) || double.IsInfinity(sit) || double.IsNaN(stand) || double.IsInfinity(stand)
                || sit < 0 || stand < 0 || hours.ContainsKey(hour)) throw new IOException("统计文件格式错误");
            hours.Add(hour, new[] { sit, stand });
        }
    }

    public void ResetClock(DateTime now) { last = now; if (SamplingInterrupted != null) SamplingInterrupted(); }

    public void Track(DateTime now, bool active, bool standing, int startMinute, int endMinute, int days)
    {
        DateTime from = last;
        last = now;
        // A stalled UI, sleep or clock jump is unknown time, not posture evidence.
        if (active && now > from && (now - from).TotalSeconds <= 5)
            AddInterval(from, now, standing, startMinute, endMinute, days);
        else if ((!active || now < from || (now - from).TotalSeconds > 5) && SamplingInterrupted != null) SamplingInterrupted();
        if ((now - saved).TotalSeconds >= 15) { Save(); saved = now; }
    }

    internal void AddInterval(DateTime from, DateTime to, bool standing, int startMinute, int endMinute, int days)
    {
        for (DateTime day = from.Date; day < to; day = day.AddDays(1))
        {
            if (!(WorkDayResolver != null ? WorkDayResolver(day) : (days & (1 << (int)day.DayOfWeek)) != 0)) continue;
            DateTime a = from > day.AddMinutes(startMinute) ? from : day.AddMinutes(startMinute);
            DateTime b = to < day.AddMinutes(endMinute) ? to : day.AddMinutes(endMinute);
            while (a < b)
            {
                DateTime hour = new DateTime(a.Year, a.Month, a.Day, a.Hour, 0, 0);
                DateTime end = b < hour.AddHours(1) ? b : hour.AddHours(1);
                if (BreakEnabled && BreakStartMinutes < BreakEndMinutes)
                {
                    DateTime breakStart = day.AddMinutes(BreakStartMinutes), breakEnd = day.AddMinutes(BreakEndMinutes);
                    if (a >= breakStart && a < breakEnd) { a = breakEnd < b ? breakEnd : b; continue; }
                    if (a < breakStart && end > breakStart) end = breakStart;
                }
                double[] values;
                if (!hours.TryGetValue(hour, out values)) hours[hour] = values = new double[2];
                values[standing ? 1 : 0] += (end - a).TotalSeconds;
                if (IntervalRecorded != null) IntervalRecorded(a, end, standing);
                dirty = true;
                a = end;
            }
        }
    }

    public double[] Sum(DateTime from, DateTime to)
    {
        double[] total = new double[2];
        foreach (var pair in hours)
            if (pair.Key >= from && pair.Key < to) { total[0] += pair.Value[0]; total[1] += pair.Value[1]; }
        return total;
    }

    public bool HasUnsavedChanges { get { return dirty; } }
    public bool IsReadable { get { return !unreadable; } }

    public void Save()
    {
        if (!dirty || unreadable) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllLines(temp, hours.OrderBy(p => p.Key).Select(p => p.Key.ToString("yyyy-MM-dd HH", CultureInfo.InvariantCulture)
                + "," + p.Value[0].ToString("R", CultureInfo.InvariantCulture) + "," + p.Value[1].ToString("R", CultureInfo.InvariantCulture)).ToArray());
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
            dirty = false;
            Error = "";
        }
        catch (Exception ex) { Error = "统计暂未保存，将自动重试：" + ex.Message; }
    }

    public static DateTime PeriodStart(DateTime date, int period)
    {
        if (period == 1) return date.Date.AddDays(-((int)date.DayOfWeek + 6) % 7);
        if (period == 2) return new DateTime(date.Year, date.Month, 1);
        if (period == 3) return new DateTime(date.Year, 1, 1);
        return date.Date;
    }

    public static DateTime Next(DateTime date, int period, int direction)
    {
        if (period == 3) return date.AddYears(direction);
        if (period == 2) return date.AddMonths(direction);
        return date.AddDays(direction * (period == 1 ? 7 : 1));
    }
}

internal sealed class StatisticsForm : Form
{
    private readonly ActivityStatistics data;
    private readonly BehaviorInsights insights;
    private readonly Label behavior = new Label();
    private readonly ComboBox period = new ComboBox();
    private readonly DateTimePicker date = new DateTimePicker();
    private readonly Label summary = new Label();
    private readonly Label note = new Label();
    private readonly Chart chart = new Chart();
    private readonly Timer refresh = new Timer { Interval = 5000 };
    private readonly Button next = new Button { Text = L10n.T("下一期"), AutoSize = true };

    public StatisticsForm(ActivityStatistics data, BehaviorInsights insights = null)
    {
        this.data = data;
        this.insights = insights;
        Text = L10n.T("起身啦 · 时间统计 | UpYouGo");
        Icon = Program.AppIcon;
        Size = new Size(980, 810);
        MinimumSize = new Size(900, 720);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(247, 249, 248);
        Font = new Font("Microsoft YaHei UI", 10);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), RowCount = 5, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 85));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 138));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
        Controls.Add(layout);
        var navigation = new FlowLayoutPanel { Dock = DockStyle.Fill };
        period.DropDownStyle = ComboBoxStyle.DropDownList;
        period.Items.AddRange(new object[] { L10n.T("日 · 按小时"), L10n.T("周 · 按天"), L10n.T("月 · 按天"), L10n.T("年 · 按月") });
        period.Width = 145;
        period.SelectedIndex = 0;
        date.Format = DateTimePickerFormat.Custom;
        date.CustomFormat = "yyyy-MM-dd";
        date.Width = 150;
        date.MaxDate = DateTime.Today;
        var previous = new Button { Text = L10n.T("上一期"), AutoSize = true };
        var today = new Button { Text = L10n.T("回到今天"), AutoSize = true };
        navigation.Controls.AddRange(new Control[] { period, previous, date, next, today });
        layout.Controls.Add(navigation, 0, 0);
        summary.Dock = DockStyle.Fill;
        summary.Font = new Font(Font.FontFamily, 13, FontStyle.Bold);
        summary.ForeColor = Color.FromArgb(37, 61, 57);
        layout.Controls.Add(summary, 0, 1);
        behavior.Dock = DockStyle.Fill;
        behavior.BackColor = Color.FromArgb(233, 244, 240);
        behavior.ForeColor = Color.FromArgb(37, 61, 57);
        behavior.Padding = new Padding(16, 12, 16, 8);
        behavior.Font = new Font(Font.FontFamily, 10);
        behavior.Margin = new Padding(0, 0, 0, 12);
        layout.Controls.Add(behavior, 0, 2);
        chart.Dock = DockStyle.Fill;
        chart.BackColor = Color.White;
        var area = new ChartArea("time");
        area.AxisX.MajorGrid.Enabled = false;
        area.AxisX.Interval = 1;
        area.AxisX.LabelStyle.Font = new Font(Font.FontFamily, 8);
        area.AxisY.Minimum = 0;
        area.AxisY.Title = L10n.T("小时");
        area.AxisY.MajorGrid.LineColor = Color.FromArgb(235, 239, 237);
        chart.ChartAreas.Add(area);
        chart.Legends.Add(new Legend { Docking = Docking.Top, Alignment = StringAlignment.Far });
        foreach (string name in new[] { L10n.T("久坐"), L10n.T("站立") })
        {
            var series = new Series(name) { ChartType = SeriesChartType.StackedColumn, Color = name == L10n.T("久坐") ? Color.FromArgb(226, 161, 92) : Color.FromArgb(47, 158, 143) };
            chart.Series.Add(series);
        }
        layout.Controls.Add(chart, 0, 3);
        note.Dock = DockStyle.Fill;
        note.Padding = new Padding(0, 12, 0, 0);
        note.ForeColor = Color.DimGray;
        layout.Controls.Add(note, 0, 4);
        period.SelectedIndexChanged += (_, __) => Render();
        date.ValueChanged += (_, __) => Render();
        previous.Click += (_, __) => MovePeriod(-1);
        next.Click += (_, __) => MovePeriod(1);
        today.Click += (_, __) => { date.Value = DateTime.Today; Render(); };
        refresh.Tick += (_, __) => Render();
        FormClosed += (_, __) => refresh.Dispose();
        Render();
        refresh.Start();
    }

    public void RefreshLanguage()
    {
        L10n.Controls(this);
        chart.ChartAreas[0].AxisY.Title = L10n.T("小时");
        chart.Series[0].Name = L10n.T("久坐");
        chart.Series[1].Name = L10n.T("站立");
        Render();
    }

    private void MovePeriod(int direction)
    {
        DateTime target = ActivityStatistics.Next(ActivityStatistics.PeriodStart(date.Value, period.SelectedIndex), period.SelectedIndex, direction);
        date.Value = target < date.MinDate ? date.MinDate : target > DateTime.Today ? DateTime.Today : target;
    }

    private static string Duration(double seconds)
    {
        if (seconds > 0 && seconds < 60) return L10n.T("不足 1 分钟");
        return string.Format(L10n.T("{0} 小时 {1} 分钟"), (int)(seconds / 3600), (int)(seconds / 60) % 60);
    }

    private void RenderBehavior(DateTime start, DateTime end)
    {
        if (insights == null || end <= insights.StartedAt)
        {
            behavior.Text = L10n.T("本周期尚未启用行为记录。\n新版启用后开始积累，旧时长统计不会换算成起身次数。");
            return;
        }
        BehaviorSummary result = insights.Summarize(start, end);
        string response = result.ResponseCount == 0 ? L10n.T("暂无样本") : Math.Round(result.ResponseSeconds / result.ResponseCount / 60, 1).ToString("0.0") + L10n.T(" 分钟（") + result.ResponseCount + L10n.T(" 次）");
        int max = result.SnoozesByHour.Max();
        int[] peakHours = Enumerable.Range(0, 24).Where(h => max > 0 && result.SnoozesByHour[h] == max).ToArray();
        string peak = max == 0 ? L10n.T("暂无延后记录") : string.Join("、", peakHours.Take(3).Select(h => h.ToString("00") + ":00").ToArray())
            + (peakHours.Length > 3 ? L10n.T(" 等 ") + peakHours.Length + L10n.T(" 个小时") : "") + L10n.T("（各 ") + max + L10n.T(" 次）");
        behavior.Text = L10n.T("确认起身  ") + result.StandCount + L10n.T(" 次     最长连续坐姿计时  ") + Duration(result.LongestSittingSeconds)
            + L10n.T("\n起身提醒后平均响应  ") + response + L10n.T("     起身提醒延后  ") + result.SnoozeCount + L10n.T(" 次")
            + L10n.T("\n延后最集中的小时：") + peak
            + L10n.T("\n从 ") + insights.StartedAt.ToString("yyyy-MM-dd HH:mm") + L10n.T(" 开始记录；按手动确认统计，暂停或离开会中断连续计时。");
    }

    private void Render()
    {
        date.MaxDate = DateTime.Today;
        int p = period.SelectedIndex;
        DateTime start = ActivityStatistics.PeriodStart(date.Value, p);
        DateTime end = ActivityStatistics.Next(start, p, 1);
        next.Enabled = end <= DateTime.Today;
        double[] total = data.Sum(start, end);
        double all = total[0] + total[1];
        summary.Text = start.ToString("yyyy.MM.dd") + (p == 0 ? "" : " — " + end.AddDays(-1).ToString("yyyy.MM.dd"))
            + L10n.T("\n久坐  ") + Duration(total[0]) + L10n.T("     站立  ") + Duration(total[1]) + L10n.T("     站立占比  ") + (all == 0 ? "—" : (total[1] / all).ToString("P0"));
        RenderBehavior(start, end);
        foreach (Series series in chart.Series) series.Points.Clear();
        double maximum = 0;
        for (DateTime a = start; a < end; )
        {
            DateTime b = p == 0 ? a.AddHours(1) : p == 3 ? a.AddMonths(1) : a.AddDays(1);
            double[] values = data.Sum(a, b);
            maximum = Math.Max(maximum, (values[0] + values[1]) / 3600);
            string label = p == 0 ? a.ToString("HH") : p == 3 ? a.ToString(L10n.T("M月")) : a.ToString("M/d");
            for (int i = 0; i < 2; i++)
            {
                int index = chart.Series[i].Points.AddXY(label, values[i] / 3600);
                chart.Series[i].Points[index].ToolTip = a.ToString(p == 0 ? "MM-dd HH:00" : "yyyy-MM-dd") + " " + chart.Series[i].Name + "：" + Duration(values[i]);
            }
            a = b;
        }
        chart.ChartAreas[0].AxisY.Maximum = Math.Max(1, Math.Ceiling(maximum * 1.15));
        note.Text = (all == 0 ? L10n.T("本周期暂无记录。开始计时并确认姿势后，数据会自动积累。\n") : L10n.T("按确认的姿势记录；到点未切换仍计入原姿势。周一为每周起点。\n"))
            + L10n.T("暂停、非提醒时段、锁屏、睡眠及演示不计入；仅保存本机记录。")
            + (string.IsNullOrEmpty(data.Error) ? "" : "\n" + L10n.Composed(data.Error))
            + (insights == null || string.IsNullOrEmpty(insights.Error) ? "" : "\n" + L10n.Composed(insights.Error));
    }
}
