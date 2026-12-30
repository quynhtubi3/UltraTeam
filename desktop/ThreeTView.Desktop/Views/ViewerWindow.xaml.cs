using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
namespace ThreeTView.Desktop.Views;
public partial class ViewerWindow:Window {
    private readonly MainViewModel model;
    private readonly RemoteTextTracker textTracker=new();
    private readonly Dictionary<RemoteSession,NativeSurface> surfaces=new();
    private readonly Dictionary<RemoteSession,TaskCompletionSource<nint>> surfaceReady=new();
    private readonly Dictionary<RemoteSession,Button> tileHeaders=new();
    private readonly Dictionary<RemoteSession,Border> paneFrames=new();
    private readonly List<RemoteSession> tileOrder=[];
    private readonly Dictionary<Key,RemoteSession> pendingShortcut=new();
    private readonly Dictionary<RemoteSession,StackPanel> paneActions=new();
    private RemoteSession? maximized;
    private bool selectingTile;
    private readonly HashSet<RemoteSession> splitPanes=new();
    public ObservableCollection<RemoteSession> MinimizedPanes {get;}=[];
    private readonly DispatcherTimer toastTimer=new(){Interval=TimeSpan.FromSeconds(3)};
    public ICommand AddTabCommand {get;}
    public ICommand CloseTabCommand {get;}
    public ObservableCollection<RemoteSession> WindowSessions {get;}=[];
    public static readonly DependencyProperty DisplayedSessionProperty=DependencyProperty.Register(nameof(DisplayedSession),typeof(RemoteSession),typeof(ViewerWindow),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,(d,e)=>{var window=(ViewerWindow)d;if(window.model is not null)window.UpdateSelectedSession();}));
    public RemoteSession? DisplayedSession {get=>(RemoteSession?)GetValue(DisplayedSessionProperty);set=>SetValue(DisplayedSessionProperty,value);}

    private RemoteSession? selectedSession;
    private bool allowClose,fullscreen,closing,retired;
    private InjectedInputFilter? inputFilter;
    private SharingWindow? sessionDock;
    private readonly Func<ViewerWindow,SharingWindow>? dockFactory;
    private System.Windows.Interop.HwndSource? monitorSource;
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code,uint mapType);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window,uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);
    private const uint MapVkToChar=2;
    private const int WmGetMinMaxInfo=0x0024;
    [StructLayout(LayoutKind.Sequential)] private struct MonitorRect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo{public uint Size;public MonitorRect Monitor,Work;public uint Flags;}
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxPoint{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo{public MinMaxPoint Reserved,MaxSize,MaxPosition,MinTrackSize,MaxTrackSize;}
    private WindowState restoreState=WindowState.Normal;

    public ViewerWindow(MainViewModel model,Func<ViewerWindow,SharingWindow>? dockFactory=null){
        InitializeComponent();
        SourceInitialized+=(_,_)=>{
            var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var area=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>()};
            if(!GetMonitorInfoW(MonitorFromWindow(handle,2),ref area))return;
            var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(this);
            Width=Math.Min(Width,(area.Work.Right-area.Work.Left)/dpi.DpiScaleX);
            Height=Math.Min(Height,(area.Work.Bottom-area.Work.Top)/dpi.DpiScaleY);
        };
        this.model=model;this.dockFactory=dockFactory;DataContext=model;Focusable=true;
#if SUPPORT_SDK
        AddTabButton.Visibility=Visibility.Collapsed;
#endif
        Closing+=OnClosing;Closed+=OnClosed;
        PreviewMouseDown+=(_,_)=>CancelPaste();
        PreviewKeyDown+=(_,e)=>OnKey(e,true);PreviewKeyUp+=(_,e)=>OnKey(e,false);
        PreviewTextInput+=OnPreviewTextInput;
        PreviewGotKeyboardFocus+=(_,e)=>{if(LocalTextInput(e))SetInputActive(false);};
        Activated+=(_,_)=>{sessionDock?.AttachViewer(this);if(selectedSession!=null)sessionDock?.SelectChat(selectedSession);SetInputActive(true);};
        Deactivated+=(_,_)=>{pendingShortcut.Clear();SetInputActive(false);};
        StateChanged+=(_,_)=>{
            if(WindowState!=WindowState.Minimized){restoreState=WindowState;SyncAfterLayout();}
            SetInputActive(IsActive && WindowState!=WindowState.Minimized);
            UpdateCaptionGlyphs();
        };
        model.PropertyChanged+=ModelPropertyChanged;
        SourceInitialized+=(_,_)=>{UpdateInputFilter();AttachMonitorBounds();};
        Loaded+=OnLoaded;
        AddTabCommand=new ActionCommand(OpenAddSession);
        CloseTabCommand=new ParameterCommand(parameter=>{if(parameter is RemoteSession session)session.Disconnect.Execute(null);});
        toastTimer.Tick+=(_,_)=>{toastTimer.Stop();ToolbarToast.Visibility=Visibility.Collapsed;};
        SessionTabs.PreviewMouseRightButtonDown+=OpenSplitMenu;
        SessionTabs.SelectionChanged+=(_,_)=>{if(SessionTabs.SelectedItem is { } item)SessionTabs.ScrollIntoView(item);};
        DpiChanged+=(_,_)=>SyncAfterLayout();
        SurfaceHost.Background=Brushes.Transparent;
        DirectFiles.BindDrop(SurfaceHost,ResolveDrop);
        DirectFiles.BindDrop(SessionTabs,point=>{
            if(TabAtDropPoint(point) is not {} peer || !peer.CanControl || !peer.Presenting || peer.IsClosed || peer.IsEnded)return null;
            return paths=>QueueDrop(peer,paths,true);
        });
        SurfaceHost.SizeChanged+=(_,_)=>{UpdateSurfaceVisibility();SyncAfterLayout();};
        UpdateSelectedSession();
        SetInputActive(false);
    }

    public Task<nint> AddSessionAsync(RemoteSession session)=>AddSessionAsync(session,null);
    internal Task<nint> AddSessionAsync(RemoteSession session,NativeSurface? prepared){
        Dispatcher.VerifyAccess();
        if(retired || closing)throw new InvalidOperationException("Cửa sổ xem đang đóng.");
        if(surfaceReady.TryGetValue(session,out var existing))return existing.Task;
        if(surfaces.Count>=12)throw new InvalidOperationException("Tối đa 12 máy trong một cửa sổ xem.");
        // Each worker keeps the same parent HWND across layout and visibility changes.
        var surface=prepared??new NativeSurface();
        surface.Visibility=Visibility.Hidden;
        surface.FilesDropped+=paths=>QueueDrop(session,paths);
        surface.SetWaiting(session.Status);
        var ready=new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
        surfaces.Add(session,surface);surfaceReady.Add(session,ready);
        var header=new Button{Tag=session,Style=(Style)FindResource("TileHeader"),HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(3,3,3,0)};
        System.Windows.Automation.AutomationProperties.SetAutomationId(header,"SelectRemoteTile");
        System.Windows.Automation.AutomationProperties.SetName(header,"Chọn máy "+session.DisplayTitle);
        header.Click+=SelectTile;tileHeaders.Add(session,header);
        session.ActivationRequested+=ActivateTile;session.PropertyChanged+=TileChanged;
        surface.Loaded+=SurfaceLoaded;
        var frame=new Border{CornerRadius=new CornerRadius(10),IsHitTestVisible=false,Tag=session};
        paneFrames.Add(session,frame);
        SurfaceHost.Children.Add(frame);
        SurfaceHost.Children.Add(surface);
        SurfaceHost.Children.Add(header);
        var actions=new StackPanel{Orientation=Orientation.Horizontal};
        paneActions.Add(session,actions);
        AddPaneButton(actions,"\uE921","Thu nhỏ",()=>MinimizePane(session));
        AddPaneButton(actions,"\uE922","Phóng to / khôi phục",()=>TogglePane(session));
        AddPaneButton(actions,"\uE8BB","Ngắt kết nối máy này",()=>session.Disconnect.Execute(null),"CaptionCloseButton");
        var swap=new Button{Height=double.NaN,VerticalAlignment=VerticalAlignment.Stretch,Opacity=1,Content="\uE8AB",Command=session.InviteRoleChange,ToolTip=UiLanguage.Text("Đổi quyền điều khiển"),
            Style=(Style)FindResource("CaptionButton")};
        System.Windows.Automation.AutomationProperties.SetAutomationId(swap,"SwapSessionRoles");
        System.Windows.Automation.AutomationProperties.SetName(swap,"Đổi vai với máy "+session.DisplayTitle);
        actions.Children.Insert(0,swap);
        SurfaceHost.Children.Add(actions);
        tileOrder.Add(session);
        session.CloseShortcutSlot=Enumerable.Range(1,12).First(slot=>WindowSessions.All(s=>s.CloseShortcutSlot!=slot));
        WindowSessions.Add(session);
        if(selectedSession is null||ReferenceEquals(model.SelectedSession,session))DisplayedSession=session;
        Title=WindowSessions.Count==1?"3TViewer — "+session.DisplayTitle:UiLanguage.Text("3TViewer — Màn hình từ xa");
        UpdateSurfaceVisibility();
        if(IsActive)SetInputActive(true);
        if(surface.HandleValue!=0){surface.Loaded-=SurfaceLoaded;ready.TrySetResult(surface.HandleValue);}
        return ready.Task;
    }
    private void SurfaceLoaded(object sender,RoutedEventArgs e){
        if(sender is not NativeSurface surface)return;
        surface.Loaded-=SurfaceLoaded;
        foreach(var entry in surfaces){
            if(!ReferenceEquals(entry.Value,surface))continue;
            surface.SetNativeVisible(surface.Visibility==Visibility.Visible);
            if(surface.HandleValue!=0)surfaceReady[entry.Key].TrySetResult(surface.HandleValue);
            else surfaceReady[entry.Key].TrySetException(new InvalidOperationException("Không tạo được vùng hiển thị native."));
            break;
        }
    }
    // Called by CloseViewer only AFTER this session has awaited native shutdown;
    // selection/collection changes must never destroy a live engine's parent HWND.
    public void RemoveSession(RemoteSession session){
        Dispatcher.VerifyAccess();
        if(!surfaces.Remove(session,out var surface))return;
        session.ActivationRequested-=ActivateTile;session.PropertyChanged-=TileChanged;tileOrder.Remove(session);splitPanes.Remove(session);
        if(tileHeaders.Remove(session,out var header)){header.Click-=SelectTile;header.Tag=null;SurfaceHost.Children.Remove(header);}
        surface.Loaded-=SurfaceLoaded;
        if(surfaceReady.Remove(session,out var ready))ready.TrySetCanceled();
        SurfaceHost.Children.Remove(surface);
        surface.Dispose();
        if(paneFrames.Remove(session,out var frame))SurfaceHost.Children.Remove(frame);
        if(paneActions.Remove(session,out var actions))SurfaceHost.Children.Remove(actions);
        if(maximized==session)maximized=null;
        MinimizedPanes.Remove(session);WindowSessions.Remove(session);
        if(selectedSession is null||ReferenceEquals(selectedSession,session))DisplayedSession=WindowSessions.LastOrDefault(s=>!s.PaneMinimized);
        Title=WindowSessions.Count==1?"3TViewer — "+WindowSessions[0].DisplayTitle:UiLanguage.Text("3TViewer — Màn hình từ xa");
        UpdateSurfaceVisibility();
    }
    private void AddPaneButton(Panel panel,object icon,string label,Action click,string style="CaptionButton"){
        var button=new Button{Content=icon,Style=(Style)FindResource(style),VerticalAlignment=VerticalAlignment.Stretch,Height=double.NaN,ToolTip=UiLanguage.Text(label)};
        if(style=="CaptionCloseButton")button.Tag=new CornerRadius(0,7,0,0);
        System.Windows.Automation.AutomationProperties.SetName(button,label);
        button.Click+=(_,_)=>click();panel.Children.Add(button);
    }
    private void MinimizePane(RemoteSession session){
        if(selectedSession==session)SetInputActive(false);
        if(maximized==session)maximized=null;
        session.PaneMinimized=true;
        if(!MinimizedPanes.Contains(session))MinimizedPanes.Add(session);
        if(selectedSession==session){
            var next=splitPanes.FirstOrDefault(s=>!s.PaneMinimized);
            selectingTile=next!=null;
            try{DisplayedSession=next??tileOrder.FirstOrDefault(s=>!s.PaneMinimized);}
            finally{selectingTile=false;}
        }
        UpdateSurfaceVisibility();
    }
    private void TogglePane(RemoteSession session){
        DisplayedSession=session;
        maximized=session;
        UpdateSurfaceVisibility();
    }
    private void RestorePane(object sender,RoutedEventArgs e){
        if(sender is Button{DataContext:RemoteSession session})DisplayedSession=session;
    }
    internal void RevealRoleSwap(RemoteSession session){
        if(retired || closing || !WindowSessions.Contains(session))return;
        DisplayedSession=session;
        if(WindowState==WindowState.Minimized)RestoreFromDock();
        if(!IsVisible)Show();
        // Raise this viewer once without leaving it always on top or routing input to a background session.
        var pinned=Topmost;
        try{Topmost=true;Activate();}
        finally{Topmost=pinned;}
        if(IsActive)Keyboard.Focus(SurfaceHost);
    }
    private bool syncPending, aligningVideo;
    // Commit the new WPF geometry before the next tab can expose a native HWND.
    // Keep the deferred pass for later DPI, window chrome and layout notifications.
    private void AlignVideoNow(){
        if(aligningVideo || retired || closing || !IsLoaded || !IsVisible || WindowState==WindowState.Minimized)return;
        aligningVideo=true;
        try{
            UpdateLayout();
            foreach(var surface in surfaces.Values)surface.SyncToLayout();
        }finally{aligningVideo=false;}
    }
    private void SyncAfterLayout(){
        if(syncPending || retired || closing || !IsLoaded)return;
        syncPending=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            syncPending=false;
            AlignVideoNow();
        }));
    }
    private void UpdateSurfaceVisibility(){
        if(SurfaceHost is null)return;
        var visible=fullscreen && selectedSession is {} selected && tileOrder.Contains(selected)?new[]{selected}:tileOrder.Where(s=>!s.PaneMinimized&&(maximized==s||(maximized==null&&splitPanes.Contains(s)))).ToArray();
        bool single=visible.Length==1;
        var only=single?visible[0]:null;
        SingleRoleSwap.Command=only?.InviteRoleChange;
        SingleRoleSwap.SetResourceReference(ToolTipProperty,"Ui123");
        ToolTipService.SetShowOnDisabled(SingleRoleSwap,true);
        SingleRoleSwap.Visibility=only!=null?Visibility.Visible:Visibility.Collapsed;
        foreach(var session in tileOrder){
            bool show=Array.IndexOf(visible,session)>=0;
            session.PaneVisible=show;
            var visibility=show?Visibility.Visible:Visibility.Hidden;
            var surface=surfaces[session];
            if(surface.Visibility!=visibility){
                surface.Visibility=visibility;
                if(!show)surface.SetNativeVisible(false);
                SyncAfterLayout();
            }
            paneFrames[session].Visibility=fullscreen?Visibility.Hidden:visibility;
            tileHeaders[session].Visibility=paneActions[session].Visibility=single?Visibility.Collapsed:visibility;
        }
        int count=visible.Length;
        if(count==0)return;
        double width=SurfaceHost.ActualWidth,height=SurfaceHost.ActualHeight;
        if(width<=0||height<=0)return;
        // Each row receives a fraction of the height proportional to its pane count.
        // Consequently even an incomplete row fills the viewport at the same area per pane.
        int rows=Math.Clamp((int)Math.Round(Math.Sqrt(count*height/width)),1,count);
        for(int row=0,index=0;row<rows;row++){
            int columns=count/rows+(row<count%rows?1:0);
            double cellWidth=width/columns,cellHeight=height*columns/count,y=height*index/count;
            for(int col=0;col<columns;col++,index++){
                var session=visible[index];
                surfaces[session].SetRounded(!single);
                if(single){
                    Place(paneFrames[session],0,0,cellWidth,cellHeight);
                    Place(surfaces[session],0,0,cellWidth,cellHeight);
                    continue;
                }
                double x=col*cellWidth,bar=Math.Min(34,cellHeight/2);
                double buttonWidth=Math.Min(32,Math.Max(1,(cellWidth-12)/4));
                var actions=paneActions[session];
                var swap=(Button)actions.Children[0];
                swap.Visibility=Visibility.Visible;
                swap.SetResourceReference(ToolTipProperty,"Ui123");
                ToolTipService.SetShowOnDisabled(swap,true);
                var zoom=(Button)actions.Children[2];
                zoom.Content=maximized==session?"\uE923":"\uE922";
                zoom.SetResourceReference(ToolTipProperty,maximized==session?"Ui166":"Ui167");
                System.Windows.Automation.AutomationProperties.SetName(zoom,(string)zoom.ToolTip);
                foreach(var button in actions.Children.OfType<Button>())button.Width=buttonWidth;
                Place(paneFrames[session],x+4,y+4,cellWidth-8,cellHeight-8);
                Place(tileHeaders[session],x+8,y+6,cellWidth-16,bar-3);
                var actionsWidth=(swap.Visibility==Visibility.Visible?4:3)*buttonWidth;
                tileHeaders[session].Padding=new Thickness(10,0,actionsWidth+6,0);
                const double actionInset=5;
                Place(actions,x+cellWidth-4-actionInset-actionsWidth,y+4+actionInset,actionsWidth,bar-2*actionInset);
                Place(surfaces[session],x+8,y+bar+4,cellWidth-16,cellHeight-bar-12);
                UpdateTileHeader(session);
            }
        }
    }
    private static void Place(FrameworkElement element,double x,double y,double width,double height){
        element.HorizontalAlignment=HorizontalAlignment.Left;element.VerticalAlignment=VerticalAlignment.Top;
        element.Width=Math.Max(1,width);element.Height=Math.Max(1,height);
        element.Margin=new Thickness(Math.Max(0,x),Math.Max(0,y),0,0);
        Grid.SetRow(element,0);Grid.SetColumn(element,0);Grid.SetRowSpan(element,1);Grid.SetColumnSpan(element,1);
    }
    private void OpenSplitMenu(object sender,MouseButtonEventArgs e){
        if(e.OriginalSource is not DependencyObject d || ItemsControl.ContainerFromElement(SessionTabs,d) is not ListBoxItem {DataContext:RemoteSession other} tab || DisplayedSession is not {} current)return;
        var menu=TabMenu(current,other);
        menu.PlacementTarget=tab;
        menu.Placement=PlacementMode.MousePoint;
        e.Handled=true;menu.IsOpen=true;
    }
    internal ContextMenu TabMenu(RemoteSession current,RemoteSession other){
        var menu=new ContextMenu{Template=(ControlTemplate)FindResource("SplitMenuTemplate")};
        menu.SetResourceReference(ForegroundProperty,"Ink");
        var split=TabAction("\uE89F",UiLanguage.Text("Chia màn hình"));
        var partner=other!=current?current:tileOrder.LastOrDefault(s=>s!=other&&!s.IsClosed&&!s.IsEnded);
        split.IsEnabled=partner!=null&&!other.IsEnded&&!other.IsClosed;
        if(!split.IsEnabled)split.Opacity=.55;
        split.Click+=(_,_)=>{if(partner!=null)SplitWith(partner,other);};
        menu.Items.Add(split);
        AddDisplays(menu,other);
        return menu;
    }
    private MenuItem TabAction(string glyph,string label,bool selected=false){
        var row=new DockPanel{MinWidth=158,LastChildFill=true};
        var icon=new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Text=glyph,FontSize=15,Width=26,VerticalAlignment=VerticalAlignment.Center};
        icon.SetResourceReference(ForegroundProperty,"Ink");
        if(glyph=="\uE89F"){
            var panes=new System.Windows.Shapes.Path{Data=Geometry.Parse("M1,1 H15 V13 H1 Z M8,1 V13"),
                StrokeThickness=1.4,StrokeLineJoin=PenLineJoin.Round,Width=26,Height=15,VerticalAlignment=VerticalAlignment.Center};
            panes.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Ink");
            row.Children.Add(panes);
        }else row.Children.Add(icon);
        if(selected){
            var check=new TextBlock{Text="\uE73E",FontFamily=icon.FontFamily,Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            check.SetResourceReference(ForegroundProperty,"Ink");
            DockPanel.SetDock(check,Dock.Right);row.Children.Add(check);
        }
        row.Children.Add(new TextBlock{Text=label,FontSize=13,VerticalAlignment=VerticalAlignment.Center});
        var item=new MenuItem{Header=row,Template=(ControlTemplate)FindResource("SplitMenuItemTemplate")};
        item.SetResourceReference(ForegroundProperty,"Ink");
        System.Windows.Automation.AutomationProperties.SetName(item,label);
        return item;
    }
    internal void SplitWith(RemoteSession current,RemoteSession other){
            if(!tileOrder.Contains(current)||!tileOrder.Contains(other))return;
            if(maximized!=null)splitPanes.Clear();
            splitPanes.Add(current);splitPanes.Add(other);
            other.PaneMinimized=false;MinimizedPanes.Remove(other);
            maximized=null;UpdateSurfaceVisibility();
    }
    private void UpdateTileHeader(RemoteSession session){
        if(!tileHeaders.TryGetValue(session,out var header))return;
        System.Windows.Automation.AutomationProperties.SetName(header,"Chọn máy "+session.DisplayTitle);
        bool selected=ReferenceEquals(session,selectedSession);
        var frame=paneFrames[session];
        frame.BorderThickness=new Thickness(selected?2:1);
        frame.SetResourceReference(Border.BorderBrushProperty,selected?"Accent":"Line");
        frame.SetResourceReference(Border.BackgroundProperty,selected?"PanelAlt":"Panel");
        header.Content=session.DisplayTitle;
        header.SetResourceReference(Control.BorderBrushProperty,selected?"Accent":"Line");
        header.Background=Brushes.Transparent;
        header.SetResourceReference(Control.ForegroundProperty,"Ink");header.BorderThickness=new Thickness(0);
    }
    private void TileChanged(object? sender,PropertyChangedEventArgs e){
        if(retired||sender is not RemoteSession session)return;

        if(e.PropertyName is nameof(RemoteSession.RoleInviteAvailable) or nameof(RemoteSession.CanControl))UpdateSurfaceVisibility();
        if(e.PropertyName is nameof(RemoteSession.Status) or nameof(RemoteSession.Presenting) or nameof(RemoteSession.LinkState) or nameof(RemoteSession.IsEnded)){
            if(surfaces.TryGetValue(session,out var surface))
            {
                bool offline=session.IsEnded || session.LinkState==RemoteLinkState.Offline;
                surface.SetWaiting(session.Presenting && !offline ? null : session.Status,!offline);
            }
        }
        if(e.PropertyName==nameof(RemoteSession.HasInputFocus)){if(session==selectedSession && !session.HasInputFocus)CancelPaste();UpdateTileHeader(session);}
        if(e.PropertyName is nameof(RemoteSession.CanControl) or nameof(RemoteSession.Status) or nameof(RemoteSession.DisplayTitle)){UpdateTileHeader(session);Title=WindowSessions.Count==1?"3TViewer — "+session.DisplayTitle:UiLanguage.Text("3TViewer — Màn hình từ xa");}
    }
    private void SelectTile(object sender,RoutedEventArgs e){if(sender is Button{Tag:RemoteSession session})ActivateTile(session);}
    private void ActivateTile(RemoteSession session){
        if(retired||closing||session.IsClosed||!model.Sessions.Contains(session)||!surfaces.TryGetValue(session,out var surface)||surface.Visibility!=Visibility.Visible)return;
        // A cross-process native child can own Win32 focus before WPF has
        // delivered Activated. Accept a click only for our foreground root;
        // delayed requests from a background window still cannot steal input.
        var root=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var foreground=GetForegroundWindow();
        if(!IsActive){
            if(root==IntPtr.Zero||(foreground!=root&&GetAncestor(foreground,2)!=root))return;
            Activate();
        }
        // Native consumes the activation click. The existing bounded owner
        // router fences the previous session OFF before ACK-enabling this one.
        // Window.Focus can restore the last toolbar/tab focus instead of moving
        // it. Use a dedicated non-text target inside the video content.
        selectingTile=true;
        try{DisplayedSession=session;}finally{selectingTile=false;}
        Keyboard.Focus(SurfaceHost);SetInputActive(IsActive);
    }
    internal void BindSessionDock(SharingWindow? dock){
        if(ReferenceEquals(sessionDock,dock))return;
        sessionDock?.SuppressForFullscreen(this,false);
        sessionDock=dock;
        if(IsActive&&selectedSession!=null)dock?.SelectChat(selectedSession);
        if(fullscreen)dock?.SuppressForFullscreen(this,true);
    }
    internal static (int X,int Y,int Width,int Height) FitViewer(int x,int y,int width,int height,double scaleX,double scaleY){
        int w=Math.Min(width,(int)Math.Round(1180*scaleX));
        int h=Math.Min(height,(int)Math.Round(780*scaleY));
        return (x+(width-w)/2,y+(height-h)/2,w,h);
    }
    private void OnLoaded(object sender,RoutedEventArgs e){
        // WPF can center using the original size before the monitor DPI is known.
        var hwnd=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var info=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>()};
        if(WindowState==WindowState.Normal&&!fullscreen&&GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref info)){
            var work=info.Work;
            var dpi=VisualTreeHelper.GetDpi(this);
            var box=FitViewer(work.Left,work.Top,work.Right-work.Left,work.Bottom-work.Top,dpi.DpiScaleX,dpi.DpiScaleY);
            SetWindowPos(hwnd,0,box.X,box.Y,box.Width,box.Height,0x0014);
        }
        UpdateTabStripLimit();
        if(retired)return;
        if(sessionDock is null && (dockFactory is null || WindowSessions.Any(s=>!s.IsClosed && !s.IsEnded))){
            var dock=dockFactory?.Invoke(this)??new SharingWindow(selectedSession,this,()=>{
            CancelPaste();textTracker.Clear();selectedSession?.ReleaseInput();
            });
            BindSessionDock(dock);
            if(dockFactory is null)dock.Show();
        }
        Activate();Keyboard.Focus(SurfaceHost);SetInputActive(IsActive);
    }
    public void OpenSessionPanel(){if(selectedSession is not null)sessionDock?.SelectChat(selectedSession);sessionDock?.ExpandChat();}
    public void CollapseSessionPanel()=>sessionDock?.CollapsePanel();
    public void RestoreFromDock(){
        if(retired)return;
        WindowState=fullscreen?WindowState.Normal:restoreState;
        if(fullscreen)CoverMonitor();
        sessionDock?.CollapsePanel();Activate();Keyboard.Focus(SurfaceHost);SetInputActive(IsActive);
    }
    private void OpenAddSession(){
        if(retired || model.AddRemoteSession is not { } showMainWindow)return;
        SetInputActive(false);
        OptionsMenu.IsOpen=false;
        model.PendingViewerWindow=this;
        showMainWindow();
    }
    private void AttachMonitorBounds(){
        var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        monitorSource=System.Windows.Interop.HwndSource.FromHwnd(handle);
        monitorSource?.AddHook(MonitorBoundsHook);
    }
    // Borderless windows maximize over the taskbar unless WM_GETMINMAXINFO
    // reports the monitor work area; F11 instead uses the whole monitor.
    // WM_GETMINMAXINFO uses physical pixels on the current monitor.
    internal static (int Width,int Height) MinimumTrack(int width,int height,double dpiX,double dpiY,int panes){
        var (w,h)=panes switch { >=3 => (1080,640), 2 => (960,540), _ => (800,480) };
        return (Math.Min((int)Math.Round(w*dpiX),(int)(width*0.90)),
                Math.Min((int)Math.Round(h*dpiY),(int)(height*0.90)));
    }
    private nint MonitorBoundsHook(nint hwnd,int message,nint wParam,nint lParam,ref bool handled){
        if(message!=WmGetMinMaxInfo)return 0;
        var monitor=MonitorFromWindow(hwnd,2);
        if(monitor==0)return 0;
        var area=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfoW(monitor,ref area))return 0;
        var bounds=fullscreen?area.Monitor:area.Work;
        var info=Marshal.PtrToStructure<MinMaxInfo>(lParam);
        info.MaxPosition.X=bounds.Left-area.Monitor.Left;info.MaxPosition.Y=bounds.Top-area.Monitor.Top;
        info.MaxSize.X=bounds.Right-bounds.Left;info.MaxSize.Y=bounds.Bottom-bounds.Top;
        if(!fullscreen){
            var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(this);
            var minimum=MinimumTrack(info.MaxSize.X,info.MaxSize.Y,dpi.DpiScaleX,dpi.DpiScaleY,
                tileOrder.Count(s=>s.PaneVisible));
            info.MinTrackSize.X=minimum.Width;
            info.MinTrackSize.Y=minimum.Height;
        }
        info.MaxTrackSize.X=area.Monitor.Right-area.Monitor.Left;info.MaxTrackSize.Y=area.Monitor.Bottom-area.Monitor.Top;
        Marshal.StructureToPtr(info,lParam,false);handled=true;return 0;
    }
    private void MinimizeToDock(object sender,RoutedEventArgs e){
        CloseMenus(sender,e);SetInputActive(false);WindowState=WindowState.Minimized;sessionDock?.CollapsePanel();
    }
    private void OptionsOpened(object sender,EventArgs e){
        SetInputActive(false);
    }
    private void AddDisplays(ContextMenu menu,RemoteSession target){
        if(target is not {CanControl:true,Presenting:true,IsEnded:false,IsClosed:false,Displays:{Count:>1} list})return;
        var line=new Separator{Template=(ControlTemplate)FindResource("TabDivider")};
        line.SetResourceReference(BackgroundProperty,"Line");
        menu.Items.Add(line);
        for(int i=0;i<list.Count;i++){
            int index=i;
            var button=TabAction("\uE7F4",string.Format(UiLanguage.Text("Màn hình {0}"),i+1),i==list.Current);
            button.IsEnabled=list.Allows(i);
            // MenuItem.Click is deferred by WPF. Check the input source while
            // the original mouse or keyboard message is still being dispatched.
            button.PreviewMouseLeftButtonUp+=(_,e)=>{
                if(button.IsMouseOver)ChooseDisplay(e);
            };
            button.PreviewKeyDown+=(_,e)=>{
                if(!e.IsRepeat && e.Key is Key.Enter or Key.Space)ChooseDisplay(e);
            };
            async void ChooseDisplay(RoutedEventArgs e){
                e.Handled=true;
                if(!menu.IsOpen || !button.IsEnabled || !LocalConsentInput.IsLocalGesture())return;
                menu.IsOpen=false;
                if(!tileOrder.Contains(target)||!ReferenceEquals(target.Displays,list)){
                    if(!closing)ViewerDialog.Show(this,"Phiên đã thay đổi. Hãy chọn lại màn hình.","3TViewer");
                    return;
                }
                DisplayedSession=target;
                if(target.Chat.Files is {} files && (files.QueuedCount>0 || files.Transfers.Any(t=>t.Active || t.AwaitingAccept))){
                    ViewerDialog.Show(this,"Hãy hoàn tất hoặc hủy các tệp đang gửi và nhận trước khi đổi màn hình.","3TViewer");
                    return;
                }
                if(!await target.SelectDisplayAsync(list,index) && !closing)
                    ViewerDialog.Show(this,"Phiên đã thay đổi. Hãy chọn lại màn hình.","3TViewer");
            }
            menu.Items.Add(button);
        }
    }
    private void OptionsClosed(object sender,EventArgs e)=>SetInputActive(IsActive);
    private void CloseMenus(object sender,RoutedEventArgs e)=>OptionsMenu.IsOpen=false;
    private void TabStripSizeChanged(object sender,SizeChangedEventArgs e)=>UpdateTabStripLimit();
    private void UpdateTabStripLimit(){
        if(SessionTabs is null||TabStripHost is null||TabStripHost.ActualWidth<=0)return;
        var reserved=OptionsButton.Width+OptionsButton.Margin.Left+OptionsButton.Margin.Right+AddTabButton.Width+AddTabButton.Margin.Left+AddTabButton.Margin.Right
            +CaptionButtons.ActualWidth+CaptionButtons.Margin.Left+CaptionButtons.Margin.Right
            +TabStripHost.Padding.Left+TabStripHost.Padding.Right;
        SessionTabs.MaxWidth=Math.Max(80,TabStripHost.ActualWidth-reserved);
    }
    private void CaptionMinimizeClick(object sender,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
    private void CaptionMaximizeClick(object sender,RoutedEventArgs e){
        if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);
    }
    private void CaptionCloseClick(object sender,RoutedEventArgs e)=>Close();
    private void UpdateCaptionGlyphs(){
        bool maximized=WindowState==WindowState.Maximized;
        CaptionMaximize.Content=maximized?"\uE923":"\uE922";
        string caption=maximized?"Khôi phục cửa sổ":"Phóng to cửa sổ";
        CaptionMaximize.SetResourceReference(ToolTipProperty,maximized?"Ui180":"Ui181");
        System.Windows.Automation.AutomationProperties.SetName(CaptionMaximize,caption);
    }
    // Chrome-style title bar: dragging starts on the empty part of the tab strip only.
    private void TabStripMouseDown(object sender,MouseButtonEventArgs e){
        if(e.OriginalSource is not DependencyObject source)return;
        if(FindAncestor<ButtonBase>(source) is not null||FindAncestor<ListBoxItem>(source) is not null||FindAncestor<ScrollViewer>(source) is not null)return;
        if(e.ClickCount==2){
            if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);
            return;
        }
        if(WindowState!=WindowState.Normal)return;
        try{DragMove();}catch(InvalidOperationException){}
    }
    private static T? FindAncestor<T>(DependencyObject? node) where T:DependencyObject{
        while(node is not null&&node is not T)node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
        return node as T;
    }
    // Chrome scrolls the tab strip with a plain vertical wheel instead of
    // showing a scrollbar inside the slim strip.
    private void SessionTabsWheel(object sender,MouseWheelEventArgs e){
        var scroll=FindScrollViewer(SessionTabs);
        if(scroll is null||scroll.ScrollableWidth<=0)return;
        scroll.ScrollToHorizontalOffset(Math.Clamp(scroll.HorizontalOffset-e.Delta,0,scroll.ScrollableWidth));
        e.Handled=true;
    }
    private static ScrollViewer? FindScrollViewer(DependencyObject node){
        if(node is ScrollViewer viewer)return viewer;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){
            if(FindScrollViewer(VisualTreeHelper.GetChild(node,i)) is { } found)return found;
        }
        return null;
    }
    private void OpenScreenshotFolder(object sender,RoutedEventArgs e){
        try{
            var folder=Directory.CreateDirectory(ScreenCapture.ScreenshotFolder);
            Process.Start(new ProcessStartInfo(folder.FullName){UseShellExecute=true});
            CloseMenus(sender,e);
        }catch(Exception error) when(error is Win32Exception or IOException or UnauthorizedAccessException){
            ShowToast("Không mở được thư mục ảnh");
        }
    }
    private void TakeScreenshot(object sender,RoutedEventArgs e){
        CapturePulse.BeginAnimation(OpacityProperty,null);
        ShutterFlash.BeginAnimation(OpacityProperty,null);
        try{
            if(DisplayedSession is not { } session||!surfaces.TryGetValue(session,out var surface)||surface.HandleValue==0){ShowToast("Chưa có hình để chụp");return;}
            toastTimer.Stop();
            ToolbarToast.Visibility=Visibility.Collapsed;
            ScreenCapture.Save(surface.HandleValue);
            ShowCaptureFeedback();
        }catch(Exception error) when(error is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException){ShowToast("Không chụp được màn hình");}
    }
    internal void ShowCaptureFeedback(){
        var fade=SystemParameters.ClientAreaAnimation;
        CapturePulse.BeginAnimation(OpacityProperty,
            new DoubleAnimation(1,fade?0:1,TimeSpan.FromMilliseconds(620)){
                AccelerationRatio=0.8,FillBehavior=FillBehavior.Stop});
        if(fade)
            ShutterFlash.BeginAnimation(OpacityProperty,
                new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(240)){
                    AccelerationRatio=0.6,FillBehavior=FillBehavior.Stop});
    }
    private void ShowToast(string text){ToolbarToast.Text=text;ToolbarToast.Visibility=Visibility.Visible;toastTimer.Stop();toastTimer.Start();}
    private void ModelPropertyChanged(object? sender,PropertyChangedEventArgs e){
        if(retired)return;
        if((string.IsNullOrEmpty(e.PropertyName)||e.PropertyName==nameof(MainViewModel.SelectedSession))&&model.SelectedSession is { } next&&WindowSessions.Contains(next))DisplayedSession=next;
    }
    private void UpdateSelectedSession(){
        var next=DisplayedSession;if(next is not null&&!WindowSessions.Contains(next))return;
        if(!ReferenceEquals(selectedSession,next)){
            if(next!=null){
                if(!selectingTile){
                    if(maximized!=null || splitPanes.Count(p=>!p.PaneMinimized)<2)maximized=next;
                    else splitPanes.Add(next);
                }
                next.PaneMinimized=false;MinimizedPanes.Remove(next);
            }
            CancelPaste();textTracker.Clear();
            if(selectedSession is not null)selectedSession.PropertyChanged-=SessionPropertyChanged;
            selectedSession?.SelectPlayback(false);
            selectedSession=next;
            next?.SelectPlayback(true);
            if(next!=null&&IsActive)sessionDock?.SelectChat(next);
            if(selectedSession is not null)selectedSession.PropertyChanged+=SessionPropertyChanged;
        }
        // Never fall back to the main model: its chat belongs to the local Host.
        if(sessionDock is not null&&dockFactory is null)sessionDock.DataContext=selectedSession;
        UpdateSurfaceVisibility();
        if(syncPending)AlignVideoNow();
        UpdateInputFilter();if(IsActive)SetInputActive(true);
    }
    private void SessionPropertyChanged(object? sender,PropertyChangedEventArgs e){
        if(retired || !ReferenceEquals(sender,selectedSession))return;
        if(string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(RemoteSession.CanControl) or nameof(RemoteSession.CanTypeText)){
            CancelPaste();textTracker.Clear();UpdateInputFilter();
            if(selectedSession?.CanControl!=true)selectedSession?.ReleaseInput();
        }
    }
    private void SetInputActive(bool active){
        bool windowActive=IsActive&&!retired&&!closing&&WindowState!=WindowState.Minimized;
        active=active&&windowActive&&OptionsMenu?.IsOpen!=true&&!IsTextControl(Keyboard.FocusedElement as DependencyObject);
        if(!active){CancelPaste();textTracker.Clear();selectedSession?.ReleaseInput();}
        // MainViewModel serializes native focus transitions with tab selection.
        model.SetViewerWindowInput(this,windowActive,active,selectedSession);
    }
    // Keep marked mouse messages out of the input router. Only the two window
    // sizing actions are local to this Viewer and cannot forward remote input.
    private Button? pressedCaption;
    private void HandleCaptionGesture(int x,int y,bool down){
        var previous=pressedCaption;pressedCaption=null;
        if(retired || closing || fullscreen || !IsVisible || !IsEnabled || OptionsMenu.IsOpen ||
            WindowState==WindowState.Minimized || Mouse.Captured!=null)return;
        var point=PointFromScreen(new Point(x,y));
        var hit=InputHitTest(point) as DependencyObject;
        while(hit is Visual && hit is not Button)hit=VisualTreeHelper.GetParent(hit);
        if(hit is not Button button || !button.IsEnabled || (button!=CaptionMinimize && button!=CaptionMaximize))return;
        if(down){pressedCaption=button;return;}
        if(previous!=button)return;
        Dispatcher.InvokeAsync(()=>{
            if(retired || closing || fullscreen || !IsEnabled || !button.IsVisible || inputFilter==null)return;
            if(button==CaptionMinimize)SystemCommands.MinimizeWindow(this);
            else CaptionMaximizeClick(button,new RoutedEventArgs());
        });
    }
    private void UpdateInputFilter(){
        if(retired)return;
        var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if(selectedSession?.CanControl==true && inputFilter is null && handle!=IntPtr.Zero)inputFilter=new InjectedInputFilter(handle,HandleCaptionGesture);
        else if(selectedSession?.CanControl!=true){pressedCaption=null;inputFilter?.Dispose();inputFilter=null;}
    }
    private static bool IsTextControl(DependencyObject? source){
        while(source is not null){
            if(source is TextBoxBase or PasswordBox or ComboBox or ButtonBase or ListBoxItem or MenuItem)return true;
            source=source is Visual?VisualTreeHelper.GetParent(source):source is FrameworkContentElement content?content.Parent:LogicalTreeHelper.GetParent(source);
        }
        return false;
    }
    private static bool LocalTextInput(InputEventArgs e)=>IsTextControl(e.OriginalSource as DependencyObject) || IsTextControl(Keyboard.FocusedElement as DependencyObject);
    internal bool HandleSessionShortcut(Key key,ModifierKeys modifiers,bool down,bool repeat){
        if(key<Key.F1 || key>Key.F12)return false;
        if(!down && pendingShortcut.Remove(key,out var captured)){
            if(!retired && !closing && WindowSessions.Contains(captured) && captured.Disconnect.CanExecute(null))
                captured.Disconnect.Execute(null);
            return true;
        }
        if(modifiers!=(ModifierKeys.Control|ModifierKeys.Shift))return false;
        if(down && !repeat && !pendingShortcut.ContainsKey(key)){
            var slot=(int)key-(int)Key.F1+1;
            var target=WindowSessions.FirstOrDefault(s=>s.CloseShortcutSlot==slot);
            if(target is not null)pendingShortcut[key]=target;
        }
        return true;
    }
    private int pasteGeneration;
    private bool pasteKeyHeld;
    private (RemoteSession Target,string[] Parts,long Started)? pendingPaste;
    private (FileTransferViewModel Files,long Generation)? filePaste;
    internal RemoteSession? TabAtDropPoint(Point point){
        if(SessionTabs.InputHitTest(point) is not DependencyObject hit ||
           ItemsControl.ContainerFromElement(SessionTabs,hit) is not ListBoxItem item)return null;
        return SessionTabs.ItemContainerGenerator.ItemFromContainer(item) as RemoteSession;
    }
    // WPF chrome and the native video must resolve the same peer, even in split view.
    private Action<string[]>? ResolveDrop(Point point){
        foreach(var (peer,surface) in surfaces){
            if(!surface.IsVisible || !peer.Presenting || !peer.CanControl || peer.IsEnded || peer.IsClosed)continue;
            var area=paneFrames[peer].IsVisible?(FrameworkElement)paneFrames[peer]:surface;
            if(new Rect(area.TranslatePoint(new Point(),SurfaceHost),area.RenderSize).Contains(point))
                return paths=>QueueDrop(peer,paths);
        }
        return null;
    }
    private void QueueDrop(RemoteSession peer,string[] paths,bool tab=false){
        if(peer.Chat.Files is not {} files)return;
        var stamp=files.Generation;
        Dispatcher.InvokeAsync(()=>OfferDirectFiles(peer,files,stamp,paths,false,tab));
    }
    private bool confirmingFiles;
    private async void OfferDirectFiles(RemoteSession session,FileTransferViewModel files,long stamp,string[] paths,bool pasted,bool tab=false){
        var group=session.Chat.InGroup;
        bool Current()=>!retired && !closing && !session.IsEnded && !session.IsClosed && session.Presenting && session.CanControl &&
            surfaces.TryGetValue(session,out var surface) && (surface.IsVisible || (tab && WindowSessions.Contains(session))) &&
            (!pasted || ReferenceEquals(session,selectedSession)) &&
            group==session.Chat.InGroup && ReferenceEquals(files,session.Chat.Files) && files.Generation==stamp && files.CanSend;
        if(confirmingFiles || closing || retired)return;
        if(!Current()){ViewerDialog.Show(this,"Phiên chưa sẵn sàng nhận tệp.","3TViewer");return;}
        confirmingFiles=true;
        try{
            if(!DirectFiles.Valid(paths)){ViewerDialog.Show(this,DirectFiles.Invalid,"3TViewer");return;}
            var choice=ChatPanel.ConfirmFiles(this,paths,[session.DisplayTitle]);
            if(choice.Indices.Length!=1)return;
            await DirectFiles.SubmitAsync(files,stamp,choice.Paths,group,Current);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException){
            if(!closing)ViewerDialog.Show(this,"Không gửi được tệp đã chọn.","3TViewer");
        }finally{confirmingFiles=false;}
    }
    private string? directPaste;
    private void CancelPaste(){directPaste=null;filePaste=null;pendingPaste=null;pasteGeneration++;}
    private void PreparePaste(RemoteSession session){
        CancelPaste();
        if(!session.HasInputFocus || !session.CanTypeText || !LocalConsentInput.IsLocalGesture())return;
        var generation=pasteGeneration;
        try{
            var parts=LocalTextPaste.Split(Clipboard.GetText(TextDataFormat.UnicodeText));
            if(generation!=pasteGeneration)return;
            if(parts is null){ViewerDialog.Show(this,"Chọn một dòng văn bản tối đa 2.048 ký tự rồi sao chép lại.","3TViewer",MessageBoxButton.OK,MessageBoxImage.Information);return;}
            pendingPaste=(session,parts,Environment.TickCount64);
            _=ExpirePaste(generation);
        }catch(Exception ex) when(ex is ExternalException or InvalidOperationException){
            ViewerDialog.Show(this,"Không đọc được bảng tạm.","3TViewer");
        }
    }
    private async Task ExpirePaste(int generation){
        await Task.Delay(3000);
        if(generation==pasteGeneration){pendingPaste=null;filePaste=null;}
    }
    private async Task FinishPaste(){
        if(pendingPaste is not {} paste || Keyboard.Modifiers!=ModifierKeys.None)return;
        pendingPaste=null;
        var files=filePaste;filePaste=null;
        var generation=pasteGeneration;
        if(Environment.TickCount64-paste.Started>3000)return;
        if(directPaste is {} text){
            directPaste=null;
            var target=paste.Target;
            if(!await target.Chat.Tools.PasteAsync(text) || generation!=pasteGeneration || selectedSession!=target ||
               !IsActive || retired || closing || !target.HasInputFocus || Keyboard.Modifiers!=ModifierKeys.None)return;
            target.SendKey(0xA2,true);
            target.SendKey(0x56,true);
            target.SendKey(0x56,false);
            target.SendKey(0xA2,false);
            return;
        }
        if(files is {} batch){
            // Finish routing Ctrl-up before opening a modal confirmation window.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if(generation==pasteGeneration && IsActive && selectedSession==paste.Target)
                OfferDirectFiles(paste.Target,batch.Files,batch.Generation,paste.Parts,true);
            return;
        }
        try{
            for(int i=0;i<paste.Parts.Length;i++){
                if(i>0)await Task.Delay(55);
                var part=paste.Parts[i];
                if(generation!=pasteGeneration || selectedSession!=paste.Target || !IsActive || retired || closing ||
                    !paste.Target.HasInputFocus || Keyboard.Modifiers!=ModifierKeys.None)return;
                if(!await paste.Target.SendTextAsync(part))return;
            }
        }catch(Exception ex) when(ex is InvalidOperationException or TimeoutException or IOException or OperationCanceledException){
            // An unacknowledged part may have been applied. Never replay it.
        }
    }
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    private void OnKey(KeyEventArgs e,bool down){
        if(OptionsMenu.IsOpen)return;
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.V && pasteKeyHeld && (!down || e.IsRepeat)){
            if(!down){pasteKeyHeld=false;_=FinishPaste();}
            e.Handled=true;return;
        }
        if(down && !e.IsRepeat){pasteKeyHeld=false;CancelPaste();}
        if(IsActive && HandleSessionShortcut(key,Keyboard.Modifiers,down,e.IsRepeat)){e.Handled=true;return;}
        // Local window shortcuts work even with no session and are never sent.
        if(key==Key.F1 && (selectedSession?.CanControl!=true||LocalTextInput(e))){if(down && !e.IsRepeat){if(sessionDock?.IsExpanded==true)sessionDock.CollapsePanel();else OpenSessionPanel();}e.Handled=true;return;}
        if(key==Key.F11){if(down && !e.IsRepeat)Toggle();e.Handled=true;return;}
        if(key==Key.Escape && fullscreen){if(down && !e.IsRepeat)Toggle();e.Handled=true;return;}
        var session=selectedSession;
        if(retired || closing || !IsActive || WindowState==WindowState.Minimized || LocalTextInput(e) || session?.CanControl!=true)return;
        if(session.Presenting && session.LinkState==RemoteLinkState.Live && down && !e.IsRepeat && session.HasInputFocus && (key is Key.C or Key.X) && Keyboard.Modifiers==ModifierKeys.Control)
        {
            session.ClipboardAtRemoteCopy=GetClipboardSequenceNumber();
            if(key==Key.C && LocalConsentInput.IsLocalGesture())session.Chat.Tools.ExpectCopy();
        }
        if(session.Presenting && session.LinkState==RemoteLinkState.Live && down && !e.IsRepeat && key==Key.V && Keyboard.Modifiers==ModifierKeys.Control &&
           LocalTextPaste.UseLocal(session.ClipboardAtRemoteCopy,GetClipboardSequenceNumber(),LocalConsentInput.IsLocalGesture())){
            CancelPaste();
            var generation=pasteGeneration;
            try{
                var data=Clipboard.GetDataObject();
                if(session.HasInputFocus && session.Chat.Tools.DirectPaste && data!=null &&
                   !data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.UnicodeText) is string text && text.Length>0){
                    e.Handled=true;pasteKeyHeld=true;
                    if(generation!=pasteGeneration || session!=selectedSession || !session.HasInputFocus)return;
                    directPaste=text;
                    pendingPaste=(session,[],Environment.TickCount64);
                    _=ExpirePaste(generation);
                    return;
                }
                var content=DirectFiles.ReadPaste(data,session.HasInputFocus && session.CanTypeText);
                if(content is {} local){
                    e.Handled=true;pasteKeyHeld=true;
                    if(generation!=pasteGeneration || session!=selectedSession || (!local.Files && !session.HasInputFocus))return;
                    if(local.Parts is null){
                        ViewerDialog.Show(this,local.Files?DirectFiles.Invalid:"Chọn một dòng văn bản tối đa 2.048 ký tự rồi sao chép lại.","3TViewer");return;
                    }
                    if(local.Files){
                        if(session.Chat.Files is not {} files)return;
                        filePaste=(files,files.Generation);
                    }
                    pendingPaste=(session,local.Parts,Environment.TickCount64);
                    _=ExpirePaste(generation);
                    return;
                }
            }catch(Exception ex) when(ex is ExternalException or InvalidOperationException or ArgumentException or NotSupportedException){
                e.Handled=true;pasteKeyHeld=true;
                ViewerDialog.Show(this,"Không đọc được bảng tạm. Hãy thử dán lại.","3TViewer");return;
            }
        }
        if(down && !e.IsRepeat && LocalTextPaste.IsShortcut(key,Keyboard.Modifiers)){
            e.Handled=true;pasteKeyHeld=true;PreparePaste(session);return;
        }
        var vk=KeyInterop.VirtualKeyFromKey(key);
        if(vk<1 || vk>255)return;
        bool modifier=(Keyboard.Modifiers&(ModifierKeys.Control|ModifierKeys.Alt))!=0;
        // Right Alt can compose characters (AltGr); keep that path with TextInput.
        if(textTracker.RouteShortcut(vk,down,modifier && !Keyboard.IsKeyDown(Key.RightAlt))){
            if(!down || !e.IsRepeat)session.SendKey(vk,down);
            if(!down && !pasteKeyHeld)_=FinishPaste();
            e.Handled=true;return;
        }
        // Text-producing keys are withheld until matching TextInput decides raw
        // keys vs Unicode. The tracker is cleared whenever this session changes.
        if(session.CanTypeText && RemoteTextTracker.IsTextCandidate(vk)){
            if(down){textTracker.Withhold(vk,modifier);return;}
            if(textTracker.TryResolveKeyUp(vk,modifier,out bool tap,out bool up)){
                if(tap){session.SendKey(vk,true);session.SendKey(vk,false);}
                if(up)session.SendKey(vk,false);
                e.Handled=true;return;
            }
        }
        session.SendKey(vk,down);e.Handled=true;
        if(!down && !pasteKeyHeld)_=FinishPaste();
    }
    private void OnPreviewTextInput(object sender,TextCompositionEventArgs e){
        var session=selectedSession;
        if(OptionsMenu.IsOpen || retired || closing || !IsActive || WindowState==WindowState.Minimized || LocalTextInput(e) || session?.CanControl!=true || !session.CanTypeText)return;
        var text=e.Text;
        if(string.IsNullOrEmpty(text)||!TextInputDelivery.IsValid(text)){e.Handled=true;return;}
        var decision=textTracker.TextCommitted(text,vk=>(int)MapVirtualKeyW((uint)vk,MapVkToChar));
        switch(decision.Type){
            case RemoteTextDecisionType.RawKeyDown:session.SendKey(decision.Vk,true);break;
            case RemoteTextDecisionType.UnicodeText:_=SendRemoteText(session,text);break;
        }
        e.Handled=true;
    }
    private static async Task SendRemoteText(RemoteSession session,string text){
        // Capture the recipient before awaiting. Never retry an unacknowledged
        // commit or send it to a newly selected tab.
        try{await session.SendTextAsync(text);}catch(Exception error) when(error is InvalidOperationException or TimeoutException or System.IO.IOException or ObjectDisposedException or OperationCanceledException){}
    }
    private void Fullscreen(object sender,RoutedEventArgs e){CloseMenus(sender,e);Toggle();}
    internal bool PluginFullscreen => fullscreen;
    private bool videoOnly;
    internal void SetVideoOnly(bool value)
    {
        videoOnly = value;
        TabStripHost.Visibility = MinimizedStrip.Visibility =
            fullscreen || value ? Visibility.Collapsed : Visibility.Visible;
        SyncAfterLayout();
    }
    internal void TogglePluginFullscreen() => Toggle();
    internal void CapturePluginFrame() => TakeScreenshot(this, new RoutedEventArgs());
    private WindowState beforeFullscreen;
    private bool beforeTopmost;
    private Rect beforeBounds;
    private System.Windows.Shell.WindowChrome? beforeChrome;
    private void CoverMonitor(){
        var hwnd=new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var info=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref info))return;
        var rect=info.Monitor;
        SetWindowPos(hwnd,-1,rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top,0x0020);
    }
    private void Toggle(){
        if(!fullscreen){
            beforeFullscreen=WindowState;beforeBounds=RestoreBounds;beforeTopmost=Topmost;
            beforeChrome=System.Windows.Shell.WindowChrome.GetWindowChrome(this);
            fullscreen=true;
            // Remove the maximized work-area inset before sizing the client HWND in physical pixels.
            WindowState=WindowState.Normal;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this,null);
            ResizeMode=ResizeMode.NoResize;Topmost=true;CoverMonitor();
        }else{
            fullscreen=false;Topmost=beforeTopmost;ResizeMode=ResizeMode.CanResize;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this,beforeChrome);
            if(!beforeBounds.IsEmpty){
                Left=beforeBounds.Left;Top=beforeBounds.Top;Width=beforeBounds.Width;Height=beforeBounds.Height;
            }
            WindowState=beforeFullscreen;
        }
        TabStripHost.Visibility=MinimizedStrip.Visibility=fullscreen||videoOnly?Visibility.Collapsed:Visibility.Visible;
        sessionDock?.SuppressForFullscreen(this,fullscreen);
        SyncAfterLayout();
        UpdateLayout();
        UpdateSurfaceVisibility();
        AlignVideoNow();
        Keyboard.Focus(SurfaceHost);
    }
    private void OnClosing(object? sender,CancelEventArgs e){
        SetInputActive(false);
        if(allowClose)return;
        e.Cancel=true;if(closing)return;closing=true;
        // Defer so the final session's CloseViewer callback cannot reenter this
        // WPF Closing event. The local Host engine is deliberately untouched.
        Dispatcher.BeginInvoke(new Action(async()=>await CloseSessionsAndWindowAsync()));
    }
    private async Task CloseSessionsAndWindowAsync(){
        try{
            await Task.WhenAll(WindowSessions.ToArray().Select(session=>session.CloseAsync()));
            if(retired)return;
            // A tab may already be closing independently. Its native teardown
            // still owns the surface; the last CloseViewer callback closes us.
            if(surfaces.Count>0 || WindowSessions.Count>0)return;
            allowClose=true;Close();
        }catch(Exception){
            closing=false;
            if(!retired){
                ViewerDialog.Show(this,"Không thể kết thúc tất cả phiên từ xa. Hãy thử đóng lại.","3TViewer",MessageBoxButton.OK,MessageBoxImage.Warning);
                SetInputActive(IsActive);
            }
        }
    }
    public void CloseFromEngine(){
        if(retired)return;
        if(surfaces.Count>0 || WindowSessions.Count>0){Close();return;}
        allowClose=true;Close();
    }
    private void OnClosed(object? sender,EventArgs e){
        retired=true;
        if(ReferenceEquals(model.PendingViewerWindow,this))model.PendingViewerWindow=null;
        SetInputActive(false);
        toastTimer.Stop();
        monitorSource?.RemoveHook(MonitorBoundsHook);monitorSource=null;
        model.PropertyChanged-=ModelPropertyChanged;
        if(selectedSession is not null)selectedSession.PropertyChanged-=SessionPropertyChanged;
        selectedSession?.SelectPlayback(false);
        selectedSession=null;
        sessionDock?.SuppressForFullscreen(this,false);
        if(dockFactory is null)sessionDock?.CloseFromEngine();else sessionDock?.DetachViewer(this);sessionDock=null;
        pressedCaption=null;inputFilter?.Dispose();inputFilter=null;
        foreach(var entry in tileHeaders){entry.Key.ActivationRequested-=ActivateTile;entry.Key.PropertyChanged-=TileChanged;entry.Value.Click-=SelectTile;entry.Value.Tag=null;}
        paneActions.Clear();tileHeaders.Clear();tileOrder.Clear();MinimizedPanes.Clear();WindowSessions.Clear();
        foreach(var surface in surfaces.Values)surface.Loaded-=SurfaceLoaded;
        foreach(var ready in surfaceReady.Values)ready.TrySetCanceled();
        surfaces.Clear();surfaceReady.Clear();
        DataContext=null;
    }
    private sealed class ParameterCommand(Action<object?> run):ICommand {
        event EventHandler? ICommand.CanExecuteChanged {add{}remove{}}
        public bool CanExecute(object? parameter)=>true;
        public void Execute(object? parameter)=>run(parameter);
    }
}
