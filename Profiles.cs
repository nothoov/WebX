using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace WebX
{
    static partial class Program
    {
        public static string ProfileId = "default";
        public static string AppSite;
        public static bool Startup = true;
        public static string ProfileArgs { get { return ProfileId=="default" ? "" : "--profile="+ProfileId+" "; } }
        public static string DataRoot { get { return ProfileId=="default" ? Data : Directory.GetParent(Data).Parent.FullName; } }

        // Resolve an opaque ID before creating any WebViews, profile services
        // or IPC channels. A missing profile must never fall back to Personal.
        internal static string SelectProfile(string[] args)
        {
            string id=null,app=null,link=null;
            Startup=true;
            foreach(var arg in args)
            {
                if(arg.StartsWith("--profile=",StringComparison.Ordinal) && id==null) id=arg.Substring(10);
                else if(arg.StartsWith("--app=",StringComparison.Ordinal) && app==null) app=arg.Substring(6);
                else if(Address.IsWeb(arg) && link==null) link=arg;
                else if(arg.StartsWith("--app=",StringComparison.Ordinal) || arg.StartsWith("--profile=",StringComparison.Ordinal))
                    throw new InvalidDataException("Use one profile and one app per window.");
                else Startup=false;
            }
            if(id!=null && id!="default")
            {
                string path=LocalProfiles.ProfilePath(DataRoot,id);
                if(path==null || !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER")))
                    throw new InvalidDataException("This WebX profile is unavailable. Open WebX without a profile argument to use Personal.");
                Data=path;
                ProfileId=id;
            }
            if(app!=null)
            {
                if(!Startup || link!=null || (link=LocalProfiles.ReadApp(Data,app))==null)
                    throw new InvalidDataException("This website app is unavailable in the selected profile.");
                AppSite=new Uri(link).GetLeftPart(UriPartial.Authority);
            }
            if(link!=null)Startup=false;
            return link;
        }
    }

    internal static class LocalProfiles
    {
        internal sealed class Entry
        {
            public string key {get;set;}
            public string label {get;set;}
        }

        static bool ValidId(string id)
        {
            Guid guid;
            return Guid.TryParseExact(id,"N",out guid) && id==guid.ToString("N");
        }

        static bool Plain(string path)
        {
            return (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
        }

        static string Store(string root,string name)
        {
            string path=Path.Combine(root,name);
            Directory.CreateDirectory(path);
            if(!Plain(path))throw new IOException("Unexpected profile folder.");
            return path;
        }

        static string Read(string path)
        {
            try
            {
                if(!File.Exists(path) || !Plain(path) || new FileInfo(path).Length>32768)return null;
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser));
            }
            catch(CryptographicException){}
            catch(UnauthorizedAccessException){}
            catch(IOException){}
            return null;
        }

        static void Write(string path,string label)
        {
            var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(label),null,DataProtectionScope.CurrentUser);
            string temp=path+"."+Guid.NewGuid().ToString("N");
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                file.Write(bytes,0,bytes.Length);
            try
            {
                if(!File.Exists(path))File.Move(temp,path);
                else if(Plain(path))File.Replace(temp,path,null);
                else throw new IOException("Unexpected settings file.");
            }
            finally {if(File.Exists(temp))File.Delete(temp);}
        }

        const string NameFile="profile-name.dat";

        public static string ProfilePath(string root,string id)
        {
            if(id=="default")return root;
            if(!ValidId(id))return null;
            string people=Path.Combine(root,"People"), path=Path.Combine(people,id);
            if(!Directory.Exists(path) || !Plain(people) || !Plain(path) || String.IsNullOrEmpty(Name(path)))return null;
            return path;
        }

        public static string Name(string path){return Read(Path.Combine(path,NameFile));}
        public static IEnumerable<Entry> Profiles(string root)
        {
            yield return new Entry {key="default",label=Name(root)??"Personal"};
            var folder=Path.Combine(root,"People");
            if(!Directory.Exists(folder) || !Plain(folder))yield break;
            foreach(var dir in Directory.EnumerateDirectories(folder).Take(64))
            {
                var key=Path.GetFileName(dir);
                if(!ValidId(key) || !Plain(dir))continue;
                string label=Name(dir);
                if(!String.IsNullOrEmpty(label))yield return new Entry {key=key,label=label};
            }
        }

        public static void Rename(string path,string name)
        {
            if(String.IsNullOrWhiteSpace(name) || name.Length>32 || name.Any(Char.IsControl))
                throw new ArgumentException("Use a name of up to 32 characters.");
            Write(Path.Combine(path,NameFile),name.Trim());
        }

        public static string Create(string root,string name)
        {
            var profiles=Profiles(root).ToList();
            if(profiles.Count>=32)throw new ArgumentException("WebX supports up to 32 local profiles.");
            if(String.IsNullOrWhiteSpace(name) || profiles.Any(p=>String.Equals(p.label,name.Trim(),StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Choose a different profile name.");
            string key=Guid.NewGuid().ToString("N");
            var directory=Store(Store(root,"People"),key);
            Rename(directory,name);
            return key;
        }

        static string AppPath(string data,string key)
        {
            if(!ValidId(key))return null;
            string folder=Path.Combine(data,"Site apps");
            if(!Directory.Exists(folder) || !Plain(folder))return null;
            return Path.Combine(folder,key+".app");
        }

        static string AppUrl(string link)
        {
            if(!Address.IsWeb(link) || link.Length>4096 || !link.StartsWith("https://",StringComparison.OrdinalIgnoreCase))return null;
            return new Uri(link).GetLeftPart(UriPartial.Path);
        }

        public static string ReadApp(string data,string key)
        {
            var path=AppPath(data,key);
            return path==null?null:AppUrl(Read(path));
        }

        public static IEnumerable<Entry> Apps(string data)
        {
            string folder=Path.Combine(data,"Site apps");
            if(!Directory.Exists(folder) || !Plain(folder))yield break;
            foreach(var file in Directory.EnumerateFiles(folder,"*.app").Take(128))
            {
                string key=Path.GetFileNameWithoutExtension(file);
                string url=ReadApp(data,key);
                if(url!=null)yield return new Entry {key=key,label=url};
            }
        }

        public static string SaveApp(string data,string link)
        {
            string url=AppUrl(link);
            if(url==null)throw new ArgumentException("Open a secure HTTPS page to save a website app.");
            var entries=Apps(data).ToList();
            var match=entries.FirstOrDefault(x=>x.label==url);
            if(match!=null)return match.key;
            if(entries.Count>=64)throw new ArgumentException("Remove a saved website app to make room for another.");
            string key=Guid.NewGuid().ToString("N");
            Write(Path.Combine(Store(data,"Site apps"),key+".app"),url);
            return key;
        }

        public static void RemoveApp(string data,string key)
        {
            string path=AppPath(data,key);
            if(path!=null && File.Exists(path) && Plain(path))File.Delete(path);
        }
    }

    sealed partial class Browser
    {
        void ProfileAction(Command c)
        {
            if(active==null || active.Private || privateWindow || WindowEnding)return;
            try
            {
                string args=null;
                switch(c.field)
                {
                    case "identity":
                        if(Program.ProfileId=="default")return;
                        Send(new {kind="localProfiles",current=Program.ProfileId,
                            profiles=new[]{new LocalProfiles.Entry{key=Program.ProfileId,label=LocalProfiles.Name(Program.Data)}},
                            apps=new LocalProfiles.Entry[0],action=c.field});
                        return;
                    case "list": break;
                    case "rename": LocalProfiles.Rename(Program.Data,c.value); break;
                    case "create":
                        args="--profile="+LocalProfiles.Create(Program.DataRoot,c.value);
                        break;
                    case "open":
                        if(LocalProfiles.ProfilePath(Program.DataRoot,c.value)==null)return;
                        args="--profile="+c.value;
                        break;
                    case "saveApp":
                        if(active.Id!=c.id || active.Url!=c.url || active.Busy)return;
                        args=Program.ProfileArgs+"--app="+LocalProfiles.SaveApp(Program.Data,active.Url);
                        break;
                    case "openApp":
                        if(LocalProfiles.ReadApp(Program.Data,c.value)==null)return;
                        args=Program.ProfileArgs+"--app="+c.value;
                        break;
                    case "removeApp": LocalProfiles.RemoveApp(Program.Data,c.value); break;
                    default:return;
                }
                if(args!=null)
                    using(Process.Start(new ProcessStartInfo(Application.ExecutablePath,args){UseShellExecute=false})){}
                Send(new {kind="localProfiles",current=Program.ProfileId,
                    profiles=LocalProfiles.Profiles(Program.DataRoot).ToArray(),
                    apps=LocalProfiles.Apps(Program.Data).ToArray(),action=c.field});
            }
            catch(ArgumentException e){Notify(e.Message);}
            catch(Exception){Notify("WebX couldn’t open or save this item. Check your profile folder and try again.");}
        }
    }
}
