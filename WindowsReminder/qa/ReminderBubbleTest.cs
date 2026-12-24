using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class ReminderBubbleTest
{
    private static int checks;
    private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    private static T Field<T>(object obj, string name) { return (T)obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj); }
    private static ReminderSnapshot State(bool standing)
    {
        return new ReminderSnapshot(standing ? ReminderProductState.SitDue : ReminderProductState.StandDue,
            standing ? ReminderPhase.Standing : ReminderPhase.Sitting, true, true, true, 0, 120, 1800, 600, 540, 1080, 127, 0, 1, DateTime.UtcNow);
    }
    [STAThread]
    public static int Main()
    {
        try { return Run(); } catch (Exception ex) { Console.Error.WriteLine("FAIL after " + checks + ": " + ex.Message); return 1; }
    }
    private static int Run()
    {
        Application.EnableVisualStyles();
        using (var form = new OverlayForm(null))
        {
            form.Location = new Point(-4000, -4000); form.Show(); Application.DoEvents();
            Check(form.TransparencyKey.IsEmpty, "no color key can leak into antialiased edges or child controls");
            Check((bool)typeof(OverlayForm).GetProperty("ShowWithoutActivation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form, null), "reminder does not activate on show");
            var screen = new Rectangle(-1920, 0, 1920, 1080);
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                form.SetVisualScale(scale);
                foreach (var pet in new[] { new Rectangle(-1900, 10, 128, 100), new Rectangle(-160, 10, 128, 100), new Rectangle(-1900, 930, 128, 100), new Rectangle(-160, 930, 128, 100) })
                {
                    form.PlaceWithin(pet, screen);
                    Check(screen.Contains(form.Bounds), "bubble inside monitor at scale " + scale);
                    bool bottom = Field<bool>(form, "tailOnBottom"); int anchor = Field<int>(form, "tailAnchorX");
                    int seam = (int)Math.Round((bottom ? 140 : 12) * scale);
                    Check(form.Region.IsVisible(anchor, seam - 1) && form.Region.IsVisible(anchor, seam + 1), "tail and card have no seam above or below pet");
                    Check(bottom ? form.Bottom <= pet.Top : form.Top >= pet.Bottom, "bubble does not cover pet");
                    foreach (Control child in form.Controls)
                        Check(form.Region.IsVisible(child.Left + 1, child.Top + 1) && form.Region.IsVisible(child.Right - 2, child.Bottom - 2), "control remains within solid surface: " + child.GetType().Name);
                    Region region = form.Region;
                    form.PlaceWithin(pet, screen); form.UpdateDisplay(State(false));
                    Check(object.ReferenceEquals(region, form.Region), "repeated reminder ticks reuse geometry");
                }
                foreach (Control control in form.Controls)
                {
                    Label label = control as Label;
                    if (label != null)
                    {
                        Size size = TextRenderer.MeasureText(label.Text, label.Font, new Size(label.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                        Check(size.Width <= label.Width && size.Height <= label.Height, "label fits at scale " + scale + ": " + label.Text);
                    }
                }
            }
            form.SetVisualScale(1);
            form.UpdateDisplay(State(true));
            Check(Field<Label>(form, "titleLabel").Text == "可以坐下啦" && Field<BubbleButton>(form, "confirmButton").Text == "我坐下了", "standing phase updates title and action");
            Check(Field<Label>(form, "timeLabel").Text.Contains("12 分钟"), "context time uses standing duration");
            var menu = Field<ContextMenuStrip>(form, "snoozeMenu");
            Check(menu.Items.Count == 3 && menu.Items[0].Text == "2 分钟后提醒" && menu.Items[2].Text == "10 分钟后提醒", "all snooze choices retained");
            Check(!menu.ShowImageMargin && menu.Renderer is BubbleMenuRenderer, "snooze menu uses matching surface with no icon gutter");
            var button = Field<BubbleButton>(form, "confirmButton"); int clicks = 0;
            button.Click += (_, __) => clicks++;
            typeof(BubbleButton).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(button, new object[] { new KeyEventArgs(Keys.Space) });
            typeof(BubbleButton).GetMethod("OnKeyUp", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(button, new object[] { new KeyEventArgs(Keys.Space) });
            Check(clicks == 1 && button.AccessibleRole == AccessibleRole.PushButton, "keyboard confirmation fires once and has button semantics");
            // A hidden reminder must not leave its snooze menu floating over the user's work.
            form.Location = new Point(-4000, -4000);
            menu.Show(new Point(-4000, -4000)); form.Hide();
            Check(!menu.Visible, "hiding reminder also closes its menu");
            form.SetVisualScale(1); form.PlaceWithin(new Rectangle(150, 260, 78, 78), new Rectangle(0, 0, 375, 400));
            Check(new Rectangle(0, 0, 375, 400).Contains(form.Bounds), "compact reminder fits a 375px work area");
            L10n.Language = "en"; form.UpdateDisplay(State(false));
            foreach (Control child in form.Controls)
            {
                var label = child as Label; if (label == null) continue;
                Size measured = TextRenderer.MeasureText(label.Text, label.Font, new Size(label.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                Check(measured.Height <= label.Height, "English label fits: " + label.Text);
            }
            L10n.Language = "zh-CN";
        }
        using (var speech = new PetSpeechForm())
        {
            speech.Say("好开心！再陪我一会儿。", new Rectangle(300, 300, 100, 100)); speech.Hide();
            foreach (Rectangle pet in new[] { new Rectangle(12, 8, 100, 100), new Rectangle(280, 280, 78, 78) })
            {
                Rectangle screen = new Rectangle(0, 0, 375, 400); speech.PlaceWithin(pet, screen);
                Check(screen.Contains(speech.Bounds), "social speech stays within narrow work area");
                Check(speech.Region != null && !speech.Region.IsVisible(0, 0), "social speech has genuinely rounded transparent corners");
                Check(Field<bool>(speech, "tailOnBottom") ? speech.Bottom <= pet.Top : speech.Top >= pet.Bottom, "social speech avoids covering pet");
            }
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                speech.SetVisualScale(scale);
                speech.PlaceWithin(new Rectangle(-800, 400, 112, 112), new Rectangle(-1920, -100, 1920, 1080));
                Check(Math.Abs(speech.Font.Size - 12 * scale) < .01f, "speech font scales with DPI " + scale);
                Check(speech.Region.IsVisible(speech.Width / 2, 20 * scale), "speech shape resizes with DPI " + scale);
            }
        }
        Console.WriteLine("PASS: " + checks + " bubble geometry, DPI, text, actions and nonactivation checks.");
        return 0;
    }
}
