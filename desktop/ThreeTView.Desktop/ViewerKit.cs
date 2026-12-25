// Shared by the 3TViewer SDK and its WinForms host. Refresh with Refresh-SupportRuntime.ps1.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ThreeTView.SupportUI
{
    internal static class Kit
    {
        public static readonly Color Page=Color.FromArgb(244,247,251), Ink=Color.FromArgb(35,59,82),
            Muted=Color.FromArgb(82,111,136), Line=Color.FromArgb(207,219,231), Blue=Color.FromArgb(8,121,191),
            Tint=Color.FromArgb(234,246,255), Green=Color.FromArgb(15,124,84), Red=Color.FromArgb(185,53,56);
        public static Font Font(float size,bool bold=false)=>new Font(bold?"Segoe UI Semibold":"Segoe UI",size);
        public static void Round(Graphics g,Rectangle bounds,int r,Color fill,Color border)
        {
            if(bounds.Width<3||bounds.Height<3)return;
            int d=Math.Max(1,Math.Min(r*2,Math.Min(bounds.Width-1,bounds.Height-1)));
            int x=bounds.X,y=bounds.Y,right=bounds.Right-d-1,bottom=bounds.Bottom-d-1;
            using var p=new GraphicsPath();
            p.AddArc(x,y,d,d,180,90);p.AddArc(right,y,d,d,270,90);
            p.AddArc(right,bottom,d,d,0,90);p.AddArc(x,bottom,d,d,90,90);p.CloseFigure();
            var mode=g.SmoothingMode;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var brush=new SolidBrush(fill);
            using var pen=new Pen(border);
            g.FillPath(brush,p);g.DrawPath(pen,p);
            g.SmoothingMode=mode;
        }
        public static void Star(Graphics g,Rectangle box,bool filled=true)
        {
            var points=new PointF[10];
            for(int i=0;i<10;i++)
            {
                float radius=Math.Min(box.Width,box.Height)*(i%2==0?.49f:.245f);
                float angle=(i-2.5f)*MathF.PI/5;
                points[i]=new(box.X+box.Width*.5f+radius*MathF.Cos(angle),box.Y+box.Height*.52f+radius*MathF.Sin(angle));
            }
            var old=g.SmoothingMode;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var fill=new SolidBrush(filled?Color.FromArgb(255,190,23):Color.FromArgb(255,249,227));
            using var edge=new Pen(filled?Color.FromArgb(255,174,12):Color.FromArgb(243,188,65),Math.Max(1,box.Width/21f)){LineJoin=LineJoin.Round};
            g.FillPolygon(fill,points);g.DrawPolygon(edge,points);
            g.SmoothingMode=old;
        }
        public static void CenterGlyph(Graphics g,string text,Font font,Rectangle rect,Color color)
        {
            using var path=new GraphicsPath();
            using var family=font.FontFamily;
            float em=font.Unit==GraphicsUnit.Pixel?font.Size:font.SizeInPoints*g.DpiY/72f;
            path.AddString(text,family,(int)font.Style,em,PointF.Empty,StringFormat.GenericTypographic);
            if(path.PointCount==0)return;
            var bounds=path.GetBounds();
            using var move=new Matrix();
            move.Translate(rect.Left+(rect.Width-bounds.Width)/2f-bounds.Left,
                           rect.Top+(rect.Height-bounds.Height)/2f-bounds.Top);
            path.Transform(move);
            using var brush=new SolidBrush(color);
            var saved=g.Save();
            try{g.SmoothingMode=SmoothingMode.AntiAlias;g.FillPath(brush,path);}
            finally{g.Restore(saved);}
        }
        public static void Draw(Graphics g,string text,Font font,Rectangle rect,Color color,bool center=false)
        {
            if(center&&font.Name=="Segoe MDL2 Assets"){CenterGlyph(g,text,font,rect,color);return;}
            TextRenderer.DrawText(g,text,font,rect,color,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|
                TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding|
                (center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
        }
        public static Bitmap Symbol(string glyph,int size,Color color)
        {
            var image=new Bitmap(size,size);
            using var g=Graphics.FromImage(image);
            using var font=new Font("Segoe MDL2 Assets",size*.85f,GraphicsUnit.Pixel);
            CenterGlyph(g,glyph,font,new Rectangle(0,0,size,size),color);
            return image;
        }
        public static Label Glyph(string glyph,int size=40)
        {
            return new GlyphLabel{Font=new Font("Segoe MDL2 Assets",size*.37f),Text=glyph,
                TextAlign=ContentAlignment.MiddleCenter,ForeColor=Blue,BackColor=Tint,Size=new Size(size,size),Margin=Padding.Empty};
        }
        public static Panel Field(TextBox box,int height=40,string glyph="")
        {
            var panel=new Frame{Height=height,Margin=new Padding(3,4,3,4),Padding=new Padding(11,9,11,7)};
            box.BorderStyle=BorderStyle.None;box.BackColor=Color.White;box.ForeColor=Ink;
            box.Dock=box.Multiline?DockStyle.Fill:DockStyle.Top;
            panel.Controls.Add(box);
            if(glyph.Length>0){
                var icon=Glyph(glyph,32);icon.BackColor=Color.White;icon.ForeColor=Muted;
                icon.Dock=DockStyle.Left;icon.TextAlign=ContentAlignment.MiddleLeft;
                icon.Click+=(_,__)=>box.Focus();panel.Controls.Add(icon);
            }
            if(!box.Multiline)panel.Layout+=(_,_)=>{
                int pad=Math.Max(1,(panel.ClientSize.Height-box.PreferredHeight)/2);
                if(panel.Padding.Top!=pad)panel.Padding=new Padding(panel.Padding.Left,pad,panel.Padding.Right,pad);
            };
            box.GotFocus+=(_,__)=>panel.Invalidate();
            box.LostFocus+=(_,__)=>panel.Invalidate();
            panel.Click+=(_,__)=>box.Focus();
            return panel;
        }
    }

    internal sealed class GlyphLabel:Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if(string.IsNullOrEmpty(Text))return;
            var area=ClientRectangle;
            if(TextAlign==ContentAlignment.MiddleLeft)
                area.Width=Math.Min(area.Width,LogicalToDeviceUnits(22));
            Kit.CenterGlyph(e.Graphics,Text,Font,area,ForeColor);
        }
    }

    internal sealed class Frame:Panel
    {
        public Frame(){DoubleBuffered=true;BackColor=Color.White;}
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor??Kit.Page);
            Kit.Round(e.Graphics,ClientRectangle,8*DeviceDpi/96,BackColor,ContainsFocus && Controls.Count>0 && Controls[0] is TextBox or ComboBox or DateTimePicker or CheckBox?Kit.Blue:Kit.Line);
        }
    }

    internal sealed class ViewerButton:Button
    {
        private bool hover,pressed;
        internal string Glyph="";
        internal bool Primary;
        internal bool Danger=false;
        internal bool Star=false;
        public ViewerButton()
        {
            FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
            DoubleBuffered=true;Cursor=Cursors.Hand;Font=Kit.Font(9.75f,true);
            AutoSize=true;AutoSizeMode=AutoSizeMode.GrowAndShrink;
            Padding=new Padding(12,6,12,6);Margin=new Padding(4);
        }
        public override Size GetPreferredSize(Size proposedSize)
        {
            int s=DeviceDpi;
            return new Size(TextRenderer.MeasureText(Text,Font).Width+Padding.Horizontal+(Glyph.Length>0?23*s/96:0),
                Math.Max(36*s/96,Font.Height+Padding.Vertical));
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=pressed=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=true;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.Clear(Parent?.BackColor??Kit.Page);
            int s=DeviceDpi;
            Color accent=Danger?Kit.Red:Kit.Blue;
            var bg=!Enabled?Color.FromArgb(226,233,241):Primary?(hover||pressed?ControlPaint.Dark(accent,.12f):accent):hover?Kit.Tint:Color.FromArgb(239,246,252);
            var fg=!Enabled?Kit.Muted:Primary?Color.White:accent;
            if(Star){
                fg=ForeColor;bg=hover?Color.FromArgb(255,245,214):Parent?.BackColor??Color.White;
            }
            Kit.Round(g,ClientRectangle,8*s/96,bg,Star?Parent?.BackColor??Color.White:Primary&&Enabled?accent:Kit.Line);
            var rect=ClientRectangle;
            if(Glyph.Length!=0){
                int gap=22*s/96;
                var labelWidth=TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
                int x=Math.Max(0,(Width-labelWidth-gap)/2);
                using var font=new Font("Segoe MDL2 Assets",10.5f);
                int iconWidth=Math.Min(gap,LogicalToDeviceUnits(16));
                Kit.Draw(g,Glyph,font,new Rectangle(x,0,iconWidth,Height),fg,true);
                rect.X=x+gap;rect.Width=Math.Max(1,Math.Min(labelWidth,Width-rect.X));
            }
            if(Star)
            {
                int side=Math.Min(Height-6,34*s/96);
                Kit.Star(g,new Rectangle((Width-side)/2,(Height-side)/2,side,side),Text=="★");
            }
            else Kit.Draw(g,Text,Font,rect,fg,true);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4),fg,bg);
        }
    }
}
