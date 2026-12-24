using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

internal static class PixelCatTest
{
    private static int checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        checks++;
        Console.WriteLine("PASS: " + message);
    }

    public static int Main()
    {
        try
        {
            var motion = new PixelCatMotion(42);
            Check(motion.Frame == 0, "starts grounded at rest");
            motion.TouchAt(0);
            motion.Advance(.15);
            Check(motion.Frame == 21, "touch reaches a visible forward paw and nuzzle");
            motion.TouchAt(.16);
            Check(motion.Frame == 21, "repeated touch does not restart or snap");
            motion.Advance(.4);
            Check(motion.Frame == 22, "touch alternates the front paws");
            motion.Advance(2.1);
            Check(motion.CurrentAction == PixelCatMotion.Action.Touch, "repeated affection queues one more response");
            motion.Advance(4.4);
            Check(motion.Frame == 0, "affection finishes and returns to rest");
            motion.SetReminder(1, 5);
            motion.Advance(5.45);
            Check(motion.Frame == 24, "stretch passes through intermediate pose");
            motion.Advance(5.85);
            Check(motion.Frame == 26, "stretch holds full extension");
            Check(!motion.TouchAt(5.9), "reminder has priority over petting");
            motion.Advance(8);
            Check(motion.Frame == 0, "reminder returns to rest rather than looping continuously");
            motion.Advance(8);
            Check(motion.Frame == 0, "reminder has a quiet interval");
            motion.SetDragging(true, 9);
            motion.Advance(20);
            Check(motion.Frame == 0, "dragging interrupts and suspends automatic actions");
            motion.SetDragging(false, 20);
            motion.Advance(21);
            Check(motion.CurrentAction == PixelCatMotion.Action.Stretch, "reminder resumes after drag release");
            motion.SetReminder(0, 22);
            Check(motion.Frame == 0, "confirmation cancels reminder motion");
            motion.SetReminder(2, 23);
            Check(motion.CurrentAction == PixelCatMotion.Action.Settle, "sit reminder uses settling rather than stretching");
            motion.Configure(true, false, 24);
            motion.Advance(1000);
            Check(motion.Frame == 0, "reduced motion disables automatic animation");
            motion.SetReminder(0, 1000);
            motion.TouchAt(1001);
            Check(motion.Frame == 5, "reduced motion retains a static touch response");
            motion.Advance(1002);
            Check(motion.Frame == 0, "static response clears");
            motion.Configure(false, true, 1003);
            motion.Advance(1010);
            Check(motion.Frame == 0, "quiet profile delays idle actions");
            motion.Preview(PixelCatMotion.Action.Stretch, 2000);
            motion.Advance(2100);
            Check(motion.Frame == 0, "late timer tick catches up without stuck poses");
            motion.SetAttention(true);
            Check(motion.Frame == 16, "hover attention opens the eyes");
            motion.SetAttention(false);
            Check(motion.Frame == 0, "attention returns to rest");

            Check(motion.LookToward(-.5, 3000), "pointer triggers attentive look");
            motion.Advance(3000.3);
            Check(motion.Frame == 18, "head tilts toward left pointer");
            Check(!motion.LookToward(.5, 3000.31), "pointer movement does not restart current gesture");
            motion.Advance(3002);
            Check(motion.LookToward(.5, 3003), "attention can respond again after cooldown");
            motion.Advance(3003.3);
            Check(motion.Frame == 19, "head tilts toward right pointer");
            motion.Preview(PixelCatMotion.Action.Greet, 4000);
            motion.Advance(4000.6);
            Check(motion.Frame == 29, "greeting visibly reaches with front paw");
            motion.Preview(PixelCatMotion.Action.Yawn, 5000);
            motion.Advance(5000.9);
            Check(motion.Frame == 27, "yawn has its own expressive face");
            motion.Expressive = false;
            motion.Preview(PixelCatMotion.Action.Yawn, 6000);
            motion.Advance(6000.8);
            Check(motion.Frame < 16, "missing extension falls back to original actions");

            // Drive only the timer: no hover, touch, or preview commands.
            bool autonomous = true, quietAutonomous = true, startsVisible = true;
            for (int seed = 0; seed < 20; seed++)
            {
                for (int quiet = 0; quiet < 2; quiet++)
                {
                    var idle = new PixelCatMotion(seed);
                    idle.Configure(false, quiet == 1, 0);
                    bool head = false, tail = false;
                    int duration = quiet == 1 ? 55 : 25;
                    for (int tick = 0; tick <= duration * 20; tick++)
                    {
                        idle.Advance(tick / 20.0);
                        head |= idle.Frame == 18 || idle.Frame == 19;
                        tail |= idle.CurrentAction == PixelCatMotion.Action.Tail && idle.Frame == 14;
                        if (quiet == 0 && tick == 60)
                            startsVisible &= idle.CurrentAction == PixelCatMotion.Action.Look || idle.CurrentAction == PixelCatMotion.Action.Tail;
                    }
                    if (quiet == 0) autonomous &= head && tail;
                    else quietAutonomous &= head && tail;
                }
            }
            Check(startsVisible, "starts a visible autonomous gesture after three seconds without hover");
            Check(autonomous, "autonomously raises head and swishes tail within 25 seconds across 20 seeds");
            Check(quietAutonomous, "paused quiet profile still raises head and swishes tail without hover");
            var swish = new PixelCatMotion(1);
            swish.Preview(PixelCatMotion.Action.Tail, 0);
            swish.Advance(.8);
            Check(swish.CurrentAction == PixelCatMotion.Action.Tail && swish.Frame == 14, "tail returns through intermediate poses instead of snapping back");

            string root = AppDomain.CurrentDomain.BaseDirectory;
            using (var atlas = PixelCatAtlas.TryLoad(root))
            {
                Check(atlas != null && atlas.HasExpressive, "both production atlases load");
                using (var contact = new Bitmap(1024, 1280))
                using (var g = Graphics.FromImage(contact))
                using (var font = new Font("Segoe UI", 9))
                {
                    g.Clear(Color.FromArgb(246, 245, 241));
                    for (int frame = 0; frame < 32; frame++)
                    {
                        using (var cell = new Bitmap(128, 100, PixelFormat.Format32bppArgb))
                        using (var cg = Graphics.FromImage(cell))
                        {
                            atlas.Draw(cg, new Rectangle(0, 0, 128, 100), frame, 1);
                            Check(cell.GetPixel(0, 0).A == 0 && cell.GetPixel(127, 99).A == 0, "frame " + frame + " preserves transparent exterior");
                            int bottom = 0;
                            for (int y = 0; y < 100; y++) for (int x = 0; x < 128; x++) if (cell.GetPixel(x, y).A > 200) bottom = y;
                            Check(bottom >= 95 && bottom <= 98, "frame " + frame + " shares ground baseline");
                        }
                        int left = frame % 4 * 256, top = frame / 4 * 160;
                        g.FillRectangle(frame % 2 == 0 ? Brushes.White : Brushes.DimGray, left, top, 252, 156);
                        g.DrawString("FRAME " + frame.ToString("00"), font, frame % 2 == 0 ? Brushes.DimGray : Brushes.White, left + 10, top + 8);
                        atlas.Draw(g, new Rectangle(left + 40, top + 30, 172, 110), frame, 1);
                    }
                    contact.Save(Path.Combine(root, "qa", "pixel-cat-expressions.png"), ImageFormat.Png);
                }
            }
            Check(PixelCatAtlas.TryLoad(Path.Combine(root, "missing-assets")) == null, "missing atlas permits legacy fallback");
            Console.WriteLine("PASS: " + checks + " pixel cat checks");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
