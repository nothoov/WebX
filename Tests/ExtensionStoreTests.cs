using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Web.Script.Serialization;

namespace WebX
{
    // No store requests or live extensions. Signature checks run separately.
    static class ExtensionStoreTests
    {
        const string Id = "abcdefghijklmnopabcdefghijklmnop";
        const string Store = "https://chromewebstore.google.com";
        const string Key = "d2VieC10ZXN0LWtleQ==";
        const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        static int count;

        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception("Extension store check failed: " + label);
            count++;
        }

        static void Addresses()
        {
            Check(ExtensionStore.ListingId(Store+"/detail/"+Id)==Id,"short listing");
            Check(ExtensionStore.ListingId(Store+"/detail/example/"+Id+"/?hl=en#reviews")==Id,"localized listing");
            foreach (string url in new[] {
                null, "", "http://chromewebstore.google.com/detail/"+Id,
                Store+".example.org/detail/"+Id, Store+"@example.org/detail/"+Id,
                Store+":4433/detail/"+Id, Store+"/search?q=/detail/"+Id,
                Store+"/detail/"+Id+"/reviews", Store+"/detail/"+Id.Substring(1),
                Store+"/detail/"+Id+"a", Store+"/detail/"+Id.Replace("p","q")
            }) Check(ExtensionStore.ListingId(url)==null,"invalid listing "+url);

            Check(ExtensionStore.PackageHost(new Uri("https://clients2.google.com/service/update2/crx")),"update host");
            Check(ExtensionStore.PackageHost(new Uri("https://clients2.googleusercontent.com/file.crx")),"package host");
            Check(!ExtensionStore.PackageHost(null),"missing redirect");
            foreach (string url in new[] {
                "/other", "http://clients2.google.com/", "https://clients2.google.com.example.org/",
                "https://clients2.google.com:444/", "https://example.org@clients2.google.com/",
                "https://clients2.google.com@example.org/", "https://other.googleusercontent.com/"
            }) Check(!ExtensionStore.PackageHost(new Uri(url,UriKind.RelativeOrAbsolute)),"invalid redirect "+url);
        }

        static void Queries()
        {
            const string runtime="158.0.4370.61";
            string prefix="https://clients2.google.com/service/update2/crx?response=redirect&prodversion="+runtime+
                "&acceptformat=crx3&x=id%3D"+Id;
            Check(ExtensionStore.PackageUri(Id,runtime,null).AbsoluteUri==prefix+"%26installsource%3Dondemand%26uc",
                "interactive install");
            Check(ExtensionStore.PackageUri(Id,runtime+" beta","4.10.3.2").AbsoluteUri==prefix+"%26v%3D4.10.3.2%26uc",
                "version-aware update check");
            foreach(var v in new[]{"", "0", "1.02", "1.2.3.4.5", "65536", "1&uc", "1.0.0%26uc"})
            {
                bool rejected=false;
                try { ExtensionStore.PackageUri(Id,runtime,v); }
                catch(InvalidDataException) { rejected=true; }
                Check(rejected,"invalid update version "+v);
            }
            foreach(var pair in new[]{new[]{Id+"&uc",runtime},new[]{Id,runtime+"&uc"},new[]{Id,null},new[]{null,runtime}})
            {
                bool rejected=false;
                try { ExtensionStore.PackageUri(pair[0],pair[1],"1"); }
                catch(InvalidDataException) { rejected=true; }
                Check(rejected,"invalid extension ID or runtime");
            }
        }

        static void Fixture(string path, string manifest)
        {
            if (File.Exists(path)) File.Delete(path);
            using (var zip = ZipFile.Open(path,ZipArchiveMode.Create))
            {
                using (var text = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                    text.Write(manifest);
                using (var text = new StreamWriter(zip.CreateEntry("_locales/en/messages.json").Open()))
                    text.Write(@"{""addonName"":{""message"":""Test controls""}}");
                using (var icon = zip.CreateEntry("icons/test.png").Open())
                {
                    var bytes = Convert.FromBase64String(Png);
                    icon.Write(bytes,0,bytes.Length);
                }
            }
        }

        static void Prepare(string temp)
        {
            var root = Directory.CreateDirectory(Path.Combine(temp,"managed")).FullName;
            var zip = Path.Combine(temp,"test.zip");
            const string manifest = @"{""name"":""__MSG_ADDONNAME__"",""version"":""1.2.3"",""manifest_version"":3,
                ""default_locale"":""en"",""options_page"":""settings.html"",
                ""action"":{""default_popup"":""panel.html"",""default_icon"":{""16"":""missing.png"",""32"":""icons/test.png""}}}";
            Fixture(zip,manifest);
            var p = ExtensionPackage.Prepare(zip,true,root,Key);
            Check(p.Name=="Test controls","localized name");
            Check(p.Links.icon==Png,"toolbar icon");
            string disk = File.ReadAllText(Path.Combine(p.Folder,"manifest.json"));
            var json = new JavaScriptSerializer();
            Check(disk==p.Manifest,"prepared manifest");
            Check(((System.Collections.Generic.Dictionary<string,object>)json.DeserializeObject(disk))["key"] as string==Key,
                "verified developer key inserted");
            ExtensionPackage.Remember(root,Id,p.Links);
            var pages = ExtensionPackage.Read(root,Id);
            Check(pages.store && pages.version=="1.2.3" && pages.archive==p.Links.archive,"store metadata persisted");
            Check(pages.popup=="panel.html" && pages.options=="settings.html" && pages.icon==Png,"controls persisted");
            try { ExtensionPackage.Remember(root,"../invalid",pages); throw new Exception("Accepted invalid record ID"); }
            catch (ArgumentException) { }
            ExtensionPackage.Remember(root,Id,null);
            Check(!Directory.Exists(p.Folder) && !ExtensionPackage.Read(root,Id).store,"removed metadata and copy");

            var keyed = manifest.Insert(1,"\"key\":\""+Key+"\",");
            Fixture(zip,keyed);
            p = ExtensionPackage.Prepare(zip,true,root,Key);
            Check(p.Manifest==keyed,"existing matching key kept");
            ExtensionPackage.DeleteCopy(root,p.Links);
            foreach (var invalid in new[] {keyed.Replace(Key,"d3Jvbmc="),manifest.Replace("version\":3","version\":2"),
                                          manifest.Replace("version\":3","version\":4")})
            {
                Fixture(zip,invalid);
                try { ExtensionPackage.Prepare(zip,true,root,Key); throw new Exception("Accepted invalid store manifest"); }
                catch (InvalidDataException) { }
                Check(!Directory.EnumerateFileSystemEntries(root).Any(),"failed install removed");
            }

            File.WriteAllBytes(Path.Combine(root,"outside.png"),Convert.FromBase64String(Png));
            foreach (var path in new[] {"../outside.png","icons/../../outside.png","https://example.org/a.png","icons/test.png:stream"})
            {
                Fixture(zip,manifest.Replace("icons/test.png",path));
                p = ExtensionPackage.Prepare(zip,true,root,Key);
                Check(p.Links.icon==null,"unsafe icon "+path);
                ExtensionPackage.DeleteCopy(root,p.Links);
            }
        }

        static void Main()
        {
            Addresses();
            Queries();
            string temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WebX-Store-"+Guid.NewGuid().ToString("N"))).FullName;
            try { Prepare(temp); }
            finally { Directory.Delete(temp,true); }
            Console.WriteLine("Passed {0} offline extension store checks.",count);
        }
    }
}
