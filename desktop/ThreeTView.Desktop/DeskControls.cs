using System.Drawing;
using System.Windows.Forms;
using ThreeTView.SupportUI;

namespace ThreeTView.Desktop;

internal static class DeskControls
{
    internal static void Face(Graphics g,Rectangle box,string? avatar,string name,Font font){
        if(!string.IsNullOrEmpty(avatar)){
            try{
                using var stream=new System.IO.MemoryStream(Convert.FromBase64String(avatar));
                using var image=Image.FromStream(stream);
                if(image.Width==80&&image.Height==80){
                    using var clip=new System.Drawing.Drawing2D.GraphicsPath();clip.AddEllipse(box);
                    var saved=g.Save();
                    try{g.SetClip(clip,System.Drawing.Drawing2D.CombineMode.Intersect);g.DrawImage(image,box);}
                    finally{g.Restore(saved);}
                    return;
                }
            }catch(Exception ex) when(ex is ArgumentException or FormatException or System.Runtime.InteropServices.ExternalException){}
        }
        Kit.Round(g,box,box.Width/2,Kit.Tint,Kit.Tint);
        Kit.CenterGlyph(g,string.IsNullOrWhiteSpace(name)?"?":System.Globalization.StringInfo.GetNextTextElement(name.Trim()).ToUpperInvariant(),font,box,Kit.Blue);
    }
    internal static Control Select(ComboBox box)
    {
        box.FlatStyle=FlatStyle.Flat;
        box.BackColor=Color.White;
        box.DrawMode=DrawMode.OwnerDrawFixed;
        void FitItem()=>box.ItemHeight=box.LogicalToDeviceUnits(24);
        FitItem();
        box.HandleCreated+=(_,_)=>FitItem();
        box.DpiChangedAfterParent+=(_,_)=>FitItem();
        box.DrawItem+=(_,e)=>{
            if(e.Index<0||e.Index>=box.Items.Count)return;
            bool selected=(e.State&DrawItemState.Selected)!=0 && (e.State&DrawItemState.ComboBoxEdit)==0;
            using var brush=new SolidBrush(selected?Kit.Tint:Color.White);
            e.Graphics.FillRectangle(brush,e.Bounds);
            var rect=Rectangle.Inflate(e.Bounds,-3,0);
            if(box.Items[e.Index] is SupportListForm.Choice person){
                int d=rect.Height-2*box.LogicalToDeviceUnits(2);
                var avatarBox=new Rectangle(rect.Left,rect.Top+(rect.Height-d)/2,d,d);
                if(person.Id==0){
                    Kit.Round(e.Graphics,avatarBox,d/2,Kit.Tint,Kit.Tint);
                    using var group=new Font("Segoe MDL2 Assets",d*.58f,FontStyle.Regular,GraphicsUnit.Pixel);
                    Kit.CenterGlyph(e.Graphics,"\uE716",group,avatarBox,Kit.Blue);
                }else Face(e.Graphics,avatarBox,person.Avatar,person.Title,box.Font);
                rect.X+=d+6;rect.Width-=d+6;
            }
            Kit.Draw(e.Graphics,box.GetItemText(box.Items[e.Index])??"",box.Font,rect,Kit.Ink);
        };
        return Wrap(box);
    }

    internal static Control Wrap(Control input,string prefix="")
    {
        var frame=new Frame{Height=38,Margin=new Padding(4)};
        input.Margin=Padding.Empty;
        var label=new Label{Text=prefix,AutoSize=true,ForeColor=Kit.Muted};
        frame.Controls.Add(input);
        if(prefix!="")frame.Controls.Add(label);
        frame.Layout+=(_,_)=>{
            int pad=frame.LogicalToDeviceUnits(new Size(10,10)).Width;
            int x=pad;
            if(prefix!="")
            {
                label.Location=new Point(x,(frame.Height-label.Height)/2);
                x+=label.Width+pad;
            }
            input.SetBounds(x,(frame.Height-input.Height)/2,Math.Max(1,frame.Width-x-pad),input.Height);
        };
        if(input is ComboBox or DateTimePicker)
        {
            // Keep keyboard navigation and the native popup, clip the inset Windows border.
            void ClipEdge()
            {
                int rim=input.LogicalToDeviceUnits(2);
                var bounds=Rectangle.Inflate(input.ClientRectangle,-rim,-rim);
                if(bounds.Width>0&&bounds.Height>0)input.Region=new Region(bounds);
            }
            input.SizeChanged+=(_,_)=>ClipEdge();
            input.HandleCreated+=(_,_)=>ClipEdge();
        }
        frame.Click+=(_,_)=>{
            input.Focus();
            if(input is ComboBox combo)combo.DroppedDown=true;
            if(input is CheckBox check)check.Checked=!check.Checked;
        };
        input.GotFocus+=(_,_)=>frame.Invalidate();
        input.LostFocus+=(_,_)=>frame.Invalidate();
        return frame;
    }
}

internal sealed class DeskCombo : ComboBox
{
    public DeskCombo()
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.DoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
        SelectedIndexChanged+=(_,_)=>Invalidate();
        DropDownClosed+=(_,_)=>Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.Clear(BackColor);
        int side=LogicalToDeviceUnits(18);
        var area=new Rectangle(0,0,Math.Max(1,ClientSize.Width-side),ClientSize.Height);
        if(SelectedIndex>=0)OnDrawItem(new DrawItemEventArgs(g,Font,area,SelectedIndex,DrawItemState.ComboBoxEdit));
        float scale=DeviceDpi/96f;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var stroke=new Pen(Enabled?Kit.Muted:Kit.Line,1.45f*scale){
            StartCap=System.Drawing.Drawing2D.LineCap.Round,EndCap=System.Drawing.Drawing2D.LineCap.Round,
            LineJoin=System.Drawing.Drawing2D.LineJoin.Round};
        float x=ClientSize.Width-side*.5f,y=(ClientSize.Height-1)*.5f;
        g.DrawLines(stroke,new PointF[]{new(x-3.5f*scale,y-1.7f*scale),new(x,y+1.7f*scale),new(x+3.5f*scale,y-1.7f*scale)});
    }
}

internal sealed class DeskDate : DateTimePicker
{
    internal DeskDate(string name)
    {
        AccessibleName=name;
        Format=DateTimePickerFormat.Custom;CustomFormat="dd/MM/yyyy";
        ShowCheckBox=true;Checked=false;
    }
    protected override CreateParams CreateParams
    {
        get
        {
            var style=base.CreateParams;
            style.ExStyle&=~0x200; // WS_EX_CLIENTEDGE, the shared frame supplies the border.
            style.Style&=~0x800000;
            return style;
        }
    }
}
