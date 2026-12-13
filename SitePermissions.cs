using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PermissionKind = Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind;
using PermissionState = Microsoft.Web.WebView2.Core.CoreWebView2PermissionState;

namespace WebX
{
    sealed partial class Browser
    {
        // Match an exact WebView2 origin, including scheme and non-default port.
        // Never expand to sibling domains or use a frame-supplied address.
        static string PermissionOrigin(string address)
        {
            Uri uri;
            if (String.IsNullOrEmpty(address) || !Uri.TryCreate(address,UriKind.Absolute,out uri) ||
                (uri.Scheme!="https" && uri.Scheme!="http") || String.IsNullOrEmpty(uri.Host) ||
                !String.IsNullOrEmpty(uri.UserInfo) || uri.HostNameType==UriHostNameType.Basic) return null;
            string host = uri.IdnHost.ToLowerInvariant();
            if (uri.HostNameType==UriHostNameType.IPv6) host="["+host.Trim('[',']')+"]";
            return uri.Scheme + "://" + host + (uri.IsDefaultPort ? "" : ":"+uri.Port);
        }

        // Only these controls can be changed by the private shell bridge.
        static readonly PermissionKind[] ManagedKinds = {
            PermissionKind.Camera, PermissionKind.Microphone, PermissionKind.Geolocation,
            PermissionKind.Notifications, PermissionKind.ClipboardRead, PermissionKind.Autoplay,
            PermissionKind.MultipleAutomaticDownloads, PermissionKind.OtherSensors,
            PermissionKind.LocalFonts, PermissionKind.WindowManagement, PermissionKind.PersistentStorage,
            PermissionKind.MidiSystemExclusiveMessages, PermissionKind.FileReadWrite
        };

        static async Task<Dictionary<string,Dictionary<string,string>>> ReadSitePermissions(
            CoreWebView2Profile profile, string only)
        {
            var entries = new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
            foreach (var setting in await profile.GetNonDefaultPermissionSettingsAsync())
            {
                var kind = setting.PermissionKind;
                if (!ManagedKinds.Contains(kind)) continue;
                string origin = PermissionOrigin(setting.PermissionOrigin);
                if (origin==null || (only!=null && only!=origin)) continue;
                if (!entries.ContainsKey(origin)) entries[origin] = new Dictionary<string,string>();
                entries[origin][kind.ToString()] = setting.PermissionState.ToString();
            }
            return entries;
        }

        bool permissionWrite;
        async Task ManagePermissions(Tab t, Command c)
        {
            if (t!=active || c.id!=t.Id || (c.field!="settings" && c.field!="site")) return;
            bool site = c.field=="site", writing=c.value!="list";
            string origin = c.url ?? "";
            var navigation = t.Navigation;
            var view = t.View;
            Func<bool> valid = () => !IsDisposed && active==t && t.View==view && t.Navigation==navigation &&
                (site ? t.Core!=null && !t.Busy && origin==PermissionOrigin(t.Url) &&
                        origin==PermissionOrigin(t.Core.Source)
                      : t.Core==null && (!writing || catalog));
            Action<string> fail = message => {
                if (!IsDisposed && t==active)
                    Send(new {kind="permissions", id=t.Id, token=c.selection, error=message});
            };
            if (writing && permissionWrite) {fail("Wait for the previous change and refresh.");return;}
            if (writing) permissionWrite=true;
            WebView2 temporary=null;
            try
            {
                if (!valid()) {fail("The page changed. Refresh the permissions list.");return;}
                if ((site || writing) && (origin.Length==0 || origin!=PermissionOrigin(origin)))
                    throw new InvalidOperationException();
                var source = site ? t : tabs.FirstOrDefault(a => a.Private==t.Private && a.Core!=null);
                CoreWebView2Profile profile;
                string name = t.Private ? "Private" : "Browser";
                if (source!=null) profile=source.Core.Profile;
                else
                {
                    // Settings may be the only tab. Read the same profile websites use,
                    // never the WebX Interface profile or the other browsing mode.
                    temporary = new WebView2 {Visible=false,AllowExternalDrop=false};
                    Controls.Add(temporary);
                    var options=env.CreateCoreWebView2ControllerOptions();
                    options.ProfileName=name;
                    options.IsInPrivateModeEnabled=t.Private;
                    await temporary.EnsureCoreWebView2Async(env,options);
                    if (!valid()) return;
                    profile=temporary.CoreWebView2.Profile;
                }
                if (profile.IsInPrivateModeEnabled!=t.Private ||
                    !String.Equals(profile.ProfileName,name,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException();

                var entries=await ReadSitePermissions(profile,site ? origin : null);
                if (writing)
                {
                    if (!valid()) {fail("The page changed. Refresh the permissions list.");return;}
                    // Settings can only edit previously saved origins. New exceptions
                    // require the exact current page via the address bar.
                    if (!site && !entries.ContainsKey(origin)) {fail("No saved permissions remain for this site.");return;}
                    if (c.value=="reset")
                    {
                        Dictionary<string,string> saved;
                        if (entries.TryGetValue(origin,out saved))
                            foreach (var kind in ManagedKinds)
                            {
                                if (!valid()) {fail("Refresh to check the remaining permissions.");return;}
                                if (saved.ContainsKey(kind.ToString()))
                                    await profile.SetPermissionStateAsync(kind,origin,PermissionState.Default);
                            }
                    }
                    else
                    {
                        var kind=ManagedKinds.FirstOrDefault(k=>k.ToString()==c.value);
                        if (kind==PermissionKind.UnknownPermission || c.index<0 || c.index>2)
                            throw new InvalidOperationException();
                        if (c.index==1 && !origin.StartsWith("https://",StringComparison.Ordinal))
                        { fail("WebX only saves Allow for HTTPS sites."); return; }
                        var state=c.index==0?PermissionState.Default:c.index==1?PermissionState.Allow:PermissionState.Deny;
                        await profile.SetPermissionStateAsync(kind,origin,state);
                    }
                    entries=await ReadSitePermissions(profile,site ? origin : null);
                    // Read back the effective state. Runtime policy can override
                    // a requested choice without granting the requested access.
                    Dictionary<string,string> actual;
                    bool found=entries.TryGetValue(origin,out actual);
                    string recorded;
                    bool accepted=c.value=="reset" ? !found :
                        c.index==0 ? !found || !actual.ContainsKey(c.value) :
                        found && actual.TryGetValue(c.value,out recorded) &&
                            recorded==(c.index==1 ? "Allow" : "Deny");
                    if (!accepted) {fail("The browser didn’t save this change. Refresh to check the current settings.");return;}
                }
                if (valid()) Send(new {kind="permissions", id=t.Id, token=c.selection, entries, changed=writing});
                else fail("The page changed. Refresh to check permissions.");
            }
            catch (Exception)
            {
                fail("WebX couldn’t read or update permissions. Refresh to check the current settings.");
            }
            finally
            {
                if (writing) permissionWrite=false;
                if (temporary!=null) temporary.Dispose();
            }
        }
    }
}
