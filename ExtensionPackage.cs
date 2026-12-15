using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace WebX
{
    // The runtime loads unpacked folders in place. Retain ZIP contents under
    // WebX and never move, delete or change a user-selected unpacked folder.
    internal sealed class ExtensionPackage
    {
        const int MaxBytes = 128 * 1024 * 1024;
        internal sealed class Pages
        {
            public string popup { get; set; }
            public string options { get; set; }
            public string archive { get; set; }
            public string icon { get; set; }
            public string version { get; set; }
            public string worker { get; set; }
            public bool contextReady { get; set; }
            public string limits { get; set; }
            public string Compatibility()
            {
                if(!String.IsNullOrEmpty(limits))return "Limited support · "+limits;
                if(action && contextReady)return "Toolbar action runs on the selected tab.";
                if(popup!=null)return contextReady?"Popup can access the selected tab with its existing permissions.":"Popup available. Selected-tab access may be limited.";
                if(options!=null)return "Options available. No toolbar popup.";
                return "No popup detected. Check background features on a supported page.";
            }
            public bool action { get; set; }
            public int targetVersion { get; set; }
            public string reviewVersion { get; set; }
            public bool store { get; set; }
        }
        internal string Folder, Manifest, Name;
        internal Pages Links = new Pages();

        static string Child(Dictionary<string,object> manifest, string key, string name)
        {
            object value;
            if (!manifest.TryGetValue(key, out value)) return null;
            var child = value as Dictionary<string,object>;
            return child != null && child.TryGetValue(name, out value) ? value as string : null;
        }

        internal static string PageUrl(string id, string page)
        {
            if (!Regex.IsMatch(id, @"\A[a-p]{32}\z") || String.IsNullOrWhiteSpace(page) ||
                page.StartsWith("//") || page.Contains("\\") || page.Contains(":") || page.Any(Char.IsControl)) return null;
            Uri uri;
            if (!Uri.TryCreate("chrome-extension://" + id + "/" + page.TrimStart('/'), UriKind.Absolute, out uri) ||
                uri.Scheme != "chrome-extension" || uri.Host != id || uri.AbsolutePath == "/") return null;
            return uri.AbsoluteUri;
        }

        // Only read small local assets below the selected folder. No absolute
        // paths, drive names, alternate streams, symlinks or external URLs.
        static string Asset(string folder,string name,int limit)
        {
            if (String.IsNullOrWhiteSpace(name)) return null;
            string path=folder;
            foreach(string part in name.TrimStart('/').Split('/'))
            {
                if (part.Length==0 || part.EndsWith(".") || part.EndsWith(" ") ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars())>=0) return null;
                path=Path.Combine(path,part);
                if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return null;
            }
            return new FileInfo(path).Length<=limit ? path : null;
        }

        static string Icon(string folder,Dictionary<string,object> data)
        {
            object action;
            data.TryGetValue("action",out action);
            foreach(var section in new[]{action as Dictionary<string,object>,data})
            {
                object icon;
                if(section==null || !section.TryGetValue(section==data?"icons":"default_icon",out icon)) continue;
                var sizes=icon as Dictionary<string,object>;
                var paths=sizes==null ? new[]{icon as string} :
                    sizes.OrderBy(k=>IconOrder(k.Key)).Select(k=>k.Value as string).ToArray();
                foreach(string name in paths.Take(12))
                {
                    try
                    {
                        var path=Asset(folder,name,32768);
                        if(path==null)continue;
                        var bytes=File.ReadAllBytes(path);
                        if(bytes.Length>=24 && bytes.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) &&
                            bytes[16]==0 && bytes[17]==0 && bytes[18]<=1 && bytes[20]==0 && bytes[21]==0 && bytes[22]<=1)
                            return Convert.ToBase64String(bytes);
                    }
                    catch(Exception) { /* Use the next size or the initial. */ }
                }
            }
            return null;
        }

        static int IconOrder(string size)
        {
            int n;
            return Int32.TryParse(size,out n) && n>0 ? Math.Abs(n-32) : Int32.MaxValue;
        }

        static string DisplayName(string folder,Dictionary<string,object> data)
        {
            object name,locale;
            if(!data.TryGetValue("name",out name) || !(name is string))throw new InvalidDataException("Missing extension name.");
            var text=(string)name;
            var msg=Regex.Match(text,@"\A__MSG_(\w+)__\z");
            if(!msg.Success || !data.TryGetValue("default_locale",out locale)) return text;
            try
            {
                string path=Asset(folder,"_locales/"+locale+"/messages.json",1024*1024);
                var entries=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(path));
                var key=entries.Keys.FirstOrDefault(k=>k.Equals(msg.Groups[1].Value,StringComparison.OrdinalIgnoreCase));
                if(key!=null)return Child(entries,key,"message") ?? text;
            }
            catch(Exception) { /* The manifest name and verified ID remain visible. */ }
            return text;
        }

        internal static ExtensionPackage Prepare(string source, bool zip, string root, string storeKey=null)
        {
            if(storeKey!=null && !zip)throw new ArgumentException();
            var package = new ExtensionPackage();
            try
            {
                if (zip)
                {
                    package.Links.archive = Guid.NewGuid().ToString("N");
                    package.Folder = Path.Combine(root, package.Links.archive);
                    Extract(source, package.Folder);
                }
                else package.Folder = source;
                string path = Path.Combine(package.Folder, "manifest.json");
                if (!File.Exists(path)) throw new InvalidDataException("Choose the extension folder that contains manifest.json.");
                if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("The extension manifest exceeds 1 MB.");
                package.Manifest = File.ReadAllText(path);
                var data = new JavaScriptSerializer().DeserializeObject(package.Manifest) as Dictionary<string,object>;
                object version;
                if (data == null || !data.TryGetValue("manifest_version", out version))
                    throw new InvalidDataException("Missing manifest_version. Choose a built browser extension.");
                if (!Object.Equals(version,3) && !Object.Equals(version,2))
                    throw new InvalidDataException("Unknown manifest version. Try a Manifest V3 release.");
                if(storeKey!=null)
                {
                    if(!Object.Equals(version,3))throw new InvalidDataException("Install a Manifest V3 extension from the store.");
                    // WebView2 derives unpacked IDs from the path unless the
                    // manifest supplies the public key verified in the CRX.
                    object key;
                    if(data.TryGetValue("key",out key))
                    {
                        if(!(key is string) || Regex.Replace((string)key,@"\s","")!=storeKey)
                            throw new InvalidDataException("The manifest key doesn’t match the signed extension.");
                    }
                    else
                    {
                        package.Manifest=package.Manifest.Insert(package.Manifest.IndexOf('{')+1,
                            "\"key\":"+new JavaScriptSerializer().Serialize(storeKey)+",");
                        File.WriteAllText(path,package.Manifest);
                    }
                    package.Links.store=true;
                }
                var limits=new List<string>();
                if(Object.Equals(version,2))limits.Add("legacy Manifest V2");
                if(data.ContainsKey("side_panel"))limits.Add("no native side panel");
                object permissions;
                if(data.TryGetValue("permissions",out permissions) && permissions is object[])
                {
                    var names=((object[])permissions).OfType<string>();
                    if(names.Contains("activeTab"))limits.Add("no temporary activeTab grant");
                    if(names.Contains("nativeMessaging"))limits.Add("requires a native app");
                }
                package.Links.limits=String.Join(", ",limits);
                package.Name=DisplayName(package.Folder,data);
                package.Links.icon=Icon(package.Folder,data);
                package.Links.version=data.ContainsKey("version") ? data["version"] as string : null;
                package.Links.popup = Child(data,"action","default_popup") ?? Child(data,"browser_action","default_popup");
                object options;
                package.Links.options = Child(data,"options_ui","page") ??
                    (data.TryGetValue("options_page", out options) ? options as string : null);
                return package;
            }
            catch
            {
                DeleteCopy(root, package.Links);
                throw;
            }
        }

        // Reject ambiguous Windows names and extract only regular files. Count
        // actual bytes as well as the sizes in the archive directory.
        static void Extract(string source, string output)
        {
            if (new FileInfo(source).Length > MaxBytes) throw new InvalidDataException("Choose a ZIP under 128 MB.");
            using (var zip = ZipFile.OpenRead(source))
            {
                if (zip.Entries.Count > 10000) throw new InvalidDataException("The ZIP contains over 10,000 entries.");
                var files = new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('\\','/');
                    bool directory = name.EndsWith("/");
                    if (directory) name = name.Substring(0, name.Length-1);
                    foreach (string part in name.Split('/'))
                        if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") ||
                            part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                            Regex.IsMatch(part, @"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)",
                                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                            throw new InvalidDataException("The ZIP contains a path that is unsafe on Windows.");
                    if (directory || name.StartsWith("__MACOSX/")) continue;
                    if (files.ContainsKey(name)) throw new InvalidDataException("The ZIP contains duplicate file names.");
                    files.Add(name,entry);
                }
                const string manifest = "manifest.json";
                string prefix = "";
                if (!files.ContainsKey(manifest))
                {
                    var manifests = files.Keys.Where(k=>k.EndsWith("/"+manifest, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (manifests.Length != 1)
                        throw new InvalidDataException(manifests.Length == 0 ? "No manifest.json found. Use the extension’s release ZIP." :
                            "This ZIP contains several extensions. Unpack it and select a single extension folder.");
                    prefix = manifests[0].Substring(0, manifests[0].Length - manifest.Length);
                }
                Directory.CreateDirectory(output);
                long remaining = MaxBytes;
                var buffer = new byte[65536];
                foreach (var item in files)
                {
                    if (!item.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string name = item.Key.Substring(prefix.Length);
                    if (name.StartsWith("_metadata/", StringComparison.OrdinalIgnoreCase)) continue;
                    string target = Path.GetFullPath(Path.Combine(output, name));
                    if (!target.StartsWith(output + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Invalid extension file path.");
                    if (item.Value.Length > remaining) throw new InvalidDataException("The expanded ZIP exceeds 128 MB.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var input = item.Value.Open())
                    using (var file = new FileStream(target,FileMode.CreateNew,FileAccess.Write))
                    {
                        int size;
                        while ((size=input.Read(buffer,0,buffer.Length))>0)
                        {
                            if ((remaining-=size)<0) throw new InvalidDataException("The expanded ZIP exceeds 128 MB.");
                            file.Write(buffer,0,size);
                        }
                        if (file.Length!=item.Value.Length) throw new InvalidDataException("Incomplete ZIP entry.");
                    }
                }
            }
        }

        static string Record(string root,string id)
        {
            if (!Regex.IsMatch(id, @"\A[a-p]{32}\z")) throw new ArgumentException();
            return Path.Combine(root, id+".json");
        }

        internal static Pages Read(string root,string id)
        {
            try
            {
                string path=Record(root,id);
                if (File.Exists(path)) return new JavaScriptSerializer().Deserialize<Pages>(File.ReadAllText(path)) ?? new Pages();
            }
            catch (Exception) { /* Legacy installs have no saved pages. */ }
            return new Pages();
        }

        internal static void Remember(string root,string id,Pages pages)
        {
            string path=Record(root,id);
            var previous=Read(root,id);
            if (pages==null) File.Delete(path);
            else
            {
                Directory.CreateDirectory(root);
                string temp=Path.Combine(root,Guid.NewGuid().ToString("N")+".tmp");
                try
                {
                    File.WriteAllText(temp,new JavaScriptSerializer().Serialize(pages));
                    if(File.Exists(path))File.Replace(temp,path,null);
                    else File.Move(temp,path);
                }
                finally { if(File.Exists(temp))File.Delete(temp); }
            }
            if (pages==null || previous.archive!=pages.archive) DeleteCopy(root,previous);
        }

        internal static void DeleteCopy(string root,Pages pages)
        {
            if (pages.archive==null || !Regex.IsMatch(pages.archive,@"\A[a-f0-9]{32}\z")) return;
            var folder=Path.Combine(root,pages.archive);
            try
            {
                if (Directory.Exists(folder) && (File.GetAttributes(root)&FileAttributes.ReparsePoint)==0 &&
                    (File.GetAttributes(folder)&FileAttributes.ReparsePoint)==0) Directory.Delete(folder,true);
            }
            catch (IOException) { /* The runtime may still hold an open file. */ }
            catch (UnauthorizedAccessException) { }
        }
    }
}
