using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.CSharp;

namespace WebX
{
    internal static class ReleasePackageTests
    {
        const string Url = "https://github.com/nothoov/WebX/releases/download/v0.3/WebX-v0.3-Windows-x64.zip";
        static int checks;
        static void Check(bool result, string message)
        {
            if (!result) throw new Exception(message);
            checks++;
        }
        static void Reject<T>(Action run, string message) where T : Exception
        {
            try { run(); }
            catch (T) { checks++; return; }
            throw new Exception(message);
        }

        // Local PE files with the same version resource layout as the browser.
        // They are read as bytes and never run.
        static byte[] Fixture(string root, string version, string product="WebX")
        {
            string path = Path.Combine(root, product + "-" + version + ".exe");
            using (var provider = new CSharpCodeProvider())
            using (var temps = new TempFileCollection(root, false))
            {
                var options = new CompilerParameters {
                    GenerateExecutable=true, OutputAssembly=path, TempFiles=temps
                };
                var result = provider.CompileAssemblyFromSource(options,
                    "using System.Reflection; [assembly:AssemblyProduct(\""+product+"\")]" +
                    "[assembly:AssemblyInformationalVersion(\""+version+"\")]" +
                    "[assembly:AssemblyVersion(\""+version+".0.0\")]" +
                    "[assembly:AssemblyFileVersion(\""+version+".0.0\")]" +
                    "class Fixture { static void Main() {} }");
                if (result.Errors.HasErrors) throw new Exception(result.Errors[0].ToString());
            }
            return File.ReadAllBytes(path);
        }

