using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WebX
{
    sealed partial class Browser
    {
        // Lightweight native controller. The player and audio remain in the tab.
        sealed class MusicWindow : Form
        {
            const int W=352,H=183;
            static readonly Color Base=Color.FromArgb(22,25,37), Muted=Color.FromArgb(167,179,203),
                Ink=Color.FromArgb(244,246,255), Accent=Color.FromArgb(157,190,255), Line=Color.FromArgb(60,68,91);
            readonly Action<string,double> send;
            readonly ToolTip tips=new ToolTip();
            readonly MusicButton play,previous,next,speaker,pin,trayButton,closeButton;
            readonly Range seek,volume;
            string source="",song="",artist="",notice="";
            DateTime until;
            double seconds,length;
            float scale;
            bool dragging;
            Point origin;

            protected override bool ShowWithoutActivation {get{return true;}}

            public MusicWindow(Icon logo,Action<string,double> action,Rectangle work,Point? saved)
            {
                send=action;
                Text="WebX music player";
                Name="WebXMusic";
                AccessibleName=Text;
                Icon=logo;
                AutoScaleMode=AutoScaleMode.None;
                TopMost=true;
                FormBorderStyle=FormBorderStyle.None;
                ShowInTaskbar=false;
                StartPosition=FormStartPosition.Manual;
                BackColor=Base;
                DoubleBuffered=true;
                Location=new Point(work.Left+20,work.Top+20);
                var dpi=GetDpiForWindow(Handle);
                scale=Math.Max(1,dpi/96f);
                ClientSize=new Size(P(W),P(H));
                var corner=new Point(work.Right-Width-P(18),work.Bottom-Height-P(18));
                if(saved.HasValue && Screen.FromPoint(saved.Value).WorkingArea.Contains(new Rectangle(saved.Value,Size)))
                    corner=saved.Value;
                Location=corner;
                int round=2,dark=1;
                DwmSetWindowAttribute(Handle,20,ref dark,4);
                DwmSetWindowAttribute(Handle,33,ref round,4);
                pin=Add("pin",188,6,28,"Turn off always on top",()=>{
                    TopMost=!TopMost;
                    pin.Checked=TopMost;
                    Describe(pin,TopMost?"Turn off always on top":"Keep on top");
                });
                pin.Checked=true;
                trayButton=Add("tray",218,6,28,"Minimize WebX to tray",()=>send("tray",0));
                Add("return",248,6,28,"Return to playing tab",()=>send("return",0));
                Add("minimize",286,6,28,"Minimize player to tray (Esc)",()=>send("minimize",0));
                closeButton=Add("close",316,6,28,"Close player and keep listening",Close);
                previous=Add("previous",12,135,34,"Previous track",()=>send("previous",0));
                play=Add("play",51,132,40,"Play",()=>send("toggle",0));
                next=Add("next",96,135,34,"Next track",()=>send("next",0));
                speaker=Add("volume",192,136,32,"Mute tab",()=>send("mute",0));
                seek=Bar("Playback position",57,103,238,amount=>send("seek",amount*length));
                volume=Bar("Player volume",227,141,108,amount=>send("volume",amount));
                ActiveControl=play;
            }

            int P(int value){return (int)Math.Round(value*scale);}
            MusicButton Add(string glyph,int x,int y,int size,string caption,Action onClick)
            {
                var button=new MusicButton {Name=glyph,Glyph=glyph,Cursor=Cursors.Hand,
                    Bounds=new Rectangle(P(x),P(y),P(size),P(size))};
                button.Click+=(s,e)=>onClick();
                Controls.Add(button);
                Describe(button,caption);
                return button;
            }
            void Describe(MusicButton button,string caption)
            {
                if(button.AccessibleName==caption)return;
                button.AccessibleName=caption;
                tips.SetToolTip(button,caption);
                button.Invalidate();
            }
            Range Bar(string caption,int x,int y,int width,Action<double> changed)
            {
                var bar=new Range {AccessibleName=caption,Changed=changed,Bounds=new Rectangle(P(x),P(y),P(width),P(22))};
                Controls.Add(bar);
                tips.SetToolTip(bar,caption);
                return bar;
            }
            public void BrowserVisibility(bool shown,bool playerOnly=false)
            {
                trayButton.Glyph=shown?"tray":"restore";
                Describe(trayButton,shown?"Minimize WebX to tray":"Show WebX");
                Describe(closeButton,playerOnly?"Close player and exit WebX":"Close player and keep listening");
            }
            public void Hint(string message)
            {
                notice=message;
                until=DateTime.UtcNow.AddSeconds(3);
                Invalidate();
            }
            static string Plain(string raw)
            {
                return ExtensionText(raw??"");
            }
            public void Display(Track track,Tab tab,bool loaded)
            {
                string host=Protection.Host(tab.Url);
                if(host.StartsWith("www.",StringComparison.Ordinal))host=host.Substring(4);
                source=tab.Private?"Private tab":host;
                song=Plain(track==null?"":track.title);
                if(song=="")song=Plain(tab.Title);
                if(song=="")song="WebX music player";
                artist=Plain(track==null?"":track.artist);
                if(track==null)artist=loaded?"No supported player on this page":"Looking for playback…";
                else if(artist=="")artist=track.playing?"Playing":"Paused";
                AccessibleName=song+" · "+artist;
                play.Glyph=track!=null && track.playing?"pause":"play";
                Describe(play,play.Glyph=="pause"?"Pause":"Play");
                play.Enabled=track!=null && track.canPlay;
                previous.Enabled=track!=null && track.canPrevious;
                next.Enabled=track!=null && track.canNext;
                speaker.Glyph=tab.Muted?"muted":"volume";
                Describe(speaker,tab.Muted?"Unmute tab":"Mute tab");
                seconds=track==null?0:track.position;
                length=track==null?0:track.duration;
                seek.Enabled=length>0 && track.canSeek;
                seek.Set(length>0?seconds/length:0);
                volume.Enabled=track!=null && track.canVolume;
                volume.Set(track==null || tab.Muted?0:track.volume);
                Invalidate();
            }

            static string Time(double value)
            {
                int t=(int)Math.Max(0,Math.Min(359999,value));
                return (t>=3600?t/3600+":":"")+(t/60%60).ToString(t>=3600?"00":"0")+":"+(t%60).ToString("00");
            }

            void Label(Graphics g,string text,int x,int y,int w,int h,float size,Color color,bool strong=false,bool center=false)
            {
                using(var font=new Font(strong?"Segoe UI Semibold":"Segoe UI",size*scale,FontStyle.Regular,GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g,text,font,new Rectangle(P(x),P(y),P(w),P(h)),color,
                        TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|
                        TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|(center?TextFormatFlags.HorizontalCenter:0));
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var outline=new Pen(Line))g.DrawRectangle(outline,0,0,ClientSize.Width-1,ClientSize.Height-1);
                g.DrawIcon(Icon,new Rectangle(P(17),P(11),P(19),P(19)));
                Label(g,source,44,7,139,26,12,Muted,true);
                var saved=g.Save();
                g.ScaleTransform(scale,scale);
                // Vinyl label and grooves stay local, even for private tracks.
                using(var disc=new LinearGradientBrush(new Rectangle(17,44,53,53),
                    Color.FromArgb(54,72,106),Color.FromArgb(31,34,56),52))
                using(var groove=new Pen(Color.FromArgb(74,151,179,227),.7f))
                using(var band=new LinearGradientBrush(new Rectangle(32,57,24,25),
                    Color.FromArgb(106,237,220),Color.FromArgb(144,99,252),58))
                {
                    g.FillEllipse(disc,17,44,52,52);
                    for(int i=1;i<=10;i+=3)g.DrawEllipse(groove,17+i,44+i,52-2*i,52-2*i);
                    g.FillEllipse(band,31,58,24,24);
                    using(var hole=new SolidBrush(Base))g.FillEllipse(hole,40,67,6,6);
                }
                g.Restore(saved);
                Label(g,song,82,45,251,25,17,Ink,true);
                Label(g,until>DateTime.UtcNow?notice:artist,82,71,251,21,13,Muted);
                Label(g,Time(seek.Capture?seek.Fraction*length:seconds),3,103,54,22,length>=3600?10:12,Muted,false,true);
                Label(g,length>0?Time(length):"–:––",295,103,54,22,length>=3600?10:12,Muted,false,true);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if(e.Button==MouseButtons.Left){dragging=true;origin=e.Location;Capture=true;}
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if(!dragging || !Capture)return;
                var work=Screen.FromPoint(Cursor.Position).WorkingArea;
                Location=new Point(Math.Max(work.Left,Math.Min(work.Right-Width,Cursor.Position.X-origin.X)),
                    Math.Max(work.Top,Math.Min(work.Bottom-Height,Cursor.Position.Y-origin.Y)));
            }
            protected override void OnMouseUp(MouseEventArgs e){Capture=dragging=false;}

            protected override bool ProcessCmdKey(ref Message msg,Keys key)
            {
                if(key==Keys.Escape){send("minimize",0);return true;}
                if(key==Keys.Space){send("toggle",0);return true;}
                if(key==Keys.Left || key==Keys.Right)
                {
                    if(volume.Focused && volume.Enabled)volume.Adjust(key==Keys.Left?-.05:.05);
                    else if(seek.Enabled)send("seek",Math.Max(0,Math.Min(length,seconds+(key==Keys.Left?-5:5))));
                    return true;
                }
                if(key==Keys.Up || key==Keys.Down)
                {
                    if(volume.Enabled)volume.Adjust(key==Keys.Up ? .05 : -.05);
                    return true;
                }
                return base.ProcessCmdKey(ref msg,key);
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing)tips.Dispose();
                base.Dispose(disposing);
            }

            sealed class Range : Control
            {
                public Action<double> Changed;
                public double Fraction {get;private set;}
                public Range()
                {
                    AccessibleRole=AccessibleRole.Slider;
                    Cursor=Cursors.Hand;
                    DoubleBuffered=true;
                    TabStop=true;
                }
                public void Set(double amount)
                {
                    if(Capture)return;
                    Fraction=Math.Min(1,Math.Max(0,amount));Invalidate();
                }
                public void Adjust(double delta){Set(Fraction+delta);Changed(Fraction);}
                void MoveKnob(int x)
                {
                    double padding=Height*.25;
                    Fraction=Math.Max(0,Math.Min(1,(x-padding)/(Width-2*padding)));
                    Invalidate();
                    Parent.Invalidate();
                }
                protected override void OnMouseDown(MouseEventArgs e)
                {
                    if(e.Button==MouseButtons.Left){Focus();Capture=true;MoveKnob(e.X);}
                }
                protected override void OnMouseMove(MouseEventArgs e){if(Capture)MoveKnob(e.X);}
                protected override void OnMouseUp(MouseEventArgs e)
                {
                    if(e.Button!=MouseButtons.Left)return;
                    MoveKnob(e.X);Capture=false;Changed(Fraction);
                }
                protected override void OnGotFocus(EventArgs e){Invalidate();}
                protected override void OnLostFocus(EventArgs e){Invalidate();}
                protected override void OnPaint(PaintEventArgs e)
                {
                    var g=e.Graphics;
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    float r=Height*.25f,y=Height/2f,x=r+(float)Fraction*(Width-2*r);
                    using(var pen=new Pen(Line,Height*.17f){StartCap=LineCap.Round,EndCap=LineCap.Round})
                    {
                        g.DrawLine(pen,r,y,Width-r,y);
                        if(!Enabled)return;
                        pen.Color=Accent;
                        g.DrawLine(pen,r,y,x,y);
                    }
                    using(var knob=new SolidBrush(Focused?Ink:Accent))g.FillEllipse(knob,x-r,y-r,2*r,2*r);
                }
            }

            sealed class MusicButton : Button
            {
                public string Glyph;
                public bool Checked;
                bool over;
                public MusicButton(){DoubleBuffered=true;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;}
                protected override void OnMouseEnter(EventArgs e){over=true;Invalidate();}
                protected override void OnMouseLeave(EventArgs e){over=false;Invalidate();}
                protected override void OnPaint(PaintEventArgs e)
                {
                    var g=e.Graphics;
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.Clear(Base);
                    bool main=Glyph=="play" || Glyph=="pause";
                    bool highlight=over || (Focused && ShowFocusCues);
                    if(main || highlight && Enabled)
                    using(var bg=new SolidBrush(main?(Enabled?(highlight?Ink:Accent):Line):Line))
                        g.FillEllipse(bg,0,0,Width-1,Height-1);
                    g.TranslateTransform(Width/2f,Height/2f);
                    float k=Width/(main?40f:32f);
                    g.ScaleTransform(k,k);
                    var color=main?Base:!Enabled?Line:Checked?Accent:Ink;
                    using(var pen=new Pen(color,1.65f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
                    using(var brush=new SolidBrush(color))
                    switch(Glyph)
                    {
                        case "play":g.FillPolygon(brush,new[]{new Point(-5,-9),new Point(9,0),new Point(-5,9)});break;
                        case "pause":g.FillRectangle(brush,-6,-8,4,16);g.FillRectangle(brush,2,-8,4,16);break;
                        case "previous":case "next":
                            if(Glyph=="previous")g.RotateTransform(180);
                            g.FillPolygon(brush,new[]{new Point(-6,-7),new Point(5,0),new Point(-6,7)});
                            g.DrawLine(pen,7,-6,7,6);break;
                        case "volume":case "muted":
                            g.DrawPolygon(pen,new[]{new Point(-9,-3),new Point(-6,-3),new Point(-1,-7),new Point(-1,7),new Point(-6,3),new Point(-9,3)});
                            if(Glyph=="volume"){g.DrawArc(pen,-4,-5,10,10,-42,84);g.DrawArc(pen,-6,-9,16,18,-42,84);}
                            else{g.DrawLine(pen,3,-3,9,3);g.DrawLine(pen,9,-3,3,3);}break;
                        case "pin":
                            if(!Checked)g.RotateTransform(32);
                            g.DrawPolygon(pen,new[]{new Point(-5,-7),new Point(5,-7),new Point(4,-6),new Point(4,-1),
                                new Point(7,3),new Point(-7,3),new Point(-4,-1),new Point(-4,-6)});
                            g.DrawLine(pen,0,3,0,9);break;
                        case "tray":g.DrawLine(pen,-7,6,7,6);g.DrawLine(pen,-4,-3,0,1);g.DrawLine(pen,4,-3,0,1);break;
                        case "minimize":g.DrawLine(pen,-6,0,6,0);break;
                        case "restore":g.DrawRectangle(pen,-7,-6,14,12);g.DrawLine(pen,-7,-2,7,-2);break;
                        case "return":
                            g.DrawLines(pen,new[]{new Point(-1,-6),new Point(-7,-6),new Point(-7,7),new Point(6,7),new Point(6,1)});
                            g.DrawLine(pen,-1,1,7,-7);g.DrawLine(pen,1,-7,7,-7);g.DrawLine(pen,7,-7,7,-1);break;
                        case "close":g.DrawLine(pen,-5,-5,5,5);g.DrawLine(pen,-5,5,5,-5);break;
                    }
                }
            }
        }
    }
}
