using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        // Workspaces are named snapshots. Unlike live groups they never contain
        // private tabs, or document contents, form values or history stacks.
        sealed class WorkspacePage
        {
            public string url {get;set;}
            public TabGroup group {get;set;}
            public bool pinned {get;set;}
            public bool muted {get;set;}
        }
        sealed class Workspace
        {
            public string name {get;set;}
            public int selected {get;set;}
            public WorkspacePage[] pages {get;set;}
        }
        static bool IsWorkspace(string key)
        {
            Guid id;
            return key!=null && key.Length==42 && key.EndsWith(".workspace",StringComparison.Ordinal)
                && Guid.TryParseExact(key.Substring(0,32),"N",out id);
        }
        Workspace ReadWorkspace(string key)
        {
            if(!IsWorkspace(key))return null;
            try
            {
                string path=Path.Combine(LibraryFolder,key);
                if(!File.Exists(path)||new FileInfo(path).Length>1024*1024)return null;
                var raw=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
                var saved=json.Deserialize<Workspace>(Encoding.UTF8.GetString(raw));
                if(saved==null || !LibraryName(saved.name) || saved.pages==null || saved.pages.Length==0 ||
                    saved.pages.Length>LibraryTabLimit || saved.selected<0 || saved.selected>=saved.pages.Length)return null;
                foreach(var page in saved.pages)
                {
                    if(page==null || !LibraryLink(page.url))return null;
                    var g=page.group;
                    if(g!=null && (page.pinned || !LibraryName(g.name) || g.color<0 || g.color>5 || g.id<=0))return null;
                }
                return saved;
            }
            catch(IOException) {}
            catch(InvalidOperationException) {}
            catch(ArgumentException) {}
            catch(CryptographicException) {}
            return null;
        }
        void SendWorkspaces(List<object> entries)
        {
            if(!Directory.Exists(LibraryFolder))return;
            foreach(string path in Directory.GetFiles(LibraryFolder,"*.workspace").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                var key=Path.GetFileName(path);
                var saved=ReadWorkspace(key);
                if(saved==null)continue;
                entries.Add(new {key,kind="workspace",saved.name,count=saved.pages.Length,
                    hosts=saved.pages.Select(p=>Protection.Host(p.url)).Distinct().Take(3).ToArray(),
                    at=(long)(File.GetLastWriteTimeUtc(path)-new DateTime(1970,1,1)).TotalMilliseconds});
            }
        }
        Workspace SnapshotWorkspace(string name)
        {
            if(privateWindow || active==null || active.Private || !LibraryName(name))return null;
            var regular=tabs.Where(t=>!t.Private && t.Url!="").ToArray();
            if(regular.Length==0 || regular.Length>LibraryTabLimit || regular.Any(t=>!LibraryLink(t.Url)))return null;
            return new Workspace {
                name=name,selected=Math.Max(0,Array.IndexOf(regular,active)),
                pages=regular.Select(t=>new WorkspacePage {
                    url=t.Url,group=t.Group,pinned=t.Pinned,muted=t.Muted
                }).ToArray()
            };
        }
        void WriteWorkspace(Workspace space,string existing)
        {
            if(existing!=null && !IsWorkspace(existing))throw new ArgumentException("Invalid workspace key");
            Directory.CreateDirectory(LibraryFolder);
            string key=existing??Guid.NewGuid().ToString("N")+".workspace";
            string path=Path.Combine(LibraryFolder,key);
            string temp=Path.Combine(LibraryFolder,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                byte[] data=Encoding.UTF8.GetBytes(json.Serialize(space));
                if(data.Length>1024*1024-2048)throw new IOException("Workspace is too large");
                File.WriteAllBytes(temp,ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser));
                if(existing==null)File.Move(temp,path);
                else File.Replace(temp,path,null);
            }
            finally{ TryDelete(temp); }
        }

        void ManageWorkspace(Command c)
        {
            var creating=c.field=="createWorkspace";
            var key=creating?null:c.selection;
            var saved=creating?null:ReadWorkspace(key);
            if(!creating && saved==null){SendLibrary("This workspace is unavailable.",true);return;}
            if(c.field=="delete")
            {
                File.Delete(Path.Combine(LibraryFolder,key));
                SendLibrary("Workspace deleted");
                return;
            }
            if(c.field=="open")
            {
                SwitchWorkspace(saved);
                return;
            }
            string name=(c.value??"").Trim();
            if(c.field=="updateWorkspace")name=saved.name;
            if(!LibraryName(name)){SendLibrary("Enter a workspace name up to 60 characters.",true);return;}
            if(creating || c.field=="updateWorkspace")
            {
                saved=SnapshotWorkspace(name);
                if(saved==null){SendLibrary("A workspace needs 1 to 24 regular web pages.",true);return;}
            }
            else if(c.field=="rename")saved.name=name;
            else return;
            WriteWorkspace(saved,key);
            SendLibrary(creating?"Workspace saved":"Workspace updated");
        }

        bool SafeToSwitch(Tab t)
        {
            return t!=musicTab && !t.Audio && t.Downloading==0 && !t.Busy;
        }
        Tab[] WorkspaceTabs(Workspace space)
        {
            var groups=new Dictionary<int,TabGroup>();
            return space.pages.Select(p=>{
                TabGroup g=null;
                if(p.group!=null && !groups.TryGetValue(p.group.id,out g))
                {
                    g=new TabGroup{id=++nextGroup,name=p.group.name,color=p.group.color,collapsed=p.group.collapsed};
                    groups.Add(p.group.id,g);
                }
                return new Tab {Id=++sequence,Url=p.url,Title=Protection.Host(p.url),Group=g,
                    Pinned=p.pinned,Muted=p.muted,Deferred=true};
            }).ToArray();
        }
        void SwitchWorkspace(Workspace space)
        {
            var original=tabs.Where(t=>!t.Private).ToArray();
            var addresses=original.Select(t=>t.Url).ToArray();
            if(!original.All(SafeToSwitch))
            {
                SendLibrary("Wait for pages to finish loading and stop playback or tab downloads before switching.",true);
                return;
            }
            int count=original.Count(t=>t.Url!="");
            if(count>0 && MessageBox.Show(this,
                "Switch to “"+space.name+"” and replace "+count+" open regular "+(count==1?"page":"pages")+
                "?\n\nUnsaved changes will be lost. Private tabs stay open.","Switch workspace",
                MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)
            { SendLibrary(); return; }
            if(WindowEnding || !ready || active==null || active.Private)return;
            if(!tabs.Where(t=>!t.Private).SequenceEqual(original) ||
                !original.Select(t=>t.Url).SequenceEqual(addresses) || !original.All(SafeToSwitch))
            { SendLibrary("Your tabs changed. Try switching again.",true); return; }
            var opened=WorkspaceTabs(space);
            EndSplit();
            // Select only the saved foreground page. The rest stay deferred.
            tabs.AddRange(opened);
            var selected=opened[space.selected];
            active=selected;
            foreach(var tab in original)Remove(tab,true);
            var ordered=tabs.OrderByDescending(t=>t.Pinned).ToArray();
            tabs.Clear(); tabs.AddRange(ordered);
            SelectTab(selected);
            Notify("Switched to "+space.name);
        }
    }
}
