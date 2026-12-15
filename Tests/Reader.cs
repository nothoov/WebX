using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        [STAThread] static int Main()
        {
            Program.Data = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixture");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Program.Data);
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", null);
            int result = 1;
            using (var timeout = new System.Threading.Timer(_ => Environment.Exit(2), null, 45000, -1))
            using (var app = new Browser(null))
            {
                var handle = app.Handle;
                app.BeginInvoke((Action)(async () => {
                    try { await app.TestReader(); result = 0; }
                    catch (Exception ex) { Console.Error.WriteLine(ex); }
                    finally { Application.ExitThread(); }
                }));
                Application.Run();
            }
            return result;
        }

        static void Check(bool ok, string label)
        {
            if (!ok) throw new Exception("Failed " + label);
            Console.WriteLine("PASS " + label);
        }

        static async Task WaitReader(CoreWebView2 page, string expression, string label)
        {
            for (int i = 0; i < 80; i++)
            {
                if (await page.ExecuteScriptAsync(expression) == "true") { Check(true, label); return; }
                await Task.Delay(40);
            }
            throw new Exception("Failed " + label);
        }

        async Task TestReader()
        {
            var options = new CoreWebView2EnvironmentOptions {
                AdditionalBrowserArguments = "--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
            };
            env = await CoreWebView2Environment.CreateAsync(null, Program.Data, options);
            Check(String.Equals(env.UserDataFolder, Program.Data, StringComparison.OrdinalIgnoreCase), "isolated profile");
            var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "article");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "index.html"), @"<!doctype html>
                <title>Sample</title><nav><p>SECRET</p></nav><article>
                <h1>Quiet morning</h1><p hidden>SECRET</p><p style='opacity:0'>SECRET</p>
                <section style='filter:blur(8px)'><p>SECRET</p></section>
                <section style='max-height:2px;overflow:hidden'><p>SECRET</p></section>
                <p>Listen <span style='visibility:hidden'>SECRET</span> to the <b>rain</b>. &lt;img src=x&gt;</p>
                </article><script>
                const article=document.querySelector('article');
                for(let i=0;i<72;i++) article.appendChild(document.createElement('p')).textContent='Sunshine spills from the clouds and the hills glow.';
                </script>");

            var view = new WebView2 { Width = 1000, Height = 700 };
            Controls.Add(view);
            await view.EnsureCoreWebView2Async(env);
            var page = view.CoreWebView2;
            page.SetVirtualHostNameToFolderMapping("reader.test", folder, CoreWebView2HostResourceAccessKind.DenyCors);
            var loaded = new TaskCompletionSource<bool>();
            page.NavigationCompleted += (s,e) => loaded.TrySetResult(e.IsSuccess);
            page.Navigate("https://reader.test/index.html");
            Check(await loaded.Task, "article loaded");
            active = new Tab { Id = 1, View = view, Url = page.Source, Ready = true };
            tabs.Add(active);
            ready = true;
            const string root = "document.querySelector('[data-webx-reader]')";
            await page.ExecuteScriptAsync("scrollTo(0,500); window.before=scrollY");
            HandleCommand(new Command { cmd="reader" });
            await WaitReader(page, "!!" + root, "Open Reader view");
            Check(await page.ExecuteScriptAsync("window.shadow=" + root + @".shadowRoot;
                window.box=shadow.querySelector('dialog');
                box.open && box.scrollHeight>box.clientHeight && shadow.querySelector('h1').textContent==='Quiet morning' &&
                box.textContent.includes('rain') && !box.textContent.includes('SECRET') && !box.querySelector('img')") == "true",
                "Headline, visible paragraphs, hidden sections excluded and no copied markup");
            Check(await page.ExecuteScriptAsync(@"window.buttons=shadow.querySelectorAll('button');
                window.past=box.dataset.theme; buttons[2].click(); buttons[1].click();
                box.dataset.theme!==past && getComputedStyle(box.querySelector('article')).fontSize==='22px'") == "true",
                "Reading theme and text size");
            KeysDown(view, new KeyEventArgs(Keys.Alt | Keys.R));
            await WaitReader(page, "!" + root + " && scrollY===before && before>0", "Alt+R restores original scroll position");
            Check(await page.ExecuteScriptAsync(ReaderScript.Value) == "\"open\"", "Reopen Reader view");
            await page.ExecuteScriptAsync(root + ".shadowRoot.querySelector('dialog').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
            await WaitReader(page, "!" + root, "Escape closes Reader view");
            await page.ExecuteScriptAsync("document.body.textContent='A login form'");
            Check(await page.ExecuteScriptAsync(ReaderScript.Value) == "\"empty\"", "Non-article stays unchanged");
        }
    }
}
