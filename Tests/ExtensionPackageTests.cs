using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace WebX
{
    static class ExtensionPackageTests
    {
        const string Id="abcdefghijklmnopabcdefghijklmnop";
        const string Manifest=@"{""name"":""Example"",""version"":""1.0"",""manifest_version"":3,
            ""action"":{""default_popup"":""panel.html""},""options_ui"":{""page"":""/settings.html""}}";

        static void Check(bool value)
        {
            if (!value) throw new Exception("Extension package check failed.");
        }

        static void Zip(string path,params string[] names)
        {
            if (File.Exists(path)) File.Delete(path);
            using (var zip=ZipFile.Open(path,ZipArchiveMode.Create))
                foreach (var name in names)
                    using(var writer=new StreamWriter(zip.CreateEntry(name).Open()))
                        writer.Write(name.EndsWith("manifest.json") ? Manifest : "example");
        }

        static void Main()
        {
            string temp=Path.Combine(Path.GetTempPath(),"WebX-Test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string source=Path.Combine(temp,"fixture.zip"), root=Path.Combine(temp,"managed");
                Zip(source,"out/manifest.json","out/panel.html","out/settings.html","out/_metadata/data","readme");
                var p=ExtensionPackage.Prepare(source,true,root);
                Check(p.Manifest==Manifest && File.Exists(Path.Combine(p.Folder,"panel.html")));
                Check(!File.Exists(Path.Combine(p.Folder,"readme")) && !Directory.Exists(Path.Combine(p.Folder,"_metadata")));
                ExtensionPackage.Remember(root,Id,p.Links);
                var pages=ExtensionPackage.Read(root,Id);
                string origin="chrome-extension://"+Id+"/";
                Check(ExtensionPackage.PageUrl(Id,pages.popup)==origin+"panel.html");
                Check(ExtensionPackage.PageUrl(Id,pages.options)==origin+"settings.html");
                foreach(var page in new[]{"https://example.org","//bad/","\\evil","javascript:void(0)",""})
                    Check(ExtensionPackage.PageUrl(Id,page)==null);
                ExtensionPackage.Remember(root,Id,null);
                Check(File.Exists(source) && !Directory.Exists(p.Folder));
                foreach(var name in new[]{"../escape","/absolute","x/../../escape","a:b","NUL.txt","C:/path",
                                           "bad./file","x\\..\\escape","MANIFEST.JSON","trailing "})
                {
                    Zip(source,"manifest.json",name);
                    try { ExtensionPackage.Prepare(source,true,root); throw new Exception("Accepted "+name); }
                    catch(InvalidDataException) {}
                    Check(!Directory.EnumerateFileSystemEntries(root).Any());
                }
                Zip(source,"a/manifest.json","b/manifest.json");
                try { ExtensionPackage.Prepare(source,true,root); throw new Exception("Ambiguous ZIP"); }
                catch(InvalidDataException) {}
                string manifest=Path.Combine(temp,"manifest.json");
                File.WriteAllText(manifest,Manifest);
                var direct=ExtensionPackage.Prepare(temp,false,root);
                ExtensionPackage.Remember(root,Id,direct.Links);
                ExtensionPackage.Remember(root,Id,null);
                Check(File.Exists(manifest));
                Console.WriteLine("Extension package tests passed.");
            }
            finally { Directory.Delete(temp,true); }
        }
    }
}
