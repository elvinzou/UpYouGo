using System;
using System.IO;
using System.Web.Script.Serialization;
internal static class LauncherProbe
{
    static void Main(string[] args) { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "received.json"), new JavaScriptSerializer().Serialize(args)); }
}
