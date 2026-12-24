using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class PackageManifest
{
    public string Product { get; set; }
    public string Version { get; set; }
    public Dictionary<string, string> Files { get; set; }
}
internal sealed class InstalledState
{
    public string Current { get; set; }
    public string Previous { get; set; }
    public bool Pending { get; set; }
    public string SavedPrevious { get; set; }
}
internal static class InstallPaths
{
    public static string Root { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "UpYouGo"); } }
    public static string Quote(string value)
    {
        var result = new StringBuilder("\""); int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            result.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            result.Append(c); slashes = 0;
        }
        result.Append('\\', slashes * 2); return result.Append('"').ToString();
    }
    public static bool ValidVersion(string version) { Version parsed; return version != null && Regex.IsMatch(version, @"^\d+\.\d+\.\d+$") && Version.TryParse(version, out parsed); }
    public static string Child(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(":")) throw new IOException("安装包含无效路径。");
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("安装包路径超出目标目录。");
        string current = fullRoot.TrimEnd(Path.DirectorySeparatorChar);
        if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("安装目录不能是链接目录。");
        foreach (string part in path.Substring(fullRoot.Length).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("安装路径不能包含链接。");
        }
        return path;
    }
    public static string Hash(string path)
    { using (var stream = File.OpenRead(path)) using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(); }
    public static void AtomicWrite(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, text, Encoding.UTF8);
        if (File.Exists(path)) File.Replace(temporary, path, path + ".bak"); else File.Move(temporary, path);
    }
}
internal sealed class InstallStore
{
    public readonly string Root;
    public InstallStore(string root) { Root = Path.GetFullPath(root); }
    public InstalledState Read()
    {
        string file = InstallPaths.Child(Root, "installation.json");
        if (!File.Exists(file)) return new InstalledState();
        InstalledState state = new JavaScriptSerializer().Deserialize<InstalledState>(File.ReadAllText(file));
        if (state == null || (state.Current != null && !InstallPaths.ValidVersion(state.Current)) || (state.Previous != null && !InstallPaths.ValidVersion(state.Previous)) || (state.SavedPrevious != null && !InstallPaths.ValidVersion(state.SavedPrevious))) throw new IOException("安装状态损坏，停止更新以保留原版本。");
        return state;
    }
    public string App(string version)
    {
        if (!InstallPaths.ValidVersion(version)) throw new IOException("版本号无效。");
        return InstallPaths.Child(Root, "versions/" + version + "/UpYouGo.exe");
    }
    public void Write(InstalledState state) { InstallPaths.AtomicWrite(InstallPaths.Child(Root, "installation.json"), new JavaScriptSerializer().Serialize(state)); }
    public static PackageManifest Inspect(string zipPath)
    {
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            var manifestEntry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/') == "UpYouGo/update-manifest.json");
            if (manifestEntry == null || manifestEntry.Length > 65536) throw new IOException("请选择新版 UpYouGo 完整更新 ZIP。");
            PackageManifest manifest;
            using (var reader = new StreamReader(manifestEntry.Open())) manifest = new JavaScriptSerializer().Deserialize<PackageManifest>(reader.ReadToEnd());
            if (manifest == null || manifest.Product != "UpYouGo" || !InstallPaths.ValidVersion(manifest.Version) || manifest.Files == null || !manifest.Files.ContainsKey("UpYouGo.exe") || manifest.Files.Count > 100) throw new IOException("更新包清单无效。");
            foreach (string required in new[] { "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll", "Assets/app.ico" })
                if (!manifest.Files.ContainsKey(required)) throw new IOException("更新包缺少运行文件：" + required);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in manifest.Files.Keys)
            {
                if (key.Contains("\\") || key.Split('/').Any(p => p == "." || p == ".." || p.Length == 0 || p.TrimEnd(' ', '.') != p) || !keys.Add(key)) throw new IOException("更新包清单路径无效。");
                InstallPaths.Child(Path.Combine(Path.GetTempPath(), "UpYouGo-validation"), key);
            }
            long total = 0; var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                string canonical = entry.FullName.Replace('\\', '/');
                if (canonical.EndsWith("/")) continue;
                if (!canonical.StartsWith("UpYouGo/", StringComparison.Ordinal) || !seen.Add(canonical)) throw new IOException("更新包包含重复或无效条目。");
                string name = canonical.Substring(8);
                if (name == "update-manifest.json") continue;
                if (!manifest.Files.ContainsKey(name) || !Regex.IsMatch(manifest.Files[name], "^[a-fA-F0-9]{64}$")) throw new IOException("更新包文件与清单不一致。");
                InstallPaths.Child(Path.Combine(Path.GetTempPath(), "UpYouGo-validation"), name);
                total += entry.Length;
                if (entry.Length > 100 * 1024 * 1024 || total > 200 * 1024 * 1024) throw new IOException("更新包过大。");
            }
            if (seen.Count != manifest.Files.Count + 1) throw new IOException("更新包缺少文件。");
            return manifest;
        }
    }
    public PackageManifest Stage(string zipPath)
    {
        PackageManifest manifest = Inspect(zipPath);
        string stage = InstallPaths.Child(Root, "staging/" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            foreach (var pair in manifest.Files)
            {
                string file = InstallPaths.Child(stage, pair.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (var input = zip.Entries.Single(e => e.FullName.Replace('\\', '/') == "UpYouGo/" + pair.Key).Open()) using (var output = new FileStream(file, FileMode.CreateNew)) input.CopyTo(output);
                if (!string.Equals(InstallPaths.Hash(file), pair.Value, StringComparison.OrdinalIgnoreCase)) throw new IOException("文件校验失败：" + pair.Key + "。当前版本未改动。");
            }
        }
        File.WriteAllText(InstallPaths.Child(stage, "update-manifest.json"), new JavaScriptSerializer().Serialize(manifest));
        string destination = InstallPaths.Child(Root, "versions/" + manifest.Version);
        if (Directory.Exists(destination))
        {
            if (Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Length != manifest.Files.Count + 1) throw new IOException("已有版本包含额外文件，请使用新版本号。");
            foreach (var pair in manifest.Files)
            {
                string file = InstallPaths.Child(destination, pair.Key);
                if (!File.Exists(file) || !string.Equals(InstallPaths.Hash(file), pair.Value, StringComparison.OrdinalIgnoreCase)) throw new IOException("该版本号已有不同内容，请使用新版本号发布。");
            }
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            // Both resolved absolute paths were checked under this installation root; rename on the same volume.
            Directory.Move(stage, destination);
        }
        return manifest;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
    public void VerifyVersion(string version)
    {
        string directory = Path.GetDirectoryName(App(version));
        var manifest = new JavaScriptSerializer().Deserialize<PackageManifest>(File.ReadAllText(InstallPaths.Child(directory, "update-manifest.json")));
        if (manifest == null || manifest.Version != version || manifest.Product != "UpYouGo" || manifest.Files == null || !manifest.Files.ContainsKey("UpYouGo.exe")) throw new IOException("已安装版本清单损坏。");
        foreach (var pair in manifest.Files)
        {
            string file = InstallPaths.Child(directory, pair.Key);
            if (!File.Exists(file) || !string.Equals(InstallPaths.Hash(file), pair.Value, StringComparison.OrdinalIgnoreCase)) throw new IOException("已安装版本校验失败：" + pair.Key);
        }
    }
    // The injected activation callback makes upgrade/failure/rollback testable without touching a real app.
    public void Activate(string version, Func<string, bool> startAndCheck)
    {
        InstalledState old = Read();
        VerifyVersion(version);
        Write(new InstalledState { Current = version, Previous = old.Current, SavedPrevious = old.Previous, Pending = true });
        bool ready = false;
        try { ready = startAndCheck(App(version)); }
        finally
        {
            if (ready) Write(new InstalledState { Current = version, Previous = old.Current == version ? old.Previous : old.Current, Pending = false });
            else Write(old);
        }
        if (!ready) throw new IOException("启动验证失败，未启用该版本；已恢复更新前的安装状态。");
    }
    public string RecoverInterrupted()
    {
        InstalledState state = Read();
        if (state.Pending)
        {
            state.Current = state.Previous; state.Previous = state.SavedPrevious; state.SavedPrevious = null; state.Pending = false; Write(state);
        }
        return state.Current;
    }
}
