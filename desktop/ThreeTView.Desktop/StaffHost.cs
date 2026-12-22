using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using ThreeTView.Support;
using ThreeTView.SupportUI;

namespace ThreeTView.Desktop;

// One host per plugin. Only commands and menu state cross the process boundary.
internal sealed class StaffHost : ApplicationContext
{
    private readonly Control dispatch=new();
    private readonly StreamWriter output=new(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
    private readonly System.Windows.Forms.Timer timer=new(){Interval=3000};
    private SupportSession? session;
    private DeskLink? monitor;
    private SupportListForm? queue,admin;
    private Form? dialog;
    private RequestToast? toast;
    private HashSet<Guid> waiting=[];
    private bool polling,exiting;
    private Task logout=Task.CompletedTask;

    internal StaffHost()
    {
        _=dispatch.Handle;
        timer.Tick+=(_,_)=>Poll();
        timer.Start();
        _=Task.Run(ReadOwner);
    }

    private async Task ReadOwner()
    {
        try
        {
            using var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
            while(await reader.ReadLineAsync() is string command)
            {
                if(command is "account" or "admin" or "queue" or "chat" or "avatar")dispatch.BeginInvoke(new Action(()=>Open(command)));
            }
        }
        catch(Exception e) when(e is IOException or InvalidOperationException){}
        finally {try{dispatch.BeginInvoke(new Action(Exit));}catch(InvalidOperationException){}}
    }

    private void Report()
    {
        try
        {
            string role=session==null?"offline":session.IsAdmin?"admin":"staff";
            output.WriteLine(waiting.Count>0 && session!=null?role+"-pending":role);
        }
        catch(IOException){Exit();}
    }

    private async void Upload(string proof){
        using var pick=new OpenFileDialog{Title="Chọn ảnh đại diện",Filter="Ảnh|*.png;*.jpg;*.jpeg;*.bmp"};
        if(pick.ShowDialog()!=DialogResult.OK)return;
        try{
            using var src=Image.FromFile(pick.FileName);
            using var image=new Bitmap(80,80);
            using(var g=Graphics.FromImage(image)){
                g.Clear(Color.White);
                g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                int d=Math.Min(src.Width,src.Height);
                g.DrawImage(src,new Rectangle(0,0,80,80),(src.Width-d)/2,(src.Height-d)/2,d,d,GraphicsUnit.Pixel);
            }
            using var bytes=new MemoryStream();
            image.Save(bytes,System.Drawing.Imaging.ImageFormat.Jpeg);
            using var link=new DeskLink();link.SetProof(proof);
            var result=await link.Call(new("avatar",Text:Convert.ToBase64String(bytes.ToArray())),CancellationToken.None);
            MessageBox.Show(result.Error??"Đã cập nhật ảnh đại diện.","3TViewer");
        }catch(Exception){MessageBox.Show("Không cập nhật được ảnh. Hãy kiểm tra tệp và kết nối.","3TViewer");}
    }
    private void Open(string command,Guid? accept=null)
    {
        if(exiting)return;
        if(dialog!=null){dialog.Activate();return;}
        if(session is {Active:false})SignOut();
        if(session==null)
        {
            if(command=="admin")return;
            using var login=new ViewerLoginForm();
            dialog=login;
            var result=login.ShowDialog();
            dialog=null;
            if(result!=DialogResult.OK||exiting){login.Session?.Dispose();return;}
            session=login.Session;
            Report();
            if(session?.Active==true)MessageBox.Show("Đăng nhập thành công.","3TViewer",MessageBoxButtons.OK,MessageBoxIcon.Information);
            if(command=="account"){Poll();return;}
        }
        else if(command=="account")
        {
            using var confirm=new ViewerLogoutForm(session.Code);
            dialog=confirm;
            var result=confirm.ShowDialog();
            dialog=null;
            if(result==DialogResult.OK)SignOut();
            return;
        }
        if(session?.DeskProof() is not string proof)return;
        if(command=="avatar"){Upload(proof);return;}
        if(command=="admin")
        {
            if(!session.IsAdmin)return;
            if(admin==null)
            {
                admin=new("admin",proof);
                admin.FormClosed+=(_,_)=>admin=null;
                admin.Show();
            }
            admin.Reveal();
        }
        else
        {
            monitor?.Dispose();monitor=null;
            if(queue==null)
            {
                queue=new("staff",proof);
                queue.QueueChanged=Observe;
                queue.FormClosed+=(_,_)=>queue=null;
                if(accept==null && command!="chat")queue.Show();
            }
            if(command=="chat")queue.OpenHub();else if(accept is {} id)queue.AcceptRequest(id);else queue.Reveal();
        }
    }

    private async void Poll()
    {
        if(session==null||exiting)return;
        if(session.DeskProof() is not string proof){SignOut();return;}
        if(queue!=null||polling)return;
        polling=true;
        var link=monitor??=new DeskLink();
        try
        {
            link.SetProof(proof);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var view=await link.Call(new("sync"),timeout.Token);
            if(link==monitor && view.Error==null)Observe(view.Jobs);
        }
        catch(Exception){link.Dispose();} // Preserve the last successful snapshot on reconnect.
        finally{polling=false;}
    }

    private void Observe(Job[] jobs)
    {
        var current=jobs.Where(j=>j.Started==null&&j.Ended==null&&!j.Cancelled).Select(j=>j.Id).ToHashSet();
        var incoming=jobs.Where(j=>current.Contains(j.Id)&&!waiting.Contains(j.Id)).OrderBy(j=>j.Automatic).ThenBy(j=>j.Requested).ToArray();
        bool changed=(waiting.Count==0)!=(current.Count==0);
        waiting=current;
        if(changed)Report();
        if(toast!=null&&!current.Contains(toast.RequestId))toast.Close();
        if(incoming.Length==0||session?.Active!=true)return;
        toast?.Close();
        var job=incoming[0];
        toast=new RequestToast(job,current.Count,()=>Open("queue"),()=>Open("queue",job.Id));
        toast.FormClosed+=(_,_)=>toast=null;
        toast.Show();
    }

    private void SignOut()
    {
        if(session==null)return;
        var current=session;session=null;
        current.Dispose();logout=current.Completion;
        monitor?.Dispose();monitor=null;waiting.Clear();
        toast?.Close();admin?.Close();queue?.CloseFromHost();
        if(!exiting)Report();
    }

    private async void Exit()
    {
        if(exiting)return;
        exiting=true;
        timer.Stop();dialog?.Close();SignOut();
        await Task.WhenAny(logout,Task.Delay(2000));
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){timer.Dispose();dispatch.Dispose();try{output.Dispose();}catch(IOException){}}
        base.Dispose(disposing);
    }
}

