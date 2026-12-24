using System;
using System.IO;
using System.IO.Compression;
using System.Text;

internal static class UserDataBackupTest
{
    private static int checks;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        checks++;
    }

    public static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "UpYouGo-backup-test-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(root, "data");
        Directory.CreateDirectory(data);
        try
        {
            File.WriteAllText(Path.Combine(data, "settings.ini"), "language=en\nsittingSeconds=1800\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(data, "activity-hours.csv"), "v1,2026-09-28T00:00:00.0000000Z\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(data, "behavior-events.csv"), "v1,2026-09-28T00:00:00.0000000Z\n", Encoding.UTF8);
            string archive = Path.Combine(root, "backup.upyougo");
            File.WriteAllText(Path.Combine(data, "session-state.json"), "old-live-session");
            File.WriteAllText(Path.Combine(data, "session-state.json.bak"), "old-live-backup");
            UserDataBackup.Export(data, archive);
            using (var input = File.OpenRead(archive)) using (var zip = new ZipArchive(input, ZipArchiveMode.Read)) Check(zip.GetEntry("session-state.json") == null, "portable backup excludes process checkpoint");
            Check(File.Exists(archive), "export creates archive");
            File.WriteAllText(Path.Combine(data, "settings.ini"), "language=zh-CN\n");
            File.WriteAllText(Path.Combine(data, "activity-hours.csv"), "changed\n");
            UserDataBackup.StageRestore(data, archive);
            Check(UserDataBackup.HasPending(data), "restore waits until the app closes");
            string previous = UserDataBackup.ApplyPending(data);
            Check(!UserDataBackup.HasPending(data), "pending archive is cleared after apply");
            Check(!File.Exists(Path.Combine(data, "session-state.json")) && !File.Exists(Path.Combine(data, "session-state.json.bak")), "successful restore clears old process checkpoints");
            Check(File.ReadAllText(Path.Combine(previous, "session-state.json")) == "old-live-session", "pre-restore session is preserved in safety backup");
            Check(File.ReadAllText(Path.Combine(data, "settings.ini")).Contains("language=en"), "settings restored");
            Check(File.ReadAllText(Path.Combine(data, "activity-hours.csv")).StartsWith("v1,"), "statistics restored");
            Check(File.ReadAllText(Path.Combine(previous, "settings.ini")).Contains("language=zh-CN"), "previous settings preserved");
            Check(File.ReadAllText(Path.Combine(previous, "activity-hours.csv")).Contains("changed"), "previous statistics preserved");

            File.WriteAllText(Path.Combine(data, "settings.ini"), "language=en\nmarker=before-failure\n");
            File.WriteAllText(Path.Combine(data, "session-state.json"), "current-session");
            File.WriteAllText(Path.Combine(data, "session-state.json.bak"), "current-session-backup");
            UserDataBackup.StageRestore(data, archive);
            bool restoreFailed = false;
            using (var locked = new FileStream(Path.Combine(data, "session-state.json.bak"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try { UserDataBackup.ApplyPending(data); } catch (IOException) { restoreFailed = true; }
            }
            Check(restoreFailed && File.ReadAllText(Path.Combine(data, "settings.ini")).Contains("before-failure"), "restore failure rolls settings back");
            Check(File.ReadAllText(Path.Combine(data, "session-state.json")) == "current-session" && File.ReadAllText(Path.Combine(data, "session-state.json.bak")) == "current-session-backup", "restore failure rolls deleted session back with data");

            string invalid = Path.Combine(root, "invalid.upyougo");
            using (var stream = File.Create(invalid))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("../settings.ini").Open())) writer.Write("malicious");
                using (var writer = new StreamWriter(zip.CreateEntry("manifest.txt").Open())) writer.Write("UpYouGoBackup/1\n");
            }
            bool rejected = false;
            try { UserDataBackup.StageRestore(data, invalid); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && !UserDataBackup.HasPending(data), "unknown or escaping paths are rejected");

            using (var stream = new FileStream(archive, FileMode.Open, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Update))
            {
                zip.GetEntry("settings.ini").Delete();
                using (var writer = new StreamWriter(zip.CreateEntry("settings.ini").Open())) writer.Write("language=changed\n");
            }
            rejected = false;
            try { UserDataBackup.StageRestore(data, archive); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && File.ReadAllText(Path.Combine(data, "settings.ini")).Contains("language=en"), "checksum mismatch leaves current data intact");

            string settingsOnly = Path.Combine(root, "settings-only");
            Directory.CreateDirectory(settingsOnly);
            File.WriteAllText(Path.Combine(settingsOnly, "settings.ini"), "language=zh-CN\n");
            string settingsBackup = Path.Combine(root, "settings-only.upyougo");
            UserDataBackup.Export(settingsOnly, settingsBackup);
            File.WriteAllText(Path.Combine(data, "activity-hours.csv.bak"), "older stats\n");
            UserDataBackup.StageRestore(data, settingsBackup);
            previous = UserDataBackup.ApplyPending(data);
            Check(!File.Exists(Path.Combine(data, "activity-hours.csv")) && !File.Exists(Path.Combine(data, "activity-hours.csv.bak")), "absent statistics and stale sidecar are removed");
            Check(File.Exists(Path.Combine(previous, "activity-hours.csv.bak")), "removed sidecar is retained in safety backup");

            Console.WriteLine("PASS: " + checks + " backup and restore checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL after " + checks + ": " + ex); return 1; }
        finally { Directory.Delete(root, true); }
    }
}
