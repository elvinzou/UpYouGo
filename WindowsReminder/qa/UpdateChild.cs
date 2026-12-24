using System;
using System.IO;
using System.Threading;
internal static class UpdateChild
{
    static void Main(string[] args)
    {
        if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ready.mode")))
            using (var signal = EventWaitHandle.OpenExisting(args[1])) signal.Set();
        Thread.Sleep(2000);
    }
}
