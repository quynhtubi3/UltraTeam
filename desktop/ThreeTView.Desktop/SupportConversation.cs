using System.IO;
using System.Windows;
using System.Windows.Controls;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
using ThreeTView.Support;
using Line=ThreeTView.Support.ChatLine;

namespace ThreeTView.Desktop;

// The support request owns the conversation. A viewer only borrows its dock.
internal sealed class SupportConversation : IDisposable
{
    private readonly ChatWorkspaceViewModel workspace=new();
    private readonly SharingWindow dock;
    private readonly Button request=new(){Content="Yêu cầu chia sẻ màn hình",Margin=new Thickness(6,2,6,4),
        Padding=new Thickness(4,5,4,5),FontSize=12,FontWeight=FontWeights.SemiBold};
    private readonly bool staff;
    private Line[] previous=[];
    private bool initial=true;
    private bool disposed;
    internal ChatViewModel Chat {get;}
    internal Guid Id {get;}
    internal Action? ReleaseInput {get;set;}

    internal SupportConversation(Job job,bool staff,Func<string,Task> send,Action share,Action finish)
    {
        Id=job.Id;
        this.staff=staff;
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "3TCloud","SupportSdk",staff?"staff":"customer");
        Directory.CreateDirectory(root);
        UiLanguage.Load(root);
        App.Theme(true,false);
        Chat=new ChatViewModel(send);
        Chat.SetReady(true);
        workspace.Upsert(this,staff?job.Requester:job.StaffName,Chat,new ActionCommand(finish),"Kết thúc hỗ trợ",incoming:!staff);
        workspace.Select(this);
        dock=new SharingWindow(this,releaseInput:()=>ReleaseInput?.Invoke(),workspace:workspace,preferencesRoot:root);
        dock.OpenSessionButton.Content="3TViewer • Hỗ trợ";
        var panel=(ChatWorkspacePanel)dock.WorkspaceHost.Content;
        panel.RecipientsHeading=staff?"Khách hàng":"Hỗ trợ viên";
        panel.SetViewing(false);
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(dock);
        if(staff)
        {
            request.SetResourceReference(Control.BackgroundProperty,"Accent");
            request.SetResourceReference(Control.ForegroundProperty,"AccentInk");
            request.Click+=(_,_)=>share();
            dock.SupportActions.Content=request;
            dock.SupportActions.Visibility=Visibility.Visible;
        }
        Chat.AppendText(!staff,job.Content,0,job.Requested.LocalDateTime.ToString("HH:mm"),false);
    }

    internal void Show()=>dock.ExpandChat();

    internal SharingWindow Attach(ViewerWindow viewer)
    {
        if(disposed)throw new ObjectDisposedException(nameof(SupportConversation));
        dock.AttachViewer(viewer);
        return dock;
    }

    internal void Sharing(bool pending,bool connected)
    {
        request.IsEnabled=!pending&&!connected;
        request.Content=connected?"Đang chia sẻ màn hình":pending?"Đang chờ khách xác nhận…":"Yêu cầu chia sẻ màn hình";
    }

    internal void Sync(Line[] lines)
    {
        // Matching the overlap also handles the rolling 200-line server buffer,
        // repeated text and reconnects without replaying sounds or losing a draft.
        int overlap=Math.Min(previous.Length,lines.Length);
        while(overlap>0 && !previous.AsSpan(previous.Length-overlap).SequenceEqual(lines.AsSpan(0,overlap)))overlap--;
        for(int i=overlap;i<lines.Length;i++)
        {
            var line=lines[i];
            Chat.AppendText(line.Staff==staff,line.Text,0,line.At.LocalDateTime.ToString("HH:mm"),!initial);
        }
        previous=lines;
        initial=false;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        ReleaseInput=null;
        dock.CloseFromEngine();
        workspace.Dispose();
        Chat.Files=null;
        Chat.SetReady(false);
    }
}
