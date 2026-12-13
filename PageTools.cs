using System;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        // HandleCommand already runs on the UI thread after WebView2 callbacks return.
        private async void PageTool(string action)
        {
            var tab = active;
            if (tab == null || IsDisposed) return;
            try
            {
                var core = tab.Core;
                if (core == null) { Notify("Open a page first"); return; }
                if (action == "copyUrl") { CopyText(tab.Url); return; }
                tab.View.Focus();
                switch (action)
                {
                    case "print":
                        core.ShowPrintUI();
                        break;
                    case "find":
                        var options = env.CreateFindOptions();
                        options.FindTerm = "";
                        options.SuppressDefaultFindDialog = false;
                        await core.Find.StartAsync(options);
                        break;
                    case "save":
                        var result = await core.ShowSaveAsUIAsync();
                        if (result != CoreWebView2SaveAsUIResult.Success &&
                            result != CoreWebView2SaveAsUIResult.Cancelled && tab == active && ready)
                            Notify("WebX couldn't save this page");
                        break;
                }
            }
            catch (Exception)
            {
                if (tab == active && ready && !IsDisposed)
                    Notify("This action is unavailable on the current page");
            }
        }
    }
}
