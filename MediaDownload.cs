using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        // A site player can replace the native menu. Keep Shift+right-click
        // available to the site and limit the override to actual video players.
        const string VideoMenuScript=@"window.addEventListener('contextmenu',e=>{
            if(!e.isTrusted||e.shiftKey)return;
            if(e.composedPath().some(n=>n instanceof HTMLVideoElement ||
                (n.id==='movie_player' && n.querySelector('video'))))e.stopImmediatePropagation();
        },true);";

        void MediaMenu(Tab t, CoreWebView2ContextMenuRequestedEventArgs e)
        {
            if(t!=active || t.Core==null)return;
            var target=e.ContextMenuTarget;
            bool video=target.Kind==CoreWebView2ContextMenuTargetKind.Video;
            if(!video && !target.HasLinkUri && target.Kind!=CoreWebView2ContextMenuTargetKind.Page)return;
            string url=!video && target.HasLinkUri?target.LinkUri:
                video && target.HasSourceUri && Address.IsWeb(target.SourceUri)?target.SourceUri:
                Address.IsWeb(target.FrameUri)?target.FrameUri:t.Url;
            if(!Address.IsWeb(url))return;
            // A video src can be a blob or CDN stream. Playlist identity belongs
            // to the page or clicked link, never the stream.
            var playlist=PlaylistLink.FromTarget(!video && target.HasLinkUri?target.LinkUri:null,target.FrameUri,t.Url);
            var group=env.CreateContextMenuItem(video?"Download video":target.HasLinkUri?"Download media from link":"Download media from page",
                null,CoreWebView2ContextMenuItemKind.Submenu);
            var mp4=env.CreateContextMenuItem("Video as MP4…",null,CoreWebView2ContextMenuItemKind.Command);
            var mp3=env.CreateContextMenuItem("Audio as MP3…",null,CoreWebView2ContextMenuItemKind.Command);
            mp4.CustomItemSelected+=(s,a)=>Later(()=>ChooseMedia(t,url,false));
            mp3.CustomItemSelected+=(s,a)=>Later(()=>ChooseMedia(t,url,true));
            group.Children.Add(mp4);
            group.Children.Add(mp3);
            if(playlist!=null)
            {
                group.Children.Add(env.CreateContextMenuItem("",null,CoreWebView2ContextMenuItemKind.Separator));
                var label=playlist.IsMix?"YouTube Mix":"Entire playlist";
                var videos=env.CreateContextMenuItem(label+" as MP4…",null,CoreWebView2ContextMenuItemKind.Command);
                var tracks=env.CreateContextMenuItem(label+" as MP3…",null,CoreWebView2ContextMenuItemKind.Command);
                videos.CustomItemSelected+=(s,a)=>Later(()=>ChooseMedia(t,playlist.Url,false,playlist));
                tracks.CustomItemSelected+=(s,a)=>Later(()=>ChooseMedia(t,playlist.Url,true,playlist));
                group.Children.Add(videos);
                group.Children.Add(tracks);
            }
            e.MenuItems.Insert(0,group);
        }

        void ChooseMedia(Tab t,string url,bool audio,PlaylistLink playlist=null)
        {
            if(t!=active || !Address.IsWeb(url) || finishing || url.Length>8192)return;
            if(transfers.Count(f=>f.Media!=null && f.Pending)>=2){
                Notify("Two media downloads are already running. Wait for one to finish.");return;
            }
            if(!MediaTools.Installed && MessageBox.Show(this,
                "Install yt-dlp, FFmpeg and Deno for media downloads? WebX will download about 179 MB from GitHub and check the files before use.\n\n"+
                "Only download media you have permission to save. This uses public links without your browser cookies.",
                "WebX media tools",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
            if(playlist!=null)
            {
                using(var dialog=new PlaylistDialog(preferences.light,audio,playlist.IsMix,FolderName()))
                {
                    if(dialog.ShowDialog(this)!=DialogResult.OK || finishing || t!=active)return;
                    try
                    {
                        string folder=MediaDownload.CreateAlbum(dialog.Folder,dialog.Album);
                        StartMedia(playlist.Url,folder,audio,t.Private,true,dialog.Limit);
                    }
                    catch(Exception){Notify("Can’t create the playlist folder. Choose another name or location.");}
                }
                return;
            }
            string ext=audio?".mp3":".mp4";
            using(var dialog=new SaveFileDialog{
                Title="Save "+(audio?"audio":"video")+" from "+Protection.Host(url),
                InitialDirectory=FolderName(),RestoreDirectory=true,AddExtension=true,DefaultExt=ext.Substring(1),
                FileName=DownloadSafety.SafeName((url==t.Url?t.Title:Protection.Host(url))+ext),
                Filter=audio?"MP3 audio|*.mp3":"MP4 video|*.mp4",OverwritePrompt=false})
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK || finishing || t!=active)return;
                var path=dialog.FileName;
                if(!path.EndsWith(ext,StringComparison.OrdinalIgnoreCase) || File.Exists(path) ||
                    transfers.Any(f=>f.Pending && String.Equals(f.Path,path,StringComparison.OrdinalIgnoreCase))){
                    Notify("Choose an unused file name ending in "+ext);return;
                }
                StartMedia(url,path,audio,t.Private);
            }
        }

        async void StartMedia(string url,string path,bool audio,bool hidden,bool playlist=false,int limit=0)
        {
            var job=new MediaDownload();
            var file=new Transfer { Private=hidden,Media=job,Path=path,Playlist=playlist,
                Source=Protection.Host(url)+(playlist?(audio?" · MP3 playlist":" · MP4 playlist"):""),
                Detail=MediaTools.Installed?"Checking media tools…":"Installing media tools…" };
            transfers.Insert(0,file);
            EnsureTransferTimer();
            transferTimer.Start();
            SendDownloads();
            Notify((playlist?"Playlist":"Media download")+" started · Ctrl+J for progress");
            bool verified=false;
            try
            {
                string tools=await MediaTools.EnsureAsync(job.Stop.Token);
                verified=true;
                job.Stop.Token.ThrowIfCancellationRequested();
                if(playlist)
                {
                    file.Detail="Reading playlist…";
                    await Task.Run(()=>job.SavePlaylist(tools,url,path,audio,limit));
                    file.Bytes=file.Total=job.SavedBytes;
                    file.Detail=job.Summary;
                }
                else
                {
                    file.Detail="Looking for media…";
                    await Task.Run(()=>job.Save(tools,url,path,audio));
                    file.Bytes=file.Total=new FileInfo(path).Length;
                    file.Detail="";
                }
                file.Status="done";
            }
            catch(OperationCanceledException){file.Status="canceled";file.Detail=playlist?"Canceled · "+job.Summary:"";}
            catch(Exception ex)
            {
                file.Status="failed";
                file.Detail=!verified?"Couldn’t install or verify the media tools. Check the connection and available space.":
                    playlist && job.Saved>0?job.Summary+" · Not all items could be saved":
                    ex is InvalidDataException?"No supported public media found. Sign-in or a protected player may be required.":
                    "Can’t save this file. Check the folder, file name and available space.";
            }
            finally
            {
                file.Saved=job.Saved;
                file.Media=null;
                job.Stop.Dispose();
                if(playlist && file.Saved==0)
                {
                    try { Directory.Delete(path,false); }
                    catch(IOException){} catch(UnauthorizedAccessException){}
                }
            }
            if(!IsDisposed && !finishing && transfers.Contains(file))RefreshDownloads();
        }
    }

    internal sealed partial class MediaDownload
    {
        public readonly CancellationTokenSource Stop=new CancellationTokenSource();
        public volatile string Progress;
        public int Saved { get; private set; }
        public long SavedBytes { get; private set; }
        public string Summary { get { return Saved+(Saved==1?" file saved":" files saved"); } }
        string track="";
        // Terminating the job also stops converters spawned by the downloader.
        [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(SafeFileHandle job,uint code);

        static string QuotePath(string path){return "\""+path+"\"";}
        static ProcessStartInfo StartInfo(string folder,string work,string name,string args)
        {
            return new ProcessStartInfo(Path.Combine(folder,name),args) {
                WorkingDirectory=work, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardOutput=true, RedirectStandardError=true, RedirectStandardInput=true,
                StandardOutputEncoding=Encoding.UTF8
            };
        }

        void Update(string line)
        {
            if(String.IsNullOrEmpty(line))return;
            if(line=="converting"){Progress=track+"Converting…";return;}
            var m=Regex.Match(line,@"^received:\s*(\d{1,3}(?:\.\d)?)%");
            if(m.Success)Progress=track+"Downloading · "+m.Groups[1].Value+"%";
        }

        string Run(ProcessStartInfo start,string input,Action<string> report=null)
        {
            Stop.Token.ThrowIfCancellationRequested();
            using(var job=CreateJobObject(IntPtr.Zero,null))
            using(var p=new Process{StartInfo=start})
            {
                if(job.IsInvalid)throw new IOException();
                // The URL is passed through stdin, never a command argument or a shell.
                var probe=new StringBuilder();
                p.ErrorDataReceived+=(s,e)=>{};
                p.Start();
                if(!AssignProcessToJobObject(job,p.Handle)){p.Kill();throw new IOException();}
                using(Stop.Token.Register(()=>TerminateJobObject(job,1)))
                try
                {
                    p.BeginErrorReadLine();
                    if(input!=null){
                        var bytes=Encoding.UTF8.GetBytes(input+"\n");
                        p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
                    }
                    p.StandardInput.Close();
                    // Read on the worker so each completed item is checked and
                    // moved before processing the next one. Never queue media bytes.
                    string line;
                    while((line=p.StandardOutput.ReadLine())!=null)
                    {
                        Stop.Token.ThrowIfCancellationRequested();
                        if(report!=null)report(line);
                        else if(probe.Length<4096)probe.AppendLine(line);
                    }
                    p.WaitForExit();
                    Stop.Token.ThrowIfCancellationRequested();
                    if(p.ExitCode!=0)throw new InvalidDataException();
                    return probe.ToString();
                }
                finally {TerminateJobObject(job,1);p.WaitForExit();}
            }
        }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateDirectoryW(string path,IntPtr security);

        public static string CreateAlbum(string parent,string album)
        {
            string name=DownloadSafety.SafeName(album);
            for(int n=1;n<=1000;n++)
            {
                string folder=Path.Combine(parent,n==1?name:name+" ("+n+")");
                if(folder.Length>185)throw new PathTooLongException();
                if(CreateDirectoryW(folder,IntPtr.Zero))return folder;
                int error=Marshal.GetLastWin32Error();
                if(error!=183 && error!=80)break;
            }
            throw new IOException();
        }

        public void Save(string tools,string url,string path,bool audio)
        {
            if(!Address.IsWeb(url)||url.Length>8192||File.Exists(path))throw new InvalidDataException();
            Export(tools,url,path,audio,false,0,"-a -");
        }

        public void SavePlaylist(string tools,string url,string folder,bool audio,int limit)
        {
            var list=PlaylistLink.Parse(url);
            if(list==null || (list.IsMix ? limit<1 || limit>500 : limit!=0))throw new InvalidDataException();
            Export(tools,list.Url,folder,audio,true,limit,"-a -");
        }

        // Only numeric indices are used in the converter's scratch directory.
        // The title is untrusted metadata, never an argument or a relative path.
        void Export(string tools,string url,string path,bool audio,bool playlist,int limit,string source)
        {
            Stop.Token.ThrowIfCancellationRequested();
            string root=playlist?path:Path.GetDirectoryName(path);
            string work=Path.Combine(root,".webx-media-"+Guid.NewGuid().ToString("N"));
            if(!CreateDirectoryW(work,IntPtr.Zero))throw new IOException();
            try
            {
                string format=audio?"-f ba/b -x --audio-format mp3 --audio-quality 0":
                    "-f \"bv[ext=mp4]+ba[ext=m4a]/b[ext=mp4]/bv+ba/b\" --merge-output-format mp4 --recode-video mp4";
                string selection=playlist?
                    "--yes-playlist --lazy-playlist --no-abort-on-error "+
                    (limit>0?"--playlist-items 1:"+limit.ToString(CultureInfo.InvariantCulture)+" ":"")+
                    "--print \"before_dl:track:%(playlist_index)d:%(playlist_count)s\" "+
                    "--print \"after_move:saved:%(playlist_index)d:%(title)j\" -o \"%(playlist_index)d.%(ext)s\"":
                    "--no-playlist --playlist-end 1 -o \"media.%(ext)s\"";
                string args="--ignore-config --no-plugin-dirs --no-cache-dir --encoding utf-8 --progress "+
                    "--no-mtime --no-overwrites --no-simulate --newline --no-color --no-warnings "+
                    "--socket-timeout 20 --retries 2 --fragment-retries 2 --abort-on-unavailable-fragments "+
                    "--match-filters \"!is_live\" --ffmpeg-location "+QuotePath(tools)+
                    " --js-runtimes "+QuotePath("deno:"+Path.Combine(tools,"deno.exe"))+
                    " --progress-template \"download:received:%(progress._percent_str)s\" --print post_process:converting "+
                    format+" "+selection+" "+source;
                Progress=playlist?"Reading playlist…":"Finding a public media source…";
                bool skipped=false;
                Run(StartInfo(tools,work,"yt-dlp.exe",args),url,line=>{
                    if(!playlist || !(line.StartsWith("track:") || line.StartsWith("saved:"))){Update(line);return;}
                    string[] parts=line.Split(new[]{':'},3);
                    int index;
                    if(parts.Length!=3 || !Int32.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out index) ||
                        index<1 || (limit>0 && index>limit))throw new InvalidDataException();
                    if(parts[0]=="track")
                    {
                        int count;
                        if(!Int32.TryParse(parts[2],out count) || count<index)count=limit;
                        if(limit>0 && count>limit)count=limit;
                        track="Item "+index+(count>0?" of "+count:"")+" · ";
                        Progress=track+"Starting…";
                        return;
                    }
                    string title=new JavaScriptSerializer().Deserialize<string>(parts[2]);
                    string ext=audio?".mp3":".mp4";
                    string name=index.ToString("D3",CultureInfo.InvariantCulture)+" - "+title;
                    int max=Math.Min(125,248-root.Length);
                    if(name.Length>max)name=name.Substring(0,Char.IsHighSurrogate(name[max-1])?max-1:max);
                    string dest=Path.Combine(root,DownloadSafety.SafeName(name+ext));
                    try { Commit(tools,work,index.ToString(CultureInfo.InvariantCulture),dest,audio); }
                    catch(InvalidDataException){skipped=true;return;}
                    Progress=Summary+" · Reading next item…";
                });
                if(!playlist)Commit(tools,work,"media",path,audio);
                if(skipped || Saved==0)throw new InvalidDataException();
            }
            finally
            {
                try
                {
                    if(Directory.Exists(work) && (File.GetAttributes(work)&FileAttributes.ReparsePoint)==0){
                        foreach(var file in Directory.GetFiles(work))File.Delete(file);
                        Directory.Delete(work);
                    }
                }
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }

        void Commit(string tools,string work,string stem,string path,bool audio)
        {
            string name=stem+(audio?".mp3":".mp4");
            string output=Path.Combine(work,name);
            if(!File.Exists(output) || new FileInfo(output).Length<1)throw new InvalidDataException();
            Progress=track+"Checking media…";
            string info=Run(StartInfo(tools,work,"ffprobe.exe",
                "-v error -protocol_whitelist file -show_entries format=format_name:stream=codec_type -of default=nw=1 "+name),null);
            if(audio?!info.Contains("format_name=mp3")||!info.Contains("codec_type=audio"):
                !info.Contains(",mp4,")||!info.Contains("codec_type=video"))throw new InvalidDataException();
            Stop.Token.ThrowIfCancellationRequested();
            long bytes=new FileInfo(output).Length;
            DownloadSafety.MarkInternet(output);
            File.Move(output,path);
            Saved++;
            SavedBytes+=bytes;
        }
    }
}
