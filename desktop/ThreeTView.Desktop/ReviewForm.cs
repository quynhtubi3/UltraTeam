using System.Drawing;
using System.Windows.Forms;
using ThreeTView.SupportUI;
using ThreeTView.Support;

namespace ThreeTView.Desktop;

internal class DeskForm : Form
{
    protected static ViewerButton ActionButton(string text,Action click,bool primary=false,string icon="")
    {
        var button=new ViewerButton{Text=text,Primary=primary,Glyph=icon};
        button.Click+=(_,_)=>click();
        return button;
    }

    protected static Label Caption(string text)=>new(){Text=text,AutoSize=true,ForeColor=Kit.Muted,
        Margin=new Padding(4,10,4,6),UseMnemonic=false};

    protected static FlowLayoutPanel Bar(params Control[] items)
    {
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Margin=Padding.Empty};
        bar.Controls.AddRange(items);
        return bar;
    }

    protected static TableLayoutPanel LayoutRows(params Control[] rows)
    {
        var box=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=rows.Length,ColumnCount=1,Margin=Padding.Empty};
        box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<rows.Length;i++)
        {
            box.RowStyles.Add(rows[i].Tag is "fill"?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
            box.Controls.Add(rows[i],0,i);
        }
        return box;
    }

    protected static Control Header(string glyph,Label title,Label subtitle,Control? extra=null)
    {
        var row=new TableLayoutPanel{ColumnCount=3,RowCount=1,Dock=DockStyle.Fill,AutoSize=true,Margin=new Padding(4,0,4,14)};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var icon=Kit.Glyph(glyph,48);
        icon.Margin=new Padding(0,0,12,0);icon.Anchor=AnchorStyles.Left;
        title.Font=Kit.Font(13,true);title.ForeColor=Kit.Ink;title.Margin=Padding.Empty;
        subtitle.Margin=new Padding(1,4,0,0);subtitle.Font=Kit.Font(9.5f);
        var labels=LayoutRows(title,subtitle);labels.AutoSize=true;labels.Dock=DockStyle.None;labels.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        row.Controls.Add(icon,0,0);row.Controls.Add(labels,1,0);
        if(extra!=null){extra.Anchor=AnchorStyles.Right;row.Controls.Add(extra,2,0);}
        return row;
    }

    protected static Control Card(Control contents,bool stretch=false,int padding=10)
    {
        var frame=new Frame{Dock=DockStyle.Fill,Margin=new Padding(3,2,3,9),Padding=new Padding(padding),
            AutoSize=!stretch,AutoSizeMode=AutoSizeMode.GrowAndShrink,Tag=stretch?"fill":null};
        frame.Controls.Add(contents);
        return frame;
    }

    protected static DataGridView Table()
    {
        var grid=new DeskGrid{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            AllowUserToResizeRows=false,RowHeadersVisible=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor=Color.White,BorderStyle=BorderStyle.None,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
            GridColor=Color.FromArgb(229,236,243),CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
            EnableHeadersVisualStyles=false,ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,ColumnHeadersHeight=40,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing};
        grid.RowTemplate.MinimumHeight=54;
        grid.ColumnHeadersDefaultCellStyle.BackColor=Kit.Page;
        grid.ColumnHeadersDefaultCellStyle.ForeColor=Kit.Ink;
        grid.ColumnHeadersDefaultCellStyle.Font=Kit.Font(9.5f,true);
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=Kit.Page;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor=Kit.Ink;
        grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(242,249,254);
        grid.DefaultCellStyle.SelectionForeColor=Kit.Ink;
        grid.DefaultCellStyle.Padding=new Padding(9,6,9,6);
        grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(9,0,2,0);
        return grid;
    }
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // The lists have scrollable grids. Keep fixed dialogs within the usable desktop at high DPI.
        var area=Screen.FromControl(this).WorkingArea;
        if(Width<=area.Width && Height<=area.Height)return;
        MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width),Math.Min(MinimumSize.Height,area.Height));
        Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
        Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
    }

    protected DeskForm()
    {
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        Font=Kit.Font(9.5f);ForeColor=Kit.Ink;BackColor=Kit.Page;
        StartPosition=FormStartPosition.CenterScreen;
        Padding=new Padding(14,12,14,10);
        Icon=Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
    }
}

