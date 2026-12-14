using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using CancellationTokenSource = System.Threading.CancellationTokenSource;
using Interlocked = System.Threading.Interlocked;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Reason = Microsoft.Web.WebView2.Core.CoreWebView2DownloadInterruptReason;
using DownloadState = Microsoft.Web.WebView2.Core.CoreWebView2DownloadState;

namespace WebX
{
    sealed partial class Browser
    {
        // Keep handles and local paths in this window. The interface receives
        // only opaque IDs, display names, progress and a short status.
        sealed class Transfer
        {
            public readonly string Id = Guid.NewGuid().ToString("N");
            public bool Private, Pausing;
            public string Path, Source, Status="running", Detail="";
            public long Bytes, Total=-1, SampleAt=Stopwatch.GetTimestamp(), SampleBytes;
            public double Speed;
            public Tab Owner;
            public WebView2 View;
            public CoreWebView2DownloadOperation Operation;
            public DirectDownload Direct;
            public MediaDownload Media;
            public bool Playlist;
            public int Saved;
            public GoFileView ShareView;
            public long FinishingSince,FinishedOrder;
            public bool NeedsShareReview
            {
                get { return Direct!=null && Direct.ShareId!=null &&
                    (Status=="failed" || (Direct.ShareId=="" && Pending)); }
            }
            public string DisplayStatus
            {
                get
                {
                    if(Status!="running" || Total<=0 || Bytes<Total)return Status;
                    // A delay alone cannot tell us whether the browser has a prompt.
                    // Offer its dialog only for a site download in this profile.
                    return View!=null && FinishingSince>0 && Stopwatch.GetTimestamp()-FinishingSince>5*Stopwatch.Frequency
                        ? "review" : "finalizing";
                }
            }
            public bool Pending { get { return Status!="done" && Status!="failed" && Status!="canceled"; } }

            public void Sample(long bytes)
            {
                Bytes=bytes;
                long now=Stopwatch.GetTimestamp();
                double elapsed=(now-SampleAt)/(double)Stopwatch.Frequency;
                if (elapsed<0.35 && bytes>=SampleBytes) return;
                long delta=bytes-SampleBytes;
                if (delta<0 || elapsed<=0) Speed=0;
                else if (delta>0) Speed=Speed<=0 ? delta/elapsed : Speed*0.65+0.35*delta/elapsed;
                else if (elapsed<2.5) return;
                else Speed=0;
                SampleAt=now;
                SampleBytes=bytes;
            }
        }

        readonly List<Transfer> transfers=new List<Transfer>();
        long finishedSequence;
        void TrimFinishedDownloads()
        {
            // Browser downloads are prepended, queued links are appended.
            // Age entries by completion so either kind keeps its newest files.
            int regular=0,hidden=0;
            foreach(var entry in transfers)
            {
                if(entry.Pending)continue;
                if(entry.FinishedOrder==0)entry.FinishedOrder=++finishedSequence;
                if(entry.Private)hidden++;else regular++;
            }
            if(regular<=80 && hidden<=80)return;
            foreach(var entry in transfers.Where(f=>!f.Pending).OrderBy(f=>f.FinishedOrder).ToArray())
            {
                if(entry.Private ? hidden<=80 : regular<=80)continue;
                transfers.Remove(entry);
                if(entry.Private)hidden--;else regular--;
                if(regular<=80 && hidden<=80)break;
            }
        }
        Timer transferTimer;
        void EnsureTransferTimer()
        {
            if (transferTimer!=null) return;
            transferTimer=new Timer {Interval=450};
            transferTimer.Tick+=(s,a)=>RefreshDownloads();
        }

        void TrackDownload(Tab t, WebView2 view, CoreWebView2DownloadStartingEventArgs e)
        {
            if (IsDisposed || t.View!=view || !tabs.Contains(t)) { e.Cancel=true; return; }
            try
            {
                EnsureTransferTimer();
                var op=e.DownloadOperation;
                string url=op.Uri;
                var file=new Transfer {
                    Private=t.Private, Owner=t, View=view, Operation=op, Path=e.ResultFilePath,
                    Source=String.IsNullOrEmpty(url) || url.Length>8192 ? "" : Protection.Host(url)
                };
                op.StateChanged+=TransferChanged;
                transfers.Insert(0,file);
                t.Downloading++;
                // Leave the native dialog visible for executables and other
                // active content so browser warnings are immediately accessible.
                e.Handled=!DownloadSafety.IsActiveContent(Path.GetFileName(file.Path)??"");
                // Wait for the WebView2 deferral and any Save As decision to finish.
                transferTimer.Start();
                Later(()=>{
                    if (file.Owner==active && active!=null) Notify("Download started");
                    RefreshDownloads();
                });
            }
            catch (Exception) { e.Handled=false; } // Let WebView2 manage it if the operation was unavailable.
        }

