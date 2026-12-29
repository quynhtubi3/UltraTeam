using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using ThreeTView.Desktop.Views;
namespace ThreeTView.Desktop;
public partial class MainWindow:Window {
    private readonly MainViewModel model;private ViewerWindowSet? viewers;private SharingWindow? sharing;
    private readonly ChatWorkspaceViewModel chats=new();
    private readonly Dictionary<RemoteSession,PropertyChangedEventHandler> chatSessions=new();
    private bool closing,allowClose;
    private bool formattingRemoteId;
    private readonly string profileRoot;
    private PartnerStore? partners;
    private readonly HashSet<RemoteSession> rememberedPartners=[];
    private readonly Dictionary<HostParticipant,PropertyChangedEventHandler> hostObservers=new();
    private readonly Dictionary<object,IncomingWindow> incoming=new();
    private void UpdateConsent(object source,bool pending){
        if(!pending){
            if(incoming.Remove(source,out var old))old.CloseFromEngine();
            return;
        }
        if(closing || !IsLoaded || incoming.ContainsKey(source))return;
        var dialog=source is HostParticipant participant?new IncomingWindow(participant):new IncomingWindow(model);
        incoming.Add(source,dialog);dialog.Show();
    }
    private void UpdateHostParticipants(){
        foreach(var old in hostObservers.Keys.Where(p=>!model.HostParticipants.Contains(p)).ToArray()){
            old.PropertyChanged-=hostObservers[old];hostObservers.Remove(old);old.OpenChat=null;
            UpdateConsent(old,false);
            chats.Remove(old);
        }
        foreach(var participant in model.HostParticipants.Where(p=>!hostObservers.ContainsKey(p))){
            PropertyChangedEventHandler changed=(_,_)=>{UpdateConsent(participant,participant.IsPending&&!participant.PasswordDecisionPending);UpdateChats();UpdateHostTitle();};
            hostObservers.Add(participant,changed);participant.PropertyChanged+=changed;
            participant.OpenChat=()=>{UpdateChats();chats.Select(participant);sharing?.ExpandChat();};
        }
        UpdateHostTitle();
        UpdateChats();
    }
    private SharingWindow EnsureChatDock(){
        if(sharing is null){sharing=new SharingWindow(model,viewers?.ActiveWindow,model.ReleaseInput,chats,profileRoot);sharing.Show();}
        return sharing;
    }
    private void UpdateChats(){
        if(closing)return;
        if(model.IsActive||model.IsPending)chats.Upsert(model,model.IncomingIdentity,model.Chat,model.DisconnectPrimary,"Ngắt phiên này",incoming:true);
        else chats.Remove(model);
        foreach(var participant in model.HostParticipants){
            if(participant.IsActive||participant.IsPending)chats.Upsert(participant,participant.IncomingIdentity,participant.Chat,participant.Disconnect,incoming:true);
            else chats.Remove(participant);
        }
        foreach(var old in chatSessions.Keys.Where(session=>!model.Sessions.Contains(session)).ToArray()){old.PropertyChanged-=chatSessions[old];chatSessions.Remove(old);chats.Remove(old);rememberedPartners.Remove(old);}
        foreach(var session in model.Sessions){
            if(!chatSessions.ContainsKey(session)){PropertyChangedEventHandler changed=(_,e)=>{if(e.PropertyName is nameof(RemoteSession.Presenting) or nameof(RemoteSession.ComputerName))RememberPartner(session);if(e.PropertyName is nameof(RemoteSession.Approved) or nameof(RemoteSession.IsClosed) or nameof(RemoteSession.IsEnded) or nameof(RemoteSession.Title) or nameof(RemoteSession.ComputerName))UpdateChats();};chatSessions.Add(session,changed);session.PropertyChanged+=changed;}
            if(session.IsClosed || session.IsEnded || !session.Approved)chats.Remove(session);
            else chats.Upsert(session,session.Title,session.Chat,session.Disconnect);
        }
        if(chats.Recipients.Count>0){
            var dock=EnsureChatDock();
            if(viewers is not null)foreach(var window in viewers.Windows)window.BindSessionDock(dock);
        }else if(sharing is {} idle){
            sharing=null;
            if(viewers is not null)foreach(var window in viewers.Windows)window.BindSessionDock(null);
            idle.CloseFromEngine();
        }
    }
    private void UpdateHostTitle()=>HostHeading.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty,model.IsActive||model.HasAdditionalHostSessions?"Ui136":"Ui1");
    private void ShowCopiedGlyph(){
        var duration=TimeSpan.FromMilliseconds(1100);
        var check=new ObjectAnimationUsingKeyFrames{Duration=duration,FillBehavior=FillBehavior.Stop};
        check.KeyFrames.Add(new DiscreteObjectKeyFrame(Geometry.Parse("M1,8 L5,12 L14,2"),KeyTime.FromTimeSpan(TimeSpan.Zero)));
        CopyGlyph.BeginAnimation(System.Windows.Shapes.Path.DataProperty,check);
        if(SystemParameters.ClientAreaAnimation){
            var reveal=new DoubleAnimation(.35,1,TimeSpan.FromMilliseconds(140)){FillBehavior=FillBehavior.Stop};
            CopyGlyph.BeginAnimation(OpacityProperty,reveal);
        }
    }
    public MainWindow(string root):this(root,true){}
    // Contract UI fixtures can exercise the real controls without enrolling.
    internal MainWindow(string root,bool initialize):this(root,initialize,false){}
    internal MainWindow(string root,bool initialize,bool receiveSupport){profileRoot=root;InitializeComponent();model=new(root,Dispatcher);DataContext=model;InitLanguages();
        ConfigureCredentialFocus();
        model.CredentialsCopied+=ShowCopiedGlyph;
        DataObject.AddPastingHandler(RemoteIdBox,RemoteCredentialPasting);
        DataObject.AddPastingHandler(RemoteSecret,RemoteCredentialPasting);
        RecentPartnerList.PreviewMouseUp+=(_,e)=>{
            if(e.ChangedButton==MouseButton.Left&&ItemsControl.ContainerFromElement(RecentPartnerList,e.OriginalSource as DependencyObject) is ListBoxItem{DataContext:PartnerEntry entry}){SelectRecentPartner(entry);e.Handled=true;}
        };
        RecentPartnerList.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&RecentPartnerList.SelectedItem is PartnerEntry entry){SelectRecentPartner(entry);e.Handled=true;}};
        RemoteIdBox.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Down){RecentPartnerToggle.IsChecked=true;ReloadRecentPartners();if(RecentPartnerList.Items.Count>0)RecentPartnerList.SelectedIndex=0;RecentPartnerList.Focus();e.Handled=true;}};
        model.HostWindow=()=>new WindowInteropHelper(this).Handle;
        viewers=new ViewerWindowSet(model,anchor=>{var dock=EnsureChatDock();dock.AttachViewer(anchor);return dock;});
        model.OpenViewer=viewers.OpenWhenApprovedAsync;model.CloseViewer=viewers.Remove;model.RestoreViewer=viewers.Focus;
        // Choosing a machine's chat also brings that machine's video into view.
        chats.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(ChatWorkspaceViewModel.Selected)&&chats.Selected is { } item&&item.Key is RemoteSession session)viewers?.Display(session);};
        model.AddRemoteSession=()=>{if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Show();Activate();RemoteIdBox.Focus();RemoteIdBox.SelectAll();};
        model.SharingChanged=active=>{UpdateHostTitle();UpdateChats();};
        model.HostParticipants.CollectionChanged+=(_,_)=>UpdateHostParticipants();
        model.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(MainViewModel.IsPending))UpdateConsent(model,model.IsPending&&!model.PasswordDecisionPending);};
        model.PropertyChanged+=(_,e)=>{if(e.PropertyName is nameof(MainViewModel.IsActive) or nameof(MainViewModel.IsPending) or nameof(MainViewModel.IncomingIdentity) or nameof(MainViewModel.HasAdditionalHostSessions)){UpdateHostTitle();UpdateChats();}};
        model.Sessions.CollectionChanged+=(_,_)=>UpdateChats();
        model.PropertyChanged+=(_,e)=>{
            if(e.PropertyName!=nameof(MainViewModel.PinHint) || model.PinHint.Length==0 || !IsLoaded)return;
            if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
            Activate();
            if(model.FocusPartnerId){RemoteIdBox.Focus();RemoteIdBox.SelectAll();}
            else{RemoteSecret.Focus();RemoteSecret.SelectAll();}
        };
        model.ClearRemotePassword=()=>RemoteSecret.Clear();
        // Host chat is independent of every outgoing viewer tab and its dock.
        model.OpenChat=()=>{UpdateChats();chats.Select(model);sharing?.ExpandChat();};
        model.CloseChat=()=>{}; // Peer reset archives its chat; never close other peers' panels.
        model.OpenSettings=()=>{var window=new SettingsWindow(model){Owner=this,Width=ActualWidth,Height=ActualHeight,SizeToContent=SizeToContent.Manual};window.ShowDialog();};
        if(initialize)Loaded+=async (_,_)=>await model.InitializeAsync(receiveSupport);Closing+=ClosingAsync;
        Closed+=(_,_)=>{
            model.CredentialsCopied-=ShowCopiedGlyph;
            foreach(var dialog in incoming.Values)dialog.CloseFromEngine();incoming.Clear();
            sharing?.CloseFromEngine();sharing=null;chats.Dispose();
            foreach(var entry in chatSessions)entry.Key.PropertyChanged-=entry.Value;chatSessions.Clear();
            foreach(var entry in hostObservers){entry.Key.PropertyChanged-=entry.Value;entry.Key.OpenChat=null;}hostObservers.Clear();
        };
    }
    private void RememberPartner(RemoteSession session){
        if(!session.Presenting)return;
        try{partners??=new PartnerStore(new LocalStore(profileRoot));if(rememberedPartners.Add(session)){partners.Connected(session.ConnectionId,session.TargetId,session.ComputerName);model.RememberSuccessfulCredential(session);}else if(session.ComputerName.Length>0)partners.UpdateName(session.ConnectionId,session.ComputerName);}catch(System.IO.IOException){}catch(UnauthorizedAccessException){}catch(System.Security.Cryptography.CryptographicException){}
    }
    private void ToggleRecentPartners(object sender,RoutedEventArgs e){if(RecentPartnerToggle.IsChecked==true)ReloadRecentPartners();}
    private void ReloadRecentPartners(){
        try{var entries=(partners??=new PartnerStore(new LocalStore(profileRoot))).Load();RecentPartnerList.ItemsSource=entries;RecentPartnersEmpty.Visibility=entries.Count==0?Visibility.Visible:Visibility.Collapsed;}
        catch(System.IO.IOException){RecentPartnerList.ItemsSource=null;RecentPartnersEmpty.Visibility=Visibility.Visible;}
        catch(UnauthorizedAccessException){RecentPartnerList.ItemsSource=null;RecentPartnersEmpty.Visibility=Visibility.Visible;}
    }
    private void SelectRecentPartner(PartnerEntry entry){
        RecentPartnerToggle.IsChecked=false;
        model.RemoteId=entry.Id;RemoteSecret.Clear();
        RemoteSecret.Text=model.RememberedPassword(entry.Id);
        RemoteSecret.Focus();
    }
    private void ClearRecentPartners(object sender,RoutedEventArgs e){model.ClearRememberedPartners();ReloadRecentPartners();}
    private void OpenPartners(object sender,RoutedEventArgs e){
        try{var dialog=new PartnersWindow(partners??=new PartnerStore(new LocalStore(profileRoot)),id=>{RemoteSecret.Clear();model.RemoteId=id;RemoteIdBox.Focus();}){Owner=this};dialog.ShowDialog();}
        catch(System.IO.IOException){ViewerDialog.Show(this,UiLanguage.Text("Không đọc được lịch sử đối tác."),"3TViewer");}
        catch(UnauthorizedAccessException){ViewerDialog.Show(this,UiLanguage.Text("Không có quyền đọc lịch sử đối tác."),"3TViewer");}
    }
    private void ConfigureCredentialFocus(){
        TextBox[] fields=[LocalIdBox,LocalPinText,RemoteIdBox,RemoteSecret];
        for(int index=0;index<fields.Length;index++){
            var field=fields[index];
            field.TabIndex=index;
            field.IsReadOnlyCaretVisible=true;
            field.GotKeyboardFocus+=(_,_)=>{
                if(Mouse.LeftButton!=MouseButtonState.Pressed)field.SelectAll();
            };
            field.PreviewMouseLeftButtonDown+=(_,e)=>{
                // Leave single clicks and drag selection to WPF's text hit testing.
                if(e.ClickCount!=2)return;
                field.Focus();field.SelectAll();e.Handled=true;
            };
            if(field.IsReadOnly){
                field.TextChanged+=(_,_)=>{if(field.IsKeyboardFocused)field.SelectAll();};
                continue;
            }
            field.AllowDrop=false;
            InputMethod.SetIsInputMethodEnabled(field,false);
            field.PreviewTextInput+=(_,e)=>e.Handled=!e.Text.All(char.IsAsciiDigit);
        }
        ContentRendered+=(_,_)=>{LocalIdBox.Focus();LocalIdBox.SelectAll();};
        PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Tab||Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift))return;
            e.Handled=true;
            RecentPartnerToggle.IsChecked=false;
            int at=Array.FindIndex(fields,f=>f.IsKeyboardFocusWithin);
            bool reverse=Keyboard.Modifiers==ModifierKeys.Shift;
            if(at<0)at=reverse?0:-1;
            var next=fields[(at+(reverse?-1:1)+fields.Length)%fields.Length];
            next.Focus();next.SelectAll();
        };
    }
    private void RemotePasswordChanged(object sender,RoutedEventArgs e){
        var box=(TextBox)sender;RemoteSecretPlaceholder.Visibility=box.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(DataContext is MainViewModel vm)vm.RemotePassword=box.Text;}
    private void RemoteIdTextChanged(object sender,TextChangedEventArgs e){
        if(formattingRemoteId||sender is not TextBox box)return;
        var formatted=MainViewModel.FormatEditableId(box.Text);if(formatted==box.Text)return;
        int logical=box.Text.Take(box.CaretIndex).Count(c=>c!=' '&&c!='-');
        formattingRemoteId=true;try{box.SetCurrentValue(TextBox.TextProperty,formatted);box.CaretIndex=Math.Min(formatted.Length,logical+(formatted.Contains(' ')&&logical>4?1:0));}finally{formattingRemoteId=false;}
    }
    // A combined payload only fills fields; connecting requires a separate
    // Enter/click gesture, including labeled credentials and restored history.
    private void RemoteCredentialPasting(object sender,DataObjectPastingEventArgs e){
        if(e.SourceDataObject.GetData(DataFormats.UnicodeText,true) is not string text){e.CancelCommand();return;}
        if(!RemoteCredentialText.TryParse(text,out var credential,out var labeled)){
            if(!text.All(c=>char.IsAsciiDigit(c)||c==' '&&sender==RemoteIdBox))e.CancelCommand();
            return;
        }
        e.CancelCommand();
        if(!credential.Id.All(char.IsAsciiDigit)||!credential.Password.All(char.IsAsciiDigit))return;
        model.RemoteId=credential.Id;
        RemoteSecret.Text=credential.Password;
        model.ApplyRemoteCredential(credential,labeled);
        RemoteSecret.Focus();RemoteSecret.Select(RemoteSecret.Text.Length,0);
    }
    private void ClosingAsync(object? sender,CancelEventArgs e){if(allowClose)return;e.Cancel=true;if(closing)return;closing=true;sharing?.CloseFromEngine();sharing=null;Dispatcher.BeginInvoke(new Action(async()=>{try{await model.DisposeAsync();}finally{chats.Dispose();allowClose=true;Close();}}));}
}
