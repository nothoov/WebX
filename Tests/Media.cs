using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Text;
using System.Threading.Tasks;

namespace WebX
{
    // Supply a local manifest to the same verified converters and output parser.
    internal sealed partial class MediaDownload
    {
        public void Fixture(string tools,string folder,bool audio,int limit=0)
        {
            string manifest=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"list.json");
            Export(tools,null,folder,audio,true,limit,"--no-clean-info-json --load-info-json "+QuotePath(manifest));
        }
    }

    sealed partial class Browser
    {
        static void CheckPlaylists(string tools,string root,string url)
        {
            string watch="https://www.youtube.com/watch?v=ab_1&list=PL-next&index=9";
            string normal="https://www.youtube.com/playlist?list=PL-next";
            foreach(string link in new[]{watch,normal,"https://youtu.be/ab_1?list=PL-next",
                "https://www.youtube-nocookie.com/embed/videoseries?list=PL-next",
                "https://music.youtube.com/playlist?list=PL-next&si=x"})
                if(PlaylistLink.Parse(link).Url!=normal)throw new Exception("Bad playlist URL");
            foreach(string link in new[]{"https://www.youtube.com/watch?v=ab1",normal+"&list=another",
                normal+"%0a--help",normal.Replace(".com/",".com.example/"),normal.Replace("playlist","other"),
                "https://youtube.com@example.org/playlist?list=abc"})
                if(PlaylistLink.FromTarget(link,watch,watch)!=null)throw new Exception("Unexpected playlist");
            var mix=PlaylistLink.FromTarget(null,"blob:https://youtube.com/sample",watch.Replace("PL-next","RDmusic"));
            if(!mix.IsMix || mix.Url!="https://www.youtube.com/watch?v=ab_1&list=RDmusic")
                throw new Exception("Missing Mix seed");
            Console.WriteLine("Passed playlist, Mix and unrelated link recognition");

            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            var manifest=new { _type="playlist",id="local",title="Offline",extractor="generic",extractor_key="Generic",
                webpage_url=url,entries=Array.ConvertAll(new[]{"Blue","Violet: ../two"},title=>new {
                    _type="video",id=title.Substring(0,2),title,extractor="generic",extractor_key="Generic",
                    webpage_url=url,url,ext="mp4",protocol="http",format_id="mp4",duration=2,
                    vcodec="avc1",acodec="mp4a.40.2",width=320,height=240
                }) };
            File.WriteAllText(Path.Combine(root,"list.json"),json.Serialize(manifest));
            string reserved=MediaDownload.CreateAlbum(root,"My album");
            foreach(bool audio in new[]{false,true})
            {
                var job=new MediaDownload();
                string dir=MediaDownload.CreateAlbum(root,"My album");
                job.Stop.CancelAfter(TimeSpan.FromSeconds(60));
                job.Fixture(tools,dir,audio);
                string ext=audio?".mp3":".mp4";
                if(dir==reserved || job.Saved!=2 || job.SavedBytes<=0 || Directory.GetFileSystemEntries(dir).Length!=2 ||
                    !File.Exists(Path.Combine(dir,"001 - Blue"+ext)) || !File.Exists(Path.Combine(dir,"002 - Violet_ .._two"+ext)))
                    throw new Exception("Playlist output mismatch "+String.Join(",",Directory.GetFiles(dir)));
                job.Stop.Dispose();
                Console.WriteLine("Passed ordered "+ext+" output, safe titles, folder collision and cleanup");
            }
            string limited=MediaDownload.CreateAlbum(root,"A mix");
            var shortJob=new MediaDownload();
            shortJob.Fixture(tools,limited,true,1);
            if(shortJob.Saved!=1)throw new Exception("Mix limit");
            shortJob.Stop.Dispose();
            var canceled=new MediaDownload();
            string partial=MediaDownload.CreateAlbum(root,"Stop after one");
            var task=Task.Run(()=>canceled.Fixture(tools,partial,true));
            if(!SpinWait.SpinUntil(()=>canceled.Saved==1 || task.IsCompleted,20000))throw new Exception("Missing first file");
            canceled.Stop.Cancel();
            try { task.GetAwaiter().GetResult(); throw new Exception("Cancel missed"); }
            catch(OperationCanceledException){}
            if(canceled.Saved!=1 || Directory.GetFileSystemEntries(partial).Length!=1 ||
                !File.Exists(Path.Combine(partial,"001 - Blue.mp3")))throw new Exception("Canceled cleanup");
            canceled.Stop.Dispose();
            Console.WriteLine("Passed Mix limit and cancel after first track");

            string mixed=MediaDownload.CreateAlbum(root,"Unavailable item");
            var interrupted=new MediaDownload();
            var entries=manifest.entries;
            var unavailable=new { _type="playlist",id="mixed",title="Partial",extractor="generic",extractor_key="Generic",
                webpage_url=url,entries=new object[]{entries[0],new {
                    _type="video",id="missing",title="Missing",extractor="generic",extractor_key="Generic",
                    webpage_url=url,url=url.Replace("sample.mp4","missing.mp4"),ext="mp4",protocol="http",
                    format_id="mp4",duration=2,vcodec="avc1",acodec="mp4a.40.2",width=320,height=240
                },entries[1]} };
            File.WriteAllText(Path.Combine(root,"list.json"),json.Serialize(unavailable));
            try { interrupted.Fixture(tools,mixed,false); throw new Exception("Missing item reported success"); }
            catch(InvalidDataException){}
            if(interrupted.Saved!=2 || !File.Exists(Path.Combine(mixed,"003 - Violet_ .._two.mp4")))
                throw new Exception("Available tracks were not preserved");
            interrupted.Stop.Dispose();
            Console.WriteLine("Passed unavailable item between two available videos");
        }

        // Optional integration test. Uses the verified local converters and a
        // generated two-second clip served only on the loopback interface.
        [STAThread] static int Main()
        {
            string tools=MediaTools.DirectoryPath;
            if(!MediaTools.Installed){Console.WriteLine("Install WebX media tools first.");return 1;}
            tools=MediaTools.EnsureAsync(CancellationToken.None).GetAwaiter().GetResult();
            var extdir=AppDomain.CurrentDomain.BaseDirectory;
            var info=new System.Diagnostics.ProcessStartInfo(Path.Combine(tools,"ffmpeg.exe"),
                "-loglevel error -f lavfi -i color=c=blue:s=320x240:d=2 -f lavfi -i sine=frequency=330:duration=2 -t 2 -c:v libx264 -c:a aac -movflags +faststart -n fixture.mp4"){
                WorkingDirectory=extdir, UseShellExecute=false,CreateNoWindow=true};
            using(var proc=System.Diagnostics.Process.Start(info)){
                proc.WaitForExit(); if(proc.ExitCode!=0)return 2;
            }
            var clip=File.ReadAllBytes(Path.Combine(extdir,"fixture.mp4"));
            var server=new TcpListener(IPAddress.Loopback,0);server.Start();
            string url="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/sample.mp4?part=1&two=2";
            var listen=Task.Run(()=>{
                for(;;)try {
                    using(var client=server.AcceptTcpClient())
                    using(var stream=client.GetStream())
                    using(var reader=new StreamReader(stream,Encoding.ASCII)){
                        client.ReceiveTimeout=5000;
                        string request=reader.ReadLine()??"";
                        bool head=request.StartsWith("HEAD ");
                        while(!String.IsNullOrEmpty(reader.ReadLine())){}
                        if(request.Contains("/missing.mp4")){
                            var missing=Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
                            stream.Write(missing,0,missing.Length);
                            continue;
                        }
                        var header=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nConnection: close\r\nContent-Length: "+clip.Length+"\r\n\r\n");
                        stream.Write(header,0,header.Length);
                        if(!head)stream.Write(clip,0,clip.Length);
                    }
                }catch(SocketException){break;}catch(IOException){}
            });
            try{
                foreach(bool audio in new[]{false,true}){
                    string path=Path.Combine(extdir,audio?"audio test.mp3":"video test.mp4");
                    var export=new MediaDownload();
                    export.Stop.CancelAfter(TimeSpan.FromSeconds(50));
                    export.Save(tools,url,path,audio);
                    if(!File.Exists(path))return 3;
                    Console.WriteLine("Passed {0} conversion, {1} bytes",Path.GetExtension(path),new FileInfo(path).Length);
                    try{export.Save(tools,url,path,audio);return 4;}catch(InvalidDataException){}
                    export.Stop.Dispose();
                }
                CheckPlaylists(tools,extdir,url);
                return 0;
            }catch(Exception ex){Console.WriteLine(ex);return 5;}
            finally{server.Stop();listen.Wait(2000);}
        }
    }
}
