using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        sealed class TabGroup
        {
            public int id { get; set; }
            public string name { get; set; }
            public int color { get; set; }
            public bool collapsed { get; set; }
        }
        int nextGroup;

        void TabTool(Tab tab, Command c)
        {
            if(c.field=="hide") { HideTabCard(); return; }
            if(c.field=="preview") { ShowTabCard(tab,c); return; }
            if(c.field=="detach") { MoveTab(tab,false); return; }
            if(tab.Pinned || (c.field!="fold" && tab.Private!=active.Private))return;
            var group=tab.Group;
            switch(c.field)
            {
                case "join":
                    var destination=tabs.FirstOrDefault(p=>p.Private==tab.Private && p.Group!=null && p.Group.id==c.index);
                    if(destination==null || destination.Group==group)return;
                    tabs.Remove(tab);
                    tab.Group=destination.Group;
                    tab.Group.collapsed=false;
                    tabs.Insert(tabs.FindLastIndex(p=>p.Group==tab.Group)+1,tab);
                    break;
                case "fold":
                    if(group==null || group.id!=c.index)return;
                    group.collapsed=!group.collapsed;
                    break;
                case "ungroup":
                    if(group==null || group.id!=c.index)return;
                    foreach(var page in tabs.Where(p=>p.Group==group))page.Group=null;
                    break;
                case "assign":
                    if(c.links==null || c.links.Length==0 || c.links.Length>tabs.Count || c.index<0 || c.index>5)return;
                    var name=(c.value??"").Trim();
                    if(!LibraryName(name))return;
                    var ids=new System.Collections.Generic.HashSet<string>(c.links);
                    var chosen=tabs.Where(p=>!p.Pinned && tab.Private==p.Private && ids.Contains(p.Id.ToString())).ToArray();
                    if(chosen.Length!=c.links.Length){Notify("Tabs changed. Review this group again.");return;}
                    group=tabs.Select(p=>p.Group).FirstOrDefault(g=>g!=null && g.id.ToString()==c.selection);
                    if(group==null && c.selection!="new")return;
                    if(group!=null && tabs.Any(p=>p.Group==group && tab.Private!=p.Private))return;
                    if(group==null)group=new TabGroup{id=++nextGroup};
                    group.name=name;
                    group.color=c.index;
                    group.collapsed=false;
                    foreach(var p in tabs.Where(p=>p.Group==group))p.Group=null;
                    // Move the selection together without splitting an existing group.
                    foreach(var p in chosen)p.Group=group;
                    PackGroups();
                    break;
                default:return;
            }
            Render();
        }

        void PackGroups()
        {
            // Order groups by their first member and preserve the order inside each.
            var arranged=tabs.GroupBy(t=>(object)t.Group??t).SelectMany(g=>g).ToArray();
            tabs.Clear();
            tabs.AddRange(arranged);
        }

        // Pinned tabs are a contiguous prefix, including during drag and drop.
        void TogglePin(Tab t)
        {
            if (!tabs.Remove(t)) return;
            t.Pinned = !t.Pinned;
            t.Group = null;
            tabs.Insert(tabs.TakeWhile(tab=>tab.Pinned).Count(), t);
            Render();
        }

        void ReorderTab(Tab t, int index)
        {
            if (index < 0 || index >= tabs.Count || !tabs.Remove(t)) return;
            int boundary = tabs.TakeWhile(tab=>tab.Pinned).Count();
            index=t.Pinned ? Math.Min(index,boundary) : Math.Max(index,boundary);
            if(!t.Pinned)
            {
                var before=index>0?tabs[index-1].Group:null;
                var after=index<tabs.Count?tabs[index].Group:null;
                if(t.Group!=before && t.Group!=after)t.Group=null;
                if(before!=null && before==after)
                {
                    if(tabs[index].Private==t.Private)t.Group=before;
                    else while(index<tabs.Count && tabs[index].Group==after)index++;
                }
            }
            tabs.Insert(index,t);
            Render();
        }

        void ToggleMute(Tab t)
        {
            if (!tabs.Contains(t)) return;
            var page = t.Core;
            bool mute = page == null ? !t.Muted : !page.IsMuted;
            if (page != null) page.IsMuted = mute;
            t.Muted = mute;
            dirty = true;
        }

        IEnumerable<Tab> CloseCandidates(Tab keep, bool toRight)
        {
            int index = tabs.IndexOf(keep);
            if (index < 0) yield break;
            for (int i=toRight ? index+1 : 0; i<tabs.Count; ++i)
            {
                var tab = tabs[i];
                if (tab != keep && tab.Private == keep.Private && !tab.Pinned &&
                    tab.Downloading == 0 && !tab.Audio && tab != musicTab)
                    yield return tab;
            }
        }

        void CloseRelated(Tab keep, bool toRight)
        {
            var selected = CloseCandidates(keep,toRight).ToArray();
            if (selected.Length == 0) return;
            if (selected.Length > 1 || keep.Private)
            {
                string count = selected.Length + (keep.Private ? " private" : "") + (selected.Length == 1 ? " tab" : " tabs");
                if (MessageBox.Show(this,"Close " + count + "? Unsaved changes may be lost.",
                    "WebX",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)
                    != DialogResult.OK) return;
            }
            if (!ready || WindowEnding || !tabs.Contains(keep)) return;
            // A dialog pumps messages. Never close a page opened while the
            // prompt was visible or one which has since become protected.
            var closing = new HashSet<Tab>(CloseCandidates(keep,toRight));
            closing.IntersectWith(selected);
            if (closing.Contains(active)) SelectTab(keep);
            foreach (var tab in selected.Reverse())
                if (closing.Contains(tab)) Remove(tab,true);
            Render();
        }
    }
}
