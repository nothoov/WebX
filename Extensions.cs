using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WebX
{
    sealed partial class Browser
    {
        bool extensionsBusy;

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

        async void Extensions(string action, string id)
        {
            if (!RegularWindow())
            {
                Send(new { kind = "extensions", items = new object[0] });
                if (action != "list") Notify("Manage extensions in a regular tab.");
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
                if (action != "list") Notify("Wait for the current extension action to finish.");
                return;
            }
            extensionsBusy = true;
            WebView2 temporary = null;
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
                    if (action == "add")
                    {
                        string folder = ChooseExtension();
                        if (folder != null && RegularWindow())
                        {
                            await profile.AddBrowserExtensionAsync(folder);
                            Notify("Extension added. Reload open pages to run its content scripts.");
                        }
                    }
                    else if (action == "enable" || action == "disable" || action == "remove")
                    {
                        var extension = installed.FirstOrDefault(x => x.Id == id && ManagedExtension(x));
                        if (extension == null) Notify("This extension is no longer installed.");
                        else if (action == "remove")
                        {
                            string question = "Remove this extension from all regular WebX windows?\r\n\r\n" +
                                ExtensionText(extension.Name) + "\r\n" + extension.Id +
                                "\r\n\r\nThe original extension folder will stay on disk.";
                            if (MessageBox.Show(this, question, "Remove extension?", MessageBoxButtons.YesNo,
                                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes &&
                                RegularWindow()) await extension.RemoveAsync();
                        }
                        else await extension.EnableAsync(action == "enable");
                    }
                }
                catch (Exception)
                {
                    Notify(action == "add" ? "Couldn’t load this extension. Check its manifest and WebView2 compatibility."
                                            : "WebX couldn’t change this extension.");
                }

                // WebView2 returns a snapshot. Read it again after a change.
                if (action != "list") installed = await profile.GetBrowserExtensionsAsync();
                if (!RegularWindow()) return;
                var items = installed.Where(ManagedExtension)
                    .Select(x => new { id = x.Id, name = ExtensionText(x.Name), enabled = x.IsEnabled })
                    .OrderBy(x => x.name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                Send(new { kind = "extensions", items });
            }
            catch (Exception)
            {
                if (!IsDisposed)
                {
                    Send(new { kind = "extensions", items = new object[0] });
                    Notify("Couldn’t read extensions for the regular WebX profile.");
                }
            }
            finally
            {
                extensionsBusy = false;
                if (temporary != null) temporary.Dispose();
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

        string ExtensionSummary(string folder, string manifestText)
        {
            var data = json.DeserializeObject(manifestText) as Dictionary<string, object>;
            if (data == null || !data.ContainsKey("name") || !data.ContainsKey("version"))
                throw new InvalidDataException();
            var summary = new StringBuilder();
            summary.AppendLine(ExtensionText(data["name"] as string) + "  " + ExtensionText(data["version"] as string));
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

        string ChooseExtension()
        {
            string folder;
            using (var picker = new FolderBrowserDialog {
                Description = "Choose the unpacked extension folder containing manifest.json",
                ShowNewFolderButton = false
            })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return null;
                folder = picker.SelectedPath;
            }
            string path = Path.Combine(folder, "manifest.json");
            if (!File.Exists(path)) { Notify("Choose the folder containing manifest.json."); return null; }
            string manifest = File.ReadAllText(path);
            string details = ExtensionSummary(folder, manifest);
            using (var dialog = new Form {
                Text = "Trust this unpacked extension?", Icon = Icon, ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 435),
                Font = SystemFonts.MessageBoxFont, AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi
            })
            {
                var warning = new Label { Left = 18, Top = 16, Width = 484, Height = 78, UseMnemonic = false,
                    Text = "Only add extensions from a source you trust. This extension will start immediately " +
                        "and may read or change your browsing data. Review the requested permissions below. " +
                        "A matching extension ID replaces the installed copy." };
                var info = new TextBox { Left = 18, Top = 94, Width = 484, Height = 245, Multiline = true,
                    ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = details, BackColor = SystemColors.Window };
                var note = new Label { Left = 18, Top = 351, Width = 484, Height = 30,
                    Text = "Keep the extension folder in place. WebX loads it directly." };
                var accept = new Button { Text = "Trust and add", DialogResult = DialogResult.Yes,
                    Left = 272, Top = 386, Width = 120, Height = 32 };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel,
                    Left = 402, Top = 386, Width = 100, Height = 32 };
                dialog.Controls.AddRange(new Control[] { warning, info, note, accept, cancel });
                dialog.AcceptButton = dialog.CancelButton = cancel;
                dialog.ActiveControl = cancel;
                if (dialog.ShowDialog(this) != DialogResult.Yes) return null;
            }
            if (File.ReadAllText(path) != manifest)
            {
                Notify("The extension manifest changed. Select the folder again to review it.");
                return null;
            }
            return folder;
        }
    }
}
