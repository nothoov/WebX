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
            var group=env.CreateContextMenuItem(video?"Download video":target.HasLinkUri?"Download media from link":"Download media from page",
                null,CoreWebView2ContextMenuItemKind.Submenu);
            var mp4=env.CreateContextMenuItem("Video as MP4…",null,CoreWebView2ContextMenuItemKind.Command);
            var mp3=env.CreateContextMenuItem("Audio as MP3…",null,CoreWebView2ContextMenuItemKind.Command);
            mp4.CustomItemSelected+=(s,a)=>Later(()=>ChooseMedia(t,url,false));
            mp3.CustomItemSelected+=(s,a)=>Later(()=>ChooseMedia(t,url,true));
            group.Children.Add(mp4);
            group.Children.Add(mp3);
            e.MenuItems.Insert(0,group);
        }

        void ChooseMedia(Tab t,string url,bool audio)
        {
            if(t!=active || !Address.IsWeb(url) || finishing || url.Length>8192)return;
            if(transfers.Count(f=>f.Media!=null && f.Pending)>=2){
                Notify("Two media downloads are already running. Wait for one to finish.");return;
            }
            if(!MediaTools.Installed && MessageBox.Show(this,
                "Install yt-dlp, FFmpeg and Deno for media downloads? WebX will download about 179 MB from GitHub and check the files before use.\n\n"+
                "Only download media you have permission to save. This uses public links without your browser cookies.",
                "WebX media tools",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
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

        async void StartMedia(string url,string path,bool audio,bool hidden)
        {
            var job=new MediaDownload();
            var file=new Transfer { Private=hidden,Media=job,Path=path,Source=Protection.Host(url),
                Detail=MediaTools.Installed?"Checking media tools…":"Installing media tools…" };
            transfers.Insert(0,file);
            EnsureTransferTimer();
            transferTimer.Start();
            SendDownloads();
            Notify("Media download started · Ctrl+J for progress");
            bool verified=false;
            try
            {
                string tools=await MediaTools.EnsureAsync(job.Stop.Token);
                verified=true;
                job.Stop.Token.ThrowIfCancellationRequested();
                file.Detail="Looking for media…";
                await Task.Run(()=>job.Save(tools,url,path,audio));
                file.Bytes=file.Total=new FileInfo(path).Length;
                file.Status="done";file.Detail="";
            }
            catch(OperationCanceledException){file.Status="canceled";file.Detail="";}
            catch(Exception ex)
            {
                file.Status="failed";
                file.Detail=!verified?"Couldn’t install or verify the media tools. Check the connection and available space.":
                    ex is InvalidDataException?"No supported public media found. Sign-in or a protected player may be required.":
                    "Can’t save this file. Check the folder, file name and available space.";
            }
            finally {file.Media=null;job.Stop.Dispose();}
            if(!IsDisposed && !finishing && transfers.Contains(file))RefreshDownloads();
        }
    }

    internal sealed class MediaDownload
    {
        public readonly CancellationTokenSource Stop=new CancellationTokenSource();
        public volatile string Progress;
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
            if(line=="converting"){Progress="Converting…";return;}
            var m=Regex.Match(line,@"^received:\s*(\d{1,3}(?:\.\d)?)%");
            if(m.Success)Progress="Downloading media · "+m.Groups[1].Value+"%";
        }

        string Run(ProcessStartInfo start,string input)
        {
            Stop.Token.ThrowIfCancellationRequested();
            using(var job=CreateJobObject(IntPtr.Zero,null))
            using(var p=new Process{StartInfo=start})
            {
                if(job.IsInvalid)throw new IOException();
                // The URL is passed through stdin, never a command argument or a shell.
                var probe=new StringBuilder();
                p.OutputDataReceived+=(s,e)=>{
                    if(input!=null)Update(e.Data);
                    else if(probe.Length<4096)probe.AppendLine(e.Data);
                };
                p.ErrorDataReceived+=(s,e)=>{};
                p.Start();
                if(!AssignProcessToJobObject(job,p.Handle)){p.Kill();throw new IOException();}
                using(Stop.Token.Register(()=>TerminateJobObject(job,1)))
                try
                {
                    p.BeginOutputReadLine();p.BeginErrorReadLine();
                    if(input!=null){
                        var bytes=Encoding.UTF8.GetBytes(input+"\n");
                        p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
                    }
                    p.StandardInput.Close();
                    p.WaitForExit();
                    Stop.Token.ThrowIfCancellationRequested();
                    if(p.ExitCode!=0)throw new InvalidDataException();
                    return probe.ToString();
                }
                finally {TerminateJobObject(job,1);}
            }
        }

        public void Save(string tools,string url,string path,bool audio)
        {
            if(!Address.IsWeb(url)||url.Length>8192||File.Exists(path))throw new InvalidDataException();
            string root=Path.GetDirectoryName(path);
            string work=Path.Combine(root,".webx-media-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string format=audio?"-f ba/b -x --audio-format mp3 --audio-quality 0":
                    "-f \"bv[ext=mp4]+ba[ext=m4a]/b[ext=mp4]/bv+ba/b\" --merge-output-format mp4 --recode-video mp4";
                string args="--ignore-config --no-plugin-dirs --no-playlist --playlist-end 1 --no-cache-dir "+
                    "--no-mtime --no-overwrites --no-simulate --newline --no-color --no-warnings --restrict-filenames "+
                    "--socket-timeout 20 --retries 2 --fragment-retries 2 --abort-on-unavailable-fragments "+
                    "--match-filters \"!is_live\" --ffmpeg-location "+QuotePath(tools)+
                    " --js-runtimes "+QuotePath("deno:"+Path.Combine(tools,"deno.exe"))+
                    " --progress-template \"download:received:%(progress._percent_str)s\" --progress-template \"postprocess:converting\" "+
                    format+" -o \"media.%(ext)s\" -a -";
                Progress="Finding a public media source…";
                Run(StartInfo(tools,work,"yt-dlp.exe",args),url);
                string name=audio?"media.mp3":"media.mp4";
                string output=Path.Combine(work,name);
                if(!File.Exists(output) || new FileInfo(output).Length<1)throw new InvalidDataException();
                Progress="Checking media…";
                string info=Run(StartInfo(tools,work,"ffprobe.exe",
                    "-v error -protocol_whitelist file -show_entries format=format_name:stream=codec_type -of default=nw=1 "+name),null);
                if(audio?!info.Contains("format_name=mp3")||!info.Contains("codec_type=audio"):
                    !info.Contains(",mp4,")||!info.Contains("codec_type=video"))throw new InvalidDataException();
                Stop.Token.ThrowIfCancellationRequested();
                DownloadSafety.MarkInternet(output);
                File.Move(output,path);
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
    }
}
