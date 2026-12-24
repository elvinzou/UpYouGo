using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// Only these local, user-owned files belong in a portable backup. Calendar caches can be downloaded again.
internal static class UserDataBackup
{
    private const string Header = "UpYouGoBackup/1";
    private const string PendingName = "restore-pending.upyougo";
    private const long MaxFileBytes = 32L * 1024 * 1024;
    private const long MaxArchiveBytes = 64L * 1024 * 1024;
    private static readonly string[] Names = { "settings.ini", "activity-hours.csv", "behavior-events.csv", "activity-hours.csv.bak", "behavior-events.csv.bak" };

    public static bool HasPending(string dataDirectory) { return File.Exists(Path.Combine(dataDirectory, PendingName)); }

    public static void Export(string dataDirectory, string destination)
    {
        if (!File.Exists(Path.Combine(dataDirectory, Names[0]))) throw new IOException("Settings have not been saved.");
        string full = Path.GetFullPath(destination);
        foreach (string name in Names.Concat(new[] { PendingName }))
            if (string.Equals(full, Path.GetFullPath(Path.Combine(dataDirectory, name)), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a backup file outside the active data files.");
        Directory.CreateDirectory(Path.GetDirectoryName(full));
        string temporary = full + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var manifest = new StringBuilder(Header).Append('\n');
                foreach (string name in Names)
                {
                    string path = Path.Combine(dataDirectory, name);
                    if (!File.Exists(path)) continue;
                    var info = new FileInfo(path);
                    if (info.Length > MaxFileBytes) throw new InvalidDataException("Data file is too large: " + name);
                    byte[] bytes = File.ReadAllBytes(path);
                    manifest.Append(name).Append('=').Append(Hash(bytes)).Append('\n');
                    var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                    using (var target = entry.Open()) target.Write(bytes, 0, bytes.Length);
                }
                var index = archive.CreateEntry("manifest.txt", CompressionLevel.Optimal);
                byte[] text = Encoding.UTF8.GetBytes(manifest.ToString());
                using (var target = index.Open()) target.Write(text, 0, text.Length);
            }
            if (new FileInfo(temporary).Length > MaxArchiveBytes) throw new InvalidDataException("Backup is too large.");
            Validate(temporary);
            if (File.Exists(full)) File.Replace(temporary, full, null);
            else File.Move(temporary, full);
        }
        finally { TryDelete(temporary); }
    }

    public static void StageRestore(string dataDirectory, string source)
    {
        Validate(source);
        Directory.CreateDirectory(dataDirectory);
        string pending = Path.Combine(dataDirectory, PendingName);
        string temporary = pending + ".tmp";
        try
        {
            File.Copy(source, temporary, true);
            Validate(temporary);
            if (File.Exists(pending)) File.Replace(temporary, pending, null);
            else File.Move(temporary, pending);
        }
        finally { TryDelete(temporary); }
    }

    // Called only after the old ApplicationContext has closed, while the single-instance mutex is held.
    public static string ApplyPending(string dataDirectory)
    {
        string pending = Path.Combine(dataDirectory, PendingName);
        if (!File.Exists(pending)) return null;
        string backupDirectory = null;
        var installed = new List<string>();
        var restoreNames = Names.Concat(new[] { "session-state.json", "session-state.json.bak", "session-state.json.tmp" }).ToArray();
        try
        {
            Dictionary<string, byte[]> files = Validate(pending);
            backupDirectory = Path.Combine(dataDirectory, "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(backupDirectory);
            foreach (string name in restoreNames)
            {
                string current = Path.Combine(dataDirectory, name);
                if (File.Exists(current)) File.Copy(current, Path.Combine(backupDirectory, name));
            }
            foreach (var pair in files)
            {
                string current = Path.Combine(dataDirectory, pair.Key);
                string temporary = current + ".restore.tmp";
                try
                {
                    File.WriteAllBytes(temporary, pair.Value);
                    if (File.Exists(current)) File.Replace(temporary, current, null);
                    else File.Move(temporary, current);
                    installed.Add(pair.Key);
                }
                finally { TryDelete(temporary); }
            }
            foreach (string name in restoreNames)
            {
                if (files.ContainsKey(name)) continue;
                string current = Path.Combine(dataDirectory, name);
                if (File.Exists(current)) { File.Delete(current); installed.Add(name); }
            }
            File.Delete(pending);
            return backupDirectory;
        }
        catch
        {
            foreach (string name in installed)
            {
                string previous = backupDirectory == null ? null : Path.Combine(backupDirectory, name);
                string current = Path.Combine(dataDirectory, name);
                if (previous != null && File.Exists(previous)) File.Copy(previous, current, true);
                else TryDelete(current);
            }
            TryDelete(pending);
            throw;
        }
    }

    private static Dictionary<string, byte[]> Validate(string path)
    {
        if (new FileInfo(path).Length > MaxArchiveBytes) throw new InvalidDataException("Backup is too large.");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using (var stream = File.OpenRead(path))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            if (archive.Entries.Count < 2 || archive.Entries.Count > Names.Length + 1) throw new InvalidDataException("Unexpected backup contents.");
            foreach (var entry in archive.Entries)
            {
                if (entry.Length > MaxFileBytes || files.ContainsKey(entry.FullName) ||
                    (entry.FullName != "manifest.txt" && !Names.Contains(entry.FullName)))
                    throw new InvalidDataException("Unexpected backup entry: " + entry.FullName);
                using (var input = entry.Open())
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[8192]; int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (output.Length + read > MaxFileBytes) throw new InvalidDataException("Backup entry is too large.");
                        output.Write(buffer, 0, read);
                    }
                    files.Add(entry.FullName, output.ToArray());
                }
            }
        }
        byte[] index;
        if (!files.TryGetValue("manifest.txt", out index) || !files.ContainsKey(Names[0])) throw new InvalidDataException("Backup is missing settings or manifest.");
        string[] lines = Encoding.UTF8.GetString(index).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != files.Count || lines[0] != Header) throw new InvalidDataException("Unsupported backup format.");
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in lines.Skip(1))
        {
            int equals = line.IndexOf('=');
            if (equals < 1) throw new InvalidDataException("Invalid backup manifest.");
            string name = line.Substring(0, equals);
            byte[] contents;
            if (!files.TryGetValue(name, out contents) || !listed.Add(name) ||
                !string.Equals(Hash(contents), line.Substring(equals + 1), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Backup checksum mismatch: " + name);
        }
        files.Remove("manifest.txt");
        if (listed.Count != files.Count) throw new InvalidDataException("Backup manifest is incomplete.");
        return files;
    }

    private static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }
    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
}
