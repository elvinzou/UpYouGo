using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
internal static class InstallerTest
{
    static int checks;
    static string root;
    static void Check(bool test, string name) { if (!test) throw new Exception(name); checks++; }
    static void Reject(Action action, string name) { bool rejected = false; try { action(); } catch { rejected = true; } Check(rejected, name); }
    static string Package(string version, string change, bool backslash, string fault)
    {
        string zip = Path.Combine(root, Guid.NewGuid().ToString("N") + ".zip");
        var files = new Dictionary<string, byte[]>();
        foreach (string file in new[] { "UpYouGo.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll", "Assets/app.ico" }) files.Add(file, Encoding.UTF8.GetBytes(file + change));
        if (fault == "traversal") files.Add("../escaped.txt", new byte[] {1});
        if (fault == "case") files.Add("upyougo.exe", new byte[] {1});
        var manifest = new PackageManifest { Product = "UpYouGo", Version = version, Files = new Dictionary<string,string>() };
        foreach (var pair in files) using (var sha = System.Security.Cryptography.SHA256.Create()) manifest.Files.Add(pair.Key, BitConverter.ToString(sha.ComputeHash(pair.Value)).Replace("-", "").ToLowerInvariant());
        if (fault == "runtime") { files.Remove("WebView2Loader.dll"); manifest.Files.Remove("WebView2Loader.dll"); }
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var pair in files)
            {
                if (fault == "missing" && pair.Key == "UpYouGo.exe") continue;
                string name = "UpYouGo/" + pair.Key;
                if (backslash) name = name.Replace('/', '\\');
                using (var stream = archive.CreateEntry(name).Open()) { byte[] bytes = fault == "hash" ? new byte[] {2} : pair.Value; stream.Write(bytes,0,bytes.Length); }
                if (fault == "duplicate" && pair.Key == "UpYouGo.exe") archive.CreateEntry(name);
            }
            using (var writer = new StreamWriter(archive.CreateEntry(backslash ? @"UpYouGo\update-manifest.json" : "UpYouGo/update-manifest.json").Open())) writer.Write(new JavaScriptSerializer().Serialize(manifest));
        }
        return zip;
    }
    [DllImport("shell32.dll", SetLastError=true)] static extern IntPtr CommandLineToArgvW([MarshalAs(UnmanagedType.LPWStr)] string command, out int count);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr value);
    static void QuoteCheck(string value)
    {
        int count; IntPtr argv = CommandLineToArgvW("test.exe " + InstallPaths.Quote(value), out count);
        try { Check(count == 2 && Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size)) == value, "argv round trip"); } finally { LocalFree(argv); }
    }
    static int Main(string[] args)
    {
        try
        {
            root = Path.Combine(Path.GetTempPath(), "UpYouGo-install-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            var store = new InstallStore(Path.Combine(root, "安装目录 with spaces"));
            Check(store.Read().Current == null, "empty state");
            string setupSource = Path.Combine(root, "setup-source.exe");
            string maintenance = Path.Combine(store.Root, "Maintenance.exe");
            Directory.CreateDirectory(store.Root);
            File.WriteAllText(setupSource, "new-maintenance");
            File.WriteAllText(maintenance, "old-maintenance");
            InstallRuntime.ReplaceMaintenanceExecutable(setupSource, maintenance);
            Check(File.ReadAllText(maintenance) == "new-maintenance", "maintenance executable content installed");
            Check(File.ReadAllText(maintenance + ".bak") == "old-maintenance", "previous maintenance executable retained for recovery");
            File.WriteAllText(setupSource, "newer-maintenance");
            InstallRuntime.ReplaceMaintenanceExecutable(setupSource, maintenance);
            Check(File.ReadAllText(maintenance) == "newer-maintenance" && File.ReadAllText(maintenance + ".bak") == "new-maintenance", "maintenance can be replaced repeatedly");
            string first = Package("1.0.0", "a", false, "");
            store.Stage(first); store.Activate("1.0.0", _ => true);
            Check(store.Read().Current == "1.0.0" && store.Read().Previous == null, "first install");
            store.Stage(first); Check(Directory.GetDirectories(Path.Combine(store.Root, "staging")).Length == 0, "same version leaves no staging");
            Reject(() => store.Stage(Package("1.0.0", "different", false, "")), "immutable version");
            foreach (string fault in new[] { "hash", "missing", "duplicate", "traversal", "runtime", "case" })
            {
                Reject(() => store.Stage(Package("1.1.0", "", false, fault)), fault);
                Check(store.Read().Current == "1.0.0", "rejection preserves pointer");
            }
            Check(!File.Exists(Path.Combine(store.Root, "escaped.txt")), "no zip slip");
            store.Stage(Package("1.1.0", "b", true, ""));
            Reject(() => store.Activate("1.1.0", _ => false), "readiness failure");
            Check(store.Read().Current == "1.0.0" && !store.Read().Pending, "failed activation rollback");
            Reject(() => store.Activate("1.1.0", _ => { throw new IOException("simulated launch failure"); }), "start exception");
            Check(store.Read().Current == "1.0.0", "exception rollback");
            store.Activate("1.1.0", _ => true); Check(store.Read().Previous == "1.0.0", "upgrade retains previous");
            store.Activate("1.0.0", _ => true); Check(store.Read().Current == "1.0.0" && store.Read().Previous == "1.1.0", "manual rollback");
            store.Write(new InstalledState { Current = "1.2.0", Previous = "1.0.0", SavedPrevious = "1.1.0", Pending = true });
            Check(store.RecoverInterrupted() == "1.0.0" && store.Read().Previous == "1.1.0", "interrupted journal recovery");
            File.AppendAllText(store.App("1.1.0"), "corruption");
            Reject(() => store.Activate("1.1.0", _ => true), "corrupt rollback version");
            Check(store.Read().Current == "1.0.0", "corrupt rollback retains current");
            foreach (string value in new[] { "", "plain", "路径 with spaces", @"C:\ending\", "a\"b", "a\\\"b", " ", "\\\\" }) QuoteCheck(value);
            string verified = Path.Combine(root, "verified package"); var real = new InstallStore(verified); var packaged = real.Stage(args[0]); real.VerifyVersion(packaged.Version); Check(File.Exists(real.App(packaged.Version)), "real package manifest and all hashes");
            Check(!InstallRuntime.StartAndCheck(args[1], 500), "owned child readiness timeout");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(args[1]), "ready.mode"), "ready");
            Check(InstallRuntime.StartAndCheck(args[1], 3000), "ready event handshake");
            Console.WriteLine("PASS: " + checks + " installer checks. Isolated artifacts: " + root); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
