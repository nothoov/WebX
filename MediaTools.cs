using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace WebX
{
    // Called only after the user requests a media export. The page cannot
    // provide a tool name, download location, digest or installation path.
    internal static class MediaTools
    {
        sealed class Asset
        {
            public readonly string Entry, Name, Sha256;
            public readonly int Size;
            public Asset(string entry,int size,string sha256)
            {
                Entry=entry; Name=Path.GetFileName(entry); Size=size; Sha256=sha256;
            }
        }
        sealed class Package
        {
            public readonly Uri Url;
            public readonly Asset Download;
            public readonly Asset[] Files;
            public readonly bool IsArchive;
            public Package(string path,int size,string sha256,params Asset[] files)
            {
                Url=new Uri("https://github.com/"+path);
                Download=new Asset(Path.GetFileName(path),size,sha256);
                IsArchive=files.Length!=0;
                Files=IsArchive ? files : new[]{Download};
            }
        }

        static readonly Package[] packages={
            new Package("yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe",23676803,
                "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6"),
            new Package("denoland/deno/releases/download/v2.9.9/deno-x86_64-pc-windows-msvc.zip",44360302,
                "efdeb5d780faba02b4af2dddaaae6b360c188f97f0e43774df56e0240b7aeade",
                new Asset("deno.exe",101419296,
                    "0c4af03c7512cd49fb3133539a75d4df13359ea4dc60fbf0029c8303ec061b88")),
            new Package("GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip",119467219,
                "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd",
                new Asset("ffmpeg-9.1-essentials_build/bin/ffmpeg.exe",110590976,
                    "ed8f66cb877087a96f5bbb40a2944f0e764f2ad8870d5cb647360d912e62bc07"),
                new Asset("ffmpeg-9.1-essentials_build/bin/ffprobe.exe",110374912,
                    "df0199f606faa88e9ad192732a7c3987acfb647663534c297772e17730611a08"))
        };
        public static string DirectoryPath
        {
            get { return Path.GetFullPath(Path.Combine(Program.Data,"MediaTools","2026.12.12")); }
        }
        // This is only a UI hint. EnsureAsync checks the contents on every use.
        public static bool Installed
        {
            get
            {
                string folder=DirectoryPath;
                return packages.All(p=>p.Files.All(f=>File.Exists(Path.Combine(folder,f.Name))));
            }
        }

        public static Task<string> EnsureAsync(CancellationToken token)
        {
            return Task.Run(()=>{
                // WebX windows run in separate processes sharing this directory.
                using(var gate=new Mutex(false,@"Local\WebX.MediaTools.2026.12.12"))
                {
                    try {
                        if(WaitHandle.WaitAny(new WaitHandle[]{gate,token.WaitHandle})!=0)
                            throw new OperationCanceledException(token);
                    }
                    catch(AbandonedMutexException) { /* Verify any files left by a closed window. */ }
                    try { return Ensure(token); }
                    finally { gate.ReleaseMutex(); }
                }
            },token);
        }

        static string Ensure(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string folder=DirectoryPath;
            foreach(var path in new[]{Program.Data,Path.GetDirectoryName(folder),folder})
                if((Directory.CreateDirectory(path).Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Unexpected media tools folder.");
            foreach(var package in packages)
            {
                var missing=package.Files.Where(f=>!File.Exists(Path.Combine(folder,f.Name))).ToArray();
                if(missing.Length!=0)Install(folder,package,missing,token);
            }
            foreach(var file in packages.SelectMany(p=>p.Files))
            {
                string path=Path.Combine(folder,file.Name);
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Unexpected media tool path.");
                using(var stream=File.OpenRead(path))Verify(stream,file,token);
            }
            token.ThrowIfCancellationRequested();
            return folder;
        }

        static void Verify(Stream stream,Asset file,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            stream.Position=0;
            using(var sha=SHA256.Create())
                if(stream.Length!=file.Size || !String.Equals(file.Sha256,
                    BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",""),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Media tool verification failed for "+file.Name+".");
            stream.Position=0;
        }

        static void CopyVerified(Stream source,FileStream target,Asset file,CancellationToken token)
        {
            var buffer=new byte[65536];
            int read;
            while((read=source.Read(buffer,0,buffer.Length))!=0)
            {
                token.ThrowIfCancellationRequested();
                if(target.Position+read>file.Size)throw new InvalidDataException("Unexpected media tool size.");
                target.Write(buffer,0,read);
            }
            Verify(target,file,token);
        }

        static void Fetch(Package package,FileStream target,CancellationToken token)
        {
            Uri url=package.Url;
            for(int redirects=0;redirects<=5;redirects++)
            {
                token.ThrowIfCancellationRequested();
                if(url.Scheme!="https" || !url.IsDefaultPort || url.UserInfo!="" ||
                    (url.Host!="github.com" && url.Host!="release-assets.githubusercontent.com" &&
                     url.Host!="objects.githubusercontent.com"))
                    throw new InvalidDataException("Unexpected media tool download location.");
                var request=(HttpWebRequest)WebRequest.Create(url);
                request.UserAgent="WebX";
                request.AllowAutoRedirect=false;
                request.Timeout=request.ReadWriteTimeout=30000;
                try
                {
                    using(token.Register(request.Abort))
                    using(var response=(HttpWebResponse)request.GetResponse())
                    {
                        int status=(int)response.StatusCode;
                        if(status>=300 && status<400 && Uri.TryCreate(url,response.Headers["Location"],out url))continue;
                        if(status!=200 || (response.ContentLength>=0 && response.ContentLength!=package.Download.Size))
                            throw new InvalidDataException("Unexpected media tool response.");
                        using(var source=response.GetResponseStream())CopyVerified(source,target,package.Download,token);
                        return;
                    }
                }
                catch(WebException ex)
                {
                    if(ex.Response!=null)ex.Response.Dispose();
                    token.ThrowIfCancellationRequested();
                    throw;
                }
                catch(IOException) { token.ThrowIfCancellationRequested();throw; }
            }
            throw new InvalidDataException("Too many media tool redirects.");
        }

        static void Install(string folder,Package package,Asset[] missing,CancellationToken token)
        {
            string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var payload=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                {
                    Fetch(package,payload,token);
                    if(package.IsArchive)
                    {
                        using(var zip=new ZipArchive(payload,ZipArchiveMode.Read))
                            foreach(var file in missing)Extract(zip,folder,file,token);
                        return;
                    }
                }
                Promote(temp,folder,package.Download,token);
            }
            finally { RemoveTemporary(temp); }
        }

        // Only named, pinned entries are extracted. Archive member paths are
        // never used as destination paths.
        static void Extract(ZipArchive zip,string folder,Asset file,CancellationToken token)
        {
            var entry=zip.GetEntry(file.Entry);
            if(entry==null || entry.Length!=file.Size)throw new InvalidDataException("Unexpected media tool archive.");
            string stage=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var source=entry.Open())
                using(var output=new FileStream(stage,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                    CopyVerified(source,output,file,token);
                Promote(stage,folder,file,token);
            }
            finally { RemoveTemporary(stage); }
        }

        static void Promote(string temp,string folder,Asset file,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            DownloadSafety.MarkInternet(temp);
            File.Move(temp,Path.Combine(folder,file.Name));
        }

        static void RemoveTemporary(string path)
        {
            try { File.Delete(path); }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
    }
}
