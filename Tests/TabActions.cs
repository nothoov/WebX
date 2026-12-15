using System;
using System.IO;
using System.Linq;

namespace WebX
{
    sealed partial class Browser
    {
        [STAThread] static int Main()
        {
            // Never show the form or start the browser engine. Each fixture
            // models an inactive tab without creating a page controller.
            Program.Data=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Program.Data);
            try
            {
                using(var app=new Browser(null))app.CheckTabOrder();
                using(var app=new Browser(null))app.CheckBulkClose();
                using(var app=new Browser(null))app.CheckSessionPins();
                using(var app=new Browser(null))app.CheckLiveGroups();
                using(var app=new Browser(null))app.CheckWorkspaces();
                return 0;
            }
            catch(Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        static void Check(bool condition,string name)
        {
            if(!condition)throw new Exception("Failed "+name);
            Console.WriteLine("PASS "+name);
        }

        Tab FixtureTab(string name,bool hidden=false)
        {
            var tab=Add(null,hidden,false);
            tab.Url="https://tabs.test/"+name;
            tab.Title=name;
            tab.Deferred=true;
            return tab;
        }

        void CheckTabOrder()
        {
            var a=FixtureTab("a");
            var b=FixtureTab("b");
            var c=FixtureTab("c");
            var d=FixtureTab("d");
            active=a;
            TogglePin(c);
            TogglePin(b);
            Check(c.Pinned && b.Pinned && tabs.SequenceEqual(new[]{c,b,a,d}) && active==a,
                "Pinning appends to the pinned section without changing the active tab");
            ReorderTab(b,0);
            ReorderTab(d,2);
            Check(tabs.SequenceEqual(new[]{b,c,d,a}),"Reorder within both sections");
            ReorderTab(b,3);
            ReorderTab(a,0);
            Check(tabs.Take(2).All(t=>t.Pinned) && tabs.Skip(2).All(t=>!t.Pinned) &&
                tabs.Count==4 && tabs.Distinct().Count()==4 && b.Pinned && !a.Pinned,
                "Dragging across the pin boundary keeps both sections intact");
            TogglePin(b);
            Check(!b.Pinned && tabs[0]==c && tabs[1]==b,"Unpin moves to the first unpinned position");
            ToggleMute(a);
            Check(a.Muted && a.Deferred && a.View==null,"Mute without loading a sleeping page");
            ToggleMute(a);
            Check(!a.Muted && tabs.All(t=>t.Deferred && t.View==null),"Unmute without loading a page");
        }

        void CheckBulkClose()
        {
            var pin=FixtureTab("pinned");
            var left=FixtureTab("left");
            var target=FixtureTab("target");
            var hidden=FixtureTab("private",true);
            var right=FixtureTab("right");
            var download=FixtureTab("download");
            var player=FixtureTab("music");
            var audible=FixtureTab("playing");
            var other=FixtureTab("other-private",true);
            active=target;
            TogglePin(pin);
            download.Downloading=1;
            musicTab=player;
            audible.Audio=true;
            var candidates=CloseCandidates(target,false).ToArray();
            Check(candidates.Length==2 && candidates.Contains(left) && candidates.Contains(right),
                "Close others excludes pinned, current, private, player, audible and download tabs");
            Check(CloseCandidates(target,true).SequenceEqual(new[]{right}),
                "Close to the right leaves earlier tabs alone");
            active=hidden;
            Check(CloseCandidates(hidden,false).SequenceEqual(new[]{other}),
                "Bulk close in a private tab leaves regular tabs alone");
            Check(!CloseCandidates(other,true).Any() && tabs.Count==9,"Checking candidates never closes a tab");
            // A tab can close after the menu opens but before the action runs.
            tabs.Remove(target);
            Check(!CloseCandidates(target,false).Any() && !CloseCandidates(target,true).Any(),
                "A closed menu target cannot match other tabs");
            TogglePin(target);
            ToggleMute(target);
            ReorderTab(target,0);
            Check(!target.Pinned && !target.Muted && !tabs.Contains(target),
                "Stale menu actions cannot restore or modify a closed tab");
        }

        void CheckLiveGroups()
        {
            var a=FixtureTab("a");
            var b=FixtureTab("b");
            var c=FixtureTab("c");
            var hidden=FixtureTab("private",true);
            active=a;
            var create=new Command{field="assign",value="Research",selection="new",index=2,
                links=new[]{a.Id.ToString(),hidden.Id.ToString()}};
            TabTool(a,create);
            Check(a.Group==null && hidden.Group==null,"Groups cannot cross the privacy boundary");
            create.links=new[]{a.Id.ToString(),c.Id.ToString()};
            TabTool(a,create);
            Check(a.Group!=null && a.Group==c.Group && tabs[1]==c && tabs[2]==b,"Grouping preserves order and adjacency");
            TabTool(a,new Command{field="fold",index=a.Group.id});
            Check(a.Group.collapsed && c.Group.collapsed && !a.Ready,"Folding never loads a page");
            TabTool(b,new Command{field="join",index=a.Group.id});
            Check(b.Group==a.Group && !a.Group.collapsed,"Dragging onto the label expands its group");
            TogglePin(a);
            Check(a.Group==null && b.Group==c.Group && a.Pinned,"Pins remain independent of groups");
            TabTool(b,new Command{field="ungroup",index=b.Group.id});
            Check(tabs.All(t=>t.Group==null) && tabs.Count==4,"Ungroup keeps all pages");
            Check(!CanMoveTab(hidden) && CanMoveTab(b),"Private tabs cannot move across windows");
            b.Audio=true;
            Check(!CanMoveTab(b),"Moving tabs leaves playback alone");
        }

        void CheckWorkspaces()
        {
            var pin=FixtureTab("pin");
            var first=FixtureTab("one");
            var other=FixtureTab("two");
            var hidden=FixtureTab("secret",true);
            active=other;
            TogglePin(pin);
            ToggleMute(first);
            first.Group=other.Group=new TabGroup{id=1,name="Articles",collapsed=true,color=4};
            var snapshot=SnapshotWorkspace("Personal");
            Check(snapshot.pages.Length==3 && snapshot.selected==2 && snapshot.pages.All(p=>p.url!=hidden.Url),
                "Workspace records the selected page and excludes private tabs");
            WriteWorkspace(snapshot,null);
            var key=Path.GetFileName(Directory.GetFiles(LibraryFolder,"*.workspace").Single());
            Check(IsWorkspace(key) && !IsWorkspace("../"+key) && !IsWorkspace(key+".tmp") && !LibraryKey(key),
                "Workspace filenames are isolated from history cleanup");
            var saved=ReadWorkspace(key);
            var pages=WorkspaceTabs(saved);
            Check(pages[0].Pinned && pages[1].Muted && pages[1].Group==pages[2].Group &&
                pages[1].Group.name=="Articles" && pages[2].Group.color==4 && pages[1].Group.collapsed,
                "Encrypted workspace restores pins, mute, colors and group membership");
            Check(pages.All(p=>p.Deferred && p.View==null),"Workspace restoration starts unloaded");
            active=hidden;
            Check(SnapshotWorkspace("Private")==null,"A private tab cannot save a workspace");
        }

        void CheckSessionPins()
        {
            active=Add(null,false,false);
            string[] links={"https://one.test/","https://two.test/","https://three.test/"};
            active.Private=true;
            Check(PrepareSession(links,2,2)==null && tabs.Count==1,"Private tabs skip session restoration");
            active.Private=false;
            preferences.noHistory=true;
            Check(PrepareSession(links,2,2)==null && tabs.Count==1,"Disabled history skips session restoration");
            preferences.noHistory=false;
            var selected=PrepareSession(links,2,2);
            Check(tabs.Select(t=>t.Url).SequenceEqual(links) && tabs[2]==selected &&
                tabs.Select(t=>t.Pinned).SequenceEqual(new[]{true,true,false}),
                "Session restoration preserves pinned positions and selection");
            Check(tabs.All(t=>t.Deferred && t.View==null),"Session preparation leaves all pages unloaded");
        }
    }
}