internal sealed class DeskGrid:DataGridView
{
    private readonly Font strong=Kit.Font(9.75f,true),small=Kit.Font(9.25f);
    private readonly Font clock=new("Consolas",11,FontStyle.Bold);
    internal string EmptyText="Chưa có dữ liệu";
    public DeskGrid(){DoubleBuffered=true;}
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);FitRows();
    }
    protected override void OnDpiChangedAfterParent(EventArgs e){
        base.OnDpiChangedAfterParent(e);FitRows();
    }
    void FitRows(){
        int h=LogicalToDeviceUnits(54);
        ColumnHeadersHeight=LogicalToDeviceUnits(40);
        RowTemplate.MinimumHeight=h;RowTemplate.Height=h;
        foreach(var row in Rows.OfType<DataGridViewRow>()){
            row.MinimumHeight=h;
            if(AutoSizeRowsMode==DataGridViewAutoSizeRowsMode.None)row.Height=h;
        }
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){strong.Dispose();small.Dispose();clock.Dispose();}
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if(Rows.Count==0 && Columns.Count>0)
        {
            var bounds=ClientRectangle;
            bounds.Y+=ColumnHeadersHeight;bounds.Height-=ColumnHeadersHeight;
            Kit.Draw(e.Graphics,EmptyText,Font,bounds,Kit.Muted,true);
        }
    }
    protected override void OnCellMouseEnter(DataGridViewCellEventArgs e)
    {
        base.OnCellMouseEnter(e);
        if(e.ColumnIndex>=0&&e.RowIndex>=0)InvalidateCell(e.ColumnIndex,e.RowIndex);
        Cursor=e.RowIndex>=0 && e.ColumnIndex>=0 && Columns[e.ColumnIndex] is DataGridViewButtonColumn?Cursors.Hand:Cursors.Default;
    }
    protected override void OnCellMouseLeave(DataGridViewCellEventArgs e)
    {
        base.OnCellMouseLeave(e);
        if(e.ColumnIndex>=0&&e.RowIndex>=0)InvalidateCell(e.ColumnIndex,e.RowIndex);
    }
    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        base.OnCellPainting(e);
        if(e.Handled||e.RowIndex<0||e.ColumnIndex<0||e.Graphics==null)return;
        var agent=Rows[e.RowIndex].Tag as Agent;
        int col=e.ColumnIndex;
        bool action=Columns[col] is DataGridViewButtonColumn;
        bool rating=Columns[col].Name=="stars";
        bool kind=Columns[col].Name=="requestKind";
        if(!action && agent==null && !rating && !kind)return;
        if(agent!=null && !action && col==3)return;
        var g=e.Graphics;
        int D(int n)=>LogicalToDeviceUnits(n);
        var box=e.CellBounds;
        var rect=Rectangle.Inflate(box,-D(9),0);
        int y=box.Y+box.Height/2;
        string text=e.FormattedValue?.ToString()??"";
        e.PaintBackground(e.CellBounds,true);
        e.Paint(e.CellBounds,DataGridViewPaintParts.Border);
        e.Handled=true;
        if(kind)
        {
            bool direct=Rows[e.RowIndex].Tag is Job {Automatic:false};
            using var glyph=new Font("Segoe MDL2 Assets",13);
            Kit.Draw(g,direct?"\uE77B":"\uE716",glyph,box,direct?Kit.Blue:Kit.Muted,true);
        }
        else if(rating)
        {
            for(int i=0;i<text.Length;i++)Kit.Star(g,new Rectangle(rect.X+i*D(20),y-D(9),D(18),D(18)));
        }
        else if(agent!=null && col==0)
        {
            var circle=new Rectangle(rect.Left,box.Y+(box.Height-D(32))/2,D(32),D(32));
            Kit.Round(g,circle,D(16),Kit.Tint,Kit.Tint);
            string[] parts=text.Split(" · ",2);
            DeskControls.Face(g,circle,agent.Avatar,parts[0],strong);
            rect.X+=D(40);rect.Width-=D(40);
            if(parts.Length==2)
            {
                Kit.Draw(g,parts[0],strong,new Rectangle(rect.X,y-D(21),rect.Width,D(22)),Kit.Ink);
                Kit.Draw(g,parts[1],small,new Rectangle(rect.X,y,rect.Width,D(20)),Kit.Muted);
            }
            else Kit.Draw(g,text,strong,rect,Kit.Ink);
        }
        else if(agent!=null && col==1)
        {
            if(agent.Votes==0)Kit.Draw(g,"Chưa có đánh giá",small,rect,Kit.Muted);
            else
            {
                Kit.Star(g,new Rectangle(rect.X,y-D(9),D(18),D(18)));
                rect.X+=D(21);rect.Width-=D(21);
                Kit.Draw(g,$"{agent.Average:0.0} / 5  ({agent.Votes})",strong,rect,Kit.Ink);
            }
        }
        else if(agent!=null && col==2)
        {
            bool ready=agent.Started==null;
            var fill=ready?Color.FromArgb(227,247,238):Color.FromArgb(255,244,223);
            var ink=ready?Kit.Green:Color.FromArgb(147,89,6);
            int w=Math.Min(rect.Width,TextRenderer.MeasureText(text,small).Width+D(32));
            var pill=new Rectangle(rect.Left,box.Y+(box.Height-D(28))/2,w,D(28));
            Kit.Round(g,pill,D(14),fill,fill);
            using var dot=new SolidBrush(ink);
            var smoothing=g.SmoothingMode;
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(dot,pill.X+D(10),pill.Y+(pill.Height-D(6))/2f,D(6),D(6));
            g.SmoothingMode=smoothing;
            Kit.Draw(g,text,small,new Rectangle(pill.X+D(22),pill.Y,w-D(23),pill.Height),ink);
        }
        else if(action)
        {
            bool decline=Columns[col].Name=="decline";
            bool primary=!decline && (agent==null||col==5);
            var area=new Rectangle(box.Left+D(5),box.Y+(box.Height-D(32))/2,box.Width-2*D(5),D(32));
            var fill=decline?Color.FromArgb(255,241,241):primary?Kit.Blue:Kit.Tint;
            bool hover=box.Contains(PointToClient(MousePosition));
            Kit.Round(g,area,D(7),hover?(decline?Color.FromArgb(255,224,224):primary?ControlPaint.Dark(fill,.12f):Color.FromArgb(213,238,253)):fill,fill);
            Kit.Draw(g,text,strong,area,decline?Kit.Red:primary?Color.White:Kit.Blue,true);
            if(CurrentCell?.RowIndex==e.RowIndex&&CurrentCell.ColumnIndex==col&&Focused&&ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(area,-3,-3));
        }
        else Kit.Draw(g,text,clock,rect,Kit.Blue);
    }
}

