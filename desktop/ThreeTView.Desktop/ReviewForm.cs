using System.Drawing;
using System.Windows.Forms;
using ThreeTView.Support;

namespace ThreeTView.Desktop;

internal class DeskForm : Form
{
    protected static readonly Color Teal = Color.FromArgb(12,108,102);
    protected static Button ActionButton(string text,Action click,bool primary=false)
    {
        var b=new Button{Text=text,AutoSize=true,Height=36,Padding=new Padding(9,4,9,4),
            FlatStyle=FlatStyle.Flat,BackColor=primary?Teal:Color.White,ForeColor=primary?Color.White:Teal};
        b.FlatAppearance.BorderColor=primary?Teal:Color.FromArgb(174,206,204);
        b.Click+=(_,_)=>click();
        return b;
    }

    protected static Label Caption(string text)=>new(){Text=text,AutoSize=true,Margin=new Padding(6,10,4,6),UseMnemonic=false};
    protected static FlowLayoutPanel Bar(params Control[] items)
    {
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Margin=Padding.Empty};
        bar.Controls.AddRange(items);
        return bar;
    }
    protected static DataGridView Table()
    {
        var g=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            AllowUserToResizeRows=false,RowHeadersVisible=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor=Color.White,BorderStyle=BorderStyle.None,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
            GridColor=Color.FromArgb(223,233,233),CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
            EnableHeadersVisualStyles=false,ColumnHeadersHeight=38};
        g.RowTemplate.Height=46;
        g.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(222,242,240);
        g.ColumnHeadersDefaultCellStyle.ForeColor=Teal;
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor=g.ColumnHeadersDefaultCellStyle.BackColor;
        g.ColumnHeadersDefaultCellStyle.SelectionForeColor=Teal;
        g.DefaultCellStyle.SelectionBackColor=Color.FromArgb(222,242,240);
        g.DefaultCellStyle.SelectionForeColor=Color.FromArgb(24,54,72);
        g.DefaultCellStyle.Padding=new Padding(5,3,5,3);
        return g;
    }

    protected static TableLayoutPanel LayoutRows(params Control[] rows)
    {
        var box=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=rows.Length,ColumnCount=1};
        box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<rows.Length;i++)
        {
            box.RowStyles.Add(rows[i].Tag is string s && s=="fill"?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
            box.Controls.Add(rows[i],0,i);
        }
        return box;
    }

    protected DeskForm()
    {
        Font=new Font("Segoe UI",10);
        ForeColor=Color.FromArgb(31,52,75);
        BackColor=Color.White;
        AutoScaleMode=AutoScaleMode.Dpi;
        StartPosition=FormStartPosition.CenterScreen;
        Padding=new Padding(18);
        Icon=Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
    }
}

internal sealed class ReviewForm : DeskForm
{
    public ReviewForm(Agent agent,Review[] reviews)
    {
        Text="Đánh giá • "+agent.Name;
        ClientSize=new Size(850,560);
        MinimumSize=new Size(650,460);
        var grid=Table();grid.Tag="fill";
        grid.Columns.Add("date","Ngày đánh giá");grid.Columns[0].FillWeight=24;
        grid.Columns.Add("stars","Số sao");grid.Columns[1].FillWeight=20;
        grid.Columns.Add("content","Bình luận");grid.Columns[2].FillWeight=75;
        grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells;
        var keyword=new TextBox{Width=210,PlaceholderText="Tìm trong bình luận"};
        var stars=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=130};
        stars.Items.AddRange(["Tất cả số sao","1 sao","2 sao","3 sao","4 sao","5 sao"]);
        var sort=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=145};
        sort.Items.AddRange(["Mới nhất","Cũ nhất","Điểm cao nhất","Điểm thấp nhất"]);
        var from=new DateTimePicker{Width=145,Format=DateTimePickerFormat.Short,ShowCheckBox=true,Checked=false};
        var to=new DateTimePicker{Width=145,Format=DateTimePickerFormat.Short,ShowCheckBox=true,Checked=false};
        var only=new CheckBox{Text="Có bình luận",AutoSize=true,Margin=new Padding(8,8,6,4)};
        var summary=Caption("");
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
            summary.Text=$"{agent.Name}   •   {agent.Average:0.0} / 5   •   {grid.Rows.Count} kết quả trong {reviews.Length} đánh giá gần nhất";
        }
        void ResetFilters(){keyword.Clear();stars.SelectedIndex=sort.SelectedIndex=0;from.Checked=to.Checked=only.Checked=false;Filter();}
        Controls.Add(LayoutRows(summary,Bar(keyword,stars,sort,only),Bar(Caption("Từ"),from,Caption("Đến"),to,
            ActionButton("Xóa bộ lọc",ResetFilters)),grid));
        keyword.TextChanged+=(_,_)=>Filter();stars.SelectedIndexChanged+=(_,_)=>Filter();sort.SelectedIndexChanged+=(_,_)=>Filter();
        from.ValueChanged+=(_,_)=>Filter();to.ValueChanged+=(_,_)=>Filter();only.CheckedChanged+=(_,_)=>Filter();
        ResetFilters();
    }
}

internal sealed class RatingForm : DeskForm
{
    public int Stars {get;private set;}
    private readonly TextBox comment=new(){Multiline=true,MaxLength=1000,PlaceholderText="Chia sẻ trải nghiệm của bạn (không bắt buộc)",Height=105,Width=410};
    public string Comment=>comment.Text;
    public RatingForm(string name)
    {
        Text="Đánh giá phiên hỗ trợ";
        ClientSize=new Size(455,285);
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;
        var row=Bar();
        var submit=ActionButton("Gửi đánh giá",()=>DialogResult=DialogResult.OK,true);submit.Enabled=false;
        for(int i=1;i<=5;i++)
        {
            int score=i;
            var button=ActionButton("☆",()=>{
                Stars=score;submit.Enabled=true;
                for(int n=0;n<5;n++)row.Controls[n].Text=n<score?"★":"☆";
            });
            button.AccessibleName=i+" sao";
            button.Font=new Font("Segoe UI",15);
            button.ForeColor=Color.DarkGoldenrod;
            button.AutoSize=false;button.Size=new Size(58,48);
            row.Controls.Add(button);
        }
        Controls.Add(LayoutRows(Caption("Bạn đánh giá buổi hỗ trợ của "+name+" thế nào?"),row,comment,
            Bar(submit,ActionButton("Để sau",Close))));
    }
}