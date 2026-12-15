using System;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        int CurrentZoom(Tab tab)
        {
            if (String.IsNullOrEmpty(tab.Url)) return tab.HomeZoom;
            return tab.Core == null ? preferences.pageZoom : (int)Math.Round(tab.View.ZoomFactor * 100);
        }

        void ChangeZoom(Tab tab, int direction)
        {
            bool home = String.IsNullOrEmpty(tab.Url);
            int next = direction == 0 ? 100 : CurrentZoom(tab) + Math.Sign(direction)*10;
            // The new-tab page shares the interface WebView. Resize its content
            // only, leaving the address bar, menu and other tabs at normal size.
            if (home) tab.HomeZoom = Math.Max(50, Math.Min(200, next));
            else if (tab.Core != null)
            {
                int value = direction==0 ? preferences.pageZoom : Math.Max(30, Math.Min(400, next));
                tab.View.ZoomFactor = value/100.0;
                SaveSiteZoom(tab,value);
            }
            // A programmatic ZoomFactor change does not raise ZoomFactorChanged.
            // Publish the actual value immediately, even on an otherwise idle page.
            Render();
        }

        bool HandleZoomKey(Keys key, KeyEventArgs e)
        {
            if (catalog || manager) return false;
            int step;
            switch (key)
            {
                case Keys.Oemplus: case Keys.Add: step=1; break;
                case Keys.OemMinus: case Keys.Subtract: step=-1; break;
                case Keys.D0: case Keys.NumPad0: step=0; break;
                default: return false;
            }
            int id = active.Id;
            e.Handled = true;
            Later(() => HandleCommand(new Command {cmd="zoom",id=id,index=step}));
            return true;
        }
    }
}
