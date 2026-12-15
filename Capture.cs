using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace WebX
{
    sealed partial class Browser
    {
        sealed class CaptureSize { public double width {get;set;} public double height {get;set;} }
        sealed class CaptureLayout { public CaptureSize cssContentSize {get;set;} }
        sealed class CaptureImage { public string data {get;set;} }
        bool takingPicture;

        // Only the requested WebView ever enters the image, including when
        // another app overlaps it or the second split pane contains a form.
        async Task<byte[]> CapturePixels(CoreWebView2 page,bool entire)
        {
            if (!entire)
            {
                using(var data=new MemoryStream())
                {
                    await page.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,data);
                    return data.ToArray();
                }
            }
            var layout=json.Deserialize<CaptureLayout>(await page.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics","{}"));
            double w=Math.Ceiling(layout.cssContentSize.width),h=Math.Ceiling(layout.cssContentSize.height);
            if(w<1 || h<1)throw new InvalidDataException();
            // Bound the bitmap even on infinite feeds or very high-DPI displays.
            double dpr;
            if(!Double.TryParse(await page.ExecuteScriptAsync("window.devicePixelRatio"),System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out dpr) || dpr<1 || dpr>10)dpr=1;
            double scale=Math.Min(1,Math.Min(16000/Math.Max(w,h),Math.Sqrt(18000000/(w*h))))/dpr;
            if(scale<0.05)throw new ArgumentOutOfRangeException();
            var raw=await page.CallDevToolsProtocolMethodAsync("Page.captureScreenshot",json.Serialize(new {
                format="png",captureBeyondViewport=true,fromSurface=true,clip=new {x=0,y=0,width=w,height=h,scale}
            }));
            var decoder=new JavaScriptSerializer{MaxJsonLength=96000000};
            return Convert.FromBase64String(decoder.Deserialize<CaptureImage>(raw).data);
        }

        async Task CapturePage(Tab tab,string mode)
        {
            if(takingPicture || tab.Core==null || tab.Busy || tab.ErrorText!=null || !Address.IsWeb(tab.Url))return;
            takingPicture=true;
            var page=tab.Core;
            ulong nav=tab.Navigation;
            try
            {
                await Task.Delay(180);
                if(WindowEnding || active!=tab || tab.Core!=page || nav!=tab.Navigation)return;
                var capture=CapturePixels(page,mode=="entire");
                if(await Task.WhenAny(capture,Task.Delay(15000))!=capture)
                {
                    if(!WindowEnding && active==tab)Notify("The page didn’t respond. Try capturing it again.");
                    return;
                }
                byte[] bytes=await capture;
                if(WindowEnding || active!=tab || tab.Core!=page || nav!=tab.Navigation)return;
                if(mode=="region")
                {
                    using(var input=new MemoryStream(bytes))
                    using(var snapshot=new Bitmap(input))
                    using(var picker=new RegionPicker(snapshot,tab.View.RectangleToScreen(tab.View.ClientRectangle)))
                    {
                        if(picker.ShowDialog(this)!=DialogResult.OK)return;
                        using(var output=new MemoryStream())
                        using(var crop=snapshot.Clone(picker.RegionPixels,PixelFormat.Format32bppArgb))
                        {
                            crop.Save(output,ImageFormat.Png);
                            bytes=output.ToArray();
                        }
                    }
                }
                using(var save=new SaveFileDialog{Title="Save WebX screenshot",Filter="PNG image|*.png",DefaultExt="png",
                    FileName="WebX "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")+".png",RestoreDirectory=true,AddExtension=true})
                {
                    if(save.ShowDialog(this)!=DialogResult.OK)return;
                    File.WriteAllBytes(save.FileName,bytes);
                    Notify("Saved screenshot");
                }
            }
            catch(ArgumentOutOfRangeException){Notify("Page too large. Try capturing the visible area.");}
            catch(Exception){Notify("Couldn’t save a screenshot of this page.");}
            finally{ takingPicture=false; }
        }

        sealed class RegionPicker : Form
        {
            readonly Bitmap image;
            Point start;
            bool selecting;
            Rectangle selection;
            public Rectangle RegionPixels;
            public RegionPicker(Bitmap snapshot,Rectangle bounds)
            {
                image=snapshot;
                AutoScaleMode=AutoScaleMode.None;
                Text="Select an area";
                ShowInTaskbar=false;
                FormBorderStyle=FormBorderStyle.None;
                StartPosition=FormStartPosition.Manual;
                Bounds=bounds;
                DoubleBuffered=true;
                Cursor=Cursors.Cross;
                KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)DialogResult=DialogResult.Cancel;};
                MouseDown+=(s,e)=>{
                    if(e.Button!=MouseButtons.Left){DialogResult=DialogResult.Cancel;return;}
                    Capture=selecting=true;start=e.Location;selection=Rectangle.Empty;Invalidate();
                };
                MouseMove+=(s,e)=>{if(selecting)SelectArea(e.Location);};
                MouseUp+=(s,e)=>{
                    if(!selecting)return;
                    Capture=selecting=false;SelectArea(e.Location);
                    if(selection.Width<3 || selection.Height<3)return;
                    RegionPixels=Rectangle.FromLTRB(selection.Left*image.Width/ClientSize.Width,
                        selection.Top*image.Height/ClientSize.Height,selection.Right*image.Width/ClientSize.Width,
                        selection.Bottom*image.Height/ClientSize.Height);
                    DialogResult=DialogResult.OK;
                };
            }
            void SelectArea(Point end)
            {
                selection=Rectangle.Intersect(ClientRectangle,Rectangle.FromLTRB(Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),
                    Math.Max(start.X,end.X),Math.Max(start.Y,end.Y)));
                Invalidate();
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.DrawImage(image,ClientRectangle);
                var save=g.Save();
                g.ExcludeClip(selection);
                using(var mask=new SolidBrush(Color.FromArgb(130,8,14,25)))g.FillRectangle(mask,ClientRectangle);
                g.Restore(save);
                if(selection.Width>0)g.DrawRectangle(Pens.DeepSkyBlue,selection);
                else TextRenderer.DrawText(g,"Drag to select an area    ·    Esc to cancel",SystemFonts.MessageBoxFont,new Point(14,14),Color.White,Color.FromArgb(26,31,49));
            }
        }
    }
}
