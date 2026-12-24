using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
internal static class AppUpdateSmoke
{
    static int Main(string[] args)
    {
        Process owned = null;
        try
        {
            string signalName = @"Local\UpYouGo.Ready." + Guid.NewGuid().ToString("N");
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, signalName))
            {
                owned = Process.Start(new ProcessStartInfo(args[0], "--update-ready-event " + signalName) { UseShellExecute = false });
                if (!ready.WaitOne(30000) || owned.HasExited) throw new Exception("Real WebView navigation did not signal readiness");
                Thread.Sleep(2200);
                using (var stop = EventWaitHandle.OpenExisting(@"Local\UpYouGo.Stop." + owned.Id)) stop.Set();
                if (!owned.WaitForExit(12000)) throw new Exception("Graceful stop failed");
                if (owned.ExitCode != 0) throw new Exception("App exit failed");
            }
            string hours = Path.Combine(args[1], "LumbarReminder", "activity-hours.csv");
            if (!File.Exists(hours) || new FileInfo(hours).Length == 0) throw new Exception("Activity was not flushed");
            string events = Path.Combine(args[1], "LumbarReminder", "behavior-events.csv");
            if (!File.Exists(events)) throw new Exception("Behavior data missing");
            Console.WriteLine("PASS: real app WebView readiness, named-event graceful exit, statistics flush; isolated data at " + args[1]);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { if (owned != null) { if (!owned.HasExited) { owned.Kill(); owned.WaitForExit(5000); } owned.Dispose(); } }
    }
}
