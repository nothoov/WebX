using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        static readonly Lazy<string> loginScript = new Lazy<string>(() => {
            using (var input = new StreamReader(Program.Asset("login.fill"))) return input.ReadToEnd();
        });
        static readonly HashSet<string> attemptedSignIns = new HashSet<string>();
        static string PasswordFolder { get { return Path.Combine(Program.Data,"Passwords"); } }
        readonly LoginVault vault = new LoginVault(PasswordFolder);
        ILookup<string,LoginVault.Entry> savedAccounts;
        DateTime vaultWrite;
        bool choosingLogin;

        // Cache only sign-in metadata. Reopen the vault to verify the selection
        // after any asynchronous work and just before filling the form.
        void RefreshAccounts(bool force)
        {
            if (privateWindow) return;
            try
            {
                var stamp = File.GetLastWriteTimeUtc(Path.Combine(PasswordFolder,"Logins.dat"));
                if (!force && savedAccounts!=null && stamp==vaultWrite) return;
                savedAccounts = vault.List().ToLookup(row=>row.Origin);
                vaultWrite = stamp;
                dirty = true;
            }
            catch (Exception) { savedAccounts=null; dirty=true; }
        }

        bool HasLogin(Tab tab)
        {
            return savedAccounts!=null && !privateWindow && !tab.Private && !tab.Busy &&
                tab.Core!=null && savedAccounts.Contains(LoginVault.OriginFor(tab.Url));
        }

        void ShowPasswords(bool light, string site, bool import)
        {
            if (active==null || active.Private || privateWindow || choosingLogin) return;
            choosingLogin=true;
            try
            {
                using (var dialog=new PasswordDialog(vault,light,site,import)) dialog.ShowDialog(this);
            }
            finally
            {
                choosingLogin=false;
                RefreshAccounts(true);
            }
        }

        void LoginCommand(Tab tab,string field,bool light)
        {
            if (tab.Private || privateWindow)
            {
                Notify("Open a regular tab to manage saved passwords.");
                return;
            }
            if (field=="manage" || field=="import") { ShowPasswords(light,null,field=="import"); return; }
            if (field!="fill" || full || catalog || manager) return;
            RefreshAccounts(false);
            if (!HasLogin(tab)) { Notify("No saved login for this site."); return; }
            var origin=LoginVault.OriginFor(tab.Url);
            var accounts=savedAccounts[origin].OrderBy(row=>row.Username).ToArray();
            var navigation=tab.Navigation;
            DismissContext();
            HideSuggestions();
            if (accounts.Length==1) { ManualFill(tab,navigation,accounts[0]); return; }

            var menu = new ContextMenuStrip {
                ForeColor=light ? Color.FromArgb(30,35,50) : Color.WhiteSmoke,
                ShowImageMargin=false, AutoClose=true,
                Renderer=new ToolStripProfessionalRenderer(new MenuColors(light)) { RoundedEdges=false }
            };
            menu.Items.Add("Fill login for "+origin.Replace("&","&&")).Enabled=false;
            foreach (var row in accounts)
            {
                string label=row.Username.Length>70 ? row.Username.Substring(0,70)+"…" : row.Username;
                var item=menu.Items.Add(label.Length==0 ? "No username" : label.Replace("&","&&"));
                item.ForeColor=menu.ForeColor;
                item.Padding=new Padding(6,6,10,6);
                item.Click+=(s,e)=>Later(()=>ManualFill(tab,navigation,row));
            }
            menu.Items.Add(new ToolStripSeparator());
            var manage=menu.Items.Add("Manage passwords");
            manage.ForeColor=menu.ForeColor;
            manage.Click+=(s,e)=>Later(()=>ShowPasswords(light,origin,false));
            activeContext=menu;
            menu.Closed+=(s,e)=> {
                if (activeContext==menu) activeContext=null;
                Later(menu.Dispose);
            };
            menu.Show(Cursor.Position,ToolStripDropDownDirection.BelowLeft);
        }

        async void ManualFill(Tab tab,ulong navigation,LoginVault.Entry entry)
        {
            var result=await FillLogin(tab,navigation,entry,false);
            if (active==tab && tab.Navigation==navigation)
                Notify(result=="filled" ? "Login filled. Review and sign in." : "Open a sign-in form for this site with empty login fields.");
        }

        async void CheckSavedLogin(Tab tab)
        {
            if (tab.Private || privateWindow || tab.Busy || tab.Core==null) return;
            RefreshAccounts(false);
            if (tab!=active || !HasLogin(tab)) return;
            var origin=LoginVault.OriginFor(tab.Url);
            var account=savedAccounts[origin].FirstOrDefault(row=>row.AutoLogin);
            if (account==null || attemptedSignIns.Contains(origin)) return;
            var navigation=tab.Navigation;
            // Allow a dynamically rendered form to mount. Never poll or retry a submission.
            string source=tab.Url;
            await Task.Delay(650);
            if (tab.Url!=source) return;
            await FillLogin(tab,navigation,account,true);
        }

        bool LoginTarget(Tab tab,ulong navigation,string origin)
        {
            return !IsDisposed && !Disposing && !finishing && !privateWindow && !tab.Private &&
                tab==active && !tab.Busy && !tab.Sleeping && !catalog && !manager && !choosingLogin &&
                Enabled && WindowState!=FormWindowState.Minimized && tab.Navigation==navigation &&
                tab.Core!=null && origin!=null && LoginVault.OriginFor(tab.Url)==origin &&
                LoginVault.OriginFor(tab.Core.Source)==origin;
        }

        sealed class FrameInfo
        {
            public string id {get;set;}
            public string url {get;set;}
            public string securityOrigin {get;set;}
        }
        sealed class FrameTree { public FrameInfo frame {get;set;} }
        sealed class FrameReply { public FrameTree frameTree {get;set;} }
        sealed class WorldReply { public int executionContextId {get;set;} }
        sealed class LoginResult { public string value {get;set;} }
        sealed class LoginReply { public LoginResult result {get;set;} }

        async Task<string> CallLoginForm(CoreWebView2 core,int context,string origin,bool automatic,LoginVault.Login login)
        {
            // Only the fixed function is code. Credentials are typed arguments
            // in a separate JS world, never sent to the shell or placed in a URL.
            var request=new {
                functionDeclaration=loginScript.Value, executionContextId=context,
                arguments=new object[] { new {value=origin}, new {value=automatic},
                    new {value=login==null ? null : login.Username},
                    new {value=login==null ? null : login.Password} },
                silent=true, returnByValue=true
            };
            var response=await core.CallDevToolsProtocolMethodAsync("Runtime.callFunctionOn",json.Serialize(request));
            var result=json.Deserialize<LoginReply>(response).result;
            return result==null ? null : result.value;
        }

        async Task<string> FillLogin(Tab tab,ulong navigation,LoginVault.Entry account,bool automatic)
        {
            try
            {
                string origin=account.Origin;
                if (!LoginTarget(tab,navigation,origin) ||
                    (automatic && (!account.AutoLogin || attemptedSignIns.Contains(origin)))) return null;
                var core=tab.Core;
                var source=core.Source;
                Func<bool> current=()=>LoginTarget(tab,navigation,origin) && tab.Core==core && core.Source==source;
                var tree=await core.CallDevToolsProtocolMethodAsync("Page.getFrameTree","{}");
                var frame=json.Deserialize<FrameReply>(tree).frameTree.frame;
                if (!current() || frame.securityOrigin!=origin || LoginVault.OriginFor(frame.url)!=origin) return null;
                var reply=await core.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld",
                    json.Serialize(new {frameId=frame.id,worldName="WebX logins"}));
                var world=json.Deserialize<WorldReply>(reply).executionContextId;
                if (!current() || world<=0) return null;
                if (await CallLoginForm(core,world,origin,automatic,null)!="ready" || !current()) return null;
                var login=vault.Read(account.Id);
                if (login==null || login.Origin!=origin || login.Username!=account.Username) return null;
                if (automatic && (!login.AutoLogin || !attemptedSignIns.Add(origin))) return null;
                return await CallLoginForm(core,world,origin,automatic,login);
            }
            catch (Exception) { return null; } // A navigation destroys the world. Never retry with a new document.
        }
    }
}
