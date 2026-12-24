using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
internal static class ReleaseUpdatesTest
{
    static int count;
    static void Check(bool test,string label) { if (!test) throw new Exception(label); count++; }
    static void Reject(Action action,string label) { bool rejected=false; try { action(); } catch { rejected=true; } Check(rejected,label); }
    static string Json(string version,bool preview,bool omit,string repo)
    {
        var assets = new List<object>();
        assets.Add(new { name=ReleaseUpdates.PackageName, browser_download_url="https://github.com/"+repo+"/releases/download/v"+version+"/"+ReleaseUpdates.PackageName });
        if (!omit) assets.Add(new { name=ReleaseUpdates.PackageName+".sha256", browser_download_url="https://github.com/"+repo+"/releases/download/v"+version+"/"+ReleaseUpdates.PackageName+".sha256" });
        return new JavaScriptSerializer().Serialize(new { tag_name="v"+version, draft=false, prerelease=preview, body="更新说明", assets=assets });
    }
    static void Download(bool corrupt)
    {
        var portProbe = new TcpListener(IPAddress.Loopback,0); portProbe.Start(); int port=((IPEndPoint)portProbe.LocalEndpoint).Port; portProbe.Stop();
        string origin="http://127.0.0.1:"+port+"/";
        byte[] payload=Encoding.UTF8.GetBytes("isolated update fixture"); string hash;
        using(var sha=SHA256.Create()) hash=BitConverter.ToString(sha.ComputeHash(payload)).Replace("-","");
        using(var server=new HttpListener())
        {
            server.Prefixes.Add(origin); server.Start();
            var task=Task.Run(() => { for(int i=0;i<2;i++) { var context=server.GetContext(); byte[] bytes=i==0?Encoding.UTF8.GetBytes(corrupt?new string('0',64):hash):payload; context.Response.ContentLength64=bytes.Length; context.Response.OutputStream.Write(bytes,0,bytes.Length); context.Response.Close(); } });
            string downloaded=null;
            try
            {
                var release=new AvailableRelease { ChecksumUrl=origin+"hash", DownloadUrl=origin+"zip" };
                if(corrupt) Reject(()=>ReleaseUpdates.Download(release,null),"download hash rejection");
                else { downloaded=ReleaseUpdates.Download(release,null); Check(File.ReadAllText(downloaded)=="isolated update fixture","download and checksum"); }
                task.GetAwaiter().GetResult();
            }
            finally { if(downloaded!=null) File.Delete(downloaded); server.Stop(); }
        }
    }
    static int Main()
    {
        try
        {
            const string repo="owner/product";
            Check(ReleaseUpdates.NormalizeRepository("https://github.com/owner/product.git")==repo,"repository normalization");
            Reject(()=>ReleaseUpdates.NormalizeRepository("owner/repo/extra"),"bad repository");
            Check(ReleaseUpdates.Parse(Json("1.2.0",false,false,repo),repo,"1.1.0").Notes=="更新说明","newer release");
            Check(ReleaseUpdates.Parse(Json("1.1.0",false,false,repo),repo,"1.1.0")==null,"same version");
            Check(ReleaseUpdates.Parse(Json("1.0.0",false,false,repo),repo,"1.1.0")==null,"older release");
            Check(ReleaseUpdates.Parse(Json("2.0.0",true,false,repo),repo,"1.1.0")==null,"ignore prerelease");
            Reject(()=>ReleaseUpdates.Parse(Json("2.0.0",false,true,repo),repo,"1.1.0"),"missing checksum asset");
            Reject(()=>ReleaseUpdates.Parse(Json("2.0.0",false,false,"wrong/repo"),repo,"1.1.0"),"wrong asset repository");
            string root=Path.Combine(Path.GetTempPath(),"UpYouGo-custom-root-"+Guid.NewGuid().ToString("N"),"自定义 folder");
            Directory.CreateDirectory(Path.Combine(root,"versions","1.1.0")); File.WriteAllText(Path.Combine(root,"installation.json"),"{}");
            Check(ReleaseUpdates.DiscoverRoot(Path.Combine(root,"versions","1.1.0","UpYouGo.exe"))==root,"custom root discovery");
            File.WriteAllText(Path.Combine(root,"update-repository.txt"),repo); Check(ReleaseUpdates.Repository(root)==repo,"per installation repository");
            File.WriteAllText(Path.Combine(root,"update-repository.txt"),"elvinzou/lumbar-reminder"); Check(ReleaseUpdates.Repository(root)==ReleaseUpdates.DefaultRepository,"legacy default channel migration");
            Download(false); Download(true);
            Console.WriteLine("PASS: "+count+" online release, download integrity and custom-path checks."); return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
    }
}
