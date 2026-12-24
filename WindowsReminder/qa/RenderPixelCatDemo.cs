using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

// Render actual production animation at fixed timestamps for a reproducible demo.
internal static class RenderPixelCatDemo
{
    public static void Main(string[] args)
    {
        string output = args[0];
        Directory.CreateDirectory(output);
        var motions = new[] { new PixelCatMotion(1), new PixelCatMotion(2), new PixelCatMotion(3) };
        var actions = new[] { PixelCatMotion.Action.Look, PixelCatMotion.Action.Touch, PixelCatMotion.Action.Yawn };
        string[] captions = { "抬头 · 歪头看你", "蹭头 · 交替踩爪", "哈欠 · 大幅伸展" };
        using (var atlas = PixelCatAtlas.TryLoad(AppDomain.CurrentDomain.BaseDirectory))
        using (var title = new Font("Microsoft YaHei UI", 14, FontStyle.Bold))
        using (var caption = new Font("Microsoft YaHei UI", 11))
        using (var ink = new SolidBrush(Color.FromArgb(69, 48, 35)))
        using (var paper = new SolidBrush(Color.FromArgb(248, 245, 237)))
        {
            for (int frame = 0; frame < 160; frame++)
            {
                double t = frame / 20.0;
                using (var bitmap = new Bitmap(900, 310))
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    g.DrawString("像素猫 · 更有情绪的动作", title, ink, 24, 15);
                    for (int i = 0; i < 3; i++)
                    {
                        if (frame == 10 || frame == 90) motions[i].Preview(actions[i], t);
                        motions[i].Advance(t);
                        g.FillRectangle(paper, i * 300 + 10, 58, 280, 198);
                        atlas.Draw(g, new Rectangle(i * 300 + 22, 72, 256, 174), motions[i].Frame, 2);
                        g.DrawString(captions[i], caption, ink, i * 300 + 68, 273);
                    }
                    bitmap.Save(Path.Combine(output, frame.ToString("D3") + ".png"), ImageFormat.Png);
                }
            }
        }
    }
}
