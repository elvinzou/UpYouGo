using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;

internal static class PixelCatIntegrationTest
{
    private static object Field(object value, string name) { return value.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(value); }
    [STAThread]
    public static int Main()
    {
        Application.EnableVisualStyles();
        // No application context constructor: no tray, settings writes, startup or timers.
        var app = (ReminderContext)FormatterServices.GetUninitializedObject(typeof(ReminderContext));
        using (var form = new CompanionForm(app))
        {
            var timer = (Timer)Field(form, "animationTimer");
            timer.Stop();
            var atlas = (PixelCatAtlas)Field(form, "pixelCat");
            if (atlas == null || Field(form, "petFrames") != null) throw new Exception("Native companion did not select pixel atlas.");
            using (var actual = new Bitmap(128, 100))
            using (var expected = new Bitmap(128, 100))
            using (var ga = Graphics.FromImage(actual))
            using (var ge = Graphics.FromImage(expected))
            {
                typeof(CompanionForm).GetMethod("DrawCat", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form, new object[] { ga, new Rectangle(0, 0, 128, 100) });
                atlas.Draw(ge, new Rectangle(0, 0, 128, 100), 0, 1);
                for (int y = 0; y < 100; y++) for (int x = 0; x < 128; x++) if (actual.GetPixel(x, y) != expected.GetPixel(x, y)) throw new Exception("Native and preview rendering differ.");
            }
            form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.StandDue, ReminderPhase.Sitting, true, true, true, 0, 20, 1800, 600, 540, 1110, 62, 0, 1, DateTime.UtcNow));
            var motion = (PixelCatMotion)Field(form, "pixelMotion");
            if (!PixelCatPreferences.ReducedMotion && motion.CurrentAction != PixelCatMotion.Action.Stretch) throw new Exception("Reminder did not reach native animation.");
            form.UpdateDisplay(new ReminderSnapshot(ReminderProductState.Standing, ReminderPhase.Standing, true, true, false, 600, 0, 1800, 600, 540, 1110, 62, 0, 2, DateTime.UtcNow));
            if (motion.Frame != 0) throw new Exception("Confirmation did not return native companion to rest.");
            typeof(CompanionForm).GetMethod("TriggerTouchReaction", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(form, null);
            if (motion.CurrentAction != PixelCatMotion.Action.Touch) throw new Exception("Native click reaction did not select pixel touch.");
        }
        Console.WriteLine("PASS: native atlas selection, exact renderer parity, reminder, confirmation, touch; no user settings changed.");
        return 0;
    }
}
