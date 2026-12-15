using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        // Chromium child windows have their own message queues. A WinForms
        // drop-down's normal click-away filter cannot see every pointer event.
        ContextMenuStrip activeContext;
        void DismissContext()
        {
            var menu = activeContext;
            if (menu != null && !menu.IsDisposed)
                menu.Close(ToolStripDropDownCloseReason.AppClicked);
        }

        sealed class MenuColors : ProfessionalColorTable
        {
            readonly Color bg, hover, line;
            public MenuColors(bool light)
            {
                bg = light ? Color.White : Color.FromArgb(29,31,40);
                hover = light ? Color.FromArgb(231,236,251) : Color.FromArgb(55,61,80);
                line = light ? Color.FromArgb(202,208,225) : Color.FromArgb(76,81,98);
                UseSystemColors = false;
            }
            public override Color ToolStripDropDownBackground { get { return bg; } }
            public override Color ImageMarginGradientBegin { get { return bg; } }
            public override Color ImageMarginGradientMiddle { get { return bg; } }
            public override Color ImageMarginGradientEnd { get { return bg; } }
            public override Color MenuItemSelected { get { return hover; } }
            public override Color MenuItemBorder { get { return hover; } }
            public override Color MenuBorder { get { return line; } }
            public override Color SeparatorDark { get { return line; } }
            public override Color SeparatorLight { get { return bg; } }
            public override Color CheckBackground { get { return hover; } }
        }
        static string ClipboardText()
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
            catch (ExternalException) { return ""; }
        }
        bool CopyText(string text)
        {
            if (String.IsNullOrEmpty(text)) return false;
            try { Clipboard.SetText(text); return true; }
            catch (ExternalException) { Notify("The clipboard is busy. Try again."); return false; }
        }
        void Context(Command c)
        {
            DismissContext();
            HideSuggestions();
            if (full || WindowState == FormWindowState.Minimized) return;
            chrome.Focus();
            bool light = c.light;
            var menu = new ContextMenuStrip {
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = light ? Color.FromArgb(30,35,50) : Color.WhiteSmoke,
                AutoClose = true, ShowImageMargin = false, ShowCheckMargin = c.field == "url" || c.field == "search",
                Renderer = new ToolStripProfessionalRenderer(new MenuColors(light)) { RoundedEdges = false }
            };
            Action<string,string,bool,Action> add = (label,key,enabled,action) => {
                var item = new ToolStripMenuItem(label) {
                    Enabled=enabled, ShortcutKeyDisplayString=key, ForeColor=menu.ForeColor,
                    Padding=new Padding(6,6,10,6)
                };
                item.Click += (s,e) => Later(action);
                menu.Items.Add(item);
            };
            Action line = () => menu.Items.Add(new ToolStripSeparator());
            Action<string,string> edit = (action,text) => {
                chrome.Focus();
                Send(new {kind="edit", action, text});
            };
            if (c.field == "back" || c.field == "forward") FillNavigationHistory(c,menu,add,line);
            else if (c.field == "tab")
            {
                var t = tabs.Find(x=>x.Id == c.id);
                if (t==null) { menu.Dispose(); return; }
                add(t.Private?"New private tab":"New tab","Ctrl+T",true,()=>Add(null,t.Private,true));
                if (!t.Private) add("New private tab","",true,()=>Add(null,true,true));
                add(t.Private?"New regular window":"New private window",t.Private?"Ctrl+N":"Ctrl+Shift+N",true,()=>Window(!t.Private));
                line();
                add("Reload","Ctrl+R",t.Core != null,()=>ReloadPage(t));
                add("Duplicate tab","",true,()=>Add(t.Url,t.Private,true));
                if(!t.Private) add("Move tab to new window","",CanMoveTab(t),()=>MoveTab(t,true));
                add(t.Pinned?"Unpin tab":"Pin tab","",true,()=>TogglePin(t));
                if(!t.Pinned && t.Private==active.Private)
                {
                    add(t.Group==null?"Add tab to group…":"Edit tab group…","",true,()=>Send(new {kind="editTabGroup",id=t.Id}));
                    if(t.Group!=null)add("Remove tab from group","",true,()=>{ t.Group=null; PackGroups(); Render(); });
                }
                add(t.Muted?"Unmute tab":"Mute tab","",true,()=>ToggleMute(t));
                if (CanSleepTab(t) && t.Private==active.Private) add("Put tab to sleep","",true,()=>SleepOne(t));
                add("Copy clean link","",t.Url.Length>0,()=>CopyText(CleanLink.Clean(t.Url)));
                line();
                add("Close tab","Ctrl+W",true,()=>Remove(t));
                add("Close other tabs","",CloseCandidates(t,false).Any(),()=>CloseRelated(t,false));
                add("Close tabs to the right","",CloseCandidates(t,true).Any(),()=>CloseRelated(t,true));
                if(!t.Private) add("Reopen closed tab","Ctrl+Shift+T",closed.Count>0 && !active.Private,()=>HandleCommand(new Command{cmd="reopen"}));
            }
            else if (c.field == "start")
            {
                bool hidden=active.Private;
                add(hidden?"New private tab":"New tab","Ctrl+T",true,()=>Add(null,hidden,true));
                add(hidden?"New regular window":"New private window",hidden?"Ctrl+N":"Ctrl+Shift+N",true,()=>Window(!hidden));
                add("Customize new tab","",true,()=>Shell("custom"));
                add("WebX settings","",true,()=>Shell("settings"));
            }
            else
            {
                bool bar = c.field=="url" || c.field=="search";
                string selection=c.selection??"", value=c.value??"";
                bool selected=selection.Length>0;
                string clean=CleanLink.Clean(selected ? selection : value);
                var clip=ClipboardText();
                bool paste = !String.IsNullOrEmpty(clip) && clip.Length<=(c.field=="dl-links"?65536:32760);
                if (bar)
                {
                    add("Emoji","Win+.",true,()=>edit("emoji",null));
                    line();
                }
                add("Undo","Ctrl+Z",c.undo,()=>edit("undo",null));
                line();
                add("Cut","Ctrl+X",selected,()=>{if(CopyText(selection)) edit("delete",null);});
                add("Copy","Ctrl+C",selected,()=>CopyText(selection));
                if (bar) add("Copy clean link","Ctrl+Shift+C",clean!=null,()=>CopyText(clean));
                add("Paste","Ctrl+V",paste,()=>edit("insert",clip));
                if (bar)
                {
                    string address=paste && CleanLink.Clean(clip.Trim())!=null ? clip.Trim() : null;
                    string title="Paste and go";
                    if (address!=null)
                    {
                        string shown=address.Length>56?address.Substring(0,56)+"…":address;
                        title+=" to "+shown.Replace("&","&&");
                    }
                    else if(paste) title="Paste and search";
                    add(title,"",paste && !String.IsNullOrWhiteSpace(clip),()=>edit("go",clip.Trim()));
                }
                add("Delete","Del",selected,()=>edit("delete",null));
                line();
                add("Select all","Ctrl+A",value.Length>0 && value.Length!=selection.Length,()=>edit("select",null));
                if (bar)
                {
                    line();
                    add("Manage search engines and site search","",true,()=>edit("engines",null));
                    add("Always show full URLs","",true,()=>edit("fullurl",null));
                    ((ToolStripMenuItem)menu.Items[menu.Items.Count-1]).Checked=c.showFull;
                }
            }
            activeContext = menu;
            menu.Closed += (sender,args) => {
                if (activeContext == menu) activeContext = null;
                if (!Disposing && !IsDisposed) Send(new { kind="contextClosed", index=c.index });
                Later(menu.Dispose);
            };
            try { menu.Show(chrome,new Point(c.x,c.y)); }
            catch {
                activeContext = null;
                menu.Dispose();
                throw;
            }
        }
    }
}
