using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Text;
using System.Threading.Tasks;

namespace WebX
{
    sealed partial class Browser
    {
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
                        bool head=(reader.ReadLine()??"").StartsWith("HEAD ");
                        while(!String.IsNullOrEmpty(reader.ReadLine())){}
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
                return 0;
            }catch(Exception ex){Console.WriteLine(ex);return 5;}
            finally{server.Stop();listen.Wait(2000);}
        }
    }
}
