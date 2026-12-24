using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
internal static class SetupVisualTest
{
    [STAThread] static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        using (var form = new SetupForm())
        {
            form.Show(); Application.DoEvents();
            using (var bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height)); bitmap.Save(args[0]); }
            form.Close();
        }
    }
}
