using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Reflection;
using System.Text;
namespace WebX {
    sealed partial class Browser {
        static string testDir;
        static Browser Mock(bool hidden=false){
            var b=(Browser)FormatterServices.GetUninitializedObject(typeof(Browser));
            foreach(var data in new Dictionary<string,object>{
                {"transfers",new List<Transfer>()},{"queueLeases",new List<DownloadLease>()},
                {"reviewedShares",new Dictionary<string,ShareItem>(StringComparer.Ordinal)},
                {"parallel",new[]{2,2}},{"chunkLimit",new[]{1,1}},
                {"bandwidth",new[]{new BandwidthLimiter(),new BandwidthLimiter()}},
                {"privateWindow",hidden},{"downloadFolder",testDir},{"preferences",new Preferences()}
            })typeof(Browser).GetField(data.Key,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(b,data.Value);
            b.RestoreDownloadQueue();
            return b;
        }
        Transfer AddSample(string name,bool hidden=false,bool partial=false){
            var f=new Transfer{Status="queued",Private=hidden,Source="example.invalid"};
            string url="https://example.invalid/"+name+"?token=test-link-marker";
            f.Direct=new DirectDownload {Link=new Uri(url),Folder=testDir,Partial=QueuePartial(testDir,f.Id),Name=name,Package="Package "+name,Chunks=5};
            if(partial){
                f.Status="paused"; f.Direct.Resource=url; f.Direct.Bytes=3; f.Direct.Total=6; f.Direct.ETag="\"abc\"";
                File.WriteAllBytes(f.Direct.Partial,new byte[]{1,2,3});
                f.Direct.OwnsPartial=true;
            }
            transfers.Add(f);
            return f;
        }
        static void Assert(bool ok,string desc){
            if(!ok)throw new Exception(desc);
            Console.WriteLine("PASS "+desc);
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool CreateHardLink(string newPath,string existingPath,IntPtr unused);
        [STAThread]
        static int Main(){
            try{
                testDir=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"QueueTests"));
                Directory.CreateDirectory(testDir);
                Program.Data=testDir;
                Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",testDir);
                var p=Mock(true);p.AddSample("private",true);p.CloseDownloadQueue();
                Assert(!Directory.Exists(QueueDirectory()),"No private data folder");
                var a=Mock();
                a.AddSample("private",true); a.transfers.Add(new Transfer{Status="running"});
                a.AddSample("complete").Status="done";
                a.AddSample("paused",false,true);
                a.AddSample("weak",false,true).Direct.ETag="W/\"tag\"";
                a.AddSample("segmented",false,true).Direct.Plan=new ChunkPlan();
                var changed=a.AddSample("changed",false,true);
                a.AddSample("queued");
                a.parallel[0]=9;a.chunkLimit[0]=8;
                a.SaveDownloadQueue();
                var path=Directory.GetFiles(QueueDirectory(),"*.queue").Single();
                var raw=File.ReadAllBytes(path);
                Assert(!Encoding.ASCII.GetString(raw).Contains("test-link-marker"),"No URL in ciphertext");
                var disk=a.queueLeases.Single().Read();
                Assert(disk.Links.Length==5 && !disk.Links.Any(f=>f.Link.Contains("private")),"DPAPI round trip excludes private/native/finished");
                Assert(disk.Links[0].Resume!=null && disk.Links[1].Resume==null && disk.Links[2].Resume==null,"Only single-stream strong ETag checkpoints");
                a.SaveDownloadQueue();
                Assert(raw.SequenceEqual(File.ReadAllBytes(path)),"No repeated encryption during progress");
                var b=Mock();
                Assert(b.transfers.Count==0,"Second window cannot restore an active lease");
                b.AddSample("extra");b.SaveDownloadQueue();
                a.PauseDownloadQueueAsync().Wait();a.CloseDownloadQueue();
                File.WriteAllBytes(changed.Direct.Partial,new byte[]{4,5,6,7});
                var pr=Mock(true);
                Assert(pr.transfers.Count==0,"No normal queue recovery in private window");
                var c=Mock();
                Assert(c.transfers.Count==5 && c.transfers.All(t=>t.Status=="queued" && t.Direct.Stop==null),"Restore awaiting explicit Start");
                Assert(c.parallel[0]==9 && c.chunkLimit[0]==8 && c.transfers[0].Direct.Package=="Package paused" && c.transfers[0].Direct.Chunks==5,"Limits and package restored");
                Assert(c.transfers[0].Direct.OwnsPartial && c.transfers[0].Bytes==3 && File.Exists(c.transfers[0].Direct.Partial),"Validated partial restored");
                Assert(c.transfers[3].Bytes==0 && File.ReadAllBytes(changed.Direct.Partial).Length==4,"Changed partial ignored and untouched");
                b.CloseDownloadQueue();c.CloseDownloadQueue();
                var d=Mock();
                Assert(d.transfers.Count==6,"Recover two closed queues at once");
                foreach(var t in d.transfers)StopDirect(t,true);
                d.SaveDownloadQueue();
                Assert(Directory.GetFiles(QueueDirectory(),"*.queue").Length==0,"Cancellation clears persisted pending jobs");
                var shares=Mock();
                var selected=shares.AddSample("unit.txt").Direct;
                selected.Link=new Uri("https://gofile.io/d/Example1");
                selected.ShareId=Guid.NewGuid().ToString("D");
                shares.AddSample("Example2").Direct.Link=new Uri("https://gofile.io/d/Example2");
                shares.SaveDownloadQueue();
                shares.CloseDownloadQueue();
                var reopened=Mock();
                Assert(reopened.transfers.Count==2 && reopened.transfers.All(f=>f.Status=="queued"),"Guest shares wait for Start after restart");
                Assert(reopened.transfers.Any(f=>f.Direct.Link==selected.Link && f.Direct.Name=="unit.txt" &&
                    f.Direct.ShareId==selected.ShareId),"Reviewed file identity survives recovery");
                var unreviewed=reopened.transfers.Single(f=>f.Direct.Name=="Example2");
                reopened.TransferAction(unreviewed,"resume");
                Assert(unreviewed.Direct.ShareId=="" && unreviewed.Status=="queued","Legacy GoFile pages require review before starting");
                Assert(unreviewed.NeedsShareReview,"Legacy page offers review");
                foreach(var t in reopened.transfers)StopDirect(t,true);
                Assert(!unreviewed.NeedsShareReview,"Canceled GoFile page no longer asks for review");
                reopened.SaveDownloadQueue();
                reopened.CloseDownloadQueue();
                var recent=Mock(true);
                var waiting=recent.AddSample("waiting");
                for(int i=0;i<80;i++){
                    recent.AddSample("normal"+i).Status="done";
                    recent.AddSample("private"+i,true).Status="done";
                }
                recent.TrimFinishedDownloads();
                var latest=recent.AddSample("latest");
                latest.Status="done";
                var native=new Transfer{Status="done",Private=true};
                recent.transfers.Insert(0,native);
                recent.TrimFinishedDownloads();
                Assert(recent.transfers.Count==161 && recent.transfers.Contains(latest) &&
                    recent.transfers.Contains(native) && recent.transfers.Contains(waiting) &&
                    !recent.transfers.Any(f=>f.Direct!=null && (f.Direct.Name=="normal0"||f.Direct.Name=="private0")),
                    "Keep 80 most recent finished files per profile regardless of insertion order");
                var invalid=Path.Combine(QueueDirectory(),Guid.NewGuid().ToString("N")+".queue");
                File.WriteAllText(invalid,"bad encrypted data");
                Assert(Mock().transfers.Count==0,"Malformed ciphertext ignored");
                var forged=RestoredLink(new SavedLink{Link="https://example.invalid",Name="../secret.exe",Resume=new ResumePoint{Id="../outside",Bytes=2,Total=5,ETag="\"abc\"",Resource="https://example.invalid"}},testDir);
                Assert(forged.Bytes==0 && Path.GetDirectoryName(forged.Path)==testDir && forged.Path.EndsWith(".download"),"Forged path and active filename rejected");
                var prefs=Mock();
                prefs.parallel[0]=10;prefs.chunkLimit[0]=7;prefs.bandwidth[0].Kilobytes=2048;
                prefs.SaveDownloadLimits();prefs.CloseDownloadQueue();
                var secondPrivate=Mock(true);
                Assert(secondPrivate.parallel[0]==2 && secondPrivate.chunkLimit[0]==1 && secondPrivate.bandwidth[0].Kilobytes==0,"Private window ignores regular download limits");
                secondPrivate.parallel[0]=5;secondPrivate.SaveDownloadLimits();
                var checks=Mock();
                Assert(checks.parallel[0]==10 && checks.chunkLimit[0]==7 && checks.bandwidth[0].Kilobytes==2048 &&
                    checks.bandwidth[1].Kilobytes==0 && checks.transfers.Count==0,"Explicit normal preferences persist without links");
                WriteQueueFile(Path.Combine(QueueDirectory(),"limits.dat"),new byte[]{3,4},limitsEntropy);
                var large2=Mock();
                Assert(large2.parallel[0]==3 && large2.chunkLimit[0]==4 && large2.bandwidth[0].Kilobytes==0,
                    "Legacy download preferences default to unlimited speed");
                for(int n=0;n<80;n++)checks.AddSample("first"+n);
                for(int n=0;n<75;n++)large2.AddSample("second"+n);
                checks.CloseDownloadQueue();large2.CloseDownloadQueue();
                var claims1=Mock();claims1.SaveDownloadQueue();var claims2=Mock();
                Assert(claims1.transfers.Count+claims2.transfers.Count==155 &&
                    claims1.transfers.Concat(claims2.transfers).Select(x=>x.Direct.Name).Distinct().Count()==155,
                    "155 pending jobs survive over-capacity restore split over two windows");
                foreach(var t in claims1.transfers.Concat(claims2.transfers))StopDirect(t,true);
                claims1.CloseDownloadQueue();claims2.CloseDownloadQueue();
                var server=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
                server.Start();
                var network=Mock();
                var live=network.AddSample("stream",false,true);
                live.Direct.Link=new Uri("http://127.0.0.1:"+((System.Net.IPEndPoint)server.LocalEndpoint).Port+"/stream");
                live.Direct.Resource=live.Direct.Link.AbsoluteUri;
                network.PauseDownloadQueueAsync().Wait();network.CloseDownloadQueue();
                var resumed=Mock();
                var task=System.Threading.Tasks.Task.Run(()=>{
                    using(var worker=server.AcceptTcpClient())
                    using(var stream=worker.GetStream()){
                        var reader=new StreamReader(stream);string src,line="";
                        while(!String.IsNullOrEmpty(src=reader.ReadLine()))line+=src+"\n";
                        var response=Encoding.ASCII.GetBytes("HTTP/1.1 206 Partial Content\r\nContent-Type: application/octet-stream\r\nContent-Length: 3\r\nContent-Range: bytes 3-5/6\r\nETag: \"abc\"\r\nConnection: close\r\n\r\n");
                        stream.Write(response,0,response.Length);stream.Write(new byte[]{4,5,6},0,3);
                        return line;
                    }
                });
                Assert(!task.Wait(70),"No network traffic on recovery");
                var resumeData=resumed.transfers.Single().Direct;
                File.WriteAllText(Path.Combine(testDir,"stream"),"keep");
                TransferDirect(resumeData,System.Threading.CancellationToken.None);
                Assert(task.Result.Contains("Range: bytes=3-") && task.Result.Contains("If-Range: \"abc\""),"Explicit transfer uses Range and If-Range");
                server.Stop();
                string finished=FinishDirect(resumeData);
                Assert(File.ReadAllBytes(finished).SequenceEqual(new byte[]{1,2,3,4,5,6}) && File.ReadAllText(Path.Combine(testDir,"stream"))=="keep","Byte-exact resume, existing target untouched");
                resumed.transfers.Single().Status="done";
                resumed.CloseDownloadQueue();
                var tamper=Mock();
                var original=tamper.AddSample("replace",false,true);
                var linked=tamper.AddSample("linked",false,true);
                var protectedName=Path.Combine(testDir,"user-data.txt");
                tamper.PauseDownloadQueueAsync().Wait();tamper.DisposeDownloads();
                Assert(File.Exists(linked.Direct.Partial),"Actual DisposeDownloads leaves committed partial");
                var alt=Path.Combine(testDir,"replacement");
                File.WriteAllBytes(alt,new byte[]{9,8,7});
                File.Replace(alt,original.Direct.Partial,null);
                if(!CreateHardLink(protectedName,linked.Direct.Partial,IntPtr.Zero))throw new IOException("Test filesystem lacks hardlinks");
                var tamperRestart=Mock();
                Assert(tamperRestart.transfers.All(x=>!x.Direct.OwnsPartial && x.Bytes==0),"Replaced same-size file and hard-linked file ignored");
                tamperRestart.DisposeDownloads();
                Assert(File.ReadAllBytes(protectedName).SequenceEqual(new byte[]{1,2,3}) &&
                    File.ReadAllBytes(original.Direct.Partial).SequenceEqual(new byte[]{9,8,7}),"Changed files untouched after second close");
                return 0;
            }catch(Exception e){ Console.WriteLine(e);return 1; }
        }
    }
}
