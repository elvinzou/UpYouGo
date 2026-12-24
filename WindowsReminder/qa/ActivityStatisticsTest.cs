using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

internal static class ActivityStatisticsTest
{
    private static int checks;
    private static void Equal(double expected, double actual, string name)
    {
        if (Math.Abs(expected - actual) > 0.00001) throw new Exception(name + ": " + actual + " != " + expected);
        checks++;
    }
    [STAThread]
    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lumbar-statistics-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        DateTime t = new DateTime(2026, 9, 21, 9, 59, 59);
        string path = Path.Combine(dir, "hours.csv");
        var data = new ActivityStatistics(path, t);
        data.Track(t.AddSeconds(2), true, false, 540, 1110, 62);
        Equal(1, data.Sum(t.Date.AddHours(9), t.Date.AddHours(10))[0], "hour split before");
        Equal(1, data.Sum(t.Date.AddHours(10), t.Date.AddHours(11))[0], "hour split after");
        data.Track(t.AddSeconds(4), true, true, 540, 1110, 62);
        data.Track(t.AddSeconds(5), false, true, 540, 1110, 62);
        data.Track(t.AddHours(1), true, true, 540, 1110, 62);
        Equal(2, data.Sum(t.Date, t.Date.AddDays(1))[1], "pause and sleep excluded");
        data.Track(t.AddHours(1).AddSeconds(1), true, true, 540, 1110, 62);
        Equal(3, data.Sum(t.Date, t.Date.AddDays(1))[1], "resume without backfill");
        data.Save();
        var loaded = new ActivityStatistics(path, t.AddDays(1));
        Equal(2, loaded.Sum(t.Date, t.Date.AddDays(1))[0], "reload sitting");
        Equal(3, loaded.Sum(t.Date, t.Date.AddDays(1))[1], "reload standing");
        loaded.AddInterval(t.Date.AddHours(18), t.Date.AddHours(20), false, 540, 1110, 62);
        Equal(1802, loaded.Sum(t.Date, t.Date.AddDays(1))[0], "schedule end clipped");
        loaded.AddInterval(t.Date.AddDays(-1), t.Date, false, 0, 1440, 62);
        Equal(0, loaded.Sum(t.Date.AddDays(-1), t.Date)[0], "weekend excluded");
        loaded.AddInterval(new DateTime(2026, 12, 31, 23, 59, 59), new DateTime(2027, 1, 1, 0, 0, 1), true, 0, 1440, 127);
        Equal(1, loaded.Sum(new DateTime(2026, 12, 31), new DateTime(2027, 1, 1))[1], "year boundary left");
        Equal(1, loaded.Sum(new DateTime(2027, 1, 1), new DateTime(2027, 1, 2))[1], "year boundary right");
        Equal(new DateTime(2026, 9, 14).Ticks, ActivityStatistics.PeriodStart(new DateTime(2026, 9, 20), 1).Ticks, "Monday week start");
        Equal(new DateTime(2024, 3, 1).Ticks, ActivityStatistics.Next(new DateTime(2024, 2, 1), 2, 1).Ticks, "leap month");
        var boundary = new ActivityStatistics(Path.Combine(dir, "boundary.csv"), t.Date.AddHours(9).AddSeconds(-1));
        boundary.Track(t.Date.AddHours(9).AddSeconds(1), true, false, 540, 1110, 62);
        Equal(1, boundary.Sum(t.Date, t.Date.AddDays(1))[0], "schedule start clipped");
        boundary.Track(t.Date.AddHours(8), true, false, 540, 1110, 62);
        Equal(1, boundary.Sum(t.Date, t.Date.AddDays(1))[0], "backward clock ignored");
        string blockedPath = Path.Combine(dir, "blocked");
        File.WriteAllText(blockedPath, "not a directory");
        var retry = new ActivityStatistics(Path.Combine(blockedPath, "hours.csv"), t);
        retry.Track(t.AddSeconds(1), true, false, 0, 1440, 127);
        retry.Save();
        if (string.IsNullOrEmpty(retry.Error)) throw new Exception("save failure must be visible");
        File.Delete(blockedPath);
        retry.Save();
        Equal(1, new ActivityStatistics(Path.Combine(blockedPath, "hours.csv"), t).Sum(t.Date, t.Date.AddDays(1))[0], "failed save retry");
        loaded.Save();
        File.WriteAllText(path, "corrupt");
        var recovered = new ActivityStatistics(path, t);
        Equal(2, recovered.Sum(t.Date, t.Date.AddDays(1))[0], "backup recovery");
        File.WriteAllText(path + ".bak", "corrupt backup");
        var broken = new ActivityStatistics(path, t);
        broken.Track(t.AddSeconds(1), true, false, 0, 1440, 127);
        broken.Save();
        if (File.ReadAllText(path) != "corrupt" || string.IsNullOrEmpty(broken.Error)) throw new Exception("corrupt data protection");
        checks++;
        Application.EnableVisualStyles();
        using (var form = new StatisticsForm(loaded))
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-3000, -3000);
            form.Show();
            Application.DoEvents();
            var period = (ComboBox)typeof(StatisticsForm).GetField("period", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
            var picker = (DateTimePicker)typeof(StatisticsForm).GetField("date", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
            picker.Value = new DateTime(2026, 9, 20);
            for (int i = 0; i < 4; i++)
            {
                period.SelectedIndex = i;
                form.PerformLayout();
                var chart = (System.Windows.Forms.DataVisualization.Charting.Chart)typeof(StatisticsForm).GetField("chart", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form);
                Equal(new[] { 24, 7, 30, 12 }[i], chart.Series[0].Points.Count, "chart bucket count " + i);
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                    bitmap.Save(Path.Combine(dir, "statistics-" + i + ".png"));
                }
                checks++;
            }
        }
        Console.WriteLine("PASS: " + checks + " checks. Test artifacts: " + dir);
    }
}
