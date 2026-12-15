using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace WebX
{
    sealed partial class Browser
    {
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,uint mode);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out int pid);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out int pid);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        void SetupTabTools()
        {
            previewTimer.Tick+=(s,e)=>{previewTimer.Stop(); CaptureTabPreview(active);};
            Disposed+=(s,e)=>previewTimer.Dispose();
            Deactivate+=(s,e)=>HideTabCard();
            Resize+=(s,e)=>HideTabCard();
            LocationChanged+=(s,e)=>HideTabCard();
            FormClosing+=(s,e)=>HideTabCard();
            if(!privateWindow && Program.AppSite==null)Shown+=(s,e)=>ListenForTab();
        }

        bool CanMoveTab(Tab tab)
        {
            return tabs.Contains(tab) && Program.AppSite==null && !privateWindow && !tab.Private && !tab.Busy && !tab.Audio &&
                tab!=musicTab && tab.Downloading==0 && LibraryLink(tab.Url);
        }

        // One window per process. Address only the exact window under the pointer.
        // Never put the URL on the clipboard, a drag data object or command line.
        bool movingTab;
        async void MoveTab(Tab tab,bool newWindow)
        {
            if(movingTab || WindowEnding)return;
            if(!CanMoveTab(tab)){Notify("Move a regular web page after playback or downloads finish.");return;}
            var url=tab.Url;
            var nav=tab.Navigation;
            movingTab=true;
            try
            {
                int pid=0;
                if(!newWindow)
                {
                    var root=GetAncestor(WindowFromPoint(Cursor.Position),2);
                    if(root==Handle)return;
                    GetWindowThreadProcessId(root,out pid);
                    newWindow=!SiblingProcess(pid);
                }
                // A move reopens the address. It cannot carry unsaved document
                // edits into a different process. Ask when a form looks edited.
                if(tab.Core!=null && !tab.Sleeping)
                {
                    var changed=await tab.Core.ExecuteScriptAsync(
                        "!!document.querySelector('[contenteditable=true]:focus') || "+
                        "Array.from(document.querySelectorAll('input,textarea')).some(e=>"+
                        "e.getClientRects().length && (e.type==='checkbox'||e.type==='radio' ? "+
                        "e.checked!==e.defaultChecked : e.value!==e.defaultValue))");
                    if(!ready || WindowEnding || tab.Navigation!=nav || tab.Url!=url || !CanMoveTab(tab))return;
                    if(changed=="true" && MessageBox.Show(this,
                        "Moving this tab reloads the page. Any unsaved edits will be lost. Move it anyway?",
                        "Move tab",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)
                        !=DialogResult.OK)return;
                }
                if(newWindow)
                {
                    using(var process=Process.Start(new ProcessStartInfo(Application.ExecutablePath,Program.ProfileArgs+"--new"){
                        UseShellExecute=false
                    })) pid=process.Id;
                }
                bool accepted=await TransferTab(tab,pid,newWindow,url,nav);
                if(WindowEnding || !tabs.Contains(tab))return;
                if(!accepted){ Notify("The tab stayed here. Use another regular WebX window in this profile."); return; }
                if(!ready || tab.Url!=url || nav!=tab.Navigation || !CanMoveTab(tab))
                {
                    Notify("The page changed during the move. Both tabs stayed open.");
                    return;
                }
                Remove(tab);
            }
            catch(Exception){ Notify("Couldn’t move the tab. The original is still open."); }
            finally{ movingTab=false; }
        }

        static bool SiblingProcess(int pid)
        {
            if(pid<=0)return false;
            try
            {
                using(var here=Process.GetCurrentProcess())
                using(var other=Process.GetProcessById(pid))
                    return here.Id!=pid && here.SessionId==other.SessionId &&
                        String.Equals(here.MainModule.FileName,other.MainModule.FileName,StringComparison.OrdinalIgnoreCase);
            }
            catch(Exception){return false;}
        }

        static string TabPipe(int pid,SecurityIdentifier user)
        {
            string scope=user.Value+"|"+Path.GetFullPath(Program.Data).ToUpperInvariant()+"|"+
                Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
            using(var hash=SHA256.Create())
                return "WebX.Tab.1."+pid+"."+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(scope)));
        }

        async Task<bool> TransferTab(Tab tab,int pid,bool spawned,string url,ulong navigation)
        {
            using(var identity=WindowsIdentity.GetCurrent())
            using(var pipe=new NamedPipeClientStream(".",TabPipe(pid,identity.User),
                PipeAccessRights.ReadWrite|PipeAccessRights.ReadPermissions,PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification,HandleInheritability.None))
            {
                await pipe.ConnectAsync(spawned?8000:800);
                int server;
                if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out server) || server!=pid || !SiblingProcess(server) ||
                    !identity.User.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))return false;
                var ack=new byte[1];
                var hello=pipe.ReadAsync(ack,0,1);
                if(await Task.WhenAny(hello,Task.Delay(12000))!=hello || await hello!=1 || ack[0]!=1)return false;
                if(!ready || WindowEnding || tab.Url!=url || tab.Navigation!=navigation || !CanMoveTab(tab))return false;
                AllowSetForegroundWindow(pid);
                byte[] data=Encoding.Unicode.GetBytes((tab.Pinned?"1":"0")+(tab.Muted?"1":"0")+url);
                var sent=pipe.WriteAsync(data,0,data.Length);
                if(await Task.WhenAny(sent,Task.Delay(1500))!=sent)return false;
                await sent;
                var accepted=pipe.ReadAsync(ack,0,1);
                return await Task.WhenAny(accepted,Task.Delay(6000))==accepted && await accepted==1 && ack[0]==2;
            }
        }

        async void ListenForTab()
        {
            NamedPipeServerStream server=null;
            FormClosed+=(s,e)=>{if(server!=null)server.Dispose();};
            try
            {
                SecurityIdentifier user;
                using(var identity=WindowsIdentity.GetCurrent())user=identity.User;
                var access=new PipeSecurity();
                access.SetOwner(user);
                access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                    PipeAccessRights.FullControl,AccessControlType.Deny));
                access.AddAccessRule(new PipeAccessRule(user,PipeAccessRights.FullControl,AccessControlType.Allow));
                string name;
                using(var process=Process.GetCurrentProcess())name=TabPipe(process.Id,user);
                while(!WindowEnding)
                using(server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Message,
                    PipeOptions.Asynchronous,16384,64,access))
                {
                    await server.WaitForConnectionAsync();
                    try
                    {
                        int pid;
                        if(!GetNamedPipeClientProcessId(server.SafePipeHandle,out pid)||!SiblingProcess(pid))continue;
                        for(int i=0;i<100 && !ready && !WindowEnding;i++)await Task.Delay(100);
                        if(WindowEnding || !ready || privateWindow || active==null || active.Private)continue;
                        await server.WriteAsync(new byte[]{1},0,1);
                        var data=new byte[16400];
                        var received=server.ReadAsync(data,0,data.Length);
                        if(await Task.WhenAny(received,Task.Delay(2000))!=received)continue;
                        int size=await received;
                        if(!server.IsMessageComplete || size<6 || size%2!=0 || !ready || WindowEnding || active.Private)continue;
                        string value=Encoding.Unicode.GetString(data,0,size);
                        string url=value.Substring(2);
                        if(!LibraryLink(url))continue;
                        // A tab moves by reopening its address, not cloning a live
                        // frame. A new window can reuse its one empty startup tab.
                        bool empty=tabs.Count==1 && active.Url=="" && !active.Pinned && active.Group==null && !catalog && !manager;
                        var t=empty?active:Add(null,false,false);
                        t.Url=url; t.Title=Protection.Host(url); t.Deferred=true;
                        t.Muted=value[1]=='1';
                        if(value[0]=='1')TogglePin(t);
                        SelectTab(t);
                        RestoreFromTray();
                        // Don't release the original until the new controller
                        // is ready. A failure or timeout leaves the source open.
                        for(int i=0;i<90 && !t.Ready && !WindowEnding && tabs.Contains(t);i++)await Task.Delay(50);
                        if(WindowEnding || !ready || !tabs.Contains(t) || t.Core==null)continue;
                        await server.WriteAsync(new byte[]{2},0,1);
                    }
                    catch(IOException) {}
                }
            }
            catch(Exception) { /* A closing window or unavailable pipe leaves the source tab intact. */ }
        }
    }
}