        // COM state events can arrive during a native command. Sample all active
        // downloads on a single UI timer and leave the timer off while idle.
        bool transferRefreshQueued;
        void TransferChanged(object sender,object args)
        {
            if (IsDisposed || transferTimer==null || transferRefreshQueued) return;
            transferRefreshQueued=true;
            Later(()=>{transferRefreshQueued=false; RefreshDownloads();});
        }

        // Closing the originating WebView2 can leave its operation permanently
        // InProgress while the file continues to arrive. Preserve only the
        // controller, with an empty document, until its last transfer ends.
        readonly HashSet<WebView2> blankingDownloadViews=new HashSet<WebView2>();
        void ReleasePage(WebView2 view)
        {
            if (view.IsDisposed) return;
            if (!transfers.Any(f=>f.View==view && f.Operation!=null))
            {
                Controls.Remove(view);
                view.Dispose();
                return;
            }
            view.Visible=false;
            view.Enabled=false;
            try
            {
                var core=view.CoreWebView2;
                core.IsMuted=true;
                core.Stop();
                core.Settings.AreDefaultScriptDialogsEnabled=false;
                core.ScriptDialogOpening+=(s,e)=>{
                    if (e.Kind==CoreWebView2ScriptDialogKind.Beforeunload) e.Accept();
                };
                blankingDownloadViews.Add(view);
                core.Navigate("about:blank");
                try { core.MemoryUsageTargetLevel=CoreWebView2MemoryUsageTargetLevel.Low; }
                catch (Exception) { /* Older runtimes may lack this memory hint. */ }
            }
            catch (Exception)
            {
                blankingDownloadViews.Remove(view);
                foreach (var f in transfers.Where(f=>f.View==view))
                {
                    f.Status="failed"; f.Detail="Download no longer available";
                    StopTransfer(f);
                }
                SendDownloads();
            }
        }

        void StopTransfer(Transfer file)
        {
            if(file.Media!=null){file.Media.Stop.Cancel();return;}
            if (file.Operation!=null)
            {
                try { if (file.Operation.State!=DownloadState.Completed) file.Operation.Cancel(); }
                catch (Exception) { /* The runtime may already be closing. */ }
                DetachTransfer(file);
            }
            else StopDirect(file,true);
        }

        void DetachTransfer(Transfer file)
        {
            if (file.Operation==null) return;
            try { file.Operation.StateChanged-=TransferChanged; } catch (Exception) {}
            if(file.ShareView!=null)
            {
                file.Operation=null;
                file.Speed=0;
                file.ShareView.Dispose();
                file.ShareView=null;
                return;
            }
            var retired=file.Owner.View!=file.View ? file.View : null;
            if (file.Owner.View==file.View && file.Owner.Downloading>0) file.Owner.Downloading--;
            file.Operation=null;
            file.Owner=null;
            file.View=null;
            file.Speed=0;
            if (retired!=null && !transfers.Any(f=>f.View==retired && f.Operation!=null))
            {
                blankingDownloadViews.Remove(retired);
                Controls.Remove(retired);
                retired.Dispose();
            }
        }

        static string StopReason(Reason reason)
        {
            switch(reason)
            {
                case Reason.FileNoSpace: return "Not enough disk space";
                case Reason.FileAccessDenied: return "Folder access denied";
                case Reason.FileNameTooLong: return "File name too long";
                case Reason.FileTooLarge: return "File too large";
                case Reason.FileBlockedByPolicy: case Reason.FileSecurityCheckFailed: case Reason.FileMalicious:
                    return "Download blocked";
                case Reason.ServerUnauthorized: case Reason.ServerForbidden: return "Access denied by site";
                case Reason.ServerCertificateProblem: return "Certificate error";
                case Reason.NetworkDisconnected: case Reason.NetworkFailed: case Reason.NetworkTimeout:
                    return "Connection interrupted";
                default: return "Download interrupted";
            }
        }

