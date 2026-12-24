using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
internal static class LauncherTest
{
    static int Main(string[] args)
    {
        try
        {
            string root = Path.Combine(Path.GetTempPath(), "UpYouGo-launcher-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root); File.Copy(args[0], Path.Combine(root, "UpYouGo.exe"));
            var store = new InstallStore(root);
            foreach (string version in new[] { "1.0.0", "1.1.0" }) { Directory.CreateDirectory(Path.GetDirectoryName(store.App(version))); File.Copy(args[1], store.App(version)); }
            string[] expected = { "--startup", "路径 with space", @"C:\ending\", "a\"b", "" };
            foreach (string version in new[] { "1.0.0", "1.1.0" })
            {
                store.Write(new InstalledState { Current = version });
                using (var launcher = Process.Start(new ProcessStartInfo(Path.Combine(root, "UpYouGo.exe"), string.Join(" ", expected.Select(InstallPaths.Quote))) { UseShellExecute = false }))
                    if (!launcher.WaitForExit(5000) || launcher.ExitCode != 0) throw new Exception("Launcher did not exit normally");
                string result = Path.Combine(Path.GetDirectoryName(store.App(version)), "received.json");
                for (int i=0; i<50 && !File.Exists(result); i++) Thread.Sleep(100);
                string[] actual = new JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(result));
                if (!expected.SequenceEqual(actual)) throw new Exception("Forwarded arguments differ");
            }
            Console.WriteLine("PASS: stable launcher follows two version pointers and preserves all five arguments. " + root); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
