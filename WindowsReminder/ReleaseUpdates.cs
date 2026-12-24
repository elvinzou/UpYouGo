using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class AvailableRelease
{
    public string Version, Notes, DownloadUrl, ChecksumUrl;
}
internal static class ReleaseUpdates
{
    public const string DefaultRepository = "elvinzou/upyougo-releases";
    public const string PackageName = "UpYouGo-Windows-x64.zip";
    static string Registration { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UpYouGo", "installation-location.txt"); } }
    public static string DefaultInstallRoot
    {
        get
        {
            try { if (File.Exists(Registration)) { string root = File.ReadAllText(Registration).Trim(); if (Path.IsPathRooted(root) && File.Exists(Path.Combine(root, "installation.json"))) return root; } } catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "UpYouGo");
        }
    }
    public static string DiscoverRoot(string executable)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(executable));
        if (directory.Parent != null && directory.Parent.Name == "versions" && directory.Parent.Parent != null && File.Exists(Path.Combine(directory.Parent.Parent.FullName, "installation.json"))) return directory.Parent.Parent.FullName;
        return DefaultInstallRoot;
    }
    public static void Register(string root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Registration)); File.WriteAllText(Registration, Path.GetFullPath(root));
    }
    public static string Repository(string root)
    {
        string file = Path.Combine(root, "update-repository.txt");
        string repository = File.Exists(file) ? NormalizeRepository(File.ReadAllText(file).Trim()) : DefaultRepository;
        // Migrate the default used before the public release channel existed.
        return string.Equals(repository,"elvinzou/lumbar-reminder",StringComparison.OrdinalIgnoreCase) ? DefaultRepository : repository;
    }
    public static string NormalizeRepository(string value)
    {
        value = value.Trim().Replace("https://github.com/", "").TrimEnd('/');
        if (value.EndsWith(".git")) value = value.Substring(0,value.Length-4);
        if (!Regex.IsMatch(value, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")) throw new IOException("请输入 GitHub 仓库，例如 owner/repository。");
        return value;
    }
    sealed class Client : WebClient
    {
        protected override WebRequest GetWebRequest(Uri address)
        {
            var request = (HttpWebRequest)base.GetWebRequest(address);
            request.Timeout = 20000; request.ReadWriteTimeout = 20000; return request;
        }
    }
    static Client Network()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var client = new Client(); client.Encoding = System.Text.Encoding.UTF8; client.Headers[HttpRequestHeader.UserAgent] = "UpYouGo-Updater"; return client;
    }
    public static AvailableRelease Check(string repository, string current)
    {
        repository = NormalizeRepository(repository);
        try
        {
            using (var client = Network()) return Parse(client.DownloadString("https://api.github.com/repos/" + repository + "/releases/latest"), repository, current);
        }
        catch (WebException ex)
        {
            var response = ex.Response as HttpWebResponse;
            if (response != null && response.StatusCode == HttpStatusCode.NotFound) throw new IOException("尚未找到公开正式版本，请先在此仓库发布 Release 并上传更新包。");
            throw new IOException("暂时无法连接 GitHub，请稍后重试或选择本地更新包。", ex);
        }
    }
    public static AvailableRelease Parse(string json, string repository, string current)
    {
        var serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
        var item = serializer.Deserialize<Dictionary<string,object>>(json);
        if (item.ContainsKey("draft") && (bool)item["draft"] || item.ContainsKey("prerelease") && (bool)item["prerelease"]) return null;
        string tag = item["tag_name"] as string; string version = tag == null ? "" : tag.TrimStart('v','V'); Version parsed;
        if (!Regex.IsMatch(version, @"^\d+\.\d+\.\d+$") || !Version.TryParse(version,out parsed)) throw new IOException("发布版本号必须为 v主版本.次版本.修订号。");
        if (current != null && parsed <= new Version(current)) return null;
        var release = new AvailableRelease { Version = version, Notes = item.ContainsKey("body") ? item["body"] as string : "" };
        foreach (Dictionary<string,object> asset in (IEnumerable)item["assets"])
        {
            string name = asset["name"] as string, url = asset["browser_download_url"] as string;
            if (name != PackageName && name != PackageName + ".sha256") continue;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "https" || uri.Host != "github.com" || !uri.AbsolutePath.StartsWith("/" + repository + "/releases/download/",StringComparison.Ordinal)) throw new IOException("发布资源地址与仓库不一致。");
            if (name == PackageName) release.DownloadUrl = url; else release.ChecksumUrl = url;
        }
        if (release.DownloadUrl == null || release.ChecksumUrl == null) throw new IOException("此版本缺少完整更新 ZIP 或 SHA-256 校验文件。");
        return release;
    }
    public static string Download(AvailableRelease release, Action<int> progress)
    {
        string path = Path.Combine(Path.GetTempPath(), "UpYouGo-download-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            using (var client = Network())
            {
                string hash = client.DownloadString(release.ChecksumUrl).Trim().Split(new[] {' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)[0];
                if (!Regex.IsMatch(hash, "^[a-fA-F0-9]{64}$")) throw new IOException("发布校验文件无效。");
                using (var input = client.OpenRead(release.DownloadUrl)) using (var output = File.Create(path))
                {
                    byte[] buffer = new byte[65536]; int count; long total = 0, length;
                    long.TryParse(client.ResponseHeaders[HttpResponseHeader.ContentLength],out length);
                    while ((count = input.Read(buffer,0,buffer.Length)) > 0)
                    {
                        total += count; if (total > 200L*1024*1024) throw new IOException("更新包超过大小限制。");
                        output.Write(buffer,0,count); if (progress != null) progress(length > 0 ? (int)Math.Min(100,total*100/length) : -1);
                    }
                }
                using (var input = File.OpenRead(path)) using (var sha = SHA256.Create())
                    if (!string.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-",""),hash,StringComparison.OrdinalIgnoreCase)) throw new IOException("下载校验失败，当前版本未改动，请重试。");
            }
            return path;
        }
        catch { if (File.Exists(path)) File.Delete(path); throw; }
    }
}