internal sealed class RequestToast : Form
{
    protected override bool ShowWithoutActivation=>true;
    internal Guid RequestId {get;}
    internal RequestToast(Job job,int count,Action open,Action accept)
    {
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        FormBorderStyle=FormBorderStyle.None;TopMost=true;ShowInTaskbar=false;
        StartPosition=FormStartPosition.Manual;ClientSize=new Size(380,178);
        RequestId=job.Id;
        BackColor=Kit.Line;Padding=new Padding(1);
        var panel=new Panel{Dock=DockStyle.Fill,BackColor=Color.White};
        Font=Kit.Font(9.5f);
        var title=new Label{Text=$"{job.Source} · {(job.Invite!=0?"Mời tham gia":job.Automatic?"Yêu cầu chung":"Yêu cầu cá nhân")} · {count} đang chờ",Font=Kit.Font(10,true),ForeColor=Kit.Blue,AutoSize=true,Location=new Point(14,12)};
        var sender=new Label{Text=job.Requester+" · "+job.Account,UseMnemonic=false,AutoEllipsis=true,Font=Kit.Font(10,true),ForeColor=Kit.Ink};
        sender.SetBounds(14,42,350,23);
        var message=new Label{Text=job.Content,UseMnemonic=false,AutoEllipsis=true,ForeColor=Kit.Ink};
        message.SetBounds(14,67,350,52);
        var view=new ViewerButton{Text="Xem danh sách",AutoSize=false};
        view.SetBounds(14,128,144,34);
        view.Click+=(_,_)=>{Close();open();};
        var take=new ViewerButton{Text=job.Invite!=0?"Chấp nhận":"Tiếp nhận yêu cầu",Primary=true,AutoSize=false};
        take.SetBounds(170,128,192,34);
        take.Click+=(_,_)=>{Close();accept();};
        var dismiss=new ViewerButton{Text="×",AccessibleName="Đóng",AutoSize=false};
        dismiss.SetBounds(334,8,30,30);dismiss.Click+=(_,_)=>Close();
        panel.Controls.AddRange([title,sender,message,view,take,dismiss]);Controls.Add(panel);
        var delay=new System.Windows.Forms.Timer{Interval=8000};
        delay.Tick+=(_,_)=>Close();
        Load+=(_,_)=>{
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            Location=new Point(area.Right-Width-16,area.Bottom-Height-16);
            delay.Start();
        };
        FormClosed+=(_,_)=>delay.Dispose();
    }
}
