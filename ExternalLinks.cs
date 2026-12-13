using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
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
    // Only explicit HTTP(S) launches use this channel. Each regular window
    // accepts one bounded link at a time, scoped to the user, session and profile.
    static class ExternalLinks
    {
        // Windows command lines are shorter than 32,768 UTF-16 characters.
        const int MaxBytes = 65536;
        static readonly Encoding Wire = new UnicodeEncoding(false,false,true);

        [DllImport("kernel32.dll")]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint pid);
        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(uint pid);

        static string Channel(SecurityIdentifier user)
        {
            using (var process = Process.GetCurrentProcess())
            using (var hash = SHA256.Create())
            {
                string scope = user.Value + ":" + process.SessionId + ":" + Path.GetFullPath(Program.Data).ToUpperInvariant();
                string customProfile = Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
                if (!String.IsNullOrWhiteSpace(customProfile))
                    scope += ":" + Path.GetFullPath(customProfile).ToUpperInvariant();
                return "WebX.Open.v1." + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(scope)));
            }
        }

        static bool Acknowledged(NamedPipeClientStream pipe, byte expected)
        {
            var ack = new byte[1];
            var received = pipe.ReadAsync(ack,0,1);
            return received.Wait(900) && received.Result == 1 && ack[0] == expected;
        }

        public static bool TrySend(string url)
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                using (var pipe = new NamedPipeClientStream(".", Channel(identity.User),
                    PipeAccessRights.ReadWrite | PipeAccessRights.ReadPermissions, PipeOptions.Asynchronous,
                    TokenImpersonationLevel.Identification, HandleInheritability.None))
                {
                    pipe.Connect(120);
                    if (!identity.User.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)))) return false;
                    // A busy UI must acknowledge before we give it the URL. Otherwise
                    // a delayed recipient could also open a link handled by fallback.
                    if (!Acknowledged(pipe,1)) return false;
                    uint pid;
                    if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid)) AllowSetForegroundWindow(pid);
                    byte[] payload = Wire.GetBytes(url);
                    if (payload.Length > MaxBytes || !pipe.WriteAsync(payload,0,payload.Length).Wait(750)) return false;
                    return Acknowledged(pipe,2);
                }
            }
            catch (Exception) { return false; } // Fall back to opening this link in a new window.
        }

        public static async void Listen(Form owner, Func<string,bool> open)
        {
            NamedPipeServerStream inbox = null;
            owner.FormClosed += (s,e) => { if (inbox != null) inbox.Dispose(); };
            try
            {
                SecurityIdentifier user;
                using (var identity = WindowsIdentity.GetCurrent()) user = identity.User;
                var security = new PipeSecurity();
                security.SetOwner(user);
                security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                    PipeAccessRights.FullControl, AccessControlType.Deny));
                security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
                string name = Channel(user);
                while (!owner.IsDisposed && !owner.Disposing)
                {
                    using (inbox = new NamedPipeServerStream(name,PipeDirection.InOut,
                        NamedPipeServerStream.MaxAllowedServerInstances,PipeTransmissionMode.Message,
                        PipeOptions.Asynchronous,4096,4096,security))
                    {
                        await inbox.WaitForConnectionAsync();
                        try
                        {
                            await inbox.WriteAsync(new byte[] {1},0,1);
                            var buffer = new byte[MaxBytes];
                            var received = inbox.ReadAsync(buffer,0,buffer.Length);
                            if (await Task.WhenAny(received,Task.Delay(1000)) != received) continue;
                            int length = await received;
                            if (length == 0 || !inbox.IsMessageComplete) continue;
                            var url = Wire.GetString(buffer,0,length);
                            if (!Address.IsWeb(url) || !open(url)) continue;
                            await inbox.WriteAsync(new byte[] {2},0,1);
                        }
                        catch (IOException) { /* The launching process exited. */ }
                        catch (DecoderFallbackException) { /* Invalid UTF-16. */ }
                    }
                }
            }
            catch (Exception) { /* Optional handoff is unavailable or the form closed. */ }
        }
    }
}