        static bool Retryable(Reason reason)
        {
            switch(reason)
            {
                case Reason.NetworkFailed: case Reason.NetworkTimeout: case Reason.NetworkDisconnected:
                case Reason.NetworkServerDown: case Reason.ServerFailed: case Reason.FileTransientError:
                case Reason.FileNoSpace: case Reason.ServerContentLengthMismatch: return true;
                default: return false;
            }
        }

        void RefreshDownloads()
        {
            if (IsDisposed || transferTimer==null) return;
            foreach (var file in transfers)
            {
                if(file.Media!=null){file.Detail=file.Media.Progress??file.Detail;continue;}
                if (file.Direct!=null && file.Direct.ShareId==null && file.Status=="running")
                {
                    file.Total=Interlocked.Read(ref file.Direct.Total);
                    file.Sample(Interlocked.Read(ref file.Direct.Bytes));
                }
                var op=file.Operation;
                if (op==null) continue;
                try
                {
                    if (file.ShareView==null && !String.IsNullOrEmpty(op.ResultFilePath)) file.Path=op.ResultFilePath;
                    var total=op.TotalBytesToReceive;
                    file.Total=total.HasValue && total.Value<=Int64.MaxValue ? (long)total.Value : -1;
                    file.Sample(Math.Max(0,op.BytesReceived));
                    switch(op.State)
                    {
                        case DownloadState.InProgress:
                            file.Status="running"; file.Detail="";
                            if(file.Total<=0 || file.Bytes<file.Total) file.FinishingSince=0;
                            else if(file.FinishingSince==0) file.FinishingSince=Stopwatch.GetTimestamp();
                            break;
                        case DownloadState.Completed:
                            if(file.ShareView!=null)
                            {
                                if(!String.Equals(op.ResultFilePath,file.Direct.Partial,StringComparison.OrdinalIgnoreCase))
                                    throw new IOException("Unexpected file path");
                                file.Direct.OwnsPartial=true;
                                DownloadSafety.MarkInternet(file.Direct.Partial);
                                file.Path=FinishDirect(file.Direct);
                            }
                            file.Status="done"; file.Detail="";
                            DetachTransfer(file);
                            break;
                        case DownloadState.Interrupted:
                            var reason=op.InterruptReason;
                            file.Speed=0;
                            file.FinishingSince=0;
                            // A retained, paused share still owns its controller.
                            // Keep its place until a transfer slot opens.
                            if(file.ShareView!=null && file.Status=="waiting" && op.CanResume)break;
                            if (reason==Reason.UserPaused || (reason==Reason.UserCanceled && file.Pausing && op.CanResume))
                            {
                                file.Status="paused"; file.Detail="";
                            }
                            else if (op.CanResume && Retryable(reason))
                            {
                                file.Status="retry"; file.Detail=StopReason(reason);
                            }
                            else
                            {
                                file.Status=reason==Reason.UserCanceled?"canceled":"failed";
                                file.Detail=reason==Reason.UserCanceled?"":StopReason(reason);
                                DetachTransfer(file);
                            }
                            break;
                    }
                }
                catch (Exception)
                {
                    file.Status="failed"; file.Detail="Download no longer available";
                    if(file.ShareView!=null && file.Direct.OwnsPartial)
                    {
                        file.Direct.Cleanup();
                        file.Detail="Could not save the file in this folder";
                    }
                    DetachTransfer(file);
                }
            }
            TrimFinishedDownloads();
            if(!finishing){PumpQueue(false);PumpQueue(true);}
            transferTimer.Enabled=transfers.Any(f=>f.Status=="running");
            SendDownloads();
        }

        void SendDownloads()
        {
            SaveDownloadQueue();
            if (active==null || !ready || IsDisposed) return;
            Send(new {kind="transfers", tab=active.Id, privateTab=active.Private, limit=parallel[active.Private?1:0],
                chunkLimit=chunkLimit[active.Private?1:0],
                bandwidth=bandwidth[active.Private?1:0].Kilobytes,
                items=transfers.Where(f=>f.Private==active.Private).Select(f=>new {
                    id=f.Id, name=f.Direct!=null && f.Status!="done" ? f.Direct.Name : Path.GetFileName(f.Path)??"Download", source=f.Source,
                    media=f.Media!=null, share=f.Direct!=null && f.Direct.ShareId!=null,
                    playlist=f.Playlist, saved=f.Saved,
                    resolve=f.NeedsShareReview,
                    shareUrl=f.Direct!=null && f.Direct.ShareId!=null ? f.Direct.Link.AbsoluteUri : null,
                    package=f.Direct==null?null:f.Direct.Package, chunks=f.Direct==null?0:f.Direct.ActiveChunks,
                    status=f.DisplayStatus, detail=f.Detail, bytes=f.Bytes, total=f.Total, speed=(long)f.Speed, batch=f.Direct!=null
                }).ToArray()});
        }

