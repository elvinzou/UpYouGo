using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

internal static class ReminderBubbleVisualTest
{
    private static ReminderSnapshot Snapshot(ReminderPhase phase)
    {
        return new ReminderSnapshot(phase == ReminderPhase.Sitting ? ReminderProductState.StandDue : ReminderProductState.SitDue,
            phase, true, true, true, 0, 120, 1800, 600, 540, 1080, 127, 0, 1, DateTime.UtcNow);
    }
    private static void DrawForm(Graphics g, Form form)
    {
        Point destination = form.Location;
        form.Location = new Point(-6000, -6000); form.Show(); Application.DoEvents();
        using (var bitmap = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            var state = g.Save(); g.TranslateTransform(destination.X, destination.Y);
            if (form.Region != null) g.SetClip(form.Region, CombineMode.Replace);
            g.DrawImageUnscaled(bitmap, 0, 0); g.Restore(state);
        }
        form.Hide(); form.Location = destination;
    }
    [STAThread]
    public static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        string suffix = args.Length == 0 ? "companion" : args[0];
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "qa");
        using (var dog = ReferenceDogSprites.TryLoad(AppDomain.CurrentDomain.BaseDirectory))
        using (var image = new Bitmap(1140, 740))
        using (var g = Graphics.FromImage(image))
        using (var overlay = new OverlayForm(null))
        using (var speech = new PetSpeechForm())
        using (var heading = new Font("Microsoft YaHei UI", 18, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var label = new Font("Microsoft YaHei UI", 12, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(BubbleTheme.Text))
        {
            g.Clear(Color.FromArgb(239, 235, 227));
            g.DrawString("九千岁 · 桌宠对话气泡", heading, ink, 30, 22);
            g.DrawString("实际 WinForms 绘制：互动 / 起身 / 坐下 / 顶部避让 / 英文 / 窄屏", label, Brushes.DimGray, 30, 56);
            var work = new Rectangle(0, 0, image.Width, image.Height);
            for (int i = 0; i < 6; i++)
            {
                int x = i % 3 * 380, y = i < 3 ? 100 : 410;
                g.DrawString(new[] { "摸摸回应", "起身提醒", "坐下提醒", "贴近顶部时，气泡移到下方", "English", "375px 工作区" }[i], label, Brushes.DimGray, x + 30, y);
                Rectangle pet = new Rectangle(x + 134, y + 178, 112, 112);
                if (i == 3) pet.Y = y + 32;
                if (i == 0)
                {
                    speech.Say("好开心！再陪我一会儿。", new Rectangle(-4000, -4000, 112, 112)); speech.Hide();
                    speech.PlaceWithin(pet, work); DrawForm(g, speech);
                }
                else
                {
                    if (i == 4) L10n.Language = "en";
                    overlay.UpdateDisplay(Snapshot(i == 2 ? ReminderPhase.Standing : ReminderPhase.Sitting));
                    Rectangle area = i == 3 ? new Rectangle(x, y + 28, 375, 296) : i == 5 ? new Rectangle(x, y + 20, 375, 300) : work;
                    overlay.PlaceWithin(pet, area); DrawForm(g, overlay); L10n.Language = "zh-CN";
                }
                if (dog != null) { dog.ResetLive(); dog.DrawLive(g, pet, 0, PixelCatMotion.Action.Rest, true, false, false, i == 1, 0, i == 1 ? 1 : 0); }
            }
            string path = Path.Combine(root, "reminder-bubble-" + suffix + ".png"); image.Save(path); Console.WriteLine("Rendered: " + path);
            using (var dpiImage = new Bitmap(980, 470))
            using (var dpiG = Graphics.FromImage(dpiImage))
            {
                dpiG.Clear(Color.FromArgb(239, 235, 227)); overlay.SetVisualScale(1.5f);
                for (int i = 0; i < 2; i++)
                {
                    L10n.Language = i == 0 ? "zh-CN" : "en"; overlay.UpdateDisplay(Snapshot(ReminderPhase.Standing));
                    Rectangle pet = new Rectangle(160 + i * 490, 290, 168, 168);
                    overlay.PlaceWithin(pet, new Rectangle(i * 490, 0, 490, 470)); DrawForm(dpiG, overlay);
                    if (dog != null) { dog.ResetLive(); dog.DrawLive(dpiG, pet, 0, PixelCatMotion.Action.Rest, true, false, false, false); }
                }
                string dpiPath = Path.Combine(root, "reminder-bubble-" + suffix + "-150dpi.png"); dpiImage.Save(dpiPath); Console.WriteLine("Rendered: " + dpiPath);
            }
        }
        L10n.Language = "zh-CN"; return 0;
    }
}
