using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace WebX
{
    sealed partial class Browser
    {
        // This is a work queue, not download history. Do not serialize Transfer:
        // native operations, cookies, full local paths and private tabs stay out.
        sealed class SavedQueue
        {
            public int Version, Parallel, Chunks;
            public SavedLink[] Links;
        }
        sealed class SavedLink
        {
            public string Link, Package, Name, ShareId;
            public int Chunks;
            public ResumePoint Resume;
        }
        sealed class ResumePoint
        {
            public string Id, Identity, ETag, Resource;
            public long Bytes, Total;
        }
        static readonly JavaScriptSerializer queueJson =
            new JavaScriptSerializer { MaxJsonLength=4000000, RecursionLimit=8 };

        // Hold separate leases for each recovered window, even when displaying
        // them together. No copy/delete handoff that could replay jobs on crash.
        sealed class DownloadLease : IDisposable
        {
            readonly FileStream handle;
            readonly string path;
            readonly byte[] entropy;
            public readonly HashSet<Transfer> Items=new HashSet<Transfer>();
            public string Signature;

            public DownloadLease(string directory,Guid id)
            {
                path=Path.Combine(directory,id.ToString("N")+".queue");
                entropy=Encoding.UTF8.GetBytes("WebX download queue v1 "+id.ToString("N"));
                RejectQueueLink(path+".live");
                handle=new FileStream(path+".live",FileMode.OpenOrCreate,FileAccess.ReadWrite,
                    FileShare.None,1,FileOptions.DeleteOnClose);
            }
            public void Dispose() { handle.Dispose(); }
            public void Delete() { File.Delete(path); }

            public SavedQueue Read()
            {
                var bytes=ReadQueueFile(path,4194304,entropy);
                return queueJson.Deserialize<SavedQueue>(Encoding.UTF8.GetString(bytes));
            }
            public void Write(SavedQueue snapshot)
            {
                var plain=Encoding.UTF8.GetBytes(queueJson.Serialize(snapshot));
                WriteQueueFile(path,plain,entropy);
            }
        }

        static void RejectQueueLink(string path)
        {
            try
            {
                if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
                    throw new IOException("Unexpected download queue path.");
            }
            catch(FileNotFoundException) {}
        }
        static byte[] ReadQueueFile(string path,int limit,byte[] entropy)
        {
            RejectQueueLink(path);
            using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var reader=new BinaryReader(input))
            {
                long length=input.Length;
                if(length<1 || length>limit)throw new IOException("Invalid download queue length.");
                return ProtectedData.Unprotect(reader.ReadBytes((int)length),entropy,DataProtectionScope.CurrentUser);
            }
        }
        static void WriteQueueFile(string path,byte[] plain,byte[] entropy)
        {
            var data=ProtectedData.Protect(plain,entropy,DataProtectionScope.CurrentUser);
            if(data.Length>4194304)throw new IOException();
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    output.Write(data,0,data.Length);
                    output.Flush(true);
                }
                RejectQueueLink(path);
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally { TryDelete(temp); }
        }

        // Only explicit settings changes update this file. Closing an older
        // window must never roll back preferences chosen in a newer one.
        static readonly byte[] limitsEntropy=Encoding.UTF8.GetBytes("WebX download limits v1");
        void SaveDownloadLimits()
        {
            if(privateWindow || queueClosed)return;
            try
            {
                var dir=Directory.CreateDirectory(QueueDirectory());
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
                var limits=new byte[]{(byte)parallel[0],(byte)chunkLimit[0]}
                    .Concat(BitConverter.GetBytes(bandwidth[0].Kilobytes)).ToArray();
                WriteQueueFile(Path.Combine(dir.FullName,"limits.dat"),limits,limitsEntropy);
            }
            catch(Exception)
            {
                if(ready)Notify("WebX couldn't save your download limits.");
            }
        }
        bool ReadDownloadLimits(string directory)
        {
            try
            {
                var limits=ReadQueueFile(Path.Combine(directory,"limits.dat"),4096,limitsEntropy);
                // Earlier versions stored only file and chunk counts.
                if((limits.Length!=2 && limits.Length!=6) || limits[0]<1 || limits[0]>10 || limits[1]<1 || limits[1]>8)return false;
                int kb=limits.Length==6 ? BitConverter.ToInt32(limits,2) : 0;
                if(!ValidBandwidth(kb))return false;
                parallel[0]=limits[0];
                chunkLimit[0]=limits[1];
                bandwidth[0].Kilobytes=kb;
                return true;
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            catch(CryptographicException) {}
            return false;
        }

        // A saved link never dictates a directory or destination path. A closed
        // single-stream partial can be reclaimed only in the current download
        // folder, by opaque ID and matching on-disk identity, with a strong ETag.
        [StructLayout(LayoutKind.Sequential)]
        struct PartInfo
        {
            public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh,
                ModifiedLow, ModifiedHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll")]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out PartInfo info);
        [DllImport("kernel32.dll",EntryPoint="CreateFileW",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern SafeFileHandle OpenPartMetadata(string path,uint access,uint share,IntPtr security,
            uint creation,uint flags,IntPtr template);
        static string PartIdentity(string path,long bytes)
        {
            // Query metadata only, opening the link itself rather than its target.
            const uint openExisting=3, openReparsePoint=0x00200000;
            using(var input=OpenPartMetadata(path,0,0,IntPtr.Zero,openExisting,openReparsePoint,IntPtr.Zero))
            {
                PartInfo info;
                if (input.IsInvalid || !GetFileInformationByHandle(input,out info) || info.Links!=1 ||
                    (info.Attributes & (uint)(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0 ||
                    (info.IndexHigh==0 && info.IndexLow==0) ||
                    (((long)info.SizeHigh<<32)|info.SizeLow)!=bytes)return null;
                return String.Format("{0:X8}{1:X8}{2:X8}{3:X8}{4:X8}{5:X8}{6:X8}",info.Volume,
                    info.IndexHigh,info.IndexLow,info.CreatedHigh,info.CreatedLow,info.ModifiedHigh,info.ModifiedLow);
            }
        }
        static bool CanResumeLink(ResumePoint point)
        {
            Guid id;
            Uri resource;
            return point!=null && Guid.TryParseExact(point.Id,"N",out id) && point.Bytes>0 &&
                (point.Total==-1 || point.Total>point.Bytes) &&
                Uri.TryCreate(point.Resource,UriKind.Absolute,out resource) && ValidDirectUri(resource) &&
                point.ETag!=null && point.ETag.Length<=1024 && !point.ETag.Any(Char.IsControl) && StrongTag(point.ETag);
        }
        static string QueuePartial(string folder,string id)
        {
            return Path.Combine(folder,"WebX-"+Guid.ParseExact(id,"N").ToString("N")+".part");
        }
        static ResumePoint Checkpoint(Transfer item,string folder)
        {
            var data=item.Direct;
            if (data.Stop!=null || data.Plan!=null || !data.OwnsPartial ||
                !String.Equals(data.Partial,QueuePartial(folder,item.Id),StringComparison.OrdinalIgnoreCase)) return null;
            var point=new ResumePoint { Id=item.Id, Bytes=data.Bytes, Total=data.Total,
                Resource=data.Resource, ETag=data.ETag };
            if(!CanResumeLink(point))return null;
            try { point.Identity=PartIdentity(data.Partial,point.Bytes); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            return point.Identity==null?null:point;
        }
        static void RecoverPartial(Transfer item,ResumePoint point)
        {
            if(!CanResumeLink(point) || String.IsNullOrEmpty(point.Identity))return;
            var data=item.Direct;
            string old=QueuePartial(data.Folder,point.Id);
            try
            {
                if(PartIdentity(old,point.Bytes)!=point.Identity)return;
                // Workers always use a fresh name. Never truncate a path supplied
                // by a record, and never replace a file already at the new path.
                File.Move(old,data.Partial);
                if(PartIdentity(data.Partial,point.Bytes)!=point.Identity)return;
                data.OwnsPartial=true;
                data.ETag=point.ETag;
                data.Resource=point.Resource;
                item.Bytes=data.Bytes=point.Bytes;
                item.Total=data.Total=point.Total;
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }

        readonly List<DownloadLease> queueLeases=new List<DownloadLease>();
        bool queueLoaded, queueClosed, queueWarning;
        static string QueueDirectory()
        {
            return Path.Combine(RecoveryDirectory(),"Downloads");
        }
        static Transfer RestoredLink(SavedLink link,string folder)
        {
            Uri url;
            if(link==null || !Uri.TryCreate(link.Link,UriKind.Absolute,out url) ||
                !ValidDirectUri(url) || !String.IsNullOrEmpty(url.Fragment))return null;
            string host=url.IdnHost;
            string name=DownloadSafety.SafeName(link.Name);
            var package=(link.Package??"").Trim();
            if(package.Length==0 || package.Length>80 || package.Any(c=>Char.IsControl(c) ||
                (c>='\u202A'&&c<='\u202E') || (c>='\u2066'&&c<='\u2069')))package=host;
            var item=new Transfer {Status="queued",Source=host,Path=Path.Combine(folder,name)};
            item.Direct=new DirectDownload { Link=url, Folder=folder, Name=name, Package=package,
                Chunks=Math.Max(1,Math.Min(8,link.Chunks)), Partial=QueuePartial(folder,item.Id) };
            var page=GoFilePage(url);
            if(page!=null)
            {
                item.Direct.Link=page;
                Guid selected;
                if(Guid.TryParseExact(link.ShareId,"D",out selected))item.Direct.ShareId=selected.ToString();
                else item.Direct.ShareId=""; // A previous build saved the web page itself.
            }
            else RecoverPartial(item,link.Resume);
            return item;
        }

        void RestoreDownloadQueue()
        {
            if(queueLoaded || queueClosed || privateWindow)return;
            queueLoaded=true;
            var directory=QueueDirectory();
            bool haveLimits=false;
            try
            {
                if(!Directory.Exists(directory) || (File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)return;
                haveLimits=ReadDownloadLimits(directory);
                int room=100;
                foreach(var path in Directory.EnumerateFiles(directory,"*.queue")
                    .OrderByDescending(File.GetLastWriteTimeUtc))
                {
                    Guid id;
                    if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out id))continue;
                    DownloadLease lease=null;
                    try
                    {
                        lease=new DownloadLease(directory,id);
                        var snapshot=lease.Read();
                        // Never partially claim a queue. Leave any that exceed
                        // this window's capacity intact for the next window.
                        if(snapshot==null || snapshot.Version!=1 || snapshot.Links==null ||
                            snapshot.Links.Length==0 || snapshot.Links.Length>room)continue;
                        var folder=FolderName();
                        foreach(var link in snapshot.Links)
                        {
                            Transfer item;
                            try { item=RestoredLink(link,folder); }
                            catch(ArgumentException) { continue; }
                            catch(FormatException) { continue; }
                            if(item==null)continue;
                            lease.Items.Add(item);
                            transfers.Add(item);
                            room--;
                        }
                        if(lease.Items.Count==0)continue;
                        if(!haveLimits && queueLeases.Count==0)
                        {
                            parallel[0]=Math.Max(1,Math.Min(10,snapshot.Parallel));
                            chunkLimit[0]=Math.Max(1,Math.Min(8,snapshot.Chunks));
                        }
                        queueLeases.Add(lease);
                        lease=null;
                        if(room==0)break;
                    }
                    catch(IOException) {} // leased by an open window, or unavailable
                    catch(UnauthorizedAccessException) {}
                    catch(CryptographicException) {}
                    catch(ArgumentException) {}
                    catch(InvalidOperationException) {}
                    finally { if(lease!=null)lease.Dispose(); }
                }
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            if(queueLeases.Count>0 || haveLimits)
            {
                EnsureTransferTimer();
                // New opaque IDs after recovery. Never pump or issue a request.
                SendDownloads();
            }
        }

        // SendDownloads can run twice per second. Progress does not change a
        // checkpoint until the worker has closed its stream and stopped.
        string QueueSignature(Transfer[] items,string folder)
        {
            var sig=new StringBuilder().Append(parallel[0]).Append('/').Append(chunkLimit[0]).Append('/').Append(folder);
            foreach(var item in items)
            {
                var data=item.Direct;
                sig.Append('|').Append(item.Id).Append('/').Append(data.Chunks).Append('/').Append(data.Package);
                if(data.Stop==null && data.OwnsPartial)sig.Append('|').Append(data.Bytes);
            }
            return sig.ToString();
        }
        void SaveDownloadQueue(bool closing=false)
        {
            if(!queueLoaded || privateWindow || queueClosed)return;
            try
            {
                var pending=transfers.Where(f=>f.Direct!=null && f.Pending && !f.Private).ToArray();
                if(pending.Length>0)
                {
                    if(queueLeases.Count==0)
                    {
                        var dir=Directory.CreateDirectory(QueueDirectory());
                        if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
                        queueLeases.Add(new DownloadLease(dir.FullName,Guid.NewGuid()));
                    }
                    foreach(var item in pending)
                        if(!queueLeases.Any(q=>q.Items.Contains(item)))queueLeases[0].Items.Add(item);
                }
                foreach(var lease in queueLeases.ToArray())
                {
                    var items=pending.Where(lease.Items.Contains).ToArray();
                    if(items.Length==0)
                    {
                        lease.Delete();
                        lease.Dispose();
                        queueLeases.Remove(lease);
                        continue;
                    }
                    lease.Items.IntersectWith(items);
                    string folder=FolderName();
                    string signature=QueueSignature(items,folder);
                    if(!closing && lease.Signature==signature)continue;
                    var links=items.Select(item=>new SavedLink {
                        Link=item.Direct.Link.AbsoluteUri, Name=item.Direct.Name, Package=item.Direct.Package,ShareId=item.Direct.ShareId,
                        Chunks=item.Direct.Chunks, Resume=Checkpoint(item,folder)
                    }).ToArray();
                    lease.Write(new SavedQueue { Version=1, Parallel=parallel[0], Chunks=chunkLimit[0], Links=links });
                    lease.Signature=signature;
                    // Only transfer ownership to disk after successful commit.
                    if(closing)for(int i=0;i<items.Length;i++)
                        if(links[i].Resume!=null)items[i].Direct.OwnsPartial=false;
                }
                queueWarning=false;
            }
            catch(Exception)
            {
                if(!closing && !queueWarning && ready)
                    Notify("WebX couldn't save your download queue. Keep this window open to finish.");
                queueWarning=true;
            }
        }
        async Task PauseDownloadQueueAsync()
        {
            if(!queueLoaded || privateWindow || queueClosed)return;
            var work=transfers.Where(f=>!f.Private && f.Pending && f.Direct!=null).ToArray();
            foreach(var item in work)StopDirect(item,false);
            // Allow callbacks to dispose streams on the UI thread. A stalled
            // request must not hold the window open or claim a resume point.
            for(int i=0;i<60 && work.Any(f=>f.Direct.Stop!=null);i++)await Task.Delay(25);
        }
        void CloseDownloadQueue()
        {
            SaveDownloadQueue(true);
            queueClosed=true;
            foreach(var lease in queueLeases)lease.Dispose();
            queueLeases.Clear();
        }
    }
}