        void DownloadCommand(string action,string id,string package=null,int request=0)
        {
            if (active==null) return;
            if (action=="list") { if(transferTimer==null)SendDownloads();else RefreshDownloads(); return; }
            bool hidden=active.Private;
            if (action=="enqueue") { QueueLinks(id,hidden,package,request);return; }
            if (action=="limit" || action=="chunks" || action=="bandwidth")
            {
                int count;
                if(!Int32.TryParse(id,out count))return;
                if(action=="limit")parallel[hidden?1:0]=Math.Max(1,Math.Min(10,count));
                else if(action=="chunks")chunkLimit[hidden?1:0]=Math.Max(1,Math.Min(8,count));
                else if(ValidBandwidth(count))bandwidth[hidden?1:0].Kilobytes=count;
                else return;
                if(!hidden)SaveDownloadLimits();
                PumpQueue(hidden); SendDownloads(); return;
            }
            if(action=="startPackage" || action=="pausePackage")
            {
                foreach(var entry in transfers.Where(f=>f.Private==hidden && f.Pending && f.Direct!=null && f.Direct.Package==id))
                    TransferAction(entry,action=="startPackage"?"resume":"pause");
                PumpQueue(hidden); RefreshDownloads();return;
            }
            if (action=="startAll" || action=="pauseAll" || action=="cancelAll")
            {
                string verb=action=="startAll"?"resume":action=="pauseAll"?"pause":"cancel";
                foreach(var entry in transfers.Where(f=>f.Private==hidden && f.Pending).ToArray())
                    TransferAction(entry,verb);
                PumpQueue(hidden); RefreshDownloads();return;
            }
            if (action=="clear")
            {
                transfers.RemoveAll(f=>f.Private==active.Private && !f.Pending);
                SendDownloads(); return;
            }
            var file=transfers.FirstOrDefault(f=>f.Id==id && f.Private==active.Private);
            if (file==null) return;
            if(action=="review" && file.View!=null)
            {
                RefreshDownloads();
                if(file.DisplayStatus!="review")return;
                // The dialog is profile-wide. Prefer a visible tab, then the
                // retained controller if the last website has been closed.
                var tab=active.Core!=null ? active : tabs.FirstOrDefault(t=>t.Private==hidden && t.Core!=null);
                Shell("dismiss");
                if(tab!=null && active!=tab)SelectTab(tab);
                else if(manager){manager=false; LayoutContent();}
                var owner=active;
                Later(()=>{
                    if(active!=owner || file.View==null || file.Private!=active.Private)return;
                    try { (active.Core??file.View.CoreWebView2).OpenDefaultDownloadDialog(); }
                    catch(Exception){Notify("Browser download details are unavailable.");}
                });
                return;
            }
            if (action=="reveal" && file.Playlist && !file.Pending && file.Saved>0)
            {
                if (!Directory.Exists(file.Path)) { Notify("This playlist folder was moved or deleted."); return; }
                Process.Start(new ProcessStartInfo(file.Path){UseShellExecute=true});
                return;
            }
            if (action=="reveal" && file.Status=="done")
            {
                if (!File.Exists(file.Path)) { Notify("This file was moved or deleted."); return; }
                string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                Process.Start(new ProcessStartInfo(explorer,"/select,\""+file.Path+"\""){UseShellExecute=false});
                return;
            }
            if (action=="remove" && !file.Pending) { transfers.Remove(file); SendDownloads(); return; }
            TransferAction(file,action);
            PumpQueue(hidden);
            RefreshDownloads();
        }

