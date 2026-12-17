using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
namespace ThreeTView.Desktop.ViewModels;
public abstract class Observable:INotifyPropertyChanged {
    public event PropertyChangedEventHandler? PropertyChanged;
    protected bool Set<T>(ref T field,T value,[CallerMemberName]string? name=null){if(EqualityComparer<T>.Default.Equals(field,value))return false;field=value;Changed(name);return true;}
    protected void Changed([CallerMemberName]string? name=null)=>PropertyChanged?.Invoke(this,new(name));
}
public sealed class ActionCommand(Action action,Func<bool>? enabled=null):ICommand {
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter)=>enabled?.Invoke()??true;
    public void Execute(object? parameter)=>action();
    public void Refresh()=>CanExecuteChanged?.Invoke(this,EventArgs.Empty);
}
public sealed class AsyncCommand(Func<Task> action,Action<Exception> failed,Func<bool>? enabled=null):ICommand {
    private bool running;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter)=>!running && (enabled?.Invoke()??true);
    public async void Execute(object? parameter){if(!CanExecute(parameter))return;running=true;Refresh();try{await action();}catch(Exception e){failed(e);}finally{running=false;Refresh();}}
    public void Refresh()=>CanExecuteChanged?.Invoke(this,EventArgs.Empty);
}
