using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

internal sealed class PixelCatPreview : Form
{
    private readonly PixelCatAtlas atlas;
    private readonly PixelCatMotion motion = new PixelCatMotion(42);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Timer timer = new Timer { Interval = 33 };
    private readonly CheckBox reduce = new CheckBox { Text = "减少动态效果", AutoSize = true, Margin = new Padding(12, 12, 0, 0) };
    private string actionLabel = "安静趴卧";

    [STAThread]
    public static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        using (var preview = new PixelCatPreview())
        {
            if (args.Length > 0 && args[0] == "--capture")
            {
                // Native child controls need a shown handle before DrawToBitmap.
                // Run offscreen and exit automatically; never replace the user's app.
                preview.StartPosition = FormStartPosition.Manual;
                preview.Location = new Point(-4000, -4000);
                preview.ShowInTaskbar = false;
                preview.Shown += (_, __) => preview.BeginInvoke(new System.Action(() =>
                {
                    preview.timer.Stop();
                    var panel = (FlowLayoutPanel)preview.Controls[0];
                    foreach (Control control in panel.Controls)
                    {
                        var button = control as Button;
                        if (button == null) continue;
                        if (!button.Visible || !panel.ClientRectangle.Contains(button.Bounds))
                            throw new InvalidOperationException("Preview action is not visible: " + button.Text);
                        button.PerformClick();
                    }
                    preview.motion.Preview(PixelCatMotion.Action.Rest, 0);
                    preview.actionLabel = "安静趴卧";
                    preview.Refresh();
                    string output = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "qa", "pixel-cat-preview.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(output));
                    using (var image = new Bitmap(preview.Width, preview.Height))
                    {
                        preview.DrawToBitmap(image, new Rectangle(0, 0, preview.Width, preview.Height));
                        image.Save(output, ImageFormat.Png);
                    }
                    preview.Close();
                }));
                Application.Run(preview);
                return 0;
            }
            Application.Run(preview);
        }
        return 0;
    }

    internal PixelCatPreview()
    {
        atlas = PixelCatAtlas.TryLoad(AppDomain.CurrentDomain.BaseDirectory);
        if (atlas == null) throw new FileNotFoundException("缺少 Assets/cat_pixel/cat-atlas.png");
        motion.Expressive = atlas.HasExpressive;
        Text = "像素猫 · 情绪动作第二版";
        ClientSize = new Size(800, 620);
        MinimumSize = MaximumSize = Size;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(246, 245, 241);
        Font = new Font("Microsoft YaHei UI", 9);
        var actions = new FlowLayoutPanel { Location = new Point(28, 465), Size = new Size(750, 105), BackColor = Color.Transparent };
        AddAction(actions, "放松", PixelCatMotion.Action.Rest);
        AddAction(actions, "眨眼", PixelCatMotion.Action.Blink);
        AddAction(actions, "卷尾", PixelCatMotion.Action.Tail);
        AddAction(actions, "摸摸", PixelCatMotion.Action.Touch);
        AddAction(actions, "伸展", PixelCatMotion.Action.Stretch);
        AddAction(actions, "坐下", PixelCatMotion.Action.Settle);
        AddAction(actions, "看过来", PixelCatMotion.Action.Look);
        AddAction(actions, "伸爪", PixelCatMotion.Action.Greet);
        AddAction(actions, "哈欠", PixelCatMotion.Action.Yawn);
        actions.Controls.Add(reduce);
        Controls.Add(actions);
        reduce.CheckedChanged += (_, __) => { motion.Configure(reduce.Checked, false, clock.Elapsed.TotalSeconds); Invalidate(); };
        timer.Tick += (_, __) => { if (motion.Advance(clock.Elapsed.TotalSeconds)) Invalidate(); };
        timer.Start();
        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left && e.Y > 140 && e.Y < 420) { motion.TouchAt(clock.Elapsed.TotalSeconds); actionLabel = "被摸了一下"; Invalidate(); } };
        MouseMove += (_, e) =>
        {
            if (e.Y > 170 && e.Y < 414)
            {
                double center = e.X < 478 ? 248 : 630;
                if (motion.LookToward(e.X - center, clock.Elapsed.TotalSeconds)) Invalidate();
            }
            else motion.SetAttention(false);
        };
        MouseLeave += (_, __) => { motion.SetAttention(false); Invalidate(); };
        FormClosed += (_, __) => { timer.Dispose(); atlas.Dispose(); };
    }

    private void AddAction(FlowLayoutPanel panel, string label, PixelCatMotion.Action action)
    {
        var button = new Button { Text = label, Size = new Size(74, 36), FlatStyle = FlatStyle.Flat, BackColor = Color.White, Margin = new Padding(0, 4, 8, 0) };
        button.FlatAppearance.BorderColor = Color.FromArgb(214, 214, 209);
        button.Click += (_, __) => { motion.Preview(action, clock.Elapsed.TotalSeconds); actionLabel = label; Invalidate(); };
        panel.Controls.Add(button);
    }

    private static string ActionName(PixelCatMotion.Action action)
    {
        switch (action)
        {
            case PixelCatMotion.Action.Blink: return "慢慢眨眼";
            case PixelCatMotion.Action.Tail: return "轻轻卷尾";
            case PixelCatMotion.Action.Touch: return "开心蹭头、交替踩爪";
            case PixelCatMotion.Action.Stretch: return "伸一个大懒腰";
            case PixelCatMotion.Action.Settle: return "慢慢趴好";
            case PixelCatMotion.Action.Look: return "歪头看着你";
            case PixelCatMotion.Action.Greet: return "伸爪打招呼";
            case PixelCatMotion.Action.Yawn: return "打个哈欠，再伸懒腰";
            default: return "安静陪着你";
        }
    }

    protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); PaintScene(e.Graphics); }
    private void PaintScene(Graphics g)
    {
        g.Clear(BackColor);
        using (var title = new Font("Microsoft YaHei UI", 23, FontStyle.Bold))
        using (var body = new Font("Microsoft YaHei UI", 10))
        using (var small = new Font("Microsoft YaHei UI", 9))
        using (var ink = new SolidBrush(Color.FromArgb(48, 41, 36)))
        using (var muted = new SolidBrush(Color.FromArgb(113, 108, 99)))
        using (var dark = new SolidBrush(Color.FromArgb(37, 43, 49)))
        {
            g.DrawString("会回应你的像素小猫", title, ink, 28, 25);
            g.DrawString("情绪动作 02  /  抬头看你 · 蹭头踩爪 · 打哈欠伸懒腰", body, muted, 30, 77);
            g.FillRectangle(Brushes.White, 28, 130, 440, 284);
            g.FillRectangle(dark, 488, 130, 284, 284);
            g.DrawString("3× 动作细节", small, muted, 46, 147);
            g.DrawString("1× 实际尺寸 · 深色桌面", small, Brushes.LightGray, 506, 147);
            atlas.Draw(g, new Rectangle(60, 182, 372, 216), motion.Frame, 3);
            atlas.Draw(g, new Rectangle(566, 232, 128, 100), motion.Frame, 1);
            g.DrawString("靠近看它抬头，点击摸摸；连续点击会多撒娇一轮。", body, muted, 29, 431);
            g.DrawString("当前：" + ActionName(motion.CurrentAction), small, muted, 30, 585);
        }
    }
}
