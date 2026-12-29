using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Data;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Services;
namespace ThreeTView.Desktop.Views;
public partial class SharingWindow:Window {
    private const double CompactWidth=32,CompactHoverWidth=72,CompactHeight=42,DefaultExpandedWidth=290;
    private Window? viewer;
    private readonly ChatWorkspaceViewModel? workspace;
    private ChatWorkspacePanel? workspacePanel;
    private readonly Action? releaseInput;
    private bool allowClose,closed,placing,positionReady;
    private int activationRevision;
    private void OnDockDeactivated(object? sender,EventArgs e){
        CancelHeaderGesture();
        int revision=activationRevision;
        Dispatcher.BeginInvoke(new Action(()=>{
            if(!closed && revision==activationRevision && !IsActive && IsEnabled &&
               !ComponentDispatcher.IsThreadModal)CollapsePanel();
        }),DispatcherPriority.Background);
    }
    private readonly string? preferencesRoot;
    private DockPreferences preferences;
    private double expandedWidth=DefaultExpandedWidth;
    private double expandedHeight=380;
#if SUPPORT_SDK
    internal void UseSupportLayout()
    {
        expandedHeight=500;
        ResizeGrip.Visibility=Visibility.Collapsed;
    }
#endif
    private readonly ChatDockDrag headerDrag=new();private bool dragged,saveDrag;
    private System.Windows.Forms.NotifyIcon? trayIcon;
    private System.Drawing.Icon? trayImage;
    public bool IsExpanded {get;private set;}
    [StructLayout(LayoutKind.Sequential)] private struct Rect32 {public int Left,Top,Right,Bottom;public readonly Rect Rect=>new(Left,Top,Math.Max(1,Right-Left),Math.Max(1,Bottom-Top));}
    [StructLayout(LayoutKind.Sequential)] private struct Bounds {public int Left,Top,Right,Bottom;public readonly Rect Rect=>new(Left,Top,Math.Max(1,Right-Left),Math.Max(1,Bottom-Top));}
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo {public uint Size;public Bounds Monitor,Work;public uint Flags;}
    [StructLayout(LayoutKind.Sequential)] private struct Point32 {public int X,Y;public readonly Point Point=>new(X,Y);}
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point32 point);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point32 point,uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window,out Rect32 rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    public SharingWindow(object? context,Window? viewer=null,Action? releaseInput=null,ChatWorkspaceViewModel? workspace=null,string? preferencesRoot=null){
        PreviewGotKeyboardFocus+=(_,args)=>{
            if(args.NewFocus is System.Windows.Controls.Primitives.ButtonBase button)button.FocusVisualStyle=null;
        };
        InitializeComponent();this.preferencesRoot=preferencesRoot;preferences=DockPreferences.Load(preferencesRoot) with{Edge="right",X=1};expandedHeight=preferences.Height;this.releaseInput=releaseInput;this.workspace=workspace;DataContext=context;
        CompactToggle.PreviewMouseLeftButtonDown+=(_,_)=>BeginHeaderDrag();CompactToggle.PreviewMouseMove+=MoveHeader;CompactToggle.LostMouseCapture+=(_,_)=>{headerDrag.Cancel();QueuePlace();};
        CompactTab.MouseEnter+=(_,_)=>QueuePlace(); CompactTab.MouseLeave+=(_,_)=>QueuePlace();
        CompactToggle.IsKeyboardFocusedChanged+=(_,_)=>QueuePlace();
        ResizeGrip.DragCompleted+=(_,_)=>SavePreferences();
        OpenSessionButton.PreviewMouseLeftButtonDown+=(_,_)=>BeginHeaderDrag();
        OpenSessionButton.PreviewMouseMove+=MoveHeader;
        OpenSessionButton.LostMouseCapture+=(_,_)=>headerDrag.Cancel();
        PreviewMouseLeftButtonUp+=(_,_)=>CancelHeaderGesture();
        HeaderArea.MouseMove+=MoveHeader;HeaderArea.LostMouseCapture+=(_,_)=>headerDrag.Cancel();
        if(workspace is not null){
            // A hidden legacy panel must not subscribe to the same AcceptRequested
            // event as the selected chat (that would open two receive dialogs).
            ((System.Windows.Controls.Grid)EmbeddedChat.Parent).Children.Remove(EmbeddedChat);
            workspacePanel=new ChatWorkspacePanel{DataContext=workspace};WorkspaceHost.Content=workspacePanel;WorkspaceHost.Visibility=Visibility.Visible;EmbeddedChat.Visibility=Visibility.Collapsed;
            OpenSessionButton.SetBinding(System.Windows.Controls.ContentControl.ContentProperty,new Binding(nameof(ChatWorkspaceViewModel.Title)){Source=workspace,Converter=(IValueConverter)FindResource("UiTranslator"),ConverterParameter="RefreshOnly"});
            CompactUnread.SetBinding(System.Windows.Controls.TextBlock.TextProperty,new Binding(nameof(ChatWorkspaceViewModel.BadgeLabel)){Source=workspace});
            PermissionNotice.SetBinding(System.Windows.Controls.TextBlock.TextProperty,new Binding("Selected.State"){Source=workspace});
        }
        AttachViewer(viewer);
        if(viewer is not null){
            OpenSessionButton.SetResourceReference(ToolTipProperty,"Ui223");
            ResizeGrip.Visibility=Visibility.Visible;
            CompactTab.Visibility=Visibility.Visible;ExpandedBody.Visibility=Visibility.Collapsed;
        }
        SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnDisplayChange);
        Loaded+=(_,_)=>{
            UpdateTopmost();if(preferences.Expanded)ExpandChat();else QueuePlace();
        };SizeChanged+=AnchorChanged;
        Activated+=(_,_)=>{++activationRevision;UpdateTopmost();MarkViewed();};Deactivated+=OnDockDeactivated;
        StateChanged+=(_,_)=>{if(!closed&&WindowState==WindowState.Minimized){WindowState=WindowState.Normal;CollapsePanel();}};
        PreviewKeyDown+=(_,e)=>{if(e.Key!=Key.F1)return;if(IsExpanded)CollapsePanel();else ExpandChat();e.Handled=true;};
        Closing+=OnClosing;
        Closed+=(_,_)=>{trayIcon?.Dispose();trayImage?.Dispose();SavePreferences();closed=true;AttachViewer(null);DataContext=null;if(workspacePanel is not null)workspacePanel.DataContext=null;WorkspaceHost.Content=null;};
    }
    // Deliberately no Owner and no viewer geometry/visibility subscriptions.
    // Reference is used solely by the explicit return-to-video action.
    public void AttachViewer(Window? value){viewer=value;}
    public void DetachViewer(Window value){if(ReferenceEquals(viewer,value))AttachViewer(null);}
    public void SelectChat(object key){workspace?.Select(key);}
    private void MarkViewed(){if(workspace is null)EmbeddedChat.MarkViewed();else workspacePanel?.MarkViewed();}
    private void AnchorChanged(object? sender,EventArgs e){UpdateTopmost();QueuePlace();}
    private void UpdateTopmost(){if(!closed){Topmost=true;PinButton.Content=preferences.Pinned?"\uE77A":"\uE718";PinButton.SetResourceReference(ToolTipProperty,preferences.Pinned?"Ui162":"Ui163");}}
    private void QueuePlace(){if(closed||placing)return;placing=true;Dispatcher.BeginInvoke(new Action(()=>{placing=false;if(!closed)Place();}),DispatcherPriority.Loaded);}
    private void Place(){
        var handle=new WindowInteropHelper(this).Handle;if(handle==IntPtr.Zero)return;
        // Keep the click target still until Button has processed mouse-up.
        if(!IsExpanded && CompactToggle.IsMouseCaptured)return;
        var dpi=VisualTreeHelper.GetDpi(this);var area=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>()};
        var point=new Point32{X=(int)preferences.MonitorX,Y=(int)preferences.MonitorY};
        var monitor=positionReady?MonitorFromWindow(handle,2):MonitorFromPoint(point,2);
        if(!GetMonitorInfoW(monitor,ref area))return;
        bool reveal=!IsExpanded&&(CompactTab.IsMouseOver||CompactToggle.IsKeyboardFocused);
        
        CompactIcon.HorizontalAlignment=HorizontalAlignment.Right;
        CompactLabel.HorizontalAlignment=HorizontalAlignment.Left;
        CompactLabel.Visibility=reveal?Visibility.Visible:Visibility.Collapsed;
        var compactWidth=reveal?CompactHoverWidth:CompactWidth;
        var target=DockPlacement.ChatPixels(area.Work.Rect,new Size(IsExpanded?expandedWidth:compactWidth,IsExpanded?expandedHeight:CompactHeight),dpi,preferences.Y);
        Apply(handle,target,dpi);positionReady=true;
    }
    private bool retrySave;
    private void SavePreferences(){
        preferences=(preferences with{Expanded=IsExpanded,Height=expandedHeight}).Normalize();
        if(preferences.TrySave(preferencesRoot)){
            retrySave=false;
            return;
        }
        // A short-lived reader can block the atomic rename on Windows. Retry
        // once when idle, using the latest layout, never an older snapshot.
        if(retrySave || closed || Dispatcher.HasShutdownStarted)return;
        retrySave=true;
        Dispatcher.BeginInvoke(new Action(()=>{
            if(!retrySave || closed)return;
            retrySave=false;
            preferences.TrySave(preferencesRoot);
        }),DispatcherPriority.ContextIdle);
    }
    private void CapturePosition(){
        var handle=new WindowInteropHelper(this).Handle;var area=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>()};
        if(handle==IntPtr.Zero||!GetWindowRect(handle,out var frame)||!GetMonitorInfoW(MonitorFromWindow(handle,2),ref area))return;
        var work=area.Work.Rect;
        preferences=preferences with{MonitorX=work.Left+work.Width/2,MonitorY=work.Top+work.Height/2,X=(frame.Left-work.Left)/Math.Max(1,work.Width-frame.Rect.Width),Y=(frame.Top-work.Top)/Math.Max(1,work.Height-frame.Rect.Height)};
        SavePreferences();
    }
    private void Apply(nint handle,Rect target,DpiScale dpi){
        Width=Math.Max(1,target.Width/dpi.DpiScaleX);Height=Math.Max(1,target.Height/dpi.DpiScaleY);
        SetWindowPos(handle,0,(int)Math.Round(target.Left),(int)Math.Round(target.Top),(int)Math.Round(target.Width),(int)Math.Round(target.Height),0x14|0x200);
    }
    private nint OnDisplayChange(nint hwnd,int msg,nint wp,nint lp,ref bool handled){
        if(msg==0x007E || (msg==0x001A && wp==0x002F))QueuePlace(); // display mode or SPI_SETWORKAREA
        return 0;
    }
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){base.OnDpiChanged(oldDpi,newDpi);QueuePlace();}
    private readonly HashSet<ViewerWindow> fullscreenOwners=[];
    private bool restoreAfterFullscreen;
    internal void SuppressForFullscreen(ViewerWindow viewer,bool suppress){
        if(closed)return;
        if(suppress){
            if(fullscreenOwners.Add(viewer) && fullscreenOwners.Count==1){
                restoreAfterFullscreen=IsVisible;
                if(IsVisible)Hide();
            }
        }else if(fullscreenOwners.Remove(viewer) && fullscreenOwners.Count==0 && restoreAfterFullscreen){
            restoreAfterFullscreen=false;Show();
        }
    }
    public void ExpandChat(){
        if(closed || fullscreenOwners.Count!=0)return;
        ++activationRevision;
        if(trayIcon is not null)trayIcon.Visible=false;releaseInput?.Invoke();
        if(IsExpanded){Show();QueuePlace();Activate();MarkViewed();FocusComposer();return;}
        IsExpanded=true;CompactTab.Visibility=Visibility.Collapsed;DockContent.Visibility=Visibility.Visible;
        ExpandedBody.BeginAnimation(OpacityProperty,null);ExpandedBody.Opacity=1;ExpandedBody.Visibility=Visibility.Visible;
        PanelToggle.Content="\uE921";PanelToggle.SetResourceReference(ToolTipProperty,"Ui164");System.Windows.Automation.AutomationProperties.SetName(PanelToggle,"Thu chat về cạnh phải");
        QueuePlace();Show();Activate();MarkViewed();FocusComposer();SavePreferences();
    }
    private void FocusComposer()=>Dispatcher.BeginInvoke(new Action(()=>{if(closed||!IsExpanded||!IsActive)return;if(workspacePanel is not null)workspacePanel.FocusDraft();else EmbeddedChat.FocusDraft();}),DispatcherPriority.Input);
    public void CollapsePanel(){
        if(!IsExpanded || preferences.Pinned)return;
        CollapseToEdge();
    }
    private void CollapseToEdge(){
        if(closed)return;CancelHeaderGesture();IsExpanded=false;
        PanelToggle.Content="\uE710";PanelToggle.SetResourceReference(ToolTipProperty,"Ui165");System.Windows.Automation.AutomationProperties.SetName(PanelToggle,"Mở nhắn tin");
        CompactTab.Visibility=Visibility.Visible;DockContent.Visibility=Visibility.Collapsed;
        ExpandedBody.BeginAnimation(OpacityProperty,null);ExpandedBody.Visibility=Visibility.Collapsed;
        QueuePlace();
        SavePreferences(); // Never activate or restore the Viewer on collapse.
    }
    private void ResizePanel(object sender,System.Windows.Controls.Primitives.DragDeltaEventArgs e){
        if(!IsExpanded)return;
        expandedHeight=Math.Clamp(expandedHeight+e.VerticalChange,335,600);
        QueuePlace();
    }
    private void TogglePin(object sender,RoutedEventArgs e){preferences=preferences with{Pinned=!preferences.Pinned};UpdateTopmost();SavePreferences();}
    private void HideChatInTray(){
        if(closed)return;
        if(trayIcon is null){
            using var resource=Application.GetResourceStream(App.IconUri)!.Stream;
            trayImage=new System.Drawing.Icon(resource,16,16);
            trayIcon=new System.Windows.Forms.NotifyIcon{Icon=trayImage,Text="3TViewer – Mở chat"};
            trayIcon.MouseClick+=(_,e)=>{if(e.Button==System.Windows.Forms.MouseButtons.Left)Dispatcher.BeginInvoke(new Action(ExpandChat));};
        }
        trayIcon.Visible=true;
        CollapseToEdge();
        Hide();
    }
    private void CloseChat(object sender,RoutedEventArgs e)=>HideChatInTray();
    private void BeginHeaderDrag(){
        headerDrag.Cancel();dragged=false;if(closed||Mouse.LeftButton!=MouseButtonState.Pressed)return;
        var handle=new WindowInteropHelper(this).Handle;
        if(handle!=IntPtr.Zero&&GetCursorPos(out var pointer)&&GetWindowRect(handle,out var frame))headerDrag.Begin(pointer.Point,new Point(frame.Left,frame.Top),true,5*VisualTreeHelper.GetDpi(this).DpiScaleX);
    }
    private void MoveHeader(object sender,MouseEventArgs e){
        if(Mouse.LeftButton!=MouseButtonState.Pressed){CancelHeaderGesture();return;}
        if(closed||!GetCursorPos(out var pointer)||!headerDrag.TryMove(pointer.Point,Mouse.LeftButton==MouseButtonState.Pressed,out var position))return;
        if(!dragged)releaseInput?.Invoke();
        // Recheck after callbacks: queued MouseMove state is not current state.
        if(closed||Mouse.LeftButton!=MouseButtonState.Pressed){headerDrag.Cancel();return;}
        var handle=new WindowInteropHelper(this).Handle;var area=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>()};
        if(handle==IntPtr.Zero||!GetWindowRect(handle,out var frame)||!GetMonitorInfoW(MonitorFromPoint(pointer,2),ref area))return;
        var work=area.Work.Rect;dragged=true;saveDrag=true;
        var x=Math.Max(work.Left,work.Right-frame.Rect.Width);var y=Math.Clamp(position.Y,work.Top,Math.Max(work.Top,work.Bottom-frame.Rect.Height));
        // A non-modal move avoids DragMove's primary-button exception and the
        // release-capture/reentrancy window. Size and video HWND stay unchanged.
        SetWindowPos(handle,0,(int)Math.Round(x),(int)Math.Round(y),0,0,0x01|0x04|0x10);e.Handled=true;
    }
    private void CancelHeaderGesture(){headerDrag.Cancel();if(HeaderArea.IsMouseCaptured)HeaderArea.ReleaseMouseCapture();if(saveDrag){saveDrag=false;CapturePosition();}}
    private void DragHeader(object sender,MouseButtonEventArgs e){if(closed||Mouse.LeftButton!=MouseButtonState.Pressed||e.ChangedButton!=MouseButton.Left||e.OriginalSource is not System.Windows.Controls.Grid grid)return;BeginHeaderDrag();grid.CaptureMouse();}
    private void ReturnToVideo(){if(viewer is ViewerWindow video)video.RestoreFromDock();}
    private void TogglePanel(object sender,RoutedEventArgs e){if(dragged){dragged=false;return;}if(IsExpanded)CollapseToEdge();else ExpandChat();}
    private void OpenSession(object sender,RoutedEventArgs e){if(dragged){dragged=false;return;}if(viewer is not null){CollapsePanel();ReturnToVideo();}else ExpandChat();}
    private void OnClosing(object? sender,CancelEventArgs e){if(allowClose)return;e.Cancel=true;Dispatcher.BeginInvoke(new Action(CollapsePanel));}
    public void CloseFromEngine(){if(closed)return;ExpandedBody.BeginAnimation(OpacityProperty,null);allowClose=true;Close();}
}
