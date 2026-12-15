using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        TabCard tabCard;
        bool capturingCard;
        int cardTicket;
        void HideTabCard()
        {
            cardTicket++;
            if(tabCard!=null)
            {
                tabCard.Dispose();
                tabCard=null;
            }
        }

        async void ShowTabCard(Tab tab,Command c)
        {
            HideTabCard();
            if(!Visible || WindowEnding || full || !ready || tab.Private || active.Private ||
               activeContext!=null || !LibraryLink(tab.Url))return;
            int version=cardTicket;
            var owner=active;
            var page=tab.Core;
            var navigation=tab.Navigation;
            int width=Math.Min(ClientSize.Width,(int)(278*GetDpiForWindow(Handle)/96));
            if(width<170)return;
            var card=new TabCard(tab.Title,Protection.Host(tab.Url),width,c.light);
            tabCard=card;
            bool sleeping=tab.Sleeping || tab.Deferred;
            card.Detail=sleeping?"Sleeping":page==null?"Loading":"";
            int anchor=Math.Max(0,Math.Min(c.y,ClientSize.Height-width*3/4));
            card.Location=new Point(Math.Max(0,Math.Min(c.x,ClientSize.Width-width)),anchor);
            Controls.Add(card);
            card.MouseEnter+=(s,e)=>HideTabCard();
            card.BringToFront();
            if(page==null || sleeping)return;
            try
            {
                var info=await env.GetProcessExtendedInfosAsync();
                if(version!=cardTicket || WindowEnding)return;
                long bytes=TabBytes(tab,info);
                if(bytes>0)card.Detail=Math.Max(1,bytes>>20)+" MiB";
                card.Invalidate();
            }
            catch(Exception) { /* Process information is optional. */ }
            if(version!=cardTicket || WindowEnding || tab.Sleeping || tab.Busy || capturingCard)return;
            // Only one hover is sampled at once. Nothing is cached on disk.
            capturingCard=true;
            try
            {
                // Hidden pages may have a zero-sized WinForms surface. Ask
                // Chromium to render just a thumbnail at the last scroll point.
                var metrics=json.Deserialize<ViewportInfo>(await page.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics","{}"));
                if(version!=cardTicket || WindowEnding || tab.Sleeping || navigation!=tab.Navigation)return;
                var viewport=metrics.cssVisualViewport;
                int source=Math.Max(width,Math.Min(2048,viewport.clientWidth>0?(int)viewport.clientWidth:ClientSize.Width));
                string request=json.Serialize(new { format="jpeg",quality=65,captureBeyondViewport=true,
                    clip=new {x=viewport.pageX,y=viewport.pageY,width=source,height=source/2,scale=(double)width/source} });
                var frameTask=CaptureCardFrame(page,request);
                if(await Task.WhenAny(frameTask,Task.Delay(250))!=frameTask)
                {
                    // An invisible surface can wait for the compositor's next
                    // frame. A single retry requests it without showing the tab.
                    if(version!=cardTicket || WindowEnding || tab.Sleeping || navigation!=tab.Navigation)return;
                    var retry=CaptureCardFrame(page,request);
                    await Task.WhenAny(frameTask,retry,Task.Delay(1500));
                    if(!frameTask.IsCompleted)frameTask=retry;
                    if(!frameTask.IsCompleted)return;
                }
                var capture=await frameTask;
                if(version!=cardTicket || WindowEnding || capture==null || capture.Length>2000000)return;
                if(!ready || owner!=active || !tabs.Contains(tab) || page!=tab.Core || navigation!=tab.Navigation)
                { HideTabCard(); return; }
                var image=json.Deserialize<Dictionary<string,string>>(capture);
                using(var stream=new MemoryStream(Convert.FromBase64String(image["data"])))
                using(var frame=Image.FromStream(stream))card.Preview(frame);
            }
            catch(Exception) { /* A closed or unavailable page leaves a text preview. */ }
            finally { capturingCard=false; }
        }

        static async Task<string> CaptureCardFrame(CoreWebView2 page,string request)
        {
            try{return await page.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",request);}
            catch(Exception){return null;}
        }

        sealed class ViewportInfo
        {
            public CardViewport cssVisualViewport { get;set; }
        }
        sealed class CardViewport
        {
            public double pageX { get;set; }
            public double pageY { get;set; }
            public double clientWidth { get;set; }
        }

        sealed class TabCard:Control
        {
            readonly string heading,host;
            readonly Color ink,muted,line;
            readonly int top;
            Bitmap picture;
            public string Detail="";
            int Px(int value){return Math.Max(1,value*Width/278);}
            public TabCard(string title,string domain,int width,bool light)
            {
                heading=title;host=domain;
                TabStop=false;
                SetStyle(ControlStyles.Selectable,false);
                DoubleBuffered=true;
                Width=width;
                top=Height=Px(62);
                BackColor=light?Color.White:Color.FromArgb(29,33,46);
                ink=light?Color.FromArgb(24,31,50):Color.WhiteSmoke;
                muted=light?Color.FromArgb(72,83,113):Color.FromArgb(176,188,214);
                line=light?Color.FromArgb(192,204,230):Color.FromArgb(67,79,103);
            }
            public void Preview(Image source)
            {
                int width=Width-2, height=Math.Max(1,Math.Min(Px(142),source.Height*width/source.Width));
                picture=new Bitmap(width,height);
                using(var g=Graphics.FromImage(picture))
                {
                    g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                    g.DrawImage(source,new Rectangle(0,0,width,height),0,0,source.Width,
                        Math.Min(source.Height,height*source.Width/width),GraphicsUnit.Pixel);
                }
                Height=top+height+1;
                Invalidate();
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing && picture!=null){picture.Dispose();picture=null;}
                base.Dispose(disposing);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                const TextFormatFlags flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter;
                using(var border=new Pen(line))e.Graphics.DrawRectangle(border,0,0,Width-1,Height-1);
                using(var title=new Font("Segoe UI Semibold",Px(14),GraphicsUnit.Pixel))
                using(var detail=new Font("Segoe UI",Px(12),GraphicsUnit.Pixel))
                {
                    TextRenderer.DrawText(e.Graphics,heading,title,new Rectangle(Px(10),Px(8),Width-Px(20),Px(23)),ink,flags);
                    TextRenderer.DrawText(e.Graphics,host,detail,new Rectangle(Px(10),Px(31),Width-Px(107),Px(22)),muted,flags);
                    TextRenderer.DrawText(e.Graphics,Detail,detail,new Rectangle(Width-Px(97),Px(31),Px(87),Px(22)),muted,flags|TextFormatFlags.Right);
                }
                if(picture!=null)e.Graphics.DrawImageUnscaled(picture,1,top);
            }
        }
    }
}
