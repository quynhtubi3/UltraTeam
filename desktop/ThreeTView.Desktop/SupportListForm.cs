using System.Drawing;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Windows.Forms;
using ThreeTView.Support;


namespace ThreeTView.Desktop;

internal sealed class SupportListForm : DeskForm
{
    private readonly DeskLink link=new();
    private readonly CancellationTokenSource stop=new();
    private readonly System.Windows.Forms.Timer timer=new(){Interval=1000};
    private readonly DataGridView grid=Table();
    private readonly Label info=Caption("Đang kết nối…"), heading=Caption("3TViewer");
    private readonly TextBox body=new(){Multiline=true,Height=86,Dock=DockStyle.Fill,MaxLength=2000,ScrollBars=ScrollBars.Vertical,
        PlaceholderText="Mô tả vấn đề cần hỗ trợ. Không nhập mật khẩu hoặc mã xác thực."};
    private SupportConversation? conversation;
    private readonly Label summary=new(){Dock=DockStyle.Fill,Tag="fill",Padding=new Padding(12),UseMnemonic=false,AutoEllipsis=true};
    private readonly ComboBox choice=new(){Width=260,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly Panel center=new(){Dock=DockStyle.Fill,Tag="fill"};
    private readonly Button send,openChat,rate,end;
    private readonly TableLayoutPanel listing,chat,request;
    private string role="",proof="",lastGrid="",selectedNonce="";
    private bool busy,closing,showQueue;
    private readonly Button toggle;
    private DeskView? state;
    private DateTimeOffset fetched;
    private Job? active;
    private Guid prompted;
    private RSA? key;
    private string challenge="";
    private SupportScreen? screen;
    private Task stopping=Task.CompletedTask;
    private bool staff=>role=="staff";
    private bool customer=>role=="customer";
    private bool admin=>role=="admin";
    private sealed record Choice(int Id,string Title){public override string ToString()=>Title;}

    public SupportListForm()
    {
        Text="3TViewer • Hỗ trợ trực tuyến";
        ClientSize=new Size(915,660);MinimumSize=new Size(800,580);
        heading.Font=new Font("Segoe UI",15,FontStyle.Bold);
        info.ForeColor=Teal;
        grid.Tag="fill";
        grid.CellContentClick+=GridAction;
        grid.CellDoubleClick+=(_,e)=>{if(customer && e.RowIndex>=0 && e.ColumnIndex==0) Reviews(e.RowIndex);};
        send=ActionButton("Gửi yêu cầu",()=>Run(new("create",StaffId:(choice.SelectedItem as Choice)?.Id??0,Text:body.Text.Trim(),Machine:Environment.MachineName)),true);
        openChat=ActionButton("Mở trò chuyện",()=>conversation?.Show(),true);
        rate=ActionButton("Đánh giá phiên vừa kết thúc",()=>{if(state?.Jobs.FirstOrDefault(j=>j.Ended!=null) is {} j)Rate(j);});
        end=ActionButton("Kết thúc hỗ trợ",Finish);
        chat=LayoutRows(summary,Bar(openChat,end));
        request=LayoutRows(Bar(Caption("Người hỗ trợ"),choice,send,rate),body);
        request.AutoSize=true;
        body.MinimumSize=new Size(0,86);
        listing=LayoutRows(grid,request);
        center.Controls.AddRange([listing,chat]);chat.Visible=false;
        toggle=ActionButton("Xem hàng chờ",()=>{
            if(state==null||active==null)return;
            showQueue=!showQueue;Display(state);if(!showQueue)conversation?.Show();
        });
        toggle.Visible=false;
        Controls.Add(LayoutRows(heading,Bar(info,toggle),center));
        timer.Tick+=(_,_)=>{
            if(state!=null) Times();
            if(!busy && role.Length>0 && DateTimeOffset.UtcNow-fetched>=TimeSpan.FromSeconds(3)) Run(new(admin?"admin":"sync"));
        };
        Shown+=(_,_)=>{timer.Start();_=Task.Run(ReadOwner);};
        FormClosing+=async (_,e)=>{
            if(closing){e.Cancel=!stopping.IsCompleted;return;}
            closing=true;timer.Stop();stop.Cancel();link.Dispose();key?.Dispose();
            CloseScreen();CloseConversation();
            if(!stopping.IsCompleted){e.Cancel=true;await stopping;if(!IsDisposed)BeginInvoke(new Action(Close));}
        };
        FormClosed+=(_,_)=>{timer.Dispose();};
    }

    private async Task ReadOwner()
    {
        try
        {
            using var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
            while(await reader.ReadLineAsync() is { Length: <= 4140 } line)
            {
                var pair=line.Split('|',2);
                if(pair.Length!=2 || pair[0] is not ("staff" or "admin" or "customer"))break;
                BeginInvoke(new Action(()=>{
                    if(proof!=pair[1])
                    {
                        if(role!="" && role!=pair[0])return;
                        proof=pair[1];role=pair[0];link.SetProof(proof);
                        center.Visible=false;Setup();Run(new(admin?"admin":"sync"));
                    }
                    WindowState=FormWindowState.Normal;Activate();
                }));
            }
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException){}
        finally {try{BeginInvoke(new Action(Close));}catch(InvalidOperationException){}}
    }

    private void Setup()
    {
        heading.Text=customer?"Yêu cầu nhân viên hỗ trợ":admin?"Hỗ trợ viên đang hoạt động":"Danh sách yêu cầu hỗ trợ";
        grid.Columns.Clear();lastGrid="";state=null;
        request.Visible=customer;rate.Visible=false;
        void Col(string name,int width,bool button=false)
        {
            DataGridViewColumn column=button?new DataGridViewButtonColumn():new DataGridViewTextBoxColumn();
            column.HeaderText=name;column.FillWeight=width;column.SortMode=DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(column);
        }
        if(staff){Col("TK 3TCloud",19);Col("Người yêu cầu",19);Col("Nội dung",36);Col("Đã chờ",13);Col("Thao tác",22,true);}
        else
        {
            Col("Hỗ trợ viên",25);Col("Đánh giá",23,customer);Col("Trạng thái",18);
            if(admin){Col("Đang hỗ trợ",28);Col("Thời gian",18);}
            else {Col("Chờ",9);Col("Nhận xét",18,true);Col("Chọn",14,true);}
        }
        grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells;
    }

    private void GridAction(object? sender,DataGridViewCellEventArgs e)
    {
        if(busy||e.RowIndex<0)return;
        var item=grid.Rows[e.RowIndex].Tag;
        if(customer && item is Agent a)
        {
            if(e.ColumnIndex==1||e.ColumnIndex==4)Reviews(e.RowIndex);
            if(e.ColumnIndex==5){choice.SelectedItem=choice.Items.Cast<Choice>().FirstOrDefault(x=>x.Id==a.Id);body.Focus();}
        }
        if(staff && item is Job job && e.ColumnIndex==4)
        {
            if(active!=null)MessageBox.Show(this,"Hãy kết thúc phiên hiện tại trước khi nhận yêu cầu khác.",Text);
            else Run(new("accept",job.Id));
        }
    }

    private void Reviews(int row)
    {
        if(!busy && grid.Rows[row].Tag is Agent agent)Run(new("reviews",StaffId:agent.Id),agent);
    }

    private async Task PostAsync(Guid id,string text)
    {
        if(text.Length>2000)throw new InvalidDataException();
        while(busy&&!closing && active?.Id==id)await Task.Delay(60,stop.Token);
        if(closing || active?.Id!=id || conversation?.Id!=id)throw new OperationCanceledException();
        await RunAsync(new("chat",id,Text:text));
    }

    private async void RequestShare(Guid id)
    {
        while(busy&&!closing && active?.Id==id)await Task.Delay(60);
        if(!closing && active?.Id==id && screen==null && state?.ShareNonce==null && stopping.IsCompleted)Share();
    }

    private void CloseConversation()
    {
        conversation?.Dispose();
        conversation=null;
    }

    private async void Finish()
    {
        if(active is not {} job || MessageBox.Show(this,job.Started==null?"Hủy yêu cầu hỗ trợ?":"Kết thúc phiên hỗ trợ?",
            Text,MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        while(busy&&!closing&&active?.Id==job.Id)await Task.Delay(60);
        if(!closing&&active?.Id==job.Id)Run(new("end",job.Id));
    }

    private void Rate(Job job)
    {
        prompted=job.Id;
        if(busy)return;
        timer.Stop();
        try
        {
            using var form=new RatingForm(job.StaffName);
            if(form.ShowDialog(this)==DialogResult.OK)Run(new("rate",job.Id,Text:form.Comment,Stars:form.Stars));
        }
        finally{if(!closing)timer.Start();}
    }

    private void Run(DeskCommand cmd,Agent? agent=null)=>_=RunAsync(cmd,agent);

    private async Task RunAsync(DeskCommand cmd,Agent? agent=null)
    {
        if(busy||closing)return;
        busy=true;
        try
        {
            if(staff && cmd.Action=="sync")cmd=cmd with {Nonce=challenge};
            var result=await link.Call(cmd,stop.Token);
            if(closing)return;
            fetched=DateTimeOffset.UtcNow;
            if(result.Error is {} message)
            {
                info.Text=message;
                if(cmd.Action=="chat")conversation?.Chat.Rejected();
                if(cmd.Action is "sync" or "admin"){center.Visible=false;CloseScreen();CloseConversation();}
                return;
            }
            if(agent!=null)
            {
                using var reviews=new ReviewForm(agent,result.Reviews??[]);
                reviews.ShowDialog(this);return;
            }
            
            if(cmd.Action=="create")body.Clear();
            state=result;center.Visible=true;
            Display(result);
            if(cmd.Action=="rate")info.Text="Đã lưu đánh giá. Cảm ơn bạn!";
            if(customer && result.ShareKey!=null && result.ShareNonce!=selectedNonce && active!=null)
            {
                selectedNonce=result.ShareNonce!;
                var job=active;
                string box="";
                if(MessageBox.Show(this,$"Xác nhận chia sẻ màn hình?\n\nHỗ trợ viên: {job.StaffName}\nĐồng ý sẽ bật nhận hỗ trợ bằng ID và PIN tạm thời. Người có ID và PIN có thể xem và điều khiển máy. Chỉ đồng ý nếu bạn tin tưởng hỗ trợ viên. Nhấn “Dừng chia sẻ” bất cứ lúc nào để ngắt kết nối.",
                    Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                {
                    var sdk=await OpenScreenAsync();
                    box=await sdk.ShareAsync(job.Id,selectedNonce,result.ShareKey,job.StaffName);
                }
                var reply=await link.Call(new("answer",job.Id,Text:box,Nonce:selectedNonce),stop.Token);
                info.Text=reply.Error??(box==""?"Bạn đã từ chối chia sẻ.":"Chờ yêu cầu kết nối của hỗ trợ viên.");
                if(reply.Error!=null)CloseScreen();
            }
            if(staff && result.ShareBox!=null && result.ShareNonce==challenge && key!=null && active!=null)
            {
                using var sessionKey=key;
                key=null;
                var jobId=active.Id;
                var sdk=await OpenScreenAsync();
                await sdk.ConnectAsync(jobId,challenge,sessionKey,result.ShareBox,async ()=>{
                    var fresh=await link.Call(new("sync"),stop.Token);
                    return fresh.Error==null && fresh.Jobs.Any(j=>j.Id==jobId&&j.Ended==null);
                });
            }
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(!closing)
            {
                if(cmd.Action=="chat")conversation?.Chat.Rejected();
                info.Text="Không thể hoàn tất thao tác. Đang kiểm tra lại kết nối…";
                fetched=DateTimeOffset.UtcNow;
                if(cmd.Action is "sync" or "admin")center.Visible=false;
                CloseScreen();
            }
        }
        finally{busy=false;}
    }

    private void Display(DeskView data)
    {
        var previous=active;
        active=admin?null:data.Jobs.FirstOrDefault(j=>j.Ended==null&&(customer||j.Started!=null));
        if(previous?.Id!=active?.Id)
        {
            showQueue=false;CloseScreen();CloseConversation();key?.Dispose();key=null;
        }
        toggle.Visible=staff && active!=null;
        toggle.Text=showQueue?"Trở lại trò chuyện":$"Hàng chờ ({data.Jobs.Count(j=>j.Started==null)})";
        if(active is {Started:not null} acceptedJob)
        {
            var first=conversation==null;
            conversation??=new SupportConversation(acceptedJob,staff,
                text=>PostAsync(acceptedJob.Id,text),()=>RequestShare(acceptedJob.Id),Finish);
            conversation.Sync(data.Lines);
            conversation.Sharing(data.ShareNonce!=null,screen!=null||!stopping.IsCompleted);
            if(first)conversation.Show();
        }
        listing.Visible=active==null||showQueue;chat.Visible=active!=null&&!showQueue;
        if(!showQueue && active is {} job)
        {
            bool accepted=job.Started!=null;
            heading.Text=accepted?"Trao đổi với "+(staff?job.Requester:job.StaffName):"Đang chờ "+job.StaffName+" tiếp nhận";
            end.Text=accepted?"Kết thúc hỗ trợ":"Hủy yêu cầu";
            openChat.Visible=accepted;
            summary.Text=job.Content;
            Times();return;
        }
        heading.Text=customer?"Yêu cầu nhân viên hỗ trợ":admin?"Hỗ trợ viên đang hoạt động":"Danh sách yêu cầu hỗ trợ";
        info.Text=staff?$"{data.Jobs.Count(j=>j.Started==null)} yêu cầu đang chờ":$"{data.Agents.Length} nhân viên trực tuyến";
        var signature=System.Text.Json.JsonSerializer.Serialize(staff?(object)data.Jobs:data.Agents);
        if(signature!=lastGrid)
        {
            lastGrid=signature;grid.Rows.Clear();
            if(staff)
                foreach(var row in data.Jobs.Where(j=>j.Started==null))
                {
                    int i=grid.Rows.Add(row.Account,row.Requester,row.Content,"","Tiếp nhận hỗ trợ");
                    grid.Rows[i].Tag=row;
                }
            else
            {
                int selected=(choice.SelectedItem as Choice)?.Id??0;
                choice.Items.Clear();choice.Items.Add(new Choice(0,"Tự động phân công"));
                foreach(var a in data.Agents)
                {
                    var score=a.Votes==0?"Chưa đánh giá":$"★ {a.Average:0.0} / 5  ({a.Votes})";
                    string status=a.Started==null?"Sẵn sàng":"Đang hỗ trợ";
                    int i=admin?grid.Rows.Add(a.Name,score,status,a.Customer??"—","—"):
                        grid.Rows.Add(a.Name,score,status,a.Waiting,"Xem đánh giá","Chọn");
                    grid.Rows[i].Tag=a;
                    choice.Items.Add(new Choice(a.Id,a.Name));
                }
                choice.SelectedItem=choice.Items.Cast<Choice>().FirstOrDefault(a=>a.Id==selected)??choice.Items[0];
                send.Enabled=data.Agents.Length>0;
            }
        }
        Times();
        var ended=data.Jobs.FirstOrDefault(j=>j.Ended!=null);
        rate.Visible=customer&&ended!=null;
        if(customer&&ended!=null&&prompted!=ended.Id)
        {
            prompted=ended.Id;
            BeginInvoke(new Action(()=>{if(!closing)Rate(ended);}));
        }
    }

    private void Times()
    {
        if(state==null)return;
        var now=state.Now+(DateTimeOffset.UtcNow-fetched);
        string Duration(DateTimeOffset since)
        {
            var elapsed=now-since;
            return $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        }
        if(active!=null&&!showQueue){info.Text=(active.Started==null?"Đã chờ ":"Thời gian hỗ trợ ")+Duration(active.Started??active.Requested);return;}
        foreach(DataGridViewRow row in grid.Rows)
        {
            if(row.Tag is Job j)row.Cells[3].Value=$"{(int)(now-j.Requested).TotalMinutes} phút";
            if(admin && row.Tag is Agent {Started:{} start})row.Cells[4].Value=Duration(start);
        }
    }

    private void Share()
    {
        if(busy||active==null)return;
        key?.Dispose();key=RSA.Create(3072);
        challenge=Guid.NewGuid().ToString("N");
        conversation?.Sharing(true,false);
        Run(new("share",active.Id,Text:Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),Nonce:challenge));
    }

    private async Task<SupportScreen> OpenScreenAsync()
    {
        CloseScreen();
        await stopping;
        stop.Token.ThrowIfCancellationRequested();
        var current=conversation??throw new InvalidOperationException();
        current.Sharing(false,true);
        return screen=new SupportScreen(customer,link.Leaf!,Handle,CloseScreen,current);
    }

    private void CloseScreen()
    {
        var current=screen;
        if(current==null)return;
        screen=null;
        if(conversation!=null){conversation.Chat.Files=null;conversation.ReleaseInput=null;}
        stopping=StopScreenAsync(current);
    }

    private async Task StopScreenAsync(SupportScreen current)
    {
        try {await current.DisposeAsync();}
        catch(Exception){if(!closing)info.Text="Không thể dừng chia sẻ. Hãy đóng cửa sổ hỗ trợ.";}
    }
}
