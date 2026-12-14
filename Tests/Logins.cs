using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    // Isolated profile. Only synthetic, local sign-in pages are used.
    sealed partial class Browser
    {
        [STAThread] static int Main()
        {
            Program.Data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",null);
            int result=1;
            using (var timeout=new System.Threading.Timer(_=>Environment.Exit(2),null,45000,-1))
            using (var app=new Browser(null))
            {
                var handle=app.Handle;
                app.BeginInvoke((Action)(async ()=>{
                    try { await app.TestLogins(); result=0; }
                    catch (Exception e) { Console.Error.WriteLine(e); }
                    finally { Application.ExitThread(); }
                }));
                Application.Run();
            }
            return result;
        }

        static void Check(bool ok,string label)
        {
            if (!ok) throw new Exception("Failed "+label);
            Console.WriteLine("PASS "+label);
        }

        async Task TestLogins()
        {
            const string origin="https://login.test";
            var options=new CoreWebView2EnvironmentOptions {
                AdditionalBrowserArguments="--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env=await CoreWebView2Environment.CreateAsync(null,Program.Data,options);
            Check(String.Equals(env.UserDataFolder,Program.Data,StringComparison.OrdinalIgnoreCase),"Isolated WebView2 test profile");
            var view=new WebView2 { Width=800, Height=500 };
            Controls.Add(view);
            await view.EnsureCoreWebView2Async(env);
            active=new Tab {Id=1,Ready=true,View=view,Url=origin+"/login.html",Navigation=1};
            var tab=active;
            var page=tab.Core;
            page.Settings.IsWebMessageEnabled=false;
            page.Settings.IsPasswordAutosaveEnabled=false;
            page.Settings.AreHostObjectsAllowed=false;
            await page.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled","{\"enabled\":true}");
            var folder=Directory.CreateDirectory(Path.Combine(Program.Data,"site")).FullName;
            File.WriteAllText(Path.Combine(folder,"login.html"),@"<!doctype html><form method=post action='/login'>
                <input name=email type=email autocomplete=username><input type=password autocomplete=current-password>
                <button type=submit>Sign in</button></form>
                <script>
                    const f=document.forms[0],u=f[0],p=f[1],b=f[2];
                    let submits=0;
                    f.onsubmit=e=>{ e.preventDefault(); submits++ };
                    function clearForm() {f.reset(); submits=0}
                    function filled(){return u.value==='fixture@example.test' && p.value==='fictional-123'}
                    function untouched(){return !p.value && !u.value && submits===0}
                </script>");
            page.SetVirtualHostNameToFolderMapping("login.test",folder,CoreWebView2HostResourceAccessKind.DenyCors);
            var loaded=new TaskCompletionSource<bool>();
            page.NavigationCompleted+=(s,e)=>loaded.TrySetResult(e.IsSuccess);
            page.Navigate(tab.Url);
            Check(await loaded.Task,"Local HTTPS sign-in page");
            var csv=Path.Combine(Program.Data,"synthetic.csv");
            File.WriteAllText(csv,"name,url,username,password,note\nFixture,https://login.test/,fixture@example.test,fictional-123,\n");
            Check(vault.Import(vault.Preview(csv))==1,"Import one synthetic CSV entry");
            CheckSavedLogin(tab);
            var entry=vault.List()[0];
            Check(HasLogin(tab) && !entry.AutoLogin,"Imported account shows a key with auto sign-in off");
            Check(await FillLogin(tab,1,entry,true)==null && await page.ExecuteScriptAsync("untouched()")=="true","No implicit sign-in");
            Check(await FillLogin(tab,1,entry,false)=="filled" && await page.ExecuteScriptAsync("filled() && submits===0")=="true","Manual fill does not submit");
            await page.ExecuteScriptAsync("clearForm()");
            vault.Save(entry.Id,origin,entry.Username,null,true);
            RefreshAccounts(true);
            var approved=vault.List()[0];
            Check(await FillLogin(tab,1,entry,false)==null,"Reject stale selections");
            tab.Private=true;
            Check(!HasLogin(tab) && await FillLogin(tab,1,approved,true)==null,"Private tab stays empty");
            tab.Private=false;
            tab.Busy=true;
            Check(await FillLogin(tab,1,approved,true)==null,"Nothing fills during navigation");
            tab.Busy=false;
            active=new Tab();
            Check(await FillLogin(tab,1,approved,true)==null,"No background sign-in");
            active=tab;
            Check(await FillLogin(tab,2,approved,true)==null,"Navigation ID mismatch");
            foreach (string url in new[]{"http://login.test/","https://other.test/","https://login.test:8443/"})
            {
                tab.Url=url;
                Check(!HasLogin(tab) && await FillLogin(tab,1,approved,true)==null,"Origin mismatch "+url);
            }
            tab.Url=page.Source;
            foreach (var change in new[]{
                "f.method='get'", "f.action='https://elsewhere.test/'", "b.formAction='https://elsewhere.test/'",
                "f.target='_blank'", "p.autocomplete='new-password'", "p.hidden=true", "p.readOnly=true",
                "f.append(p.cloneNode())","f.append(u.cloneNode())","u.value='typed@example.test'",
                "b.textContent='Register'", "p.style.opacity='0'"
            })
            {
                await page.ExecuteScriptAsync(change);
                Check(await FillLogin(tab,1,approved,true)!="submitted" && !attemptedSignIns.Contains(origin) && await page.ExecuteScriptAsync("!p.value && submits===0")=="true",
                    "Reject unsafe or ambiguous form "+change);
                await page.ExecuteScriptAsync("while(f.children.length>3)f.lastChild.remove(); clearForm(); f.method='post'; f.action='/login'; f.target='_self'; b.removeAttribute('formaction'); p.autocomplete='current-password'; p.readOnly=p.hidden=false; p.style.opacity='1'; b.textContent='Sign in'");
            }
            CheckSavedLogin(tab);
            for (int i=0; i<80 && await page.ExecuteScriptAsync("filled() && submits===1")!="true"; i++) await Task.Delay(40);
            Check(await page.ExecuteScriptAsync("filled() && submits===1")=="true","Approved account signs in on one standard form");
            await page.ExecuteScriptAsync("clearForm()");
            Check(await FillLogin(tab,1,approved,true)==null && await page.ExecuteScriptAsync("untouched()")=="true","No repeated auto-submission");
            Check(await FillLogin(tab,1,approved,false)=="filled" && await page.ExecuteScriptAsync("filled() && submits===0")=="true","User can still fill manually");
            await page.ExecuteScriptAsync("clearForm();u.hidden=true");
            Check(await FillLogin(tab,1,approved,false)=="filled" && await page.ExecuteScriptAsync("p.value==='fictional-123' && !u.value && submits===0")=="true","User can fill a separate password step without submitting it");
            Check(!page.Settings.IsWebMessageEnabled && !page.Settings.AreHostObjectsAllowed,"Website has no access to host messaging");
        }
    }
}