internal sealed class ReviewForm : DeskForm
{
    public ReviewForm(Agent agent,Review[] reviews)
    {
        Text="Đánh giá • "+agent.Name;
        ClientSize=new Size(850,497);
        MinimumSize=new Size(780,410);
        var grid=Table();grid.Tag="fill";
        grid.Columns.Add("date","Ngày đánh giá");grid.Columns[0].FillWeight=24;
        grid.Columns.Add("stars","Số sao");grid.Columns[1].FillWeight=20;
        grid.Columns.Add("content","Bình luận");grid.Columns[2].FillWeight=75;
        grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None;
        var keyword=new TextBox{Width=210,PlaceholderText="Tìm trong bình luận",AccessibleName="Tìm trong bình luận"};
        var stars=new DeskCombo{DropDownStyle=ComboBoxStyle.DropDownList,Width=130};
        stars.Items.AddRange(["Tất cả số sao","1 sao","2 sao","3 sao","4 sao","5 sao"]);
        var sort=new DeskCombo{DropDownStyle=ComboBoxStyle.DropDownList,Width=145};
        sort.Items.AddRange(["Mới nhất","Cũ nhất","Điểm cao nhất","Điểm thấp nhất"]);
        var from=new DeskDate("Từ ngày");
        var to=new DeskDate("Đến ngày");
        var only=new CheckBox{Text="Có bình luận",AutoSize=false,Height=28,TextAlign=ContentAlignment.MiddleLeft};
        var summary=Caption("");
        ((DeskGrid)grid).EmptyText="Không có đánh giá phù hợp với bộ lọc.";
        var find=Kit.Field(keyword,37,"\uE721");find.Width=235;
        stars.AccessibleName="Số sao";sort.AccessibleName="Sắp xếp";
        void Filter()
        {
            var filtered=reviews.Where(r=>(stars.SelectedIndex<=0||r.Stars==stars.SelectedIndex) &&
                (!only.Checked||r.Comment.Length>0) &&
                (!from.Checked||r.Date.LocalDateTime.Date>=from.Value.Date) &&
                (!to.Checked||r.Date.LocalDateTime.Date<=to.Value.Date) &&
                r.Comment.Contains(keyword.Text.Trim(),StringComparison.CurrentCultureIgnoreCase));
            var sorted=sort.SelectedIndex switch{1=>filtered.OrderBy(r=>r.Date),2=>filtered.OrderByDescending(r=>r.Stars),
                3=>filtered.OrderBy(r=>r.Stars),_=>filtered.OrderByDescending(r=>r.Date)};
            grid.Rows.Clear();
            foreach(var r in sorted)grid.Rows.Add(r.Date.LocalDateTime.ToString("dd/MM/yyyy HH:mm"),new string('★',r.Stars),
                string.IsNullOrWhiteSpace(r.Comment)?"—":r.Comment);
            summary.Text=$"{agent.Average:0.0} / 5   •   {grid.Rows.Count} kết quả trong {reviews.Length} đánh giá gần nhất";
        }
        void ResetFilters(){keyword.Clear();stars.SelectedIndex=sort.SelectedIndex=0;from.Checked=to.Checked=only.Checked=false;Filter();}
        var filters=new TableLayoutPanel{ColumnCount=4,RowCount=1,Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};
        foreach(int width in new[]{30,25,24,21})filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,width));
        var dates=new TableLayoutPanel{ColumnCount=2,RowCount=1,Margin=Padding.Empty,Dock=DockStyle.Fill,AutoSize=true};
        dates.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        dates.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        void Place(Control control,int col,int row,TableLayoutPanel? parent=null)
        {
            control.AutoSize=false;control.Margin=new Padding(4);control.Height=38;
            control.Anchor=AnchorStyles.Left|AnchorStyles.Right;
            (parent??filters).Controls.Add(control,col,row);
        }
        Place(find,0,0);Place(DeskControls.Select(stars),1,0);Place(DeskControls.Select(sort),2,0);
        Place(DeskControls.Wrap(only),3,0);
        filters.RowCount=2;filters.Controls.Add(dates,0,1);filters.SetColumnSpan(dates,3);
        Place(DeskControls.Wrap(from,"Từ ngày"),0,0,dates);Place(DeskControls.Wrap(to,"Đến ngày"),1,0,dates);
        Place(ActionButton("Xóa bộ lọc",ResetFilters,false,"\uE72C"),3,1);
        Controls.Add(LayoutRows(Header("\uE734",Caption("Đánh giá của "+agent.Name),summary),
            Card(filters),Card(grid,true,7)));
        keyword.TextChanged+=(_,_)=>Filter();stars.SelectedIndexChanged+=(_,_)=>Filter();sort.SelectedIndexChanged+=(_,_)=>Filter();
        from.ValueChanged+=(_,_)=>Filter();to.ValueChanged+=(_,_)=>Filter();only.CheckedChanged+=(_,_)=>Filter();
        ResetFilters();
    }
}