        static void Entry(ZipArchive zip, string name, byte[] bytes)
        {
            using (var file=zip.CreateEntry("WebX/"+name).Open()) file.Write(bytes,0,bytes.Length);
        }
        static byte[] Archive(byte[] binary, string label, bool complete=true)
        {
            using (var buffer=new MemoryStream())
            {
                using (var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
                {
                    Entry(zip,"WebX.exe",binary);
                    Entry(zip,"Licenses/Components.txt",Encoding.UTF8.GetBytes("WebX "+label+"\r\nNew notices"));
                    if (complete) Entry(zip,"Licenses/normal.txt.gz",new byte[]{1,2,3});
                }
                return buffer.ToArray();
            }
        }
        static string Metadata(byte[] bytes, string url=Url)
        {
            using (var hash=SHA256.Create())
            {
                string digest="sha256:"+BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                var asset=new { name="WebX-v0.3-Windows-x64.zip", browser_download_url=url, digest, size=bytes.Length };
                return new JavaScriptSerializer().Serialize(new { tag_name="v0.3", assets=new[]{asset} });
            }
        }

        static void Run(string root)
        {
            byte[] old=Fixture(root,"0.2"), next=Fixture(root,"0.3");
            byte[] data=Archive(next,"0.3");
            string json=Metadata(data);
            Check(ReleasePackage.Parse(json,"0.4")==null,"Downgrade offered");
            Check(ReleasePackage.Parse(json,"0.3.0")==null,"Same release offered");
            Reject<InvalidDataException>(()=>ReleasePackage.Parse("{\"draft\":true,"+json.Substring(1),"0.2"),"Draft offered");
            Reject<InvalidDataException>(()=>ReleasePackage.Parse("{\"prerelease\":true,"+json.Substring(1),"0.2"),"Prerelease offered");
            Reject<InvalidDataException>(()=>ReleasePackage.Parse(Metadata(data,Url+"?alternate"),"0.2"),"Unexpected URL accepted");
            Reject<InvalidDataException>(()=>ReleasePackage.Parse(json.Replace("sha256:","sha1:"),"0.2"),"Invalid digest format accepted");
            var release=ReleasePackage.Parse(json,"0.2");
            Check(release.Label=="0.3" && release.Url==Url && release.Size==data.Length,"Wrong update metadata");

            var app=Directory.CreateDirectory(Path.Combine(root,"Installed")).FullName;
            var local=Path.Combine(root,"Data");
            var exe=Path.Combine(app,"WebX.exe");
            var license=Directory.CreateDirectory(Path.Combine(app,"Licenses")).FullName;
            var notices=Path.Combine(license,"Components.txt");
            var rules=Path.Combine(license,"normal.txt.gz");
            File.WriteAllBytes(exe,old);
            File.WriteAllText(notices,"WebX 0.2\r\nOld notices");
            File.WriteAllBytes(rules,new byte[]{4,5});

            var changed=(byte[])data.Clone();
            changed[0]^=1;
            Reject<InvalidDataException>(()=>release.Verify(changed),"Incorrect SHA-256 accepted");
            // A valid ZIP with a mismatched expected digest must fail before staging.
            var wrongDigest=ReleasePackage.Parse(Metadata(changed),"0.2");
            Reject<InvalidDataException>(()=>wrongDigest.Install(data,exe,local,"0.2"),"Installer skipped SHA-256 verification");
            Reject<InvalidDataException>(()=>release.Verify(new byte[1]),"Incorrect size accepted");
            Reject<InvalidOperationException>(()=>release.Install(data,exe,local,"0.1"),"Changed installation overwritten");
            // Each malformed archive gets its own valid digest to exercise unpacking and PE validation.
            foreach (byte[] bad in new[]{
                new byte[]{1,2,3}, Archive(next,"0.3",false), Archive(old,"0.2"),
                Archive(next,"0.2"), Archive(Fixture(root,"0.3","Unrelated"),"0.3")
            })
            {
                var candidate=ReleasePackage.Parse(Metadata(bad),"0.2");
                Reject<InvalidDataException>(()=>candidate.Install(bad,exe,local,"0.2"),"Invalid archive or version accepted");
            }
            Check(File.ReadAllBytes(exe).SequenceEqual(old),"Rejected update changed the executable");

            // The two license files are replaced first. Deny the final rename to force rollback.
            using (File.Open(exe,FileMode.Open,FileAccess.Read,FileShare.Read))
                Reject<IOException>(()=>release.Install(data,exe,local,"0.2"),"Locked installation replaced");
            Check(File.ReadAllBytes(exe).SequenceEqual(old) && File.ReadAllText(notices)=="WebX 0.2\r\nOld notices" &&
                File.ReadAllBytes(rules).SequenceEqual(new byte[]{4,5}),"Rollback lost installed files");
            Check(!Directory.EnumerateFiles(local,"*",SearchOption.AllDirectories).Any(),"Rejected update left staged files");

            Reject<IOException>(()=>release.Install(data,exe,local,"0.2",()=>{
                Check(File.ReadAllBytes(exe).SequenceEqual(next),"Commit called before installation");
                throw new IOException("Registration could not be saved.");
            }),"Commit failure should abort the update");
            Check(File.ReadAllBytes(exe).SequenceEqual(old) && File.ReadAllText(notices)=="WebX 0.2\r\nOld notices" &&
                File.ReadAllBytes(rules).SequenceEqual(new byte[]{4,5}),"Rollback after final replacement lost files");
            Check(!Directory.EnumerateFiles(local,"*",SearchOption.AllDirectories).Any(),"Commit failure left staging files");

            release.Install(data,exe,local,"0.2");
            var info=FileVersionInfo.GetVersionInfo(exe);
            Check(info.ProductVersion=="0.3" && info.FileVersion=="0.3.0.0" && File.ReadAllBytes(exe).SequenceEqual(next),
                "Incorrect executable installed from .new staging");
            Check(File.ReadLines(notices).First()=="WebX 0.3" && File.ReadAllBytes(rules).SequenceEqual(new byte[]{1,2,3}),
                "License files were not updated");
            string backup=Directory.GetDirectories(Path.Combine(local,"Previous versions")).Single();
            Check(File.ReadAllBytes(Path.Combine(backup,"WebX.exe")).SequenceEqual(old) &&
                File.ReadAllText(Path.Combine(backup,"Components.txt"))=="WebX 0.2\r\nOld notices" &&
                File.ReadAllBytes(Path.Combine(backup,"normal.txt.gz")).SequenceEqual(new byte[]{4,5}),"Incomplete backup");

            string portable=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"Portable")).FullName,"WebX.exe");
            File.WriteAllBytes(portable,old);
            release.Install(data,portable,local,"0.2");
            Check(File.ReadAllBytes(portable).SequenceEqual(next),"Portable executable not updated");
            Check(!Directory.EnumerateFiles(root,"*.new",SearchOption.AllDirectories).Any(),"Leftover staging files");
        }
        public static void Main()
        {
            var root=Path.Combine(Path.GetTempPath(),"WebX-Test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { Run(root); }
            finally { Directory.Delete(root,true); }
            Console.WriteLine("Release package: {0} checks passed",checks);
        }
    }
}
