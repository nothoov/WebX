using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        readonly Timer previewTimer=new Timer {Interval=550};
        TabCard tabCard;
        Tab cardSource;

        void HideTabCard()
        {
            cardSource=null;
            if(tabCard==null)return;
            tabCard.Dispose();
            tabCard=null;
        }

        void ClearTabPreview(Tab tab)
        {
            tab.PreviewJpeg=null;
            if(tab==cardSource)HideTabCard();
            if(tab==active)previewTimer.Stop();
        }

        // One shot after a foreground load or switch. Never wake a background
        // page to capture it. Rapid switches simply restart the delay.
        void QueueTabPreview(Tab tab)
        {
            if(tab!=active || tab.Private || tab.Busy || !tab.Ready || WindowEnding)return;
            previewTimer.Stop();
            previewTimer.Start();
        }

        bool CanSnapshot(Tab tab)
        {
            return tab!=null && tab==active && ready && !WindowEnding && !full && !takingPicture &&
                !tab.Private && !tab.Deferred && !tab.Sleeping && !tab.Waiting && !tab.Busy &&
                tab.Ready && tab.View!=null && tab.View.Visible && tab.ErrorText==null &&
                (long)tab.View.Width*tab.View.Height<=18000000 &&
                WindowState!=FormWindowState.Minimized && LibraryLink(tab.Url);
        }

        static byte[] MakeThumbnail(MemoryStream raw)
        {
            raw.Position=0;
            using(var frame=Image.FromStream(raw))
            using(var small=TabCard.ScaleFrame(frame,416,212))
            using(var jpeg=new MemoryStream())
            {
                small.Save(jpeg,System.Drawing.Imaging.ImageFormat.Jpeg);
                return jpeg.Length<=65536 ? jpeg.ToArray() : null;
            }
        }

        void DrawTabPreview(Tab tab)
        {
            if(tab!=cardSource || tab.PreviewJpeg==null)return;
            using(var data=new MemoryStream(tab.PreviewJpeg,false))
            using(var frame=Image.FromStream(data))tabCard.Preview(frame);
        }

        async void CaptureTabPreview(Tab tab)
        {
            if(!CanSnapshot(tab) || tab.PreviewPending)return;
            previewTimer.Stop();
            var view=tab.View;
            var address=tab.Url;
            var navigation=tab.Navigation;
            tab.PreviewPending=true;
            try
            {
                // A clipped DevTools screenshot can leave Chromium drawing the
                // page at thumbnail size. Only resize a copy of a visible frame.
                using(var raw=new MemoryStream())
                {
                    await tab.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg,raw);
                    if(!CanSnapshot(tab) || tab.View!=view || tab.Navigation!=navigation || tab.Url!=address)return;
                    // Decode and downsample large frames off the window thread.
                    var thumbnail=await Task.Run(()=>MakeThumbnail(raw));
                    if(!CanSnapshot(tab) || tab.View!=view || tab.Navigation!=navigation || tab.Url!=address)return;
                    tab.PreviewJpeg=thumbnail;
                    DrawTabPreview(tab);
                }
            }
            catch(Exception) { /* A lost surface leaves the title and site available. */ }
            finally { tab.PreviewPending=false; }
        }

        async void ShowTabCard(Tab tab,Command c)
        {
            HideTabCard();
            if(!Visible || WindowEnding || full || !ready || tab==null || active==null ||
               tab.Private || active.Private || activeContext!=null || !LibraryLink(tab.Url))return;
            int width=Math.Min(ClientSize.Width,(int)(278*GetDpiForWindow(Handle)/96));
            if(width<170)return;
            var card=new TabCard(tab.Title,Protection.Host(tab.Url),width,c.light);
            tabCard=card;
            cardSource=tab;
            bool sleeping=tab.Sleeping || tab.Deferred;
            card.Detail=sleeping?"Sleeping":tab.View==null || !tab.Ready?"Loading":"";
            int anchor=Math.Max(0,Math.Min(c.y,ClientSize.Height-width*3/4));
            card.Location=new Point(Math.Max(0,Math.Min(c.x,ClientSize.Width-width)),anchor);
            Controls.Add(card);
            card.MouseEnter+=(s,e)=>HideTabCard();
            card.BringToFront();
            if(tab.View==null || !tab.Ready || sleeping)return;
            try
            {
                if(!tab.Busy)DrawTabPreview(tab);
                if(tab==active)CaptureTabPreview(tab);
                var info=await env.GetProcessExtendedInfosAsync();
                if(tabCard!=card || WindowEnding)return;
                long bytes=TabBytes(tab,info);
                if(bytes>0)card.Detail=Math.Max(1,bytes>>20)+" MiB";
                card.Invalidate();
            }
            catch(Exception) { /* Process information is optional. */ }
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
            public static Bitmap ScaleFrame(Image source,int width,int limit)
            {
                int height=Math.Max(1,Math.Min(limit,source.Height*width/source.Width));
                var resized=new Bitmap(width,height);
                using(var g=Graphics.FromImage(resized))
                {
                    g.InterpolationMode=InterpolationMode.HighQualityBilinear;
                    g.DrawImage(source,new Rectangle(0,0,width,height),0,0,source.Width,
                        Math.Min(source.Height,height*source.Width/width),GraphicsUnit.Pixel);
                }
                return resized;
            }
            public void Preview(Image source)
            {
                var resized=ScaleFrame(source,Width-2,Px(142));
                if(picture!=null)picture.Dispose();
                picture=resized;
                Height=top+picture.Height+1;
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