        void TransferAction(Transfer file,string action)
        {
            if(file.Media!=null){if(action=="cancel")file.Media.Stop.Cancel();return;}
            if (!file.Pending || (action=="pause" && file.Status=="running" && file.DisplayStatus!="running")) return;
            if (file.Direct!=null && file.Operation==null)
            {
                if(file.Direct.ShareId=="" && action!="cancel")return;
                if (action=="resume" && file.Status!="running") file.Status="waiting";
                else if (action=="pause" && file.Status!="retry") StopDirect(file,false);
                else if (action=="cancel") StopDirect(file,true);
                return;
            }
            var op=file.Operation;
            if (op==null) return;
            try
            {
                if (action=="cancel" && op.State!=DownloadState.Completed)
                {
                    file.Pausing=false;
                    op.Cancel();
                    file.Status="canceled"; file.Detail="";
                    DetachTransfer(file);
                }
                else if (action=="pause" && op.State==DownloadState.InProgress)
                {
                    file.Pausing=true;
                    op.Pause();
                }
                else if (action=="pause" && file.ShareView!=null && file.Status=="waiting")
                    file.Status="paused";
                else if (action=="resume" && op.State==DownloadState.Interrupted &&
                    (file.Status=="paused" || (file.Status=="retry" && op.CanResume && Retryable(op.InterruptReason))))
                {
                    if(file.ShareView!=null){file.Status="waiting";return;}
                    // Resume only the native operation. Never replay a request or
                    // navigate to a URL supplied by an interrupted transfer.
                    file.Pausing=false;
                    file.SampleBytes=file.Bytes;
                    file.SampleAt=Stopwatch.GetTimestamp();
                    op.Resume();
                }
            }
            catch (Exception) { Notify("This download action is unavailable."); }
        }


        // Direct links never navigate a tab. A fresh, credential-free GET is
        // created only after the user explicitly starts a reviewed queue.
        readonly int[] parallel={2,2};
        readonly int[] chunkLimit={1,1};
        readonly BandwidthLimiter[] bandwidth={new BandwidthLimiter(),new BandwidthLimiter()};
        static bool ValidBandwidth(int kb) { return kb==0 || (kb>=128 && kb<=102400); }
        sealed partial class DirectDownload
        {
            public int Chunks=1;
            public volatile int ActiveChunks;
            public string Package;
            public string ShareId;
            public Uri Link;
            public string Folder, Partial, ETag, Resource, Name;
            public long Total=-1, Bytes;
            public volatile bool OwnsPartial;
            public CancellationTokenSource Stop;
            public void Cleanup()
            {
                if (!OwnsPartial) return;
                try { File.Delete(Partial); OwnsPartial=false; } catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
        }
        static bool ValidDirectUri(Uri url)
        {
            return url!=null && url.IsAbsoluteUri && (url.Scheme=="http"||url.Scheme=="https")
                && url.Host.Length>0 && String.IsNullOrEmpty(url.UserInfo) && url.AbsoluteUri.Length<=8192;
        }

        void QueueLinks(string payload,bool hidden,string package=null,int request=0)
        {
            package=new string((package??"").Where(c=>!Char.IsControl(c) && !(c>='\u202A'&&c<='\u202E')
                && !(c>='\u2066'&&c<='\u2069')).Take(80).ToArray()).Trim();
            if (String.IsNullOrWhiteSpace(payload)||payload.Length>65536) { Notify("Select up to 50 files.");return; }
            int room=Math.Max(0,100-transfers.Count(f=>f.Private==hidden&&f.Pending));
            var known=new HashSet<string>(transfers.Where(f=>f.Private==hidden&&f.Pending&&f.Direct!=null)
                .Select(f=>f.Direct.ShareId==null ? f.Direct.Link.AbsoluteUri : f.Direct.Link.AbsoluteUri+FileMarker+f.Direct.ShareId),StringComparer.Ordinal);
            var batch=new List<Uri>();
            int skipped=0;
            foreach(string line in payload.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries))
            {
                Uri url;
                if(!Uri.TryCreate(line.Trim(),UriKind.Absolute,out url) || !ValidDirectUri(url)){ skipped++; continue; }
                if(GoFilePage(url)!=null)
                {
                    if(reviewOwner!=active || !reviewedShares.ContainsKey(url.AbsoluteUri))
                    {Notify("Choose the files from GoFile before adding this share.");return;}
                }
                else if(!String.IsNullOrEmpty(url.Fragment))url=new Uri(url.GetLeftPart(UriPartial.Query));
                if(!known.Add(url.AbsoluteUri)){ skipped++; continue; }
                batch.Add(url);
            }
            if(batch.Count==0){Notify("No new files to queue.");return;}
            if(batch.Count>Math.Min(50,room)){Notify("Room for "+Math.Min(50,room)+" more links in this batch.");return;}
            var origin=active;
            string folder=FolderName();
            if (preferences.ask)
            {
                using(var dialog=new FolderBrowserDialog { Description="Choose the download folder for this batch",SelectedPath=folder })
                {
                    if (dialog.ShowDialog(this)!=DialogResult.OK) { Notify("No links queued."); return; }
                    folder=dialog.SelectedPath;
                }
            }
            if (active==null||active!=origin||active.Private!=hidden) return;
            foreach(var url in batch)
            {
                var page=GoFilePage(url);
                ShareItem selected=null;
                if(page!=null && !reviewedShares.TryGetValue(url.AbsoluteUri,out selected))continue;
                var name=DownloadSafety.SafeName(selected==null?Uri.UnescapeDataString(url.Segments.LastOrDefault()??""):selected.name);
                var entry=new Transfer {Private=hidden,Status="queued",Source=url.IdnHost,Path=Path.Combine(folder,name)};
                entry.Direct=new DirectDownload { Link=page??url, Folder=folder, Name=name, ShareId=selected==null?null:selected.id,
                    Package=package.Length>0 ? package : url.IdnHost,
                    Partial=Path.Combine(folder,"WebX-"+entry.Id+".part") };
                transfers.Add(entry);
                if(page!=null)transfers.RemoveAll(f=>f.Private==hidden && f.Direct!=null && f.Direct.ShareId=="" && f.Direct.Link==page);
            }
            EnsureTransferTimer();
            SendDownloads();
            Send(new {kind="linksQueued",id=origin.Id,index=request});
            Notify(batch.Count+" queued"+(skipped==0?"":" · "+skipped+" duplicate or unavailable"));
        }

