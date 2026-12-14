using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// Exercises the WebView2 APIs used by WebX with an unpacked MV3 fixture.
sealed class ExtensionSmoke : Form
{
    const string Url = "https://extension.test/index.html";
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Profile = Path.Combine(Root, "Profile");
    static readonly string SiteFolder = Path.Combine(Root, "site");
    static readonly string Extension = Path.Combine(Root, "extension");
    CoreWebView2Environment env;

    [STAThread] static int Main(string[] args)
    {
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Profile);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", null);
        Environment.SetEnvironmentVariable("WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER", null);
        int result = 1;
        using (var timer = new System.Threading.Timer(_ => Environment.Exit(2), null, 45000, -1))
        using (var app = new ExtensionSmoke())
        {
            var handle = app.Handle;
            app.BeginInvoke((Action)(async () => {
                try { await app.RunTest(args.Single() == "install"); result = 0; }
                catch (Exception e) { Console.Error.WriteLine(e); }
                finally { Application.ExitThread(); }
            }));
            Application.Run();
        }
        return result;
    }

    static void Fixture()
    {
        Directory.CreateDirectory(SiteFolder);
        Directory.CreateDirectory(Extension);
        File.WriteAllText(Path.Combine(SiteFolder, "index.html"), "<!doctype html><title>fixture</title>");
        File.WriteAllText(Path.Combine(Extension, "manifest.json"), @"{
            ""manifest_version"":3, ""version"":""1.0"", ""name"":""WebX fixture"",
            ""content_scripts"":[{""matches"":[""https://extension.test/*""],
                ""js"":[""mark.js""], ""run_at"":""document_end""}],
            ""action"":{""default_popup"":""popup.html""}, ""permissions"":[""storage""]
        }");
        File.WriteAllText(Path.Combine(Extension, "mark.js"), "document.title = 'marked';");
        File.WriteAllText(Path.Combine(Extension, "popup.html"), "<!doctype html><script src='popup.js'></script>");
        File.WriteAllText(Path.Combine(Extension, "popup.js"), @"(async () => {
            await chrome.storage.local.set({id: chrome.runtime.id});
            document.title = (await chrome.storage.local.get('id')).id;
        })();");
    }

    async Task<WebView2> NewView(string name)
    {
        var view = new WebView2 { Visible = false, AllowExternalDrop = false };
        Controls.Add(view);
        var options = env.CreateCoreWebView2ControllerOptions();
        options.ProfileName = name;
        options.IsInPrivateModeEnabled = name == "Private";
        await view.EnsureCoreWebView2Async(env, options);
        var page = view.CoreWebView2;
        if (page.Profile.ProfileName != name || page.Profile.IsInPrivateModeEnabled != (name == "Private"))
            throw new Exception("Unexpected browsing profile");
        page.Settings.IsWebMessageEnabled = false;
        page.Settings.AreHostObjectsAllowed = false;
        page.SetVirtualHostNameToFolderMapping("extension.test", SiteFolder, CoreWebView2HostResourceAccessKind.DenyCors);
        return view;
    }

    static async Task Check(WebView2 view, string target, string title, string label)
    {
        var page = view.CoreWebView2;
        var done = new TaskCompletionSource<bool>();
        EventHandler<CoreWebView2NavigationCompletedEventArgs> loaded = (s, e) => done.TrySetResult(e.IsSuccess);
        page.NavigationCompleted += loaded;
        try
        {
            if (target == null) page.Reload();
            else page.Navigate(target);
            if (await Task.WhenAny(done.Task, Task.Delay(5000)) != done.Task || !await done.Task)
                throw new Exception("Navigation failed for " + label);
        }
        finally { page.NavigationCompleted -= loaded; }
        // Content scripts run at document_end. The popup also reads asynchronous storage.
        for (int i = 0; i < 60 && page.DocumentTitle != title; i++) await Task.Delay(50);
        string actual = await page.ExecuteScriptAsync("document.title");
        if (actual != "\"" + title + "\"") throw new Exception("Failed " + label + ", title was " + actual);
        Console.WriteLine("PASS " + label);
    }

    async Task RunTest(bool install)
    {
        if (install) Fixture();
        var options = new CoreWebView2EnvironmentOptions {
            AreBrowserExtensionsEnabled = true,
            AdditionalBrowserArguments = "--disable-background-networking --no-proxy-server --host-resolver-rules=\"MAP * ~NOTFOUND\""
        };
        env = await CoreWebView2Environment.CreateAsync(null, Profile, options);
        if (!String.Equals(env.UserDataFolder, Profile, StringComparison.OrdinalIgnoreCase))
            throw new Exception("Unexpected profile root");
        var exited = new TaskCompletionSource<bool>();
        env.BrowserProcessExited += (s, e) => exited.TrySetResult(true);
        using (var ui = await NewView("Interface"))
        {
            // The extension manager may be the first consumer of the regular profile.
            if (install)
            {
                using (var temporary = await NewView("Browser"))
                    await temporary.CoreWebView2.Profile.AddBrowserExtensionAsync(Extension);
            }

            using (var tab = await NewView("Browser"))
            {
                var profile = tab.CoreWebView2.Profile;
                var item = (await profile.GetBrowserExtensionsAsync()).Single(x => x.Name == "WebX fixture");
                if (!item.IsEnabled) throw new Exception("Fixture unexpectedly disabled");
                await Check(tab, Url, "marked", install ? "After temporary controller disposal" : "After process restart");
                if (install)
                {
                    await Check(ui, Url, "fixture", "Interface isolation");
                    using (var hidden = await NewView("Private"))
                        await Check(hidden, Url, "fixture", "Private isolation");
                    using (var popup = await NewView("Browser"))
                        await Check(popup, "chrome-extension://" + item.Id + "/popup.html", item.Id, "Standalone popup and storage");
                    await item.EnableAsync(false);
                    await Check(tab, null, "fixture", "Disable and reload");
                    item = (await profile.GetBrowserExtensionsAsync()).Single(x => x.Id == item.Id);
                    await item.EnableAsync(true);
                    await Check(tab, null, "marked", "Enable and reload");
                    using (var next = await NewView("Browser"))
                        await Check(next, Url, "marked", "New regular tab");
                }
                else
                {
                    await item.RemoveAsync();
                    await Check(tab, null, "fixture", "Remove and reload");
                    var added = await profile.AddBrowserExtensionAsync(Extension);
                    await Check(tab, null, "marked", "Add to open tab and reload");
                    await added.RemoveAsync();
                }
            }
        }
        // The second run must start a new browser process with the saved profile.
        if (await Task.WhenAny(exited.Task, Task.Delay(10000)) != exited.Task)
            throw new Exception("WebView2 did not exit");
    }
}
