using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WebX
{
    // Only compiled by the opt-in test runner. No browser window, WebView or external site.
    sealed partial class Browser
    {
        const int Workers=4, Prefix=65536;
        static readonly byte[] original=new byte[4*1024*1024+37];
        static readonly byte[] replacement=new byte[original.Length];

        static void Check(bool value,string message)
        {
            if(!value)throw new Exception(message);
        }

        // A real loopback HTTP server. The pause case withholds every response
        // after a known byte count so the assertions do not depend on link speed.
        sealed class LocalFile : IDisposable
        {
            readonly TcpListener server=new TcpListener(IPAddress.Loopback,0);
            readonly List<Task> clients=new List<Task>();
            readonly Task accept;
            readonly string scenario;
            volatile bool closing;
            public readonly TaskCompletionSource<bool> Release=new TaskCompletionSource<bool>();
            public int Gets, Ranges, ResumedBytes;
            public readonly Uri Url;

            public LocalFile(string name)
            {
                scenario=name;
                server.Start();
                Url=new Uri("http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/fixture.bin");
                accept=Accept();
            }
            async Task Accept()
            {
                try
                {
                    while(!closing)clients.Add(Respond(await server.AcceptTcpClientAsync()));
                }
                catch(ObjectDisposedException){if(!closing)throw;}
                catch(SocketException){if(!closing)throw;}
            }
            async Task Respond(TcpClient client)
            {
                using(client)
                using(var stream=client.GetStream())
                {
                    var reader=new StreamReader(stream,Encoding.ASCII);
                    string request=await reader.ReadLineAsync();
                    if(request==null)return;
                    Check(request.StartsWith("GET /fixture.bin "),"Expected only direct fixture GETs");
                    var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    string line;
                    while(!String.IsNullOrEmpty(line=await reader.ReadLineAsync()))
                    {
                        int colon=line.IndexOf(':');
                        headers[line.Substring(0,colon)]=line.Substring(colon+1).Trim();
                    }

                    string range;
                    bool partial=headers.TryGetValue("Range",out range);
                    int first=0,last=original.Length-1;
                    if(partial)
                    {
                        Interlocked.Increment(ref Ranges);
                        Check(headers["If-Range"]=="\"v1\"","Range request lacked the original strong ETag");
                        var bounds=range.Substring("bytes=".Length).Split('-');
                        first=Int32.Parse(bounds[0]);
                        last=Int32.Parse(bounds[1]);
                    }
                    else Interlocked.Increment(ref Gets);

                    bool changed=scenario=="changed" && (partial || Gets>1);
                    var bytes=changed?replacement:original;
                    string tag=scenario=="weak"?"W/\"v1\"":changed?"\"v2\"":"\"v1\"";
                    string status=partial?"206 Partial Content":"200 OK";
                    int length=last-first+1;
                    if(scenario=="pause" && Release.Task.IsCompleted)Interlocked.Add(ref ResumedBytes,length);
                    string fields=partial?"Content-Range: bytes "+first+"-"+last+"/"+bytes.Length+"\r\n":"";
                    var head=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+"\r\n"+fields+
                        "Accept-Ranges: bytes\r\nETag: "+tag+"\r\nContent-Length: "+length+"\r\nConnection: close\r\n\r\n");
                    try
                    {
                        await stream.WriteAsync(head,0,head.Length);
                        if(scenario=="pause" && !Release.Task.IsCompleted)
                        {
                            await stream.WriteAsync(bytes,first,Prefix);
                            await Release.Task;
                        }
                        else await stream.WriteAsync(bytes,first,length);
                    }
                    catch(IOException) { /* The client aborts the superseded stream on pause or fallback. */ }
                }
            }
            public void Dispose()
            {
                closing=true;
                Release.TrySetResult(true);
                server.Stop();
                accept.GetAwaiter().GetResult();
                Task.WaitAll(clients.ToArray());
            }
        }

        static void PauseAndResume(DirectDownload file,LocalFile server)
        {
            using(var stop=new CancellationTokenSource())
            {
                var download=Task.Run(()=>TransferDirect(file,stop.Token));
                bool ready=SpinWait.SpinUntil(()=>Interlocked.Read(ref file.Bytes)==Workers*Prefix,10000);
                stop.Cancel();
                try { download.GetAwaiter().GetResult(); }
                catch(OperationCanceledException) { }
                Check(ready && file.Plan!=null && file.ActiveChunks==0,"Four live streams did not pause cleanly");
                Check(server.Gets==1 && server.Ranges==Workers-1,"Unexpected probe or retry while paused");
                Check(file.Bytes==Workers*Prefix,"Incorrect paused byte count");
            }
            server.Release.SetResult(true);
            TransferDirect(file,CancellationToken.None);
            Check(server.Gets==1 && server.Ranges==Workers*2-1,"Resume did not request only the remaining ranges");
            Check(server.ResumedBytes==original.Length-Workers*Prefix,"Resume repeated or skipped data");
        }

        static void CheckTransfer(string name,BandwidthLimiter limiter=null)
        {
            using(var server=new LocalFile(name))
            {
                var file=new DirectDownload {
                    Chunks=Workers, Limiter=limiter, Link=server.Url, Folder=Program.Data, Name=name+".bin",
                    Partial=Path.Combine(Program.Data,name+".part")
                };
                if(name=="pause")PauseAndResume(file,server);
                else TransferDirect(file,CancellationToken.None);

                if(name=="parallel")Check(server.Gets==1 && server.Ranges==Workers-1,"Expected four transfers");
                if(name=="changed")Check(server.Gets==2 && server.Ranges>0,"Expected a fresh GET after an ETag change");
                if(name=="weak")Check(server.Gets==1 && server.Ranges==0,"Weak ETag should use one stream");
                var path=FinishDirect(file);
                var expected=name=="changed"?replacement:original;
                using(var sha=SHA256.Create())
                using(var saved=File.OpenRead(path))
                    Check(sha.ComputeHash(expected).SequenceEqual(sha.ComputeHash(saved)),"Incorrect SHA-256 for "+name);
                Check(file.Bytes==expected.Length && file.Total==expected.Length && !File.Exists(file.Partial),
                    "Wrong progress or leftover partial file");
                Console.WriteLine("Passed {0} with {1} full GET(s) and {2} range(s).",name,server.Gets,server.Ranges);
            }
        }
        static void CheckBandwidth()
        {
            var limiter=new BandwidthLimiter { Kilobytes=4096 };
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            // One four-piece download and one single stream share 4 MB/s.
            Task.WaitAll(Task.Run(()=>CheckTransfer("parallel",limiter)),Task.Run(()=>CheckTransfer("weak",limiter)));
            Check(elapsed.ElapsedMilliseconds>=1850,"Queued links exceeded their combined limit");
            Console.WriteLine("Passed shared bandwidth limit in {0} ms.",elapsed.ElapsedMilliseconds);

            // Give each waiter a long deadline to make a missed wake-up obvious.
            limiter.Kilobytes=128;
            using(var stop=new CancellationTokenSource())
            {
                var first=Task.Run(()=>limiter.Pace(1024*1024,128,stop.Token));
                var second=Task.Run(()=>limiter.Pace(1024*1024,128,CancellationToken.None));
                Check(!first.Wait(100) && !second.Wait(100),"Limiter did not engage");
                stop.Cancel();
                try { first.GetAwaiter().GetResult();throw new Exception("Canceled worker remained live"); }
                catch(OperationCanceledException) {}
                Check(!second.IsCompleted,"Canceling one stream released another");
                limiter.Kilobytes=0;
                Check(second.Wait(2000),"Changing the limit did not wake an active stream");
                Console.WriteLine("Passed live limit changes and cancellation.");
            }
        }
        static int Main()
        {
            Program.Data=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture")).FullName;
            WebRequest.DefaultWebProxy=null;
            new Random(1).NextBytes(original);
            new Random(2).NextBytes(replacement);
            using(var timeout=new System.Threading.Timer(_=>Environment.Exit(2),null,60000,-1))
            {
                try
                {
                    foreach(var name in new[]{"parallel","weak","changed","pause"})CheckTransfer(name);
                    CheckBandwidth();
                    return 0;
                }
                catch(Exception ex){ Console.Error.WriteLine(ex);return 1; }
            }
        }
    }
}