internal sealed class DeclineForm : DeskForm
{
    private readonly TextBox reason=new(){Multiline=true,MaxLength=1000,ScrollBars=ScrollBars.Vertical,
        AccessibleName="Lý do từ chối",PlaceholderText="Nhập lý do từ chối (bắt buộc)"};
    internal string Reason=>reason.Text.Trim();

    internal DeclineForm(string requester,bool shared=false)
    {
        Text="3TViewer • Từ chối hỗ trợ";
        ClientSize=new Size(490,318);
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;
        StartPosition=FormStartPosition.CenterParent;
        var cancel=ActionButton("Quay lại",()=>DialogResult=DialogResult.Cancel);
        cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;
        var confirm=ActionButton("Xác nhận từ chối",()=>{
            if(Reason.Length>0)DialogResult=DialogResult.OK;
        },true);
        confirm.Danger=true;confirm.Enabled=false;
        var hint=Caption(shared?"Yêu cầu vẫn hiển thị với các hỗ trợ viên khác.":"Lý do sẽ được lưu vào lịch sử hỗ trợ.");
        reason.TextChanged+=(_,_)=>confirm.Enabled=Reason.Length>0;
        var field=Kit.Field(reason,105);field.Dock=DockStyle.Fill;field.Tag="fill";
        var actions=Bar(confirm,cancel);actions.FlowDirection=FlowDirection.RightToLeft;
        var person=Caption("Người yêu cầu: "+requester);
        person.AutoSize=false;person.Height=23;person.Dock=DockStyle.Fill;person.AutoEllipsis=true;
        Controls.Add(LayoutRows(Header("\uE8FD",Caption("Từ chối hỗ trợ"),person),
            Card(LayoutRows(field,hint),true),actions));
        Shown+=(_,_)=>reason.Focus();
    }
}

