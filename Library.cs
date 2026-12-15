using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WebX
{
    sealed partial class Browser
    {
        // Keep URLs out of panel messages, labels and filenames. Separate files
        // let windows append independently without overwriting another window.
        const int LibraryTabLimit = 24, RecentLimit = 25;
        string LibraryFolder { get { return Path.Combine(recoveryFolder, "Library"); } }

        static bool LibraryLink(string url)
        {
            return !String.IsNullOrEmpty(url) && url.Length < 8192 && Address.IsWeb(url);
        }
        static bool LibraryName(string name)
        {
            return !String.IsNullOrWhiteSpace(name) && name.Length <= 60 && !name.Any(Char.IsControl);
        }
        static bool LibraryKey(string key)
        {
            Guid id;
            if (String.IsNullOrEmpty(key) || key.Length < 36 || key[32] != '.' ||
                !Guid.TryParseExact(key.Substring(0,32), "N", out id)) return false;
            string kind = key.Substring(33);
            return kind == "tab" || kind == "window" || kind == "group";
        }
        string[] LibraryFiles(bool groups)
        {
            if (!Directory.Exists(LibraryFolder)) return new string[0];
            return Directory.GetFiles(LibraryFolder).Select(Path.GetFileName)
                .Where(key => LibraryKey(key) && key.EndsWith(".group",StringComparison.Ordinal) == groups)
                .OrderByDescending(key => File.GetLastWriteTimeUtc(Path.Combine(LibraryFolder,key))).ToArray();
        }
        string WriteLibrary(string kind, string name, string[] links, string existing = null)
        {
            Directory.CreateDirectory(LibraryFolder);
            string key = existing ?? (Guid.NewGuid().ToString("N") + "." + kind);
            string path = Path.Combine(LibraryFolder,key);
            string temp = Path.Combine(LibraryFolder,Guid.NewGuid().ToString("N") + ".tmp");
            byte[] plain = Encoding.UTF8.GetBytes(name + "\n" + String.Join("\n",links));
            try
            {
                File.WriteAllBytes(temp,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));
                if (existing == null) File.Move(temp,path);
                else File.Replace(temp,path,null);
            }
            finally { TryDelete(temp); }
            return key;
        }
        string[] ReadLibrary(string key, out string name)
        {
            name = "";
            if (!LibraryKey(key)) return null;
            string path = Path.Combine(LibraryFolder,key);
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) return null;
                var data = ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
                var lines = Encoding.UTF8.GetString(data).Split('\n');
                name = lines[0];
                if (key.EndsWith(".group",StringComparison.Ordinal) && !LibraryName(name)) return null;
                if (lines.Length < 2 || lines.Length > LibraryTabLimit + 1 || !lines.Skip(1).All(LibraryLink)) return null;
                return lines.Skip(1).ToArray();
            }
            catch (IOException) { return null; }
            catch (CryptographicException) { return null; }
        }
        void RememberRecent(string kind, string[] links)
        {
            if (!ready || privateWindow || preferences.noHistory || links.Length == 0) return;
            try
            {
                string key = WriteLibrary(kind,"",links);
                if (kind == "tab")
                {
                    closed.Push(key);
                    if (closed.Count > RecentLimit) closed = new Stack<string>(closed.Take(RecentLimit).Reverse());
                }
                foreach (var old in LibraryFiles(false).Skip(RecentLimit)) TryDelete(Path.Combine(LibraryFolder,old));
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            catch (CryptographicException) {}
        }
        void RememberClosed(Tab t)
        {
            if (!t.Private && LibraryLink(t.Url)) RememberRecent("tab",new[]{t.Url});
        }
        void RememberWindow()
        {
            RememberRecent("window",tabs.Where(t => !t.Private && LibraryLink(t.Url))
                .Select(t => t.Url).Take(LibraryTabLimit).ToArray());
        }
        void ClearRecent()
        {
            closed.Clear();
            try
            {
                foreach (var key in LibraryFiles(false)) TryDelete(Path.Combine(LibraryFolder,key));
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
        void RemoveLibraryEntry(string key)
        {
            File.Delete(Path.Combine(LibraryFolder,key));
            if (closed.Contains(key)) closed = new Stack<string>(closed.Where(x => x != key).Reverse());
        }
        void ReopenClosed()
        {
            if (privateWindow || active.Private || preferences.noHistory)
            {
                Notify("Reopening tabs requires a regular tab and browsing history.");
                return;
            }
            while (closed.Count > 0)
            {
                string key = closed.Pop(), name;
                var urls = ReadLibrary(key,out name);
                if (urls == null) continue;
                TryDelete(Path.Combine(LibraryFolder,key));
                Add(urls[0],false,true);
                return;
            }
            Notify("No recently closed tabs");
        }
        void SendLibrary(string message = "", bool failed = false)
        {
            var entries = new List<object>();
            if (!privateWindow && !active.Private)
            {
                SendWorkspaces(entries);
                foreach (var key in LibraryFiles(true).Concat(preferences.noHistory ?
                    new string[0] : LibraryFiles(false).Take(RecentLimit)))
                {
                    string name;
                    var links = ReadLibrary(key,out name);
                    if (links == null) continue;
                    var time = File.GetLastWriteTimeUtc(Path.Combine(LibraryFolder,key));
                    entries.Add(new {key, kind=key.Substring(33), name, count=links.Length,
                        hosts=links.Select(Protection.Host).Distinct().Take(3).ToArray(),
                        at=(long)(time - new DateTime(1970,1,1)).TotalMilliseconds});
                }
            }
            Send(new {kind="library",id=active.Id,entries,message,failed});
        }
        void LibraryCommand(Command c)
        {
            if (c.field == "sleep")
            {
                SleepOne(tabs.FirstOrDefault(t => t.Id == c.id));
                return;
            }
            if (privateWindow || active.Private || c.id != active.Id) return;
            try
            {
                if (c.field == "list") { SendLibrary(); return; }
                if (c.field=="createWorkspace" || IsWorkspace(c.selection)) { ManageWorkspace(c); return; }
                string name = (c.value ?? "").Trim();
                if (c.field == "save" || c.field == "rename")
                {
                    if (!LibraryName(name)) { SendLibrary("Enter a name of up to 60 characters.",true); return; }
                }
                if (c.field == "save")
                {
                    var selected = new HashSet<string>(c.links ?? new string[0]);
                    var links = tabs.Where(t => selected.Contains(t.Id.ToString()) && !t.Private && LibraryLink(t.Url))
                        .Select(t => t.Url).ToArray();
                    if (links.Length < 1 || links.Length > LibraryTabLimit || links.Length != selected.Count)
                    {
                        SendLibrary("Select up to 24 open web pages. A tab may have closed.",true);
                        return;
                    }
                    WriteLibrary("group",name,links);
                    SendLibrary("Group saved");
                    return;
                }
                string key = c.selection;
                if (!LibraryKey(key)) return;
                bool group = key.EndsWith(".group",StringComparison.Ordinal);
                if (!group && preferences.noHistory) { SendLibrary(); return; }
                if (c.field == "delete")
                {
                    RemoveLibraryEntry(key);
                    SendLibrary(group ? "Group deleted" : "Removed from recently closed");
                    return;
                }
                string previous;
                var urls = ReadLibrary(key,out previous);
                if (urls == null) { SendLibrary("This entry is no longer available.",true); return; }
                if (c.field == "rename" && group)
                {
                    WriteLibrary("group",name,urls,key);
                    SendLibrary("Group renamed");
                }
                else if (c.field == "open")
                {
                    if (!group) RemoveLibraryEntry(key);
                    var first = tabs.Count;
                    foreach (var url in urls)
                        tabs.Add(new Tab {Id=++sequence,Url=url,Title=Protection.Host(url),Deferred=true});
                    if (!group) SelectTab(tabs[first]);
                    else
                    {
                        Render();
                        SendLibrary(urls.Length == 1 ? "Opened 1 background tab" :
                            "Opened " + urls.Length + " background tabs");
                    }
                }
            }
            catch (Exception)
            {
                Send(new {kind="library",id=active.Id,failed=true,message="Couldn’t access the tab library. Try again."});
            }
        }
        bool CanSleepTab(Tab t)
        {
            return t != null && t != active && t != sideTab && t != musicTab && t.Core != null && !t.Audio && !t.Busy &&
                t.Downloading == 0 && !t.Waiting && !t.Sleeping && !t.View.Visible;
        }
        async void SleepOne(Tab t)
        {
            if (!CanSleepTab(t) || t.Private != active.Private) { Notify("This tab is in use."); return; }
            bool slept = await Sleep(t,true);
            if (IsDisposed || finishing) return;
            Render();
            Notify(slept ? "Tab put to sleep" : "This tab couldn’t sleep.");
        }
    }
}
