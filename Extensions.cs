using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        bool extensionsBusy;
        CancellationTokenSource storeRequest;
        static string ExtensionRoot { get { return Path.Combine(Program.Data,"Extensions"); } }

        // These two built-in WebView2 components also appear in the snapshot
        // of a fresh profile. Do not offer controls for runtime components.
        static bool ManagedExtension(CoreWebView2BrowserExtension extension)
        {
            return extension.Id != "dgiklkfkllikcanfonkcabmbdfmgleag" && // Microsoft Clipboard
                   extension.Id != "mhjfbmdgcfjbbpaeojofohoefgiehjai";   // Edge PDF Viewer
        }

        bool RegularWindow()
        {
            return !IsDisposed && !privateWindow && active != null && !active.Private;
        }

        bool OnStoreListing(string id,int tabId)
        {
            return RegularWindow() && active.Id==tabId && !active.Busy && active.Core!=null &&
                !String.IsNullOrEmpty(id) && ExtensionStore.ListingId(active.Url)==id &&
                ExtensionStore.ListingId(active.Core.Source)==id;
        }

        async void Extensions(string action, string id,int tabId,int anchorX,int anchorY)
        {
            var clickedView = (action=="popup" || action=="click") && RegularWindow() && tabId==active.Id ? active.Core : null;
            if (action=="cancelStore")
            {
                if(storeRequest!=null)storeRequest.Cancel();
                return;
            }
            if (!RegularWindow())
            {
                Send(new { kind = "extensions", items = new object[0] });
                if (action != "list" && action!="toolbar") Notify("Manage extensions in a regular tab.");
                return;
            }
            if (!extensionsReady)
            {
                Send(new { kind = "extensions", items = new object[0] });
                Notify("Close all WebX windows and reopen WebX to enable extension support.");
                return;
            }
            if (extensionsBusy)
            {
                if (action != "list" && action!="toolbar") Notify("Wait for the current extension action to finish.");
                return;
            }
            if(action=="store" && !OnStoreListing(id,tabId)) { Notify("Open the extension’s store listing and try again."); return; }
            if(action=="toolbar" && !Directory.Exists(ExtensionRoot) && active.Core==null) return;
            extensionsBusy = true;
            WebView2 temporary = null;
            string status = "";
            try
            {
                var tab = tabs.FirstOrDefault(t => !t.Private && t.Core != null);
                CoreWebView2Profile profile;
                if (tab != null) profile = tab.Core.Profile;
                else
                {
                    temporary = new WebView2 { Visible = false, AllowExternalDrop = false };
                    Controls.Add(temporary);
                    var options = env.CreateCoreWebView2ControllerOptions();
                    options.ProfileName = "Browser";
                    options.IsInPrivateModeEnabled = false;
                    await temporary.EnsureCoreWebView2Async(env, options);
                    if (!RegularWindow()) return;
                    profile = temporary.CoreWebView2.Profile;
                }
                if (profile.IsInPrivateModeEnabled ||
                    !String.Equals(profile.ProfileName, "Browser", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException();

                var installed = await profile.GetBrowserExtensionsAsync();
                if (!RegularWindow()) return;
                try
                {
                    if (action=="store")
                    {
                        if(!OnStoreListing(id,tabId))return;
                        storeRequest = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                        Send(new {kind="extensionProgress",id});
                        var package=await ExtensionStore.Fetch(id,env.BrowserVersionString,ExtensionRoot,storeRequest.Token);
                        status=await InstallExtension(profile,package,"Chrome Web Store · "+id,id,tabId);
                    }
                    else if (action == "add" || action == "zip")
                    {
                        status = await AddExtension(profile,action == "zip");
                    }
                    else if (action == "enable" || action == "disable" || action == "remove" ||
                             action == "popup" || action == "options" || action=="click")
                    {
                        var extension = installed.FirstOrDefault(x => x.Id == id && ManagedExtension(x));
                        if (extension == null) status = "This extension is no longer installed.";
                        else if (action=="click")
                        {
                            if(!extension.IsEnabled || !ExtensionPackage.Read(ExtensionRoot,id).action)
                                status="This extension action is unavailable.";
                            else if(clickedView==null || active.Id!=tabId || active.Core!=clickedView)
                                status="Open a website to run this extension.";
                            else status=await RunExtensionAction(clickedView,id);
                            if(status!="") Notify(status);
                        }
                        else if (action == "popup" || action == "options")
                        {
                            var pages = ExtensionPackage.Read(ExtensionRoot,id);
                            string url = ExtensionPackage.PageUrl(id,action=="popup" ? pages.popup : pages.options);
                            if (action=="popup" && tabId!=0 && (active.Id!=tabId || active.Core!=clickedView)) return;
                            if (extension.IsEnabled && url != null) ShowExtension(extension.Name,id,url,action=="popup",anchorX,anchorY,clickedView);
                            else status = "This extension page is unavailable.";
                        }
                        else if (action == "remove")
                        {
                            string question = "Remove this extension from all regular WebX windows?\r\n\r\n" +
                                ExtensionText(extension.Name) + "\r\n" + extension.Id +
                                "\r\n\r\nThe original extension folder will stay on disk.";
                            if (MessageBox.Show(this, question, "Remove extension?", MessageBoxButtons.YesNo,
                                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes &&
                                RegularWindow())
                            {
                                using(var change=ExtensionChange())
                                {
                                    await extension.RemoveAsync();
                                    ExtensionPackage.Remember(ExtensionRoot,id,null);
                                }
                                status = "Removed. Reload open pages to clear its changes.";
                            }
                        }
                        else
                        {
                            using(var change=ExtensionChange()) await extension.EnableAsync(action == "enable");
                            status = "Reload open pages to apply this change.";
                        }
                    }
                }
                catch (OperationCanceledException) { status = "Extension download canceled or timed out."; }
                catch (HttpRequestException) { status = "Can’t reach the Chrome Web Store. Check your connection and retry."; }
                catch (InvalidDataException ex) { status = ex.Message; }
                catch (UnauthorizedAccessException) { status = "WebX needs access to the extension files. Check folder permissions."; }
                catch (IOException) { status = "Couldn’t read the extension. Check the file location and try a shorter path."; }
                catch (Exception)
                {
                    status = action == "add" || action == "zip" || action == "store"
                        ? "WebView2 couldn’t load this extension. Check the manifest and use a compatible Manifest V3 release."
                        : "WebX couldn’t change this extension.";
                }

                // WebView2 returns a snapshot. Read it again after a change.
                if(action=="store" && status!="" && !IsDisposed)Notify(status);
                if (action != "list" && action!="toolbar" && action!="popup" && action!="options")
                    installed = await profile.GetBrowserExtensionsAsync();
                if (!RegularWindow()) return;
                int iconBudget=2000000;
                var items = installed.Where(ManagedExtension)
                    .Select(x => {
                        var pages = ExtensionPackage.Read(ExtensionRoot,x.Id);
                        string icon=null;
                        if(pages.icon!=null && pages.icon.Length<=iconBudget)
                        {
                            icon=pages.icon;
                            iconBudget-=icon.Length;
                        }
                        return new { id = x.Id, name = ExtensionText(x.Name), enabled = x.IsEnabled,
                            icon, pages.version, pages.store, pages.reviewVersion, pages.action, compatibility=pages.Compatibility(),
                            popup = ExtensionPackage.PageUrl(x.Id,pages.popup) != null,
                            options = ExtensionPackage.PageUrl(x.Id,pages.options) != null };
                    })
                    .OrderBy(x => x.name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                Send(new { kind = "extensions", items, status, action });
            }
            catch (Exception)
            {
                if (!IsDisposed)
                {
                    const string message = "Couldn’t read extensions. Reopen WebX and try again.";
                    Send(new { kind = "extensions", items = new object[0], status = message });
                    if(action=="store")Notify(message);
                }
            }
            finally
            {
                extensionsBusy = false;
                if(storeRequest!=null)
                {
                    storeRequest.Dispose();
                    storeRequest=null;
                    if(!IsDisposed)Send(new {kind="extensionProgress",id=""});
                }
                if (temporary != null) temporary.Dispose();
            }
        }

        async Task<string> RunExtensionAction(CoreWebView2 clickedView,string id)
        {
            if(!RegularWindow() || active.Core!=clickedView || active.Busy)return "Wait for the page to load.";
            var tab=active;
            var navigation=tab.Navigation;
            using(var helper=new WebView2 {Visible=false,AllowExternalDrop=false})
            try
            {
                Controls.Add(helper);
                var options=env.CreateCoreWebView2ControllerOptions();
                options.ProfileName="Browser";
                await helper.EnsureCoreWebView2Async(env,options);
                if(!RegularWindow() || active!=tab || active.Core!=clickedView || tab.Navigation!=navigation)return "";
                var core=helper.CoreWebView2;
                core.Settings.AreHostObjectsAllowed=false;
                core.Settings.IsWebMessageEnabled=false;
                core.Settings.IsPasswordAutosaveEnabled=false;
                core.Settings.IsGeneralAutofillEnabled=false;
                core.NavigationStarting+=(s,e)=>e.Cancel=e.Uri!="chrome-extension://"+id+"/webx-action.html" ||
                    !RegularWindow() || active!=tab || tab.Core!=clickedView || tab.Navigation!=navigation;
                core.NewWindowRequested+=(s,e)=>e.Handled=true;
                core.DownloadStarting+=(s,e)=>e.Cancel=true;
                core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
                core.PermissionRequested+=(s,e)=>{e.SavesInProfile=false;e.State=CoreWebView2PermissionState.Deny;};
                return await ExtensionTarget.Click(clickedView,core,id);
            }
            catch(Exception){return "WebX couldn’t run this extension on the current page.";}
        }

        // An extension page has its own controller in the regular profile.
        // It must never inherit the WebX interface's host bridge.
        async void ShowExtension(string name,string id,string url,bool popup,int x,int y,CoreWebView2 clickedView)
        {
            var page = new Form {
                Text="WebX extension · "+ExtensionText(name), Icon=Icon,
                StartPosition=FormStartPosition.CenterParent, ShowInTaskbar=false,
                ClientSize=popup ? new Size(420,560) : new Size(800,620),
                AutoScaleDimensions=new SizeF(96,96), AutoScaleMode=AutoScaleMode.Dpi
            };
            var view=new WebView2 { Dock=DockStyle.Fill, AllowExternalDrop=false };
            page.Controls.Add(view);
            if(popup && x>0 && y>0)
            {
                var anchor=chrome.PointToScreen(new Point(x,y));
                var area=Screen.FromPoint(anchor).WorkingArea;
                page.StartPosition=FormStartPosition.Manual;
                page.FormBorderStyle=FormBorderStyle.SizableToolWindow;
                page.Shown+=(s,e)=>{
                    page.Width=Math.Min(page.Width,area.Width);
                    page.Height=Math.Min(page.Height,Math.Max(180,area.Bottom-anchor.Y));
                    page.Location=new Point(Math.Max(area.Left,Math.Min(area.Right,anchor.X)-page.Width),
                        Math.Max(area.Top,Math.Min(area.Bottom-page.Height,anchor.Y)));
                };
                page.Deactivate+=(s,e)=>Later(()=>{if(!page.IsDisposed && !page.ContainsFocus)page.Close();});
                view.KeyDown+=(s,e)=>{ if(e.KeyCode==Keys.Escape)Later(()=>{if(!page.IsDisposed)page.Close();}); };
            }
            page.Show(this);
            try
            {
                var options=env.CreateCoreWebView2ControllerOptions();
                options.ProfileName="Browser";
                await view.EnsureCoreWebView2Async(env,options);
                if (page.IsDisposed) return;
                var core=view.CoreWebView2;
                core.Settings.AreHostObjectsAllowed=false;
                core.Settings.IsWebMessageEnabled=false;
                core.Settings.IsPasswordAutosaveEnabled=false;
                core.Settings.IsGeneralAutofillEnabled=false;
                if(popup && clickedView!=null)
                {
                    await ExtensionTarget.Bind(clickedView,core,id);
                    if(page.IsDisposed)return;
                    if(!RegularWindow() || active.Core!=clickedView){page.Close();return;}
                }
                core.NavigationStarting+=(s,e)=>e.Cancel=!e.Uri.StartsWith("chrome-extension://"+id+"/",StringComparison.Ordinal);
                core.NewWindowRequested+=(s,e)=>e.Handled=true;
                core.DownloadStarting+=(s,e)=>e.Cancel=true;
                core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
                core.PermissionRequested+=(s,e)=>{e.SavesInProfile=false;e.State=CoreWebView2PermissionState.Deny;};
                core.WindowCloseRequested+=(s,e)=>Later(()=>page.Close());
                core.NavigationCompleted+=(s,e)=>{
                    if (!e.IsSuccess && e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                        Later(()=>{if(!page.IsDisposed)page.Close();Notify("This extension page couldn’t load.");});
                };
                core.Navigate(url);
            }
            catch (Exception)
            {
                if (page.IsDisposed) return;
                page.Close();
                if (!IsDisposed) Notify("WebX couldn’t open this extension page.");
            }
        }

        static string ExtensionText(string value)
        {
            return Regex.Replace(value ?? "", @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]", " ").Trim();
        }

        static object[] ManifestArray(Dictionary<string, object> manifest, string key)
        {
            object value;
            if (!manifest.TryGetValue(key, out value)) return new object[0];
            var items = value as object[];
            if (items == null) throw new InvalidDataException();
            return items;
        }

        string ExtensionSummary(string folder, ExtensionPackage package)
        {
            var data = json.DeserializeObject(package.Manifest) as Dictionary<string, object>;
            if (data == null || !data.ContainsKey("name") || !data.ContainsKey("version"))
                throw new InvalidDataException();
            var summary = new StringBuilder();
            summary.AppendLine(ExtensionText(package.Name) + "  " + ExtensionText(data["version"] as string));
            summary.AppendLine(ExtensionText(folder));
            bool listed = false;
            foreach (string key in new[] { "permissions", "host_permissions", "optional_permissions", "optional_host_permissions" })
            {
                var entries = ManifestArray(data, key);
                if (entries.Length == 0) continue;
                listed = true;
                summary.AppendLine().AppendLine(key.Replace('_', ' ').ToUpperInvariant());
                foreach (var entry in entries)
                    summary.AppendLine(ExtensionText(entry as string ?? json.Serialize(entry)));
            }
            var scripts = ManifestArray(data, "content_scripts");
            if (scripts.Length > 0)
            {
                summary.AppendLine().AppendLine("CONTENT SCRIPT MATCHES");
                foreach (var script in scripts)
                    foreach (var match in ManifestArray((Dictionary<string, object>)script, "matches"))
                        summary.AppendLine(ExtensionText(match as string));
            }
            if (scripts.Length == 0 && !listed)
                summary.AppendLine().AppendLine("No permissions listed in the manifest.");
            return summary.ToString();
        }

        async Task<string> AddExtension(CoreWebView2Profile profile, bool zip)
        {
            string source;
            if (zip)
            {
                using (var file = new OpenFileDialog { Title="Choose a browser extension", Filter="Extension ZIP (*.zip)|*.zip" })
                {
                    if (file.ShowDialog(this)!=DialogResult.OK) return "";
                    source=file.FileName;
                }
            }
            else
            {
                using (var picker = new FolderBrowserDialog {
                    Description = "Choose the unpacked extension folder containing manifest.json",
                    ShowNewFolderButton = false
                })
                {
                    if (picker.ShowDialog(this)!=DialogResult.OK) return "";
                    source=picker.SelectedPath;
                }
            }
            var package = await Task.Run(()=>ExtensionPackage.Prepare(source,zip,ExtensionRoot));
            return await InstallExtension(profile,package,source,null,0);
        }

        async Task<string> InstallExtension(CoreWebView2Profile profile,ExtensionPackage package,string source,string storeId,int tabId)
        {
            bool installed = false;
            try
            {
                if(storeId!=null)
                {
                    storeRequest.Token.ThrowIfCancellationRequested();
                    if(!OnStoreListing(storeId,tabId))return "Installation canceled. Return to the original listing to try again.";
                    storeRequest.CancelAfter(Timeout.Infinite);
                }
                if (!RegularWindow() || !TrustExtension(ExtensionSummary(source,package),package.Links.archive!=null,storeId!=null) ||
                    !RegularWindow() || (storeId!=null && !OnStoreListing(storeId,tabId))) return "";
                if (File.ReadAllText(Path.Combine(package.Folder,"manifest.json")) != package.Manifest)
                    return "The extension manifest changed. Select the folder again to review it.";
                ExtensionTarget.Prepare(package);
                package.Links.contextReady=true;
                package.Links.targetVersion=2;
                using(var change=ExtensionChange())
                {
                    CoreWebView2BrowserExtension added;
                    try { added = await profile.AddBrowserExtensionAsync(package.Folder); }
                    catch (UnauthorizedAccessException)
                    {
                        return "WebView2 rejected a reserved file or folder name. Try the developer’s release ZIP without store metadata.";
                    }
                    catch (FileNotFoundException)
                    {
                        return "WebView2 couldn’t read a valid manifest.json. Check that this is a built extension.";
                    }
                    if(storeId!=null && added.Id!=storeId)
                    {
                        await added.RemoveAsync();
                        return "WebView2 returned a different extension ID. WebX removed the extension.";
                    }
                    installed = true;
                    try { ExtensionPackage.Remember(ExtensionRoot,added.Id,package.Links); }
                    catch (Exception) { return "Extension added, but WebX couldn’t save its controls. Check local storage."; }
                    return "Extension added. Reload open pages to apply it.";
                }
            }
            finally
            {
                if (!installed) ExtensionPackage.DeleteCopy(ExtensionRoot,package.Links);
            }
        }

        bool TrustExtension(string details, bool zip, bool store, bool update=false)
        {
            using (var dialog = new Form {
                Text = update ? "Review extension update" : "Trust this extension?", Icon = Icon, ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 435),
                Font = SystemFonts.MessageBoxFont, AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi
            })
            {
                var warning = new Label { Left = 18, Top = 16, Width = 484, Height = 78, UseMnemonic = false,
                    Text = update ? "This update changes permissions or extension capabilities. Review the requested access below. Cancel to keep the installed version." :
                        "Only add extensions from a source you trust. This extension will start immediately " +
                        "and may read or change your browsing data. Review the requested permissions below. " +
                        "A matching extension ID replaces the installed copy." };
                var info = new TextBox { Left = 18, Top = 94, Width = 484, Height = 245, Multiline = true,
                    ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = details, BackColor = SystemColors.Window };
                var note = new Label { Left = 18, Top = 351, Width = 484, Height = 30,
                    Text = store ? "Signed store package. WebX adapts compatible popups and workers for the selected tab." :
                        zip ? "WebX keeps a local copy. You can move the ZIP after installing." :
                        "Keep the extension folder in place. WebX loads it directly." };
                var accept = new Button { Text = update ? "Update" : "Trust and add", DialogResult = DialogResult.Yes,
                    Left = 272, Top = 386, Width = 120, Height = 32 };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel,
                    Left = 402, Top = 386, Width = 100, Height = 32 };
                dialog.Controls.AddRange(new Control[] { warning, info, note, accept, cancel });
                dialog.AcceptButton = dialog.CancelButton = cancel;
                dialog.ActiveControl = cancel;
                return dialog.ShowDialog(this) == DialogResult.Yes;
            }
        }
    }
}
