using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace WebX
{
    // A single native engine per process. No page, rule update or search path
    // gets to supply executable code. Only the copy embedded at build time loads.
    internal static class GuardEngine
    {
        internal sealed class Status
        {
            public bool ok { get; set; }
            public int rules { get; set; }
            public int network { get; set; }
            public int cosmetic { get; set; }
            public int resources { get; set; }
            public string version { get; set; }
        }
        internal sealed class Decision
        {
            public bool block { get; set; }
            public bool exception { get; set; }
            public string redirect { get; set; }
            public string rewrite { get; set; }
            public string csp { get; set; }
        }
        internal sealed class Page
        {
            public string[] hide { get; set; }
            public string[] procedural { get; set; }
            public string[] exceptions { get; set; }
            public bool generichide { get; set; }
            public string script { get; set; }
        }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string path,IntPtr reserved,uint flags);
        [DllImport("kernel32.dll", CharSet=CharSet.Ansi, ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr library,string name);
        [DllImport("msvcrt.dll", CallingConvention=CallingConvention.Cdecl)]
        static extern UIntPtr strlen(IntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr Triple(byte[] first,byte[] second,byte[] third);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr Request(byte[] url,byte[] source,byte[] type,byte[] method);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr Lookup(byte[] url);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void Release(IntPtr buffer);

        static Triple generic;
        static Request check;
        static Lookup page;
        static Release release;
        static readonly Lazy<Status> loader=new Lazy<Status>(Initialize);
        static readonly JavaScriptSerializer json=new JavaScriptSerializer {MaxJsonLength=8000000};
        public static Status Info { get { return loader.Value; } }

        static T Import<T>(IntPtr lib,string name) where T:class
        {
            var ptr=GetProcAddress(lib,name);
            if(ptr==IntPtr.Zero)throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr,typeof(T));
        }
        static byte[] Expand(string asset,bool terminate)
        {
            using(var input=new GZipStream(Program.Asset(asset),CompressionMode.Decompress))
            using(var output=new MemoryStream())
            {
                input.CopyTo(output);
                if(terminate)output.WriteByte(0);
                return output.ToArray();
            }
        }
        static IntPtr LoadEmbedded()
        {
            var bytes=Expand("guard.dll.gz",false);
            using(var sha=SHA256.Create())
            {
                string expected=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
                var folder=Path.Combine(Program.Data,"Runtime","Guard",expected);
                Directory.CreateDirectory(folder);
                string path=Path.Combine(folder,"webx_guard.dll");
                if(!File.Exists(path))
                {
                    string tmp=path+"."+Guid.NewGuid().ToString("N");
                    try
                    {
                        File.WriteAllBytes(tmp,bytes);
                        try { File.Move(tmp,path); }
                        catch(IOException){ if(!File.Exists(path))throw; } // Another window installed it.
                    }
                    finally { if(File.Exists(tmp))File.Delete(tmp); }
                }
                using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    if(BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=expected)
                        throw new InvalidDataException("Guard library hash mismatch");
                    var handle=LoadLibraryEx(path,IntPtr.Zero,0x800); // Dependencies from System32 only.
                    if(handle==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    return handle;
                }
            }
        }
        static Status Initialize()
        {
            try
            {
                var lib=LoadEmbedded();
                release=Import<Release>(lib,"wx_free");
                check=Import<Request>(lib,"wx_check");
                page=Import<Lookup>(lib,"wx_page");
                generic=Import<Triple>(lib,"wx_generic");
                var init=Import<Triple>(lib,"wx_load");
                var status=Read<Status>(init(Expand("filters.txt.gz",true),Expand("resources.json.gz",true),
                    Expand("trusted.txt.gz",true)));
                if(status!=null && status.ok && status.rules>0 && status.resources>0)return status;
            }
            catch(Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
            // Keep domain filtering functional when native loading is unavailable.
            return new Status();
        }

        static byte[] Utf8(string value)
        {
            var bytes=new byte[Encoding.UTF8.GetByteCount(value)+1];
            Encoding.UTF8.GetBytes(value,0,value.Length,bytes,0);
            return bytes;
        }
        static T Read<T>(IntPtr ptr) where T:class
        {
            if(ptr==IntPtr.Zero)return null;
            try
            {
                ulong length=strlen(ptr).ToUInt64();
                if(length>=8000000)return null;
                int count=(int)length;
                var data=new byte[count];
                Marshal.Copy(ptr,data,0,count);
                return json.Deserialize<T>(Encoding.UTF8.GetString(data));
            }
            finally { release(ptr); }
        }
        public static Decision Match(string url,string source,string type,string method)
        {
            if(!Info.ok||url.Length>65536||source.Length>65536)return null;
            return Read<Decision>(check(Utf8(url),Utf8(source),Utf8(type),Utf8(method??"GET")));
        }
        public static Page ForPage(string url)
        {
            if(!Info.ok || url.Length>65536)return null;
            return Read<Page>(page(Utf8(url)));
        }
        public static string[] Generic(string[] classes,string[] ids,string[] exceptions)
        {
            if(!Info.ok)return null;
            return Read<string[]>(generic(Utf8(json.Serialize(classes)),Utf8(json.Serialize(ids)),
                Utf8(json.Serialize(exceptions??new string[0]))));
        }
    }
}
