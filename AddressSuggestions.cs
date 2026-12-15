using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        AddressList addressList;

        void HideSuggestions()
        {
            if (addressList == null || !addressList.Open) return;
            addressList.Clear();
            Send(new { kind="suggestionsClosed", sequence=addressList.Sequence });
        }

        void Suggestions(Command c)
        {
            if (active == null || c.id != active.Id || active.Private || privateWindow || full) return;
            if (c.links == null)
            {
                if (addressList != null && addressList.Open && addressList.Sequence == c.top)
                    addressList.Highlight(c.index);
                return;
            }
            if (c.links.Length < 3 || c.links.Length > 15 || c.links.Length % 3 != 0) return;
            if (addressList == null)
            {
                addressList = new AddressList();
                addressList.Pick = (index,newTab) => {
                    Send(new {kind="pickedSuggestion",sequence=addressList.Sequence,index,newTab});
                    HideSuggestions();
                };
                Controls.Add(addressList);
            }
            // The trusted shell supplies physical pixels measured from the address bar.
            int height = Math.Max(30, Math.Min(c.left, 256));
            int width = Math.Min(c.right, ClientSize.Width-c.x);
            int total = height * (c.links.Length / 3) + height/4;
            if (c.x < 0 || c.y < 0 || width < 80 || total > ClientSize.Height-c.y)
            {
                HideSuggestions();
                Send(new { kind="suggestionsClosed", sequence=c.top });
                return;
            }
            addressList.Present(c, new Rectangle(c.x,c.y,width,total),height);
        }

        // A non-selectable child stays above the active website without stealing
        // the address field's keyboard focus or creating another browser process.
        sealed class AddressList : Control
        {
            public Action<int,bool> Pick;
            public int Sequence;
            public bool Open { get { return rows != null; } }
            string[] rows;
            bool light;
            int rowHeight, selected, hovered, pressed;
            int Px(int value) { return (int)Math.Round(value * rowHeight / 46.0); }

            public AddressList()
            {
                Visible = false;
                TabStop = false;
                SetStyle(ControlStyles.Selectable, false);
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
            }
            public void Clear()
            {
                rows = null;
                Hide();
            }
            public void Present(Command c, Rectangle bounds, int height)
            {
                Sequence = c.top;
                rowHeight = height;
                light = c.light;
                rows = c.links;
                pressed = -1;
                Highlight(c.index);
                BackColor = light ? Color.White : Color.FromArgb(25,29,42);
                if (Size != bounds.Size)
                    using (var shape = Rounded(new Rectangle(Point.Empty,bounds.Size),Px(12)))
                        Region = new Region(shape);
                Bounds = bounds;
                BringToFront();
                Show();
            }
            public void Highlight(int index)
            {
                hovered = -1;
                selected = index;
                Invalidate();
            }
            int Hit(Point p)
            {
                int y = p.Y-rowHeight/8;
                return Open && ClientRectangle.Contains(p) && y >= 0 && y/rowHeight < rows.Length/3 ? y/rowHeight : -1;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                int index = Hit(e.Location);
                if (index != hovered) { hovered=index; Invalidate(); }
            }
            protected override void OnMouseLeave(EventArgs e) { hovered=-1; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { pressed=Hit(e.Location); }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                int index = Hit(e.Location);
                if (index >= 0 && pressed == index && (e.Button==MouseButtons.Left || e.Button==MouseButtons.Middle))
                    Pick(index, e.Button==MouseButtons.Middle || (ModifierKeys & (Keys.Control|Keys.Alt))!=0);
                pressed=-1;
            }

            static GraphicsPath Rounded(Rectangle r, int radius)
            {
                var path=new GraphicsPath();
                int d=Math.Min(2*radius,Math.Min(r.Width,r.Height));
                path.AddArc(r.Left,r.Top,d,d,180,90);
                path.AddArc(r.Right-d,r.Top,d,d,270,90);
                path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
                path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
                path.CloseFigure();
                return path;
            }
            const TextFormatFlags TextStyle = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            protected override void OnPaint(PaintEventArgs e)
            {
                if (!Open) return;
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                var ink=light?Color.FromArgb(23,30,52):Color.FromArgb(242,244,253);
                var muted=light?Color.FromArgb(83,94,124):Color.FromArgb(173,184,209);
                var accent=light?Color.FromArgb(50,82,183):Color.FromArgb(155,194,255);
                using (var shape=Rounded(new Rectangle(0,0,Width-1,Height-1),Px(12)))
                using (var pen=new Pen(light?Color.FromArgb(191,201,227):Color.FromArgb(63,74,101)))
                    g.DrawPath(pen,shape);
                using (var title=new Font("Segoe UI Semibold",Px(13),GraphicsUnit.Pixel))
                using (var detail=new Font("Segoe UI",Px(12),GraphicsUnit.Pixel))
                using (var icon=new Font("Segoe MDL2 Assets",Px(16),GraphicsUnit.Pixel))
                using (var mark=new SolidBrush(light?Color.FromArgb(228,237,255):Color.FromArgb(45,60,92)))
                for(int i=0;i<rows.Length/3;++i)
                {
                    int y=rowHeight/8+i*rowHeight;
                    bool hot=i==(hovered>=0?hovered:selected);
                    if(hot)
                        using(var shape=Rounded(new Rectangle(Px(5),y,Width-Px(10),rowHeight),Px(8)))
                            g.FillPath(mark,shape);
                    string label=rows[3*i];
                    string glyph=label=="History"?"\uE81C":label=="Bookmark"?"\uE734":label=="Shortcut"?"\uE8A7":label=="Search"?"\uE721":"\uE8AA";
                    int tag=Width>=Px(310)?Px(80):0;
                    int w=Math.Max(1,Width-Px(62)-tag);
                    TextRenderer.DrawText(g,glyph,icon,new Rectangle(Px(8),y,Px(32),rowHeight),accent,TextStyle|TextFormatFlags.HorizontalCenter);
                    TextRenderer.DrawText(g,rows[3*i+1],title,new Rectangle(Px(46),y+Px(5),w,Px(18)),ink,TextStyle);
                    TextRenderer.DrawText(g,rows[3*i+2],detail,new Rectangle(Px(46),y+Px(23),w,Px(18)),muted,TextStyle);
                    if(tag!=0)TextRenderer.DrawText(g,label,detail,new Rectangle(Width-tag-Px(16),y,tag,rowHeight),hot?accent:muted,TextStyle|TextFormatFlags.Right);
                }
            }
        }
    }
}
