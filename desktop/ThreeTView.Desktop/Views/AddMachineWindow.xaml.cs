using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
namespace ThreeTView.Desktop.Views;
// Separate top-level window so the ID/password sheet renders above the native
// video HWNDs; a WPF overlay inside the viewer cannot paint over HwndHost airspace.
public partial class AddMachineWindow:Window {
    private bool formatting;
    public Func<bool>? CanSubmit{get;set;}
    public bool Waiting{get;private set;}
    public event Action<string,string>? Submitted;
    public AddMachineWindow(){InitializeComponent();
        DataObject.AddPastingHandler(AddMachineId, PasteCredentials);
        DataObject.AddPastingHandler(AddMachinePassword, PasteCredentials);
        PreviewKeyDown+=WindowKeyDown;}
    private void PasteCredentials(object sender, DataObjectPastingEventArgs e){
        if(e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string text ||
           !RemoteCredentialText.TryParse(text,out var pair,out _) || !EnrollmentClient.NumericId(pair.Id))return;
        e.CancelCommand();
        AddMachineId.Text=MainViewModel.FormatEditableId(pair.Id);
        AddMachinePassword.Password=pair.Password;
        HideMessage();
        Refresh();
    }
    public string NormalizedId=>MainViewModel.NormalizeId(AddMachineId.Text);
    public string Password=>AddMachinePassword.Password.Trim();
    private bool CredentialsValid=>EnrollmentClient.NumericId(NormalizedId)&&EnrollmentClient.NumericPassword(Password);
    public void Refresh(){
        AddMachineConnect.IsEnabled=!Waiting&&(CanSubmit?.Invoke()??true)&&CredentialsValid;
    }
    public void SetWaiting(bool waiting){Waiting=waiting;Refresh();}
    public void ShowMessage(string text,bool error){
        AddMachineError.Text=text;AddMachineError.Visibility=Visibility.Visible;
        AddMachineError.SetResourceReference(TextBlock.ForegroundProperty,error?"StatusBad":"Muted");
    }
    public void HideMessage(){AddMachineError.Visibility=Visibility.Collapsed;AddMachineError.Text="";}
    public void FocusId()=>AddMachineId.Focus();
    private void HeaderDrag(object sender,MouseButtonEventArgs e){
        if(e.ChangedButton!=MouseButton.Left)return;
        if(e.OriginalSource is DependencyObject source&&FindAncestor<ButtonBase>(source) is not null)return;
        try{DragMove();}catch(InvalidOperationException){}
    }
    private void AddMachineIdChanged(object sender,TextChangedEventArgs e){
        AddMachineIdPlaceholder.Visibility=AddMachineId.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        if(formatting){Refresh();return;}
        var box=AddMachineId;var formatted=MainViewModel.FormatEditableId(box.Text);
        if(formatted!=box.Text){
            int logical=box.Text.Take(box.CaretIndex).Count(c=>c!=' '&&c!='-');
            formatting=true;
            try{box.Text=formatted;box.CaretIndex=Math.Min(formatted.Length,logical+(formatted.Contains(' ')&&logical>4?1:0));}finally{formatting=false;}
        }
        Refresh();
    }
    private void AddMachinePasswordChanged(object sender,RoutedEventArgs e){
        AddMachinePasswordPlaceholder.Visibility=AddMachinePassword.Password.Length==0?Visibility.Visible:Visibility.Collapsed;
        Refresh();
    }
    private void WindowKeyDown(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape){Close();e.Handled=true;}
        else if(e.Key==Key.Enter){Submit();e.Handled=true;}
    }
    private void CancelClick(object sender,RoutedEventArgs e)=>Close();
    private void ConnectClick(object sender,RoutedEventArgs e)=>Submit();
    private void Submit(){
        if(Waiting||!AddMachineConnect.IsEnabled||!CredentialsValid)return;
        Submitted?.Invoke(NormalizedId,Password);
    }
    private static T? FindAncestor<T>(DependencyObject? node) where T:DependencyObject{
        while(node is not null&&node is not T)node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
        return node as T;
    }
}