internal sealed class RatingForm : DeskForm
{
    public int Stars {get;private set;}
    private readonly TextBox comment=new(){Multiline=true,MaxLength=1000,PlaceholderText="Nhận xét (nếu có).",ScrollBars=ScrollBars.Vertical};
    public string Comment=>comment.Text;
    public RatingForm(string name,Func<int,string,Task<string?>> save)
    {
        Text="3TViewer • Đánh giá phiên hỗ trợ";
        ClientSize=new Size(488,410);
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;
        var row=Bar();
        var scale=Caption("Chọn từ 1 đến 5 sao");
        scale.ForeColor=Kit.Blue;scale.Font=Kit.Font(10,true);
        string[] titles=["","Rất không hài lòng","Không hài lòng","Bình thường","Hài lòng","Rất hài lòng"];
        var submit=ActionButton("Gửi đánh giá",()=>{},true,"\uE724");submit.Enabled=false;
        for(int i=1;i<=5;i++)
        {
            int score=i;
            var button=ActionButton("☆",()=>{
                Stars=score;submit.Enabled=true;scale.Text=titles[Stars];
                for(int n=0;n<5;n++){
                    row.Controls[n].Text=n<score?"★":"☆";
                    row.Controls[n].Invalidate();
                }
            });
            button.Name="Star"+score;button.Star=true;button.AccessibleName=i+" sao";
            button.Font=new Font("Segoe UI Symbol",23);
            button.ForeColor=Kit.Muted;
            button.AutoSize=false;button.Size=new Size(55,47);
            button.Margin=new Padding(1,0,1,0);
            row.Controls.Add(button);
        }
        var box=Kit.Field(comment,98);box.Dock=DockStyle.Top;
        var content=LayoutRows(scale,row,Caption("Nhận xét (không bắt buộc)"),box);content.AutoSize=true;
        var skip=ActionButton("Để sau",Close);CancelButton=skip;
        bool sending=false;
        FormClosing+=(_,e)=>{if(sending && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        submit.Click+=async (_,_)=>{
            if(sending||Stars==0)return;
            sending=true;
            submit.Enabled=skip.Enabled=comment.Enabled=row.Enabled=false;
            submit.Text="Đang gửi…";
            var error=await save(Stars,Comment);
            sending=false;
            if(IsDisposed)return;
            if(error==null){DialogResult=DialogResult.OK;return;}
            submit.Text="Gửi lại";
            submit.Enabled=skip.Enabled=comment.Enabled=row.Enabled=true;
            SupportDialog.Show(this,error,"Chưa lưu được đánh giá",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        };
        var actions=Bar(submit,skip);actions.FlowDirection=FlowDirection.RightToLeft;
        Controls.Add(LayoutRows(Header("\uE734",Caption("Đánh giá phiên hỗ trợ"),Caption("Hỗ trợ viên: "+name)),
            Card(content,true,14),actions));
    }
}

internal sealed class ConsentForm : DeskForm
{
    internal ConsentForm(string staff)
    {
        Text="3TViewer • Quyền truy cập";
        ClientSize=new Size(500,316);FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;
        var allow=ActionButton("Cho phép chia sẻ",()=>DialogResult=DialogResult.Yes,true,"\uE7F4");
        var deny=ActionButton("Từ chối",()=>DialogResult=DialogResult.No);
        CancelButton=deny;AcceptButton=deny;deny.TabIndex=0;allow.TabIndex=1;
        var buttons=Bar(allow,deny);buttons.FlowDirection=FlowDirection.RightToLeft;
        var warning=new Label{Text="Người có ID và PIN tạm thời có thể xem và điều khiển máy của bạn. Chỉ cho phép nếu bạn tin tưởng hỗ trợ viên.\n\nBạn có thể nhấn “Dừng chia sẻ” bất cứ lúc nào.",UseMnemonic=false,Dock=DockStyle.Fill,ForeColor=Kit.Ink};
        Controls.Add(LayoutRows(Header("\uE7F4",Caption("Xác nhận chia sẻ màn hình?"),Caption("Hỗ trợ viên: "+staff)),Card(warning,true,16),buttons));
        Shown+=(_,_)=>deny.Focus();
    }
}
