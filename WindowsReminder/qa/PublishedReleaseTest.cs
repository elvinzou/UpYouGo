using System;
using System.IO;
internal static class PublishedReleaseTest
{
    static int Main(string[] args)
    {
        string package = null;
        try
        {
            var release = ReleaseUpdates.Check(ReleaseUpdates.DefaultRepository,"0.0.0");
            if (release == null || release.Version != args[0]) throw new Exception("Public latest version differs");
            package = ReleaseUpdates.Download(release,null);
            var manifest = InstallStore.Inspect(package);
            if (manifest.Version != release.Version) throw new Exception("Asset version differs");
            if (!string.Equals(InstallPaths.Hash(package),args[1],StringComparison.OrdinalIgnoreCase)) throw new Exception("Published ZIP differs from tested local artifact");
            var store = new InstallStore(Path.Combine(Path.GetTempPath(),"UpYouGo-published-check-"+Guid.NewGuid().ToString("N")));
            store.Stage(package); store.VerifyVersion(release.Version);
            Console.WriteLine("PASS: anonymous production updater discovers " + release.Version + ", downloads exact published ZIP and verifies every payload file."); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { if(package != null && File.Exists(package)) File.Delete(package); }
    }
}
