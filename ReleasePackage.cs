using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace WebX
{
    // Only the native host chooses the repository, archive, executable and install path.
    internal sealed class ReleasePackage
    {
        public const string Feed = "https://api.github.com/repos/nothoov/WebX/releases/latest";
        public const string Repository = "https://github.com/nothoov/WebX";
        public const int MaxBytes = 64 * 1024 * 1024;
        public sealed class Release
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public Asset[] assets { get; set; }
        }
        public sealed class Asset
        {
            public string name { get; set; }
            public string browser_download_url { get; set; }
            public string digest { get; set; }
            public long size { get; set; }
        }
        public string Label { get; private set; }
        public Version Number { get; private set; }
        public string Url { get; private set; }
        public long Size { get; private set; }
        string digest;

        static Version ParseVersion(string value)
        {
            Version v;
            if(!Regex.IsMatch(value??"", @"\A[0-9]{1,5}\.[0-9]{1,5}(\.[0-9]{1,5})?\z") ||
               !Version.TryParse(value,out v)) throw new InvalidDataException();
            return new Version(v.Major,v.Minor,Math.Max(v.Build,0));
        }

        public static ReleasePackage Parse(string data, string installed)
        {
            var release = new JavaScriptSerializer {MaxJsonLength=1024*1024}.Deserialize<Release>(data);
            if(release==null || release.draft || release.prerelease || String.IsNullOrEmpty(release.tag_name)
                || release.tag_name[0]!='v') throw new InvalidDataException();
            string label=release.tag_name.Substring(1);
            var v=ParseVersion(label);
            if(v<=ParseVersion(installed))return null;
            string name="WebX-v"+label+"-Windows-x64.zip";
            string url=Repository+"/releases/download/v"+label+"/"+name;
            var asset=(release.assets??new Asset[0]).SingleOrDefault(x=>x.name==name);
            if(asset==null || asset.browser_download_url!=url || asset.size<1 || asset.size>MaxBytes ||
                !Regex.IsMatch(asset.digest??"",@"\Asha256:[a-fA-F0-9]{64}\z"))throw new InvalidDataException();
            return new ReleasePackage {Label=label,Number=v,Url=url,Size=asset.size,digest=asset.digest.Substring(7)};
        }

        public void Verify(byte[] data)
        {
            if(data.LongLength!=Size)throw new InvalidDataException();
            using(var hash=SHA256.Create()){
                var actual=BitConverter.ToString(hash.ComputeHash(data)).Replace("-","");
                if(!actual.Equals(digest,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            }
        }

        // Read only the three known entries. Archive paths are never used as filesystem paths.
        static void Unpack(ZipArchive zip,string name,string target)
        {
            var entry=zip.Entries.SingleOrDefault(x=>x.FullName.Replace('\\','/')=="WebX/"+name);
            if(entry==null || entry.Length<1 || entry.Length>MaxBytes)throw new InvalidDataException();
            using(var source=entry.Open())
            using(var file=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var buffer=new byte[65536];
                int read;
                while((read=source.Read(buffer,0,buffer.Length))>0){
                    if(file.Length+read>entry.Length)throw new InvalidDataException();
                    file.Write(buffer,0,read);
                }
                if(file.Length!=entry.Length)throw new InvalidDataException();
            }
        }

        static byte[] FileDigest(string path)
        {
            using(var sha=SHA256.Create())
            using(var stream=File.OpenRead(path))return sha.ComputeHash(stream);
        }

        public void Install(byte[] data,string exe,string localData,string installed,Action commit=null)
        {
            Verify(data);
            if(!String.Equals(Path.GetFileName(exe),"WebX.exe",StringComparison.OrdinalIgnoreCase) ||
               FileVersionInfo.GetVersionInfo(exe).ProductVersion!=installed)
                throw new InvalidOperationException("The installed application has changed.");
            var root=Path.GetDirectoryName(exe);
            var license=Path.Combine(root,"Licenses");
            var files=new[] {exe,Path.Combine(license,"Components.txt"),Path.Combine(license,"normal.txt.gz")};
            bool packaged=File.Exists(files[1]) && File.Exists(files[2]) &&
                (File.GetAttributes(license)&FileAttributes.ReparsePoint)==0 &&
                File.ReadLines(files[1]).FirstOrDefault()=="WebX "+installed;
            int count=packaged?3:1;
            string folder=String.Equals(Path.GetPathRoot(root),Path.GetPathRoot(localData),StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(localData,"Previous versions") : Path.Combine(root,"Previous versions");
            var backup=Path.Combine(folder,"WebX-"+installed+"-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(backup);
            var old=files.Select(f=>Path.Combine(backup,Path.GetFileName(f))).ToArray();
            var stage=old.Select(f=>f+".new").ToArray();
            try {
                using(var zip=new ZipArchive(new MemoryStream(data),ZipArchiveMode.Read)){
                    Unpack(zip,"WebX.exe",stage[0]);
                    Unpack(zip,"Licenses/Components.txt",stage[1]);
                    Unpack(zip,"Licenses/normal.txt.gz",stage[2]);
                }
                var info=FileVersionInfo.GetVersionInfo(stage[0]);
                if(info.ProductName!="WebX" || ParseVersion(info.ProductVersion)!=Number ||
                    File.ReadLines(stage[1]).FirstOrDefault()!="WebX "+info.ProductVersion)throw new InvalidDataException();
                var expected=stage.Take(count).Select(FileDigest).ToArray();
                int replaced=0;
                try {
                    for(int i=count-1;i>=0;i--){
                        File.Move(files[i],old[i]);
                        replaced++;
                        File.Move(stage[i],files[i]);
                    }
                    // Include the installed files and setup registration in
                    // the same rollback boundary as the executable swap.
                    for(int i=0;i<count;i++)
                        if(!FileDigest(files[i]).SequenceEqual(expected[i]))throw new InvalidDataException();
                    if(commit!=null)commit();
                } catch {
                    for(int i=count-replaced;i<count;i++){
                        if(!File.Exists(files[i]))File.Move(old[i],files[i]);
                        else if(!File.Exists(stage[i]))File.Replace(old[i],files[i],null);
                    }
                    throw;
                }
            } finally {
                foreach(var temp in stage)try { File.Delete(temp); } catch(IOException){}
                try { Directory.Delete(backup); } catch(IOException){} // Keep any previous version.
            }
        }
    }
}
