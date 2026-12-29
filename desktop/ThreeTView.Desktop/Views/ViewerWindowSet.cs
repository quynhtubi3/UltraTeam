using ThreeTView.Desktop.ViewModels;
namespace ThreeTView.Desktop.Views;
// A session's native parent is chosen before startup and never moved live.
public sealed class ViewerWindowSet(MainViewModel model,Func<ViewerWindow,SharingWindow>? dock) {
    private readonly Dictionary<RemoteSession,ViewerWindow> owners=new();
    private readonly HashSet<ViewerWindow> windows=[];
    private ViewerWindow? group;
    public IReadOnlyCollection<ViewerWindow> Windows=>windows.ToArray();
    public ViewerWindow? ActiveWindow=>windows.FirstOrDefault(w=>w.IsActive);
    private readonly Dictionary<RemoteSession,(NativeSurface Surface,ViewerWindow? Preferred)> pending=new();
    public Task<nint> OpenAsync(RemoteSession session){
        var preferred=model.PendingViewerWindow as ViewerWindow;model.PendingViewerWindow=null;
        return OpenCoreAsync(session,preferred,null);
    }
    internal Task<nint> OpenWhenApprovedAsync(RemoteSession session){
        if(session.FromRoleSwap||session.Approved)return OpenAsync(session);
        if(session.IsClosed||session.IsEnded||!model.Sessions.Contains(session)||pending.ContainsKey(session))
            throw new InvalidOperationException("Phiên xem không còn hợp lệ.");
        var surface=new NativeSurface();
        var handle=surface.Prepare(model.HostWindow?.Invoke()??0);
        pending.Add(session,(surface,model.PendingViewerWindow as ViewerWindow));
        model.PendingViewerWindow=null;
        session.PropertyChanged+=ApprovalChanged;
        return Task.FromResult(handle);
    }
    private async void ApprovalChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs args){
        if(args.PropertyName!=nameof(RemoteSession.Approved) || sender is not RemoteSession session ||
           !session.Approved || session.IsClosed || !pending.TryGetValue(session,out var entry))return;
        session.PropertyChanged-=ApprovalChanged;
        try{
            await OpenCoreAsync(session,entry.Preferred,entry.Surface);
            pending.Remove(session);
        }catch(Exception error) when(error is not OutOfMemoryException){
            if(!session.IsClosed){
                await session.CloseAsync();
                ViewerDialog.Show("Không thể mở màn hình điều khiển.","3TViewer");
            }
        }
    }
    private async Task<nint> OpenCoreAsync(RemoteSession session,ViewerWindow? preferred,NativeSurface? prepared){
        if(session.IsClosed||!model.Sessions.Contains(session)||model.Sessions.Count>model.MaxRemoteSessions)throw new InvalidOperationException("Phiên xem không còn hợp lệ hoặc vượt giới hạn.");
        if(owners.TryGetValue(session,out var existing)){Focus(session);return await existing.AddSessionAsync(session);}
        if(preferred is not null&&!windows.Contains(preferred))preferred=null;
        var window=preferred??(session.SeparateWindow?Create():group??=Create());
        try{
            var ready=window.AddSessionAsync(session,prepared);owners.Add(session,window);
            if(!window.IsVisible)window.Show();else if(window.WindowState==System.Windows.WindowState.Minimized)window.RestoreFromDock();else window.Activate();
            var parent=await ready;
            if(session.FromRoleSwap && !session.IsClosed && owners.TryGetValue(session,out var current) && current==window)
                window.RevealRoleSwap(session);
            return parent;
        }catch{owners.Remove(session);window.RemoveSession(session);if(window.WindowSessions.Count==0)window.CloseFromEngine();throw;}
    }
    private ViewerWindow Create(){
        var window=new ViewerWindow(model,dock);windows.Add(window);
        EventHandler? closed=null;closed=(_,_)=>{window.Closed-=closed;windows.Remove(window);if(ReferenceEquals(group,window))group=null;foreach(var entry in owners.Where(e=>ReferenceEquals(e.Value,window)).ToArray())owners.Remove(entry.Key);};
        window.Closed+=closed;return window;
    }
    public void Remove(RemoteSession session){
        if(pending.Remove(session,out var entry)){
            session.PropertyChanged-=ApprovalChanged;
            entry.Surface.CancelPreparation();
        }
        if(!owners.Remove(session,out var window))return;
        // Called only after RemoteSession has shut down its native engine.
        window.RemoveSession(session);if(window.WindowSessions.Count==0)window.CloseFromEngine();
    }
    public void Focus(RemoteSession session){if(session.IsClosed||!owners.TryGetValue(session,out var window))return;window.DisplayedSession=session;if(window.WindowState==System.Windows.WindowState.Minimized)window.RestoreFromDock();else window.Activate();}
    // Chat-side selection switches the video without stealing keyboard focus
    // from the chat composer.
    public void Display(RemoteSession session){if(session.IsClosed||!owners.TryGetValue(session,out var window))return;window.DisplayedSession=session;}
}
