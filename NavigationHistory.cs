using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        sealed class TravelEntry
        {
            public int id {get;set;}
            public string title {get;set;}
            public string url {get;set;}
        }
        sealed class TravelList
        {
            public int currentIndex {get;set;}
            public TravelEntry[] entries {get;set;}
        }

        // Titles come from websites. Keep them on one line and don't let a
        // title define a menu accelerator or change the direction of the host.
        static string TravelLabel(string text,int limit)
        {
            text=Regex.Replace(text,@"[\s\p{Cc}\p{Cf}]+"," ").Trim();
            if(text.Length>limit)
            {
                if(Char.IsHighSurrogate(text[limit-1]))limit--;
                text=text.Substring(0,limit)+"…";
            }
            return text.Replace("&","&&");
        }

        // Use the page's live stack, never the profile history. In particular,
        // private tabs have their own entries and never write this list to disk.
        async void FillNavigationHistory(Command command,ContextMenuStrip menu,
            Action<string,string,bool,Action> add,Action line)
        {
            bool back=command.field=="back";
            var tab=active;
            if(tab==null || tab.Id!=command.id || catalog || manager)
            {
                add("Page unavailable","",false,()=>{});
                return;
            }
            var view=tab.View;
            var navigation=tab.Navigation;
            var url=tab.Url;
            Func<bool> current=()=>ready && !WindowEnding && tab==active && !catalog && !manager &&
                tab.View==view && tab.Navigation==navigation && tab.Url==url;
            Action step=()=>{ if(current())NavigateHistory(back); };
            if(view==null)
            {
                var target=back?tab.Prev:tab.Next;
                add(target==null?"No pages":TravelLabel(target,60),"",target!=null,step);
                return;
            }

            // Show immediately so Escape, clicks outside and tab changes can
            // close this menu even if the renderer takes time to respond.
            add("Loading tab history…","",false,()=>{});
            var loading=menu.Items[0];
            await Task.Yield();
            if(menu.IsDisposed || menu!=activeContext)return;
            TravelList history=null;
            try
            {
                var page=tab.Core;
                if(page!=null)
                {
                    string data=await page.CallDevToolsProtocolMethodAsync("Page.getNavigationHistory","{}");
                    history=json.Deserialize<TravelList>(data);
                }
            }
            catch(Exception) { /* A direct Back or Forward step still works on older runtimes. */ }
            if(menu.IsDisposed || menu!=activeContext)return;
            if(!current()){DismissContext();return;}
            menu.SuspendLayout();
            try
            {
                int count=0;
                if(history!=null && history.entries!=null)
                {
                    int stepBy=back?-1:1;
                    for(int i=history.currentIndex+stepBy;i>=0 && i<history.entries.Length && count<12;i+=stepBy)
                    {
                        var entry=history.entries[i];
                        if(entry==null || !Address.IsWeb(entry.url))continue;
                        string name=String.IsNullOrWhiteSpace(entry.title)?entry.url:entry.title;
                        string site=Protection.Host(entry.url);
                        if(site.Length>28)site="…"+site.Substring(site.Length-27);
                        add(TravelLabel(name,44),site,true,()=>{
                            if(current())JumpToEntry(tab,entry.id);
                        });
                        count++;
                    }
                }
                if(count==0)
                {
                    bool home=back && history!=null && history.currentIndex==0;
                    add(home?"New tab":back?"Back":"Forward",back?"Alt+Left":"Alt+Right",true,step);
                }
                if(!tab.Private && !preferences.noHistory)
                {
                    line();
                    add("Show all history","Ctrl+H",true,()=>{if(current())Shell("history");});
                }
                loading.Dispose();
            }
            finally { menu.ResumeLayout(true); }
        }

        async void JumpToEntry(Tab tab,int id)
        {
            try
            {
                var page=tab.Core;
                if(page==null)return;
                CaptureBeforeNavigation(tab);
                await page.CallDevToolsProtocolMethodAsync("Page.navigateToHistoryEntry",json.Serialize(new {entryId=id}));
            }
            catch(Exception)
            {
                // An entry can disappear if the site replaces its forward history.
                if(tab==active && !WindowEnding)Notify("That page is no longer in this tab’s history.");
            }
        }
    }
}