        void PumpQueue(bool hidden)
        {
            if(IsDisposed || Disposing) return;
            int slots=parallel[hidden?1:0]-transfers.Count(f=>f.Private==hidden && f.Direct!=null &&
                (f.Direct.Stop!=null || (f.Operation!=null&&f.Status=="running")));
            if(slots<=0)return;
            // Keep the number of live guest pages small even at a high direct-link limit.
            int guests=2-transfers.Count(f=>f.Private==hidden && f.Direct!=null && f.Direct.ShareId!=null &&
                (f.Direct.Stop!=null || f.Operation!=null));
            foreach(var file in transfers.Where(f=>f.Private==hidden && f.Status=="waiting" && f.Direct!=null && f.Direct.Stop==null).ToArray())
            {
                if(file.ShareView!=null)
                {
                    try
                    {
                        file.Pausing=false;
                        file.SampleBytes=file.Bytes;
                        file.SampleAt=Stopwatch.GetTimestamp();
                        file.Operation.Resume();
                        file.Status="running";
                    }
                    catch(Exception){file.Status="paused";Notify("GoFile couldn’t resume this file.");continue;}
                }
                else if(file.Direct.ShareId==null)RunDirect(file);
                else if(guests>0 && file.Direct.ShareId!=""){guests--;StartShare(file);}
                else continue;
                if(--slots==0)break;
            }
        }

        static void StopDirect(Transfer file,bool cancel)
        {
            var direct=file.Direct;
            if(direct==null||!file.Pending)return;
            file.Status=cancel?"canceled":"paused";
            file.Speed=0;
            if(direct.Stop!=null) direct.Stop.Cancel();
            if(cancel)direct.Cleanup();
        }

        static bool PublicAddress(IPAddress ip)
        {
            if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
            if(IPAddress.IsLoopback(ip)||ip.IsIPv6LinkLocal||ip.IsIPv6SiteLocal||ip.IsIPv6Multicast)return false;
            var b=ip.GetAddressBytes();
            if(b.Length==16)return (b[0]&0xe0)==0x20;
            return b[0]!=0&&b[0]!=10&&b[0]!=127&&b[0]<224&&!(b[0]==169&&b[1]==254)&&
                !(b[0]==172&&b[1]>=16&&b[1]<=31)&&!(b[0]==192&&b[1]==168)&&!(b[0]==100&&b[1]>=64&&b[1]<=127);
        }

