using System.Drawing;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Windows.Forms;
using ThreeTView.Support;
using ThreeTView.SupportUI;


namespace ThreeTView.Desktop;

internal sealed class SupportListForm : DeskForm
{
    private readonly DeskLink link=new();
    private readonly CancellationTokenSource stop=new();
    private readonly System.Windows.Forms.Timer timer=new(){Interval=1000};
    private readonly DataGridView grid=Table();
    private readonly Label sectionIcon;
    private readonly Label info=Caption("Đang kết nối…"), heading=Caption("3TViewer");
    private readonly TextBox body=new(){Multiline=true,Height=86,Dock=DockStyle.Fill,MaxLength=2000,ScrollBars=ScrollBars.Vertical,
        PlaceholderText="Mô tả vấn đề cần hỗ trợ. Không nhập mật khẩu hoặc mã xác thực."};
    // Keep a separate workspace, pending handshake and viewer lifetime for every request.
    sealed class Room {
        internal SupportConversation? Chat;
        internal RSA? Key;
        internal string Challenge="";
        internal Guid Audio;
        internal SupportScreen? Screen;
        internal Task Stopping=Task.CompletedTask;
    }
    readonly Dictionary<Guid,Room> rooms=[];
    Room room=new();
    SupportConversation? conversation {get=>room.Chat;set=>room.Chat=value;}
    async void SwitchRoom(Guid id){
        while(busy&&!closing)await Task.Delay(40);
        if(!closing&&staff&&state?.Jobs.Any(j=>j.Id==id&&j.Started!=null&&j.Ended==null)==true)
            await RunAsync(new("sync",FocusJob:id));
    }
    void Retire(Room target){
        target.Key?.Dispose();target.Key=null;
        CloseScreen(target);
        target.Chat?.Dispose();target.Chat=null;
    }
    void CloseRooms(){
        foreach(var item in rooms.Values)Retire(item);
        var tasks=rooms.Values.Select(r=>r.Stopping).Append(stopping).ToArray();
        rooms.Clear();stopping=Task.WhenAll(tasks);
    }
    private readonly Label summary=new(){AutoSize=true,UseMnemonic=false,ForeColor=Kit.Ink};
    private readonly Label elapsed=new(){AutoSize=true,Anchor=AnchorStyles.Right,ForeColor=Kit.Blue,Font=new Font("Consolas",13,FontStyle.Bold)};
    private Rectangle fullBounds;
    private Size fullMinimum;
    private bool compact,wasMaximized,queueSizeSet;
    internal Action<Job[]>? QueueChanged;
    private readonly ComboBox choice=new DeskCombo(){Width=260,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly Panel center=new(){Dock=DockStyle.Fill,Tag="fill"};
    private readonly Button send,end;
    private readonly TableLayoutPanel listing,chat,request;
    private string role="",proof="",lastGrid="",selectedNonce="";
    private bool busy,closing,showQueue,hostClosing;
    private readonly Button toggle;
    private DeskView? state;
    private DateTimeOffset fetched;
    private Job? active;

    private RSA? key {get=>room.Key;set=>room.Key=value;}
    private string challenge {get=>room.Challenge;set=>room.Challenge=value;}
    private SupportScreen? screen {get=>room.Screen;set=>room.Screen=value;}
    private Task stopping {get=>room.Stopping;set=>room.Stopping=value;}
    private bool staff=>role=="staff";
    private bool customer=>role=="customer";
    private bool admin=>role=="admin";
    internal sealed record Choice(int Id,string Title,string? Avatar=null){public override string ToString()=>Title;}

    private bool readingOwner;
    internal void StartCustomerHost()
    {
        if(readingOwner)return;
        readingOwner=true;
        _=Handle;
        _=Task.Run(ReadOwner);
    }

    public SupportListForm()
    {
        Text="3TViewer • Hỗ trợ trực tuyến";
        ClientSize=new Size(930,620);MinimumSize=new Size(850,570);
        info.ForeColor=Kit.Muted;
        grid.Tag="fill";
        grid.CellClick+=GridAction;
        grid.CellDoubleClick+=(_,e)=>{if((customer||admin) && e.RowIndex>=0 && e.ColumnIndex==0) Reviews(e.RowIndex);};
        send=ActionButton("Gửi yêu cầu",()=>Run(new("create",StaffId:(choice.SelectedItem as Choice)?.Id??0,Text:SubmittedText(body.Text),Machine:Environment.MachineName)),true,"\uE724");
        end=ActionButton("Kết thúc hỗ trợ",Finish);
        ((ViewerButton)end).Danger=true;
        var title=Caption("Nội dung yêu cầu");title.ForeColor=Kit.Ink;title.Font=Kit.Font(10,true);
        var top=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=2,RowCount=1};
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(title,0,0);top.Controls.Add(elapsed,1,0);
        var detail=new Panel{Dock=DockStyle.Fill,Tag="fill",AutoScroll=true};
        detail.Controls.Add(summary);
        detail.Resize+=(_,_)=>summary.MaximumSize=new Size(Math.Max(1,detail.Width-SystemInformation.VerticalScrollBarWidth-4),0);
        chat=LayoutRows(Card(LayoutRows(top,detail),true,12),Bar(end));
        var selector=DeskControls.Select(choice);selector.Width=260;
        var input=Kit.Field(body,78);input.Dock=DockStyle.Top;
        var label=Caption("Nội dung yêu cầu");label.ForeColor=Kit.Ink;label.Font=Kit.Font(10,true);
        label.Margin=new Padding(4,1,4,4);
        var actions=Bar(send);actions.FlowDirection=FlowDirection.RightToLeft;
        var line=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=1,ColumnCount=2,Margin=Padding.Empty,AutoSize=true};
        line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var picker=Bar(Caption("Hỗ trợ viên"),selector);
        picker.WrapContents=false;
        line.Controls.Add(picker,0,0);line.Controls.Add(actions,1,0);
        request=LayoutRows(label,input,line);request.AutoSize=true;
        var compose=Card(request,false,12);
        listing=LayoutRows(Card(grid,true,7),compose);
        center.Controls.AddRange([listing,chat]);chat.Visible=false;
        toggle=ActionButton("Xem hàng chờ",()=>{
            if(state==null||active==null)return;
            showQueue=!showQueue;Display(state);if(!showQueue)conversation?.Show();
        });
        toggle.Visible=false;
        var header=Header("\uE7F4",heading,info,toggle);
        sectionIcon=(Label)header.Controls[0];
        Controls.Add(LayoutRows(header,center));
        timer.Tick+=(_,_)=>{
            if(state!=null) Times();
            if(!busy && role.Length>0 && DateTimeOffset.UtcNow-fetched>=TimeSpan.FromSeconds(3)) Run(new(admin?"admin":"sync"));
        };
        Shown+=(_,_)=>{timer.Start();if(proof.Length==0)StartCustomerHost();else if(state==null)Run(new(admin?"admin":"sync"));};
        FormClosing+=async (_,e)=>{
            if(closing){e.Cancel=!stopping.IsCompleted;return;}
            if(!hostClosing&&hub!=null&&staff&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;OpenHub();return;
            }
            if(!hostClosing && staff && showQueue && conversation!=null && e.CloseReason==CloseReason.UserClosing)
            {
                e.Cancel=true;
                showQueue=false;
                Hide();
                conversation.Show();
                return;
            }
            hub?.Stop();hub=null;closing=true;timer.Stop();stop.Cancel();link.Dispose();key?.Dispose();
            CloseScreen();CloseConversation();CloseRooms();
            if(!stopping.IsCompleted){e.Cancel=true;await stopping;if(!IsDisposed)BeginInvoke(new Action(Close));}
        };
        FormClosed+=(_,_)=>{timer.Dispose();};
    }

    internal SupportListForm(string role,string proof):this()
    {
        this.role=role;this.proof=proof;link.SetProof(proof);
        center.Visible=false;Setup();
    }

    internal void CloseFromHost()
    {
        hostClosing=true;
        Close();
    }

    internal async void AcceptRequest(Guid id)
    {
        while(busy&&!closing)await Task.Delay(60);
        if(closing||!staff)return;
        // The notification carries the exact request ID. The server validates ownership
        // and pending state atomically, even before this form's first refresh.
        if((state!=null && !state.Jobs.Any(j=>j.Id==id&&j.Started==null&&j.Ended==null&&!j.Cancelled)))
        {
            Reveal();
            SupportDialog.Show(this,"Yêu cầu không còn chờ.",Text);
            return;
        }
        // A toast may create the queue without showing the list. Keep its poller alive.
        _=Handle;
        timer.Start();
        await RunAsync(new("accept",id));
        if(!closing && conversation==null)Reveal();
    }

    ChatHub? hub;
    bool showList;
    async Task<DeskView> Fetch(DeskCommand command)
    {
        try{
            using var channel=new DeskLink();channel.SetProof(proof);
            return await channel.Call(command,stop.Token);
        }catch(Exception e) when(e is not OutOfMemoryException){
            return new(DateTimeOffset.UtcNow,[],[],[],Error:"Không thể tải dữ liệu. Vui lòng thử lại.");
        }
    }
    async Task PickupAsync(DeskCommand command){
        while(busy&&!closing)await Task.Delay(60);
        if(!closing)await RunAsync(command);
    }
    internal void OpenHub()
    {
        if(closing||admin)return;
        _=Handle;timer.Start();showList=false;showQueue=false;Hide();
        hub??=new ChatHub(staff,Fetch,Compose,ShowReviews,Reveal){SwitchRoom=SwitchRoom,PickupCommand=PickupAsync,CancelPending=Finish,Exit=CloseFromHost,Accept=AcceptRequest,Decline=DeclineRequest};
        if(state!=null){hub.Sync(active,conversation,state.Agents,false);hub.UpdateWaiting(state,active!=null);}
        else if(!busy)Run(new("sync"));
        hub.Open();
    }
    async void ShowReviews(Agent agent){
        var reply=await Fetch(new("reviews",StaffId:agent.Id));
        if(closing)return;
        if(reply.Error!=null){SupportDialog.Show(reply.Error);return;}
        using var form=new ReviewForm(agent,reply.Reviews??[]);
        form.ShowDialog();
    }
    internal static string SubmittedText(string value)
    {
        var text=value.Trim();
        for(int i=0;i<text.Length;i++)
            if(char.IsLetter(text[i]))
                return text[..i]+char.ToUpperInvariant(text[i])+text[(i+1)..];
        return text;
    }

    async void Compose(Agent? person){
        if(active!=null){SupportDialog.Show("Bạn đang có yêu cầu chưa kết thúc.",Text);return;}
        using var dialog=new Form{Text="Tạo yêu cầu hỗ trợ",AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,
            ClientSize=new Size(480,250),BackColor=Color.White,Font=Kit.Font(10),StartPosition=FormStartPosition.CenterScreen,
            FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false};
        var input=new TextBox{Multiline=true,MaxLength=2000,PlaceholderText=body.PlaceholderText,ScrollBars=ScrollBars.Vertical};
        var field=Kit.Field(input,104);field.Dock=DockStyle.None;field.SetBounds(18,68,444,108);
        var target=new DeskCombo{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Hỗ trợ viên"};
        var selector=DeskControls.Select(target);selector.SetBounds(18,16,444,38);
        target.Items.Add(new Choice(0,"Tất cả"));
        foreach(var a in state?.Agents??[])target.Items.Add(new Choice(a.Id,a.Name,a.Avatar));
        if(person!=null && !target.Items.Cast<Choice>().Any(c=>c.Id==person.Id))
            target.Items.Add(new Choice(person.Id,person.Name,person.Avatar));
        target.SelectedItem=target.Items.Cast<Choice>().First(c=>c.Id==(person?.Id??0));
        dialog.Shown+=(_,_)=>input.Focus();
        var submit=ActionButton("Gửi yêu cầu",()=>{if(!string.IsNullOrWhiteSpace(input.Text))dialog.DialogResult=DialogResult.OK;},true);
        submit.AutoSize=false;submit.SetBounds(315,192,147,38);
        var cancel=ActionButton("Hủy",()=>dialog.DialogResult=DialogResult.Cancel);cancel.AutoSize=false;cancel.SetBounds(210,192,95,38);
        dialog.Controls.AddRange([selector,field,submit,cancel]);dialog.CancelButton=cancel;
        if(dialog.ShowDialog()!=DialogResult.OK || target.SelectedItem is not Choice recipient)return;
        while(busy&&!closing)await Task.Delay(60);
        if(closing||active!=null)return;
        if(recipient.Id!=0 && state?.Agents.Any(a=>a.Id==recipient.Id)!=true){
            SupportDialog.Show("Hỗ trợ viên đã ngoại tuyến. Vui lòng chọn lại.");return;
        }
        await RunAsync(new("create",StaffId:recipient.Id,Text:SubmittedText(input.Text),Machine:Environment.MachineName));
    }
    internal void Reveal()
    {
        showList=true;
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        if(staff&&active!=null&&state!=null){showQueue=true;Display(state);}
        if(!Visible)Show();
        Activate();
    }

    private void SetCompact(bool value)
    {
        if(compact==value)return;
        compact=value;
        if(value)
        {
            wasMaximized=WindowState==FormWindowState.Maximized;
            fullBounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
            fullMinimum=MinimumSize;
            if(wasMaximized)WindowState=FormWindowState.Normal;
            var area=Screen.FromRectangle(fullBounds).WorkingArea;
            MinimumSize=LogicalToDeviceUnits(new Size(540,280));
            var size=LogicalToDeviceUnits(new Size(640,322));
            Bounds=new Rectangle(Math.Clamp(fullBounds.X+(fullBounds.Width-size.Width)/2,area.Left,Math.Max(area.Left,area.Right-size.Width)),
                Math.Clamp(fullBounds.Y+(fullBounds.Height-size.Height)/2,area.Top,Math.Max(area.Top,area.Bottom-size.Height)),size.Width,size.Height);
        }
        else
        {
            MinimumSize=fullMinimum;Bounds=fullBounds;
            if(wasMaximized)WindowState=FormWindowState.Maximized;
        }
    }

    private async Task ReadOwner()
    {
        try
        {
            using var reader=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
            while(await reader.ReadLineAsync() is { Length: <= 4140 } line)
            {
                var pair=line.Split('|',2);
                if(pair.Length!=2 || pair[0]!="customer")break;
                BeginInvoke(new Action(()=>{
                    if(proof!=pair[1])
                    {
                        if(role!="" && role!=pair[0])return;
                        proof=pair[1];role=pair[0];link.SetProof(proof);
                        center.Visible=false;Setup();Run(new(admin?"admin":"sync"));
                    }
                    OpenHub();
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
        request.Parent!.Visible=customer;
        sectionIcon.Text=customer?"\uE8F2":admin?"\uE716":"\uE8FD";
        ((DeskGrid)grid).EmptyText=staff?"Không có yêu cầu đang chờ.":"Hiện chưa có hỗ trợ viên trực tuyến.";
        void Col(string name,int width,bool button=false)
        {
            DataGridViewColumn column=button?new DataGridViewButtonColumn():new DataGridViewTextBoxColumn();
            if(button && name!="Đánh giá")column.HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;
            column.HeaderText=name;column.FillWeight=width;column.SortMode=DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(column);
        }
        if(staff)
        {
            Col("",6);Col("Tài khoản",17);Col("Người yêu cầu",19);Col("Nội dung",31);
            Col("Đã chờ",12);Col("Tiếp nhận",23,true);Col("Từ chối",14,true);
            Col("Nguồn",13);
            grid.Columns[0].Name="requestKind";
            grid.Columns[0].HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;
            grid.Columns[6].Name="decline";
        }
        else
        {
            Col("Hỗ trợ viên",25);Col("Đánh giá",22,true);Col("Trạng thái",21);
            if(admin){Col("Đang hỗ trợ",28);Col("Thời gian",18);Col("Nhận xét",21,true);}
            else {Col("Chờ riêng",12);Col("Nhận xét",19,true);Col("Chọn",12,true);}
        }
        grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        grid.AutoSizeRowsMode=staff?DataGridViewAutoSizeRowsMode.None:DataGridViewAutoSizeRowsMode.AllCells;
        if(customer)grid.Columns[3].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleCenter;
    }

    private void GridAction(object? sender,DataGridViewCellEventArgs e)
    {
        if(busy||e.RowIndex<0||e.ColumnIndex<0)return;
        var item=grid.Rows[e.RowIndex].Tag;
        if(admin && item is Agent && e.ColumnIndex is 1 or 5)Reviews(e.RowIndex);
        if(customer && item is Agent a)
        {
            if(e.ColumnIndex==1||e.ColumnIndex==4)Reviews(e.RowIndex);
            if(e.ColumnIndex==5){choice.SelectedItem=choice.Items.Cast<Choice>().FirstOrDefault(x=>x.Id==a.Id);body.Focus();}
        }
        if(staff && item is Job pending && e.ColumnIndex==6)
        {
            DeclineRequest(pending);
            return;
        }
        if(staff && item is Job job && e.ColumnIndex==5)
        {
            Run(new("accept",job.Id));
        }
    }

    private void DeclineRequest(Job pending){
        if(closing||!staff||pending.Started!=null||pending.Ended!=null)return;
        using var dialog=new DeclineForm(pending.Requester,pending.Automatic);
        if(!Visible)dialog.StartPosition=FormStartPosition.CenterScreen;
        if(dialog.ShowDialog(Visible?this:null)==DialogResult.OK&&!closing)
            _=DeclineAsync(pending.Id,dialog.Reason);
    }

    private async Task DeclineAsync(Guid id,string reason)
    {
        // A refresh can start while the modal dialog is open. Never drop a confirmed decision.
        while(busy&&!closing)await Task.Delay(60);
        if(!closing)await RunAsync(new("decline",id,Text:reason));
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

    private void Transfer(){
        if(active==null||state==null||!staff)return;
        var job=active;
        using var form=new Form{Text="Chuyển người hỗ trợ",ClientSize=new Size(390,155),FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterScreen,MaximizeBox=false,MinimizeBox=false,Font=Kit.Font(10),BackColor=Color.White};
        var list=new DeskCombo{DropDownStyle=ComboBoxStyle.DropDownList,Width=340};
        foreach(var a in state.Agents.Where(a=>a.Id!=state.Self&&job.StaffId!=a.Id&&job.Members?.Any(m=>m.Id==a.Id)!=true))
            list.Items.Add(new Choice(a.Id,a.Name,a.Avatar));
        if(list.Items.Count==0){SupportDialog.Show("Chưa có nhân viên khác sẵn sàng.",Text);return;}
        list.SelectedIndex=0;
        var field=DeskControls.Select(list);field.SetBounds(20,34,350,38);
        var sendInvite=ActionButton("Gửi lời mời",()=>form.DialogResult=DialogResult.OK,true);
        sendInvite.AutoSize=false;sendInvite.SetBounds(225,95,145,38);
        form.Controls.AddRange([new Label{Text="Chọn nhân viên đang trực tuyến",AutoSize=true,Location=new Point(20,9)},field,sendInvite]);
        if(form.ShowDialog()==DialogResult.OK&&active?.Id==job.Id&&list.SelectedItem is Choice chosen)
            _=InviteAsync(job.Id,chosen.Id);
    }
    private async Task InviteAsync(Guid id,int target){
        while(busy&&!closing)await Task.Delay(50);
        if(!closing&&active?.Id==id)await RunAsync(new("transfer",id,StaffId:target));
    }
    private Guid audioGrant {get=>room.Audio;set=>room.Audio=value;}
    private async void MediaCommand(DeskCommand command){
        while(busy&&!closing&&active?.Id==command.Id)await Task.Delay(50);
        if(closing||active?.Id!=command.Id||conversation==null)return;
        if(command.Action=="media" && ((screen!=null)!=(command.OfferId==conversation.Extension) || (command.StaffId==0?!conversation.Group:active.StaffId!=command.StaffId) || !stopping.IsCompleted)){
            conversation.ClearOffer("Phiên đã thay đổi");return;
        }
        if(command.Action=="share"){
            if(screen==null&&state?.Media?.Token==command.OfferId&&stopping.IsCompleted)Share(command);
            return;
        }
        await RunAsync(command);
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
        if(active is not {} job || SupportDialog.Show(this,job.Started==null?"Hủy yêu cầu hỗ trợ?":"Kết thúc phiên hỗ trợ?",
            Text,MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        while(busy&&!closing&&active?.Id==job.Id)await Task.Delay(60);
        if(!closing&&active?.Id==job.Id)Run(new("end",job.Id));
    }

    private void Run(DeskCommand cmd,Agent? agent=null)=>_=RunAsync(cmd,agent);

    private async Task RunAsync(DeskCommand cmd,Agent? agent=null)
    {
        if(busy||closing)return;
        busy=true;
        try
        {
            if(customer && cmd.Action=="sync" && active is {Started:null} pending)cmd=cmd with {Id=pending.Id};
            if(staff){
                var focus=cmd.FocusJob??(cmd.Action=="accept"?cmd.Id:active?.Id??Guid.Empty);
                cmd=cmd with {FocusJob=focus,Nonce=cmd.Action=="sync"&&focus==active?.Id?challenge:cmd.Nonce};
            }
            if(cmd.Action=="sync" && conversation is {ReadThrough:>0} viewed)
                cmd=cmd with {ReadJob=viewed.Id,ReadThrough=viewed.ReadThrough};
            var result=await link.Call(cmd,stop.Token);
            if(closing)return;
            fetched=DateTimeOffset.UtcNow;
            if(result.Error is {} message)
            {
                info.Text=message;
                if(cmd.Action=="share"){key?.Dispose();key=null;}
                if(cmd.Action=="media"){conversation?.ClearOffer("Không gửi được");SupportDialog.Show(message,Text);}
                if(cmd.Action is "pickup" or "approvePickup" or "rejectPickup"){
                    fetched=DateTimeOffset.MinValue;
                    SupportDialog.Show(message,Text);
                }
                if(cmd.Action=="create")SupportDialog.Show(message,Text);
                if(cmd.Action=="sync" && hub!=null){hub.Stop();hub=null;}
                if(!Visible && (cmd.Action is "sync" or "end"))Show();
                if(cmd.Action is "accept" or "decline")fetched=DateTimeOffset.MinValue;
                if(cmd.Action=="accept"&&!Visible)Show();
                if(cmd.Action is "accept" or "decline" or "transfer" or "share")SupportDialog.Show(this,message,cmd.Action=="accept"?"Không thể tiếp nhận":"Không thể từ chối yêu cầu",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                if(cmd.Action=="chat")conversation?.Chat.Rejected();
                if(cmd.Action is "sync" or "admin"){center.Visible=false;CloseScreen();CloseConversation();CloseRooms();}
                return;
            }
            if(agent!=null)
            {
                using var reviews=new ReviewForm(agent,result.Reviews??[]);
                reviews.ShowDialog(this);return;
            }
            
            if(cmd.Action=="create")body.Clear();
            bool ratingsChanged=staff && state!=null && state.RatingRevision!=result.RatingRevision;
            bool endedHere=active!=null && !result.Jobs.Any(j=>j.Ended==null&&(customer||j.Started!=null));
            state=result;center.Visible=true;
            ApplyView(result,cmd.Action=="end"?cmd.Id:Guid.Empty);
            if(ratingsChanged && !endedHere)hub?.RefreshHistory();
            if(cmd.Action=="transfer")SupportDialog.Show("Đã gửi lời mời tham gia phiên hỗ trợ.",Text);
            if(result.Declined)
                SupportDialog.Show(this,"Hỗ trợ viên đã từ chối yêu cầu. Bạn có thể chọn nhân viên khác và gửi lại.","3TViewer",MessageBoxButtons.OK,MessageBoxIcon.Information);
            if(customer && (screen==null||conversation?.Streaming==true) && result.ShareKey!=null && result.ShareNonce!=selectedNonce && active!=null)
            {
                selectedNonce=result.ShareNonce!;
                var job=active;
                var nonce=selectedNonce;
                if(result.Media?.Challenge==nonce){
                    var consent=conversation?.ConsumeOffer(result,nonce);
                    _=RespondToScreen(job.Id,nonce,result.ShareKey,consent!=null,consent);
                }else conversation?.AskScreen(result.ShareBy??job.StaffName,yes=>_=RespondToScreen(job.Id,nonce,result.ShareKey,yes));
            }
            if(staff&&active!=null){
                if(cmd.Action=="sync"&&cmd.Nonce==challenge&&result.ShareNonce==null){key?.Dispose();key=null;}
                await ReceiveScreen(room,active.Id,result);
                // A reply expires quickly. Finish a handshake already initiated before switching tabs.
                if(cmd.Action=="sync")foreach(var pair in rooms.ToArray()){
                    if(closing||pair.Value==room||pair.Value.Key==null)continue;
                    var reply=await link.Call(new("sync",FocusJob:pair.Key,Nonce:pair.Value.Challenge),stop.Token);
                    if(reply.Error==null&&reply.FocusJob==pair.Key&&!closing){
                        if(reply.ShareNonce==null){pair.Value.Key?.Dispose();pair.Value.Key=null;}
                        await ReceiveScreen(pair.Value,pair.Key,reply);
                    }
                }
            }
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(!closing)
            {
                if(cmd.Action=="media"){conversation?.ClearOffer("Không gửi được");SupportDialog.Show("Không gửi được lời mời. Vui lòng thử lại.",Text);}
                if(cmd.Action is "pickup" or "approvePickup" or "rejectPickup")SupportDialog.Show("Không thể cập nhật yêu cầu. Vui lòng kiểm tra kết nối.",Text);
                if(cmd.Action=="create")SupportDialog.Show("Không thể gửi yêu cầu. Kiểm tra lại kết nối.",Text);
                if(cmd.Action=="chat")conversation?.Chat.Rejected();
                info.Text="Không thể hoàn tất thao tác. Đang kiểm tra lại kết nối…";
                fetched=DateTimeOffset.UtcNow;
                if(cmd.Action is "sync" or "admin")center.Visible=false;
                if(cmd.Action is "sync" or "admin"){
                    CloseScreen();
                    foreach(var other in rooms.Values)CloseScreen(other);
                }
            }
        }
        finally{busy=false;}
    }

    private void Display(DeskView data)=>ApplyView(data,Guid.Empty);
    private void ApplyView(DeskView data,Guid endedByMe)
    {
        if(staff)QueueChanged?.Invoke(data.Jobs);
        var previous=active;
        active=admin?null:data.Jobs.FirstOrDefault(j=>j.Ended==null&&(customer||j.Started!=null&&(data.FocusJob==null||j.Id==data.FocusJob)));
        if(staff){
            var open=data.Jobs.Where(j=>j.Started!=null&&j.Ended==null).Select(j=>j.Id).ToHashSet();
            bool removed=false;
            foreach(var id in rooms.Keys.Where(id=>!open.Contains(id)).ToArray()){
                if(id==previous?.Id&&active==null)continue;
                Retire(rooms[id]);rooms.Remove(id);removed=true;
            }
            if(removed)hub?.RefreshHistory();
            // A background transfer can move a two-party call into its group relay.
            foreach(var other in data.Jobs.Where(j=>j.Id!=active?.Id&&open.Contains(j.Id)))
                if(rooms.TryGetValue(other.Id,out var entry)&&entry.Chat is {} background)
                    background.Calls.Connect(proof,other.StaffId,other);
            if(active!=null&&previous?.Id!=active.Id){
                if(previous!=null&&open.Contains(previous.Id))conversation?.Park();
                if(!rooms.TryGetValue(active.Id,out var next))rooms[active.Id]=next=new();
                room=next;showQueue=false;
                if(hub?.Mini==true)hub.LeaveMini();
            }
            if(active==null&&previous!=null)rooms.Remove(previous.Id);
        }
        if(customer && active==null && previous?.Started!=null && hub is {Mini:true} && conversation is {} ended){
            showQueue=false;showList=false;
            CloseScreen();key?.Dispose();key=null;
            conversation=null;
            hub.FinishMini(ended,endedByMe!=previous.Id);
            return;
        }
        if(previous?.Id!=active?.Id&&(!staff||active==null))
        {
            if(active==null && conversation!=null)hub?.KeepTranscript();
            showQueue=false;CloseScreen();CloseConversation();key?.Dispose();key=null;
        }
        if(active==null && previous?.Started!=null && hub!=null){
            showList=false;
            if(Visible)Hide();
            hub.SessionEnded(endedByMe!=previous.Id);
            if(closing)return;
        }
        hub?.UpdateWaiting(data,active!=null);
        toggle.Visible=staff && active!=null&&!showQueue;
        toggle.Text=$"Hàng chờ ({data.Jobs.Count(j=>j.Started==null)})";
        if(active is {Started:not null} acceptedJob)
        {
            var first=conversation==null;
            conversation??=new SupportConversation(acceptedJob,staff,
                text=>PostAsync(acceptedJob.Id,text),()=>RequestShare(acceptedJob.Id),()=>{if(active?.Id==acceptedJob.Id)Finish();},Reveal);
            var owner=room;
            conversation.StopScreen=()=>CloseScreen(owner);
            conversation.Self=data.Self;
            conversation.MediaCommand=MediaCommand;
            conversation.Calls.Connect(proof,acceptedJob.StaffId,acceptedJob);
            if(first&&staff&&acceptedJob.Members is {Length:>1} roster&&roster[^1].Id==data.Self)conversation.Joining=true;
            conversation.UpdateMedia(acceptedJob,data);
            conversation.Group=acceptedJob.Members?.Length>1;
            conversation.Transfer=()=>{if(active?.Id==acceptedJob.Id)Transfer();};
            conversation.Sync(data.Lines,data.LastSequence,data.PeerReadThrough);
            conversation.Sharing(data.ShareNonce!=null,screen!=null||!stopping.IsCompleted);
            if(first){showList=false;OpenHub();}
            hub?.Sync(active,conversation,data.Agents,false);
            if(!showQueue)
            {
                if(Visible)Hide();
                Times();
                return;
            }
        }
        if(hub!=null && conversation==null){
            hub.Sync(active,null,data.Agents,previous!=null&&active==null);
            if(!showList){
                if(Visible)Hide();
                return;
            }
        }
        SetCompact(active!=null&&!showQueue);
        // Size the list once. Polling must not move the window under the pointer.
        if(!compact && !queueSizeSet && (staff||admin) && WindowState==FormWindowState.Normal){
            queueSizeSet=true;
            int rows=staff?data.Jobs.Count(j=>j.Started==null):data.Agents.Length;
            var area=Screen.FromControl(this).WorkingArea;
            int oldHeight=Height;
            MinimumSize=new Size(MinimumSize.Width,Math.Min(area.Height,LogicalToDeviceUnits(350)));
            int target=LogicalToDeviceUnits(staff?433:Math.Clamp(168+Math.Min(rows,9)*58,340,620));
            Height=Math.Min(area.Height,target+Height-ClientSize.Height);
            if(Visible)Top=Math.Clamp(Top+(oldHeight-Height)/2,area.Top,Math.Max(area.Top,area.Bottom-Height));
        }
        if(!Visible)Show();
        listing.Visible=active==null||showQueue;chat.Visible=active!=null&&!showQueue;
        if(!showQueue && active is {} job)
        {
            heading.Text=job.Automatic?"Đang chờ hỗ trợ viên tiếp nhận":"Đang chờ "+job.StaffName+" tiếp nhận";
            end.Text="Hủy yêu cầu";
            if(summary.Text!=job.Content)summary.Text=job.Content;
            Times();return;
        }
        heading.Text=customer?"Yêu cầu nhân viên hỗ trợ":admin?"Hỗ trợ viên đang hoạt động":"Danh sách yêu cầu hỗ trợ";
        info.Text=staff?$"{data.Jobs.Count(j=>j.Started==null)} yêu cầu đang chờ":$"{data.Agents.Length} nhân viên trực tuyến";
        var signature=System.Text.Json.JsonSerializer.Serialize(staff?(object)data.Jobs:data.Agents);
        if(signature!=lastGrid)
        {
            lastGrid=signature;grid.Rows.Clear();
            if(staff)
                foreach(var row in data.Jobs.Where(j=>j.Started==null).OrderBy(j=>j.Automatic).ThenBy(j=>j.Requested))
                {
                    int i=grid.Rows.Add(row.Automatic?"Chung":"Cá nhân",row.Account,row.Requester,row.Invite!=0?"Lời mời từ "+(row.Members?.FirstOrDefault(m=>m.Id==row.Inviter)?.Name??row.StaffName)+" · "+row.Content:row.Content,"",row.Invite!=0?"Chấp nhận":"Tiếp nhận hỗ trợ","Từ chối",row.Source);
                    grid.Rows[i].Cells[0].ToolTipText=row.Automatic?"Chung":"Cá nhân";
                    grid.Rows[i].Tag=row;
                }
            else
            {
                var selected=choice.SelectedItem as Choice;
                choice.Items.Clear();choice.Items.Add(new Choice(0,"Tất cả"));
                foreach(var a in data.Agents)
                {
                    var score=a.Votes==0?"Chưa đánh giá":$"★ {a.Average:0.0} / 5  ({a.Votes})";
                    string status=a.Started==null?"Sẵn sàng":"Đang hỗ trợ";
                    int i=admin?grid.Rows.Add(a.Name,score,status,a.Customer??"—","—","Xem đánh giá"):
                        grid.Rows.Add(a.Name,score,status,a.Waiting,"Xem đánh giá","Chọn");
                    grid.Rows[i].Tag=a;
                    choice.Items.Add(new Choice(a.Id,a.Name,a.Avatar));
                }
                // Never turn a private request into a public one when its recipient goes offline.
                if(selected is {Id:>0} && !data.Agents.Any(a=>a.Id==selected.Id))
                    choice.Items.Add(new Choice(selected.Id,"Đã ngoại tuyến · Chọn lại"));
                choice.SelectedItem=choice.Items.Cast<Choice>().FirstOrDefault(a=>a.Id==selected?.Id)??choice.Items[0];
                send.Enabled=data.Agents.Length>0;
            }
        }
        Times();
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
        if(active?.Started is {} started)
            conversation?.UpdateSession(Duration(started),state.Jobs.Count(j=>j.Started==null));
        if(active!=null&&!showQueue)
        {
            if(active.Started==null){info.Text="Thời gian chờ";elapsed.Text=Duration(active.Requested);}
            return;
        }
        foreach(var row in grid.Rows.OfType<DataGridViewRow>())
        {
            if(row.Tag is Job j)row.Cells[4].Value=$"{(int)(now-j.Requested).TotalMinutes} phút";
            if(admin && row.Tag is Agent {Started:{} start})row.Cells[4].Value=Duration(start);
        }
    }

    private async Task RespondToScreen(Guid id,string nonce,string publicKey,bool yes,MediaOffer? issued=null)
    {
        while(busy&&!closing)await Task.Delay(50);
        if(closing||active?.Id!=id||conversation==null||state?.ShareNonce!=nonce)return;
        var existing=screen;
        busy=true;
        SupportScreen? opened=null;
        string stage="kiểm tra lời mời";
        try
        {
            string box="";
            if(yes)
            {
                var fresh=await link.Call(new("sync"),stop.Token);
                if(fresh.Error!=null||fresh.ShareNonce!=nonce||fresh.ShareKey!=publicKey||closing||screen!=existing)return;
                if(issued!=null&&((existing!=null)!=(conversation.Extension==issued.Token)||fresh.Media?.Token!=issued.Token||fresh.Media.Challenge!=nonce||
                    fresh.Media.StaffId!=issued.StaffId||fresh.Media.Audio!=issued.Audio||fresh.Media.Until<=fresh.Now||
                    issued.Until<=DateTimeOffset.UtcNow||!fresh.Jobs.Any(j=>j.Id==id&&(j.StaffId==issued.StaffId||j.Members?.Any(m=>m.Id==issued.StaffId)==true)&&j.Ended==null)))return;
                stage="mở phiên";
                opened=existing??await OpenScreenAsync(issued is {Audio:true}?issued.Token:default);
                box=existing==null?await opened.ShareAsync(id,nonce,publicKey,fresh.ShareBy??active.StaffName):await opened.InviteMore(id,nonce,publicKey);
                if(closing||screen!=opened||active?.Id!=id)return;
            }
            stage="gửi phản hồi";
            var reply=await link.Call(new("answer",id,Text:box,Nonce:nonce),stop.Token);
            if(reply.Error!=null)throw new InvalidDataException();
            state=reply;
            conversation?.Sharing(false,screen!=null);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(closing||active?.Id!=id||screen!=(opened??existing))return;
            if(stage=="mở phiên" && opened!=null)stage=opened.Stage;
            if(opened!=null&&existing==null)CloseScreen();
            // Only release the exact failed invitation. Never replay an approval.
            try{
                var fresh=await link.Call(new("sync"),stop.Token);
                if(fresh.ShareNonce==nonce && fresh.ShareKey==publicKey)
                    await link.Call(new("answer",id,Nonce:nonce),stop.Token);
            }catch(Exception failure) when(failure is not OutOfMemoryException){}
            selectedNonce="";
            if(!closing)SupportDialog.Show(opened?.Failure ?? $"Chưa hoàn tất bước {stage} ({ex.GetType().Name}). Vui lòng yêu cầu chia sẻ lại.","3TViewer");
        }
        finally{busy=false;fetched=DateTimeOffset.MinValue;}
    }

    private void Share(DeskCommand? accepted=null)
    {
        if(busy||active==null)return;
        key?.Dispose();key=RSA.Create(3072);
        audioGrant=accepted is {WithAudio:true}?accepted.OfferId:default;
        challenge=Guid.NewGuid().ToString("N");
        conversation?.Sharing(true,false);
        Run(new("share",active.Id,Text:Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),Nonce:challenge,OfferId:accepted?.OfferId??default));
    }

    private async Task ReceiveScreen(Room owner,Guid id,DeskView view){
        if(owner.Screen!=null||owner.Key==null||owner.Chat?.Id!=id||view.ShareNonce!=owner.Challenge||view.ShareBox==null)return;
        using var sessionKey=owner.Key;
        owner.Key=null;
        var audio=owner.Audio;owner.Audio=default;
        try{
            await owner.Stopping;
            if(closing||owner.Chat==null)return;
            owner.Chat.Sharing(false,true);
            var sdk=owner.Screen=new SupportScreen(false,link.Leaf!,()=>CloseScreen(owner),owner.Chat,audio);
            await sdk.ConnectAsync(id,owner.Challenge,sessionKey,view.ShareBox,async ()=>{
                var fresh=await link.Call(new("sync",FocusJob:id),stop.Token);
                return fresh.Error==null&&fresh.Jobs.Any(j=>j.Id==id&&j.Started!=null&&j.Ended==null);
            });
        }catch(Exception ex) when(ex is not OutOfMemoryException){
            CloseScreen(owner);
            owner.Chat?.Sharing(false,false);
        }
    }

    private async Task<SupportScreen> OpenScreenAsync(Guid audio=default)
    {
        CloseScreen();
        await stopping;
        stop.Token.ThrowIfCancellationRequested();
        var current=conversation??throw new InvalidOperationException();
        current.Sharing(false,true);
        var owner=room;
        return screen=new SupportScreen(customer,link.Leaf!,()=>CloseScreen(owner),current,audio);
    }

    private void CloseScreen()=>CloseScreen(room);
    private void CloseScreen(Room target)
    {
        var current=target.Screen;
        if(current==null)return;
        target.Screen=null;
        if(target.Chat is {} chat){chat.SetStreaming(false);chat.Chat.BindTools(null);chat.Chat.Files=null;chat.ReleaseInput=null;}
        target.Stopping=StopScreenAsync(current);
    }

    private async Task StopScreenAsync(SupportScreen current)
    {
        try {await current.DisposeAsync();}
        catch(Exception){if(!closing)info.Text="Không thể dừng chia sẻ. Hãy đóng cửa sổ hỗ trợ.";}
    }
}
