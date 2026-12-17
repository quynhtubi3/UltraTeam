using System.ComponentModel;
using System.Windows;
using ThreeTView.Desktop.ViewModels;
namespace ThreeTView.Desktop.Views;
public partial class IncomingWindow:Window {
    private readonly System.Windows.Input.ICommand reject;private bool allowClose,closing;
    public IncomingWindow(MainViewModel model):this(model,model.Reject){}
    public IncomingWindow(HostParticipant model):this(model,model.Reject){}
    private IncomingWindow(object model,System.Windows.Input.ICommand reject){InitializeComponent();this.reject=reject;DataContext=model;Closing+=OnClosing;}
    private void OnClosing(object? sender,CancelEventArgs e){if(allowClose)return;e.Cancel=true;if(closing)return;closing=true;Dispatcher.BeginInvoke(new Action(()=>reject.Execute(null)));}
    public void CloseFromEngine(){allowClose=true;Close();}
}