        static void TransferDirect(DirectDownload file,System.Threading.CancellationToken token)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                var plan=file.Plan;
                bool done=plan!=null
                    ? ReadChunks(file,plan,null,null,token)
                    : ReadDirect(file,true,token);
                if(!done)
                {
                    // A server changed its representation or ignored a range.
                    // All workers have stopped. Start one clean, unconditional GET.
                    file.Plan=null;
                    file.ETag=file.Resource=null;
                    Interlocked.Exchange(ref file.Bytes,0);
                    token.ThrowIfCancellationRequested();
                    ReadDirect(file,false,token);
                }
                token.ThrowIfCancellationRequested();
                try { DownloadSafety.MarkInternet(file.Partial); }
                catch(IOException) { throw new InvalidDataException("Choose a folder that supports Windows security labels"); }
                file.Plan=null;
            }
            finally { file.ActiveChunks=0; }
        }

        static bool ReadDirect(DirectDownload file,bool allowChunks,System.Threading.CancellationToken token)
        {
            file.ActiveChunks=1;
            Uri url=file.Link;
            for(int redirect=0;redirect<=5;redirect++)
            {
                token.ThrowIfCancellationRequested();
                var request=DirectRequest(url,file.Chunks);
                long offset=0;
                // Only append if the server identifies the exact same entity.
                // A full response or a missing strong validator restarts from byte zero.
                if(file.OwnsPartial && !File.Exists(file.Partial)) file.OwnsPartial=false;
                if(file.OwnsPartial && (File.GetAttributes(file.Partial)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Partial file moved");
                if(file.OwnsPartial && file.Resource==url.AbsoluteUri && StrongTag(file.ETag))
                {
                    offset=new FileInfo(file.Partial).Length;
                    if(offset!=file.Bytes || file.Total>=0 && offset>=file.Total) offset=0;
                    if(offset>0){request.AddRange(offset); request.Headers["If-Range"]=file.ETag;}
                }
                using(token.Register(request.Abort))
                using(var response=(HttpWebResponse)request.GetResponse())
                {
                    int status=(int)response.StatusCode;
                    if(status>=300 && status<400)
                    {
                        Uri next;
                        if(!Uri.TryCreate(url,response.Headers["Location"],out next) || !ValidDirectUri(next)
                            || (url.Scheme=="https" && next.Scheme!="https")) throw new InvalidDataException("Redirect blocked");
                        if((url.IdnHost!=next.IdnHost||url.Port!=next.Port) &&
                            (next.IsLoopback || Dns.GetHostAddresses(next.IdnHost).Any(ip=>!PublicAddress(ip))))
                            throw new InvalidDataException("Local redirect blocked");
                        url=next;continue;
                    }
                    var etag=response.Headers["ETag"];
                    string disposition=response.Headers["Content-Disposition"]??"";
                    ContentDispositionHeaderValue cd;
                    ContentDispositionHeaderValue.TryParse(disposition,out cd);
                    if((response.ContentType??"").StartsWith("text/html",StringComparison.OrdinalIgnoreCase)
                        && (cd==null || !String.Equals(cd.DispositionType,"attachment",StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("A direct file link is required");
                    if(cd!=null)
                    {
                        var serverName=cd.FileNameStar??cd.FileName;
                        if(!String.IsNullOrEmpty(serverName)) file.Name=DownloadSafety.SafeName(serverName.Trim('"'));
                    }
                    long total=response.ContentLength;
                    if(status==206)
                    {
                        ContentRangeHeaderValue range;
                        if(offset==0)throw new InvalidDataException("Unexpected partial response");
                        if(etag!=file.ETag || !IdentityBody(response) || !ContentRangeHeaderValue.TryParse(response.Headers["Content-Range"],out range)
                            || !String.Equals(range.Unit,"bytes",StringComparison.OrdinalIgnoreCase)
                            || range.From!=offset || range.Length==null || range.To!=range.Length-1 ||
                            (file.Total>=0 && file.Total!=range.Length) || (total>=0 && total!=range.Length-offset))
                            return false;
                        total=range.Length.Value;
                    }
                    else if(status==200)offset=0;
                    else throw new InvalidDataException("No downloadable file");
                    token.ThrowIfCancellationRequested();
                    string validator=StrongTag(etag) && IdentityBody(response)?etag:null;
                    if(allowChunks && status==200 && validator!=null)
                    {
                        var plan=PlanChunks(file,url,response,validator);
                        if(plan!=null)return ReadChunks(file,plan,request,response,token);
                    }
                    using(var source=response.GetResponseStream())
                    using(var target=new FileStream(file.Partial,file.OwnsPartial?FileMode.Open:FileMode.CreateNew,FileAccess.Write,FileShare.Delete,65536))
                    {
                        file.OwnsPartial=true;
                        if(offset==0)target.SetLength(0);
                        target.Position=offset;
                        Interlocked.Exchange(ref file.Bytes,offset);
                        Interlocked.Exchange(ref file.Total,total);
                        file.Resource=url.AbsoluteUri;
                        file.ETag=validator;
                        var buffer=new byte[65536];
                        int length;
                        while((length=file.Read(source,buffer,buffer.Length,token))>0)
                        {
                            token.ThrowIfCancellationRequested();
                            target.Write(buffer,0,length);
                            Interlocked.Add(ref file.Bytes,length);
                        }
                        if(file.Total>=0 && file.Total!=file.Bytes) throw new IOException("Incomplete file");
                    }
                    return true;
                }
            }
            throw new InvalidDataException("Too many redirects");
        }

        static string FinishDirect(DirectDownload file)
        {
            var stem=Path.GetFileNameWithoutExtension(file.Name);
            var extension=Path.GetExtension(file.Name);
            for(int i=0;i<1000;i++)
            {
                string path=Path.Combine(file.Folder,i==0?file.Name:stem+" ("+i+")"+extension);
                // Move never overwrites. Concurrent downloads can target the same name.
                try { File.Move(file.Partial,path);file.OwnsPartial=false; return path; }
                catch(IOException){if(!File.Exists(path)&&!Directory.Exists(path))throw;}
            }
            throw new IOException("No free file name");
        }

        async void RunDirect(Transfer file)
        {
            var data=file.Direct;
            data.Chunks=chunkLimit[file.Private?1:0];
            data.Limiter=bandwidth[file.Private?1:0];
            file.Status="running";file.Detail="";file.Speed=0;
            file.SampleBytes=file.Bytes;file.SampleAt=Stopwatch.GetTimestamp();
            var stop=new CancellationTokenSource();
            data.Stop=stop;
            transferTimer.Start();
            try
            {
                await Task.Run(()=>TransferDirect(data,stop.Token));
                if(!stop.IsCancellationRequested)
                {
                    file.Path=FinishDirect(data);
                    file.Status="done";
                }
            }
            catch (Exception ex)
            {
                var web=ex as WebException;
                if(web!=null && web.Response!=null) web.Response.Dispose();
                if(!stop.IsCancellationRequested)
                {
                    bool retry=ex is WebException||ex is IOException;
                    file.Status=retry?"retry":"failed";
                    file.Detail=ex is InvalidDataException?ex.Message:
                        ex is UnauthorizedAccessException?"Folder access denied":
                        ex is WebException?"Request failed":"Could not save file";
                }
            }
            finally
            {
                file.Speed=0;file.Bytes=data.Bytes;file.Total=data.Total;
                stop.Dispose();data.Stop=null;
                if(!file.Pending||IsDisposed||!transfers.Contains(file))data.Cleanup();
            }
            if(IsDisposed||!transfers.Contains(file))return;
            PumpQueue(file.Private);
            RefreshDownloads();
        }

        bool ConfirmDownloadExit(bool lastPrivate)
        {
            int count=transfers.Count(t=>t.Pending && (!lastPrivate || t.Private));
            if(count==0)return true;
            var location=lastPrivate?"the last private tab":"this window";
            var text="Closing "+location+" will stop "+count+" unfinished download"+(count==1?"":"s")+".";
            if(!lastPrivate && transfers.Any(t=>t.Pending && !t.Private && t.Direct!=null))
                text+=queueWarning ? "\n\nWebX couldn't save the queue. Closing may lose unfinished links."
                    : "\n\nSaved links will wait for Start next time. Some files may restart from the beginning.";
            if(lastPrivate || transfers.Any(t=>t.Pending && (t.Private || t.Direct==null)))
                text+="\n\nPrivate and website downloads won’t be restored.";
            if(transfers.Any(t=>t.Pending && t.Playlist && (!lastPrivate || t.Private)))
                text+="\n\nCompleted playlist files will stay on disk. Unfinished playlists won’t resume.";
            text+="\n\nClose anyway?";
            return MessageBox.Show(this,text,"WebX downloads",MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }

        void ClearPrivateDownloads()
        {
            foreach (var f in transfers.Where(t=>t.Private)) StopTransfer(f);
            transfers.RemoveAll(t=>t.Private);
            parallel[1]=2;
            chunkLimit[1]=1;
            bandwidth[1].Kilobytes=0;
        }

        void DisposeDownloads()
        {
            CancelLinkChecks();
            CloseDownloadQueue();
            foreach (var f in transfers) StopTransfer(f);
            transfers.Clear();
            if (transferTimer!=null) { transferTimer.Dispose(); transferTimer=null; }
        }
    }
}

