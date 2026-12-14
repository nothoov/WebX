using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace WebX
{
    sealed partial class Browser
    {
        sealed partial class DirectDownload
        {
            // Only this process knows which intervals have actually been written.
            // Never persist a discontiguous file as a resumable prefix.
            public volatile ChunkPlan Plan;
            public BandwidthLimiter Limiter;

            public int Read(Stream input,byte[] buffer,int count,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                int rate=Limiter==null ? 0 : Limiter.Kilobytes;
                if(rate==0)return input.Read(buffer,0,count);
                // Keep each worker's read-ahead below 1/64 s of the shared budget.
                int n=input.Read(buffer,0,Math.Min(rate*16,count));
                if(n>0)Limiter.Pace(n,rate,token);
                return n;
            }
        }

        // All direct links and their range workers share one schedule per
        // window and privacy context. No file or network I/O under this lock.
        sealed class BandwidthLimiter
        {
            readonly object gate=new object();
            volatile int kilobytes;
            long next;
            public int Kilobytes
            {
                get { return kilobytes; }
                set
                {
                    lock(gate)
                    {
                        if(kilobytes==value)return;
                        kilobytes=value;
                        next=0;
                        Monitor.PulseAll(gate);
                    }
                }
            }
            void Wake() { lock(gate)Monitor.PulseAll(gate); }
            public void Pace(int bytes,int rate,CancellationToken token)
            {
                long due;
                lock(gate)
                {
                    if(rate!=kilobytes)return;
                    long now=Stopwatch.GetTimestamp();
                    // Allow 25 ms of credit to absorb timer granularity, even
                    // after a long idle period. Charge only bytes actually read.
                    next=Math.Max(next,now-Stopwatch.Frequency/40)+bytes*Stopwatch.Frequency/(rate*1024L);
                    due=next;
                    if(due<=now)return;
                }
                // Register and dispose outside the lock. A cancellation callback
                // can run synchronously on the thread pausing the download.
                using(token.Register(Wake))
                lock(gate)
                {
                    long left;
                    while(rate==kilobytes && (left=due-Stopwatch.GetTimestamp())>0)
                    {
                        token.ThrowIfCancellationRequested();
                        Monitor.Wait(gate,(int)Math.Ceiling(left*1000.0/Stopwatch.Frequency));
                    }
                }
            }
        }
        sealed class ChunkPlan
        {
            public Uri Url;
            public string Tag;
            public long Total, Size;
            public DateTime Modified;
            public Piece[] Parts;
        }
        sealed class Piece { public long Next, End; } // End is exclusive.
        sealed class RangeUnavailable : Exception {}

        static HttpWebRequest DirectRequest(Uri url,int chunks)
        {
            var request=(HttpWebRequest)WebRequest.Create(url);
            request.Method="GET";
            request.UserAgent="WebX/0.2.13";
            request.Timeout=request.ReadWriteTimeout=30000;
            request.AllowAutoRedirect=false;
            request.UseDefaultCredentials=false;
            request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            // The Framework's per-origin default is lower than the queue limit.
            var point=request.ServicePoint;
            int limit=10*Math.Max(1,Math.Min(8,chunks));
            if(point.ConnectionLimit<limit)point.ConnectionLimit=limit;
            return request;
        }
        static bool StrongTag(string value)
        {
            EntityTagHeaderValue tag;
            return EntityTagHeaderValue.TryParse(value,out tag) && !tag.IsWeak && tag.Tag!="*" && tag.Tag==value;
        }
        static bool IdentityBody(HttpWebResponse response)
        {
            return String.IsNullOrEmpty(response.ContentEncoding) ||
                String.Equals(response.ContentEncoding,"identity",StringComparison.OrdinalIgnoreCase);
        }
        static ChunkPlan PlanChunks(DirectDownload file,Uri url,HttpWebResponse response,string tag)
        {
            const int minBlock=1024*1024;
            long total=response.ContentLength;
            if(file.Chunks<2 || total<2*minBlock ||
                !String.Equals(response.Headers["Accept-Ranges"],"bytes",StringComparison.OrdinalIgnoreCase))
                return null;
            // Avoid extending a random-access file beyond available disk space.
            try
            {
                var drive=new DriveInfo(Path.GetPathRoot(file.Partial));
                if(drive.AvailableFreeSpace<total)return null;
            }
            catch(IOException){return null;}
            catch(UnauthorizedAccessException){return null;}
            catch(ArgumentException){return null;}
            int count=(int)Math.Min(Math.Min(8,file.Chunks),total/minBlock);
            var plan=new ChunkPlan{ Url=url,Tag=tag,Total=total,Parts=new Piece[count] };
            long block=total/count;
            for(int i=0;i<count;i++)
                plan.Parts[i]=new Piece{Next=block*i,End=i==count-1?total:block*(i+1)};
            return plan;
        }

        static void CopyPiece(DirectDownload file,Piece piece,Stream input,FileStream output,CancellationToken token)
        {
            var buffer=new byte[65536];
            while(piece.Next<piece.End)
            {
                token.ThrowIfCancellationRequested();
                int n;
                try { n=file.Read(input,buffer,(int)Math.Min(buffer.Length,piece.End-piece.Next),token); }
                catch(IOException) { throw new RangeUnavailable(); }
                if(n<=0)throw new RangeUnavailable();
                // Only the short disk write is serialized. All reads run independently.
                lock(output)
                {
                    token.ThrowIfCancellationRequested();
                    output.Position=piece.Next;
                    output.Write(buffer,0,n);
                    piece.Next+=n;
                    Interlocked.Add(ref file.Bytes,n);
                }
            }
        }
        static void FetchPiece(DirectDownload file,ChunkPlan plan,Piece piece,FileStream output,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var request=DirectRequest(plan.Url,plan.Parts.Length);
            request.AddRange(piece.Next,piece.End-1);
            request.Headers["If-Range"]=plan.Tag;
            using(token.Register(request.Abort))
            {
                token.ThrowIfCancellationRequested();
                using(var response=(HttpWebResponse)request.GetResponse())
                {
                    ContentRangeHeaderValue range;
                    if(response.StatusCode!=HttpStatusCode.PartialContent || response.Headers["ETag"]!=plan.Tag ||
                        response.ContentLength!=piece.End-piece.Next || !IdentityBody(response) ||
                        !ContentRangeHeaderValue.TryParse(response.Headers["Content-Range"],out range) ||
                        !String.Equals(range.Unit,"bytes",StringComparison.OrdinalIgnoreCase) ||
                        range.From!=piece.Next || range.To!=piece.End-1 || range.Length!=plan.Total)
                        throw new RangeUnavailable();
                    using(var input=response.GetResponseStream())CopyPiece(file,piece,input,output,token);
                }
            }
        }

        static bool ReadChunks(DirectDownload file,ChunkPlan plan,HttpWebRequest initial,HttpWebResponse body,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(body==null)
            {
                if(!file.OwnsPartial || !File.Exists(file.Partial))return false;
                var info=new FileInfo(file.Partial);
                if((info.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Partial file moved");
                if(info.Length!=plan.Size || info.LastWriteTimeUtc!=plan.Modified)return false;
            }
            Exception failure=null;
            plan.Size=-1;
            using(var output=new FileStream(file.Partial,file.OwnsPartial?FileMode.Open:FileMode.CreateNew,
                FileAccess.Write,FileShare.Delete,4096))
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                file.OwnsPartial=true;
                if(body!=null)
                {
                    file.Plan=plan;
                    file.ETag=file.Resource=null;
                    Interlocked.Exchange(ref file.Bytes,0);
                    Interlocked.Exchange(ref file.Total,plan.Total);
                    output.SetLength(0);
                }
                var pending=plan.Parts.Where(p=>p.Next<p.End).ToArray();
                // Honor a lower concurrency setting if the user changed it while paused.
                int workers=Math.Min(pending.Length,Math.Max(1,file.Chunks)),index=-1;
                file.ActiveChunks=workers;
                Action read=()=>{
                    try
                    {
                        int i;
                        while(!stop.IsCancellationRequested && (i=Interlocked.Increment(ref index))<pending.Length)
                        {
                            var piece=pending[i];
                            // Reuse the original GET for the first interval, avoiding a probe request.
                            if(body!=null && piece==plan.Parts[0])
                            {
                                using(stop.Token.Register(initial.Abort))
                                using(var input=body.GetResponseStream())CopyPiece(file,piece,input,output,stop.Token);
                            }
                            else FetchPiece(file,plan,piece,output,stop.Token);
                        }
                    }
                    catch(Exception ex)
                    {
                        var web=ex as WebException;
                        if(web!=null && web.Response!=null)web.Response.Dispose();
                        if(Interlocked.CompareExchange(ref failure,ex,null)==null)stop.Cancel();
                    }
                    finally { lock(output)file.ActiveChunks--; }
                };
                if(workers>0)
                {
                    var tasks=new Task[workers-1];
                    for(int i=0;i<tasks.Length;i++)tasks[i]=Task.Run(read);
                    read();
                    Task.WaitAll(tasks);
                }
                output.Flush();
                plan.Size=output.Length;
            }
            plan.Modified=File.GetLastWriteTimeUtc(file.Partial);
            token.ThrowIfCancellationRequested();
            if(failure is RangeUnavailable || failure is WebException)return false;
            if(failure!=null)throw failure;
            if(file.Bytes!=plan.Total || plan.Size!=plan.Total || plan.Parts.Any(p=>p.Next!=p.End))
                throw new IOException("Incomplete file");
            return true;
        }
    }
}
