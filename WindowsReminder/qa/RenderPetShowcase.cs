using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

internal static class RenderPetShowcase
{
    private static void DrawForm(Graphics g, Form form)
    {
        Point position = form.Location; form.Location = new Point(-6000, -6000);
        form.Show(); Application.DoEvents();
        using (var bitmap = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            var state = g.Save(); g.TranslateTransform(position.X, position.Y);
            if (form.Region != null) g.SetClip(form.Region, CombineMode.Replace);
            g.DrawImageUnscaled(bitmap, 0, 0); g.Restore(state);
        }
        form.Hide(); form.Location = position;
    }
    [STAThread]
    public static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        string output = args[0]; Directory.CreateDirectory(output);
        Color paper = Color.FromArgb(247, 245, 239);
        var catalog = new PetCatalog(AppDomain.CurrentDomain.BaseDirectory, Path.Combine(Path.GetTempPath(), "upyougo-showcase-empty"));
        using (var image = new Bitmap(1200, 320))
        using (var g = Graphics.FromImage(image))
        using (var name = new Font("Microsoft YaHei UI", 20, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var subtitle = new Font("Microsoft YaHei UI", 13, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(BubbleTheme.Text))
        {
            g.Clear(paper); int index = 0;
            foreach (string id in new[] { "pixel-cat", "reference-dog", "capybara", "neutral-person" })
            {
                var definition = catalog.Find(id); if (definition == null) throw new Exception("Missing " + id);
                using (var preview = new PetPreview { Size = new Size(220, 210), BackColor = paper, AnimationTimeSource = () => .4 })
                using (var pet = new Bitmap(220, 210))
                {
                    preview.Select(definition); preview.DrawToBitmap(pet, new Rectangle(Point.Empty, pet.Size));
                    g.DrawImageUnscaled(pet, index * 300 + 40, 16);
                }
                var centered = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString(definition.DisplayName, name, ink, new RectangleF(index * 300, 243, 300, 32), centered);
                g.DrawString(new[] { "PIXEL CAT", "JIU QIAN SUI", "CAPYBARA", "LITTLE COMPANION" }[index], subtitle, Brushes.DimGray, new RectangleF(index * 300, 283, 300, 26), centered);
                centered.Dispose(); index++;
            }
            image.Save(Path.Combine(output, "desktop-companions.png"));
        }
        using (var image = new Bitmap(1140, 340))
        using (var g = Graphics.FromImage(image))
        using (var dog = ReferenceDogSprites.TryLoad(AppDomain.CurrentDomain.BaseDirectory))
        using (var bubble = new OverlayForm(null))
        using (var speech = new PetSpeechForm())
        {
            g.Clear(paper); var area = new Rectangle(0, 0, 1140, 340);
            for (int i = 0; i < 3; i++)
            {
                Rectangle pet = new Rectangle(134 + i * 380, 190, 112, 112);
                if (i == 0)
                {
                    speech.Say("好开心！再陪我一会儿。", new Rectangle(-4000, -4000, 112, 112)); speech.Hide();
                    speech.PlaceWithin(pet, area); DrawForm(g, speech);
                }
                else
                {
                    bool sit = i == 2;
                    var phase = sit ? ReminderPhase.Standing : ReminderPhase.Sitting;
                    bubble.UpdateDisplay(new ReminderSnapshot(sit ? ReminderProductState.SitDue : ReminderProductState.StandDue, phase, true, true, true, 0, 120, 1800, 600, 540, 1080, 127, 0, 1, DateTime.UtcNow));
                    bubble.PlaceWithin(pet, area); DrawForm(g, bubble);
                }
                dog.ResetLive(); dog.DrawLive(g, pet, 0, PixelCatMotion.Action.Rest, true, false, false, i == 1, 0, i == 1 ? 1 : 0);
            }
            image.Save(Path.Combine(output, "companion-dialogs.png"));
        }
        Console.WriteLine("Rendered product showcase: " + output);
    }
}
