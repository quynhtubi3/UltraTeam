using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Real customer controls, synthetic metadata only. No enrollment/native/input.
internal static class RecentPartnersChecks {
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    public static void Run(string root){
        var profile=Path.Combine(Path.GetTempPath(),"recent-partner-fixture-"+Guid.NewGuid().ToString("N"));
        var store=new PartnerStore(new LocalStore(profile));
        for(int i=0;i<12;i++)store.Connected((20000000+i).ToString());
        var window=(MainWindow)Activator.CreateInstance(typeof(MainWindow),Private,null,[profile,false],null)!;
        var model=(MainViewModel)window.DataContext;bool closed=false;window.Closed+=(_,_)=>closed=true;
        try{
            window.Show();window.Activate();Pump();
            var secret=(TextBox)window.FindName("RemoteSecret");
            var idBox=(TextBox)window.FindName("RemoteIdBox");
            model.RemoteId="12345678";secret.Text="1234";
            Pump();Assert.Equal("1234 5678",idBox.Text);
            var initialSize=window.RenderSize;
            var stateText=model.ServerStatus;
            var statusProperty=typeof(MainViewModel).GetProperty(nameof(MainViewModel.ServerStatus))!;
            var busyProperty=typeof(MainViewModel).GetProperty(nameof(MainViewModel.Busy))!;
            statusProperty.SetValue(model,string.Concat(Enumerable.Repeat("Đang kết nối lại… ",16)));
            busyProperty.SetValue(model,true);
            Pump();Assert.Equal(initialSize,window.RenderSize);
            statusProperty.SetValue(model,stateText);
            busyProperty.SetValue(model,false);
            Pump();Assert.Equal(initialSize,window.RenderSize);
            var fields=Descendants(window).OfType<TextBox>().ToArray();
            var ownId=fields.Single(f=>System.Windows.Automation.AutomationProperties.GetAutomationId(f)=="LocalDeviceId");
            var ownPin=fields.Single(f=>System.Windows.Automation.AutomationProperties.GetAutomationId(f)=="LocalSessionPassword");
            foreach(var (local,partner) in new[]{(ownId,idBox),(ownPin,secret)}){
                Assert.True(local.IsReadOnly);
                Assert.InRange(Math.Abs(local.TranslatePoint(new Point(),window).Y-partner.TranslatePoint(new Point(),window).Y),0,1);
                foreach(var field in new[]{local,partner}){
                    field.Select(0,Math.Min(2,field.Text.Length));
                    Assert.NotEmpty(field.SelectedText);
                    Assert.True(ApplicationCommands.Copy.CanExecute(null,field));
                }
            }
            var pinFrame=(Border)((DockPanel)ownPin.Parent).Parent;
            var copyButton=Descendants(pinFrame).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="CopyCredentials");
            // Exercise local visuals without placing test credentials on the user's clipboard.
            copyButton.Command=null;
            ownPin.Focus();Pump();Assert.Equal(window.FindResource("Accent"),pinFrame.BorderBrush);
            copyButton.Focus();Pump();Assert.Equal(window.FindResource("Line"),pinFrame.BorderBrush);
            var glyph=(System.Windows.Shapes.Path)window.FindName("CopyGlyph");
            var original=glyph.Data;
            typeof(MainWindow).GetMethod("ShowCopiedGlyph",Private)!.Invoke(window,null);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(ReferenceEquals(original,glyph.Data) && clock.ElapsedMilliseconds<800){Pump();Thread.Sleep(10);}
            Assert.NotSame(original,glyph.Data);
            while(!ReferenceEquals(original,glyph.Data) && clock.ElapsedMilliseconds<2500){Pump();Thread.Sleep(10);}
            Assert.Same(original,glyph.Data);
            idBox.Text="12345678";Pump();Assert.Equal("1234 5678",idBox.Text);Assert.Equal("1234",model.RemotePassword);
            Assert.Equal(ScrollBarVisibility.Hidden,Descendants(window).OfType<ScrollViewer>().First().VerticalScrollBarVisibility);
            model.RemoteId="87654321";Assert.Empty(model.RemotePassword);Assert.Empty(secret.Text);
            secret.Text="5678";
            typeof(MainViewModel).GetMethod("ClearSubmittedCredential",Private)!.Invoke(model,["12345678","1234"]);
            Assert.Equal("5678",model.RemotePassword);Assert.Equal("5678",secret.Text);
            typeof(MainViewModel).GetMethod("ClearSubmittedCredential",Private)!.Invoke(model,["87654321","5678"]);
            Assert.Empty(model.RemotePassword);Assert.Empty(secret.Text);

            var payload=new DataObject();payload.SetData(DataFormats.UnicodeText,"3TView\nID: 23456789\nPassword: 6789");
            var paste=new DataObjectPastingEventArgs(payload,false,DataFormats.UnicodeText);
            typeof(MainWindow).GetMethod("RemoteCredentialPasting",Private)!.Invoke(window,[window.FindName("RemoteIdBox"),paste]);
            Assert.Equal("23456789",model.RemoteId);Assert.Equal("6789",secret.Text);Assert.Equal("6789",model.RemotePassword);

            var toggle=(ToggleButton)window.FindName("RecentPartnerToggle");toggle.IsChecked=true;
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Pump();
            var popup=(Popup)window.FindName("RecentPartnersPopup");Assert.True(popup.IsOpen);
            var list=(ListBox)window.FindName("RecentPartnerList");list.UpdateLayout();Assert.Equal(10,list.Items.Count);
            var entry=Assert.IsType<PartnerEntry>(list.Items[0]);Assert.Equal("20000011",entry.Id);Assert.Equal("2000 0011",entry.DisplayId);
            var output=Path.Combine(root,"artifacts","desktop","recent-partners");Directory.CreateDirectory(output);
            var panel=(FrameworkElement)popup.Child;panel.UpdateLayout();
            var anchor=(Border)window.FindName("RemoteIdField");
            foreach(var edge in new[]{0d,1d})
                Assert.InRange(Math.Abs(panel.PointToScreen(new Point(edge*panel.ActualWidth,0)).X-
                    anchor.PointToScreen(new Point(edge*anchor.ActualWidth,0)).X),0,1);
            var copy=Descendants(window).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="CopyCredentials");
            var reset=Descendants(window).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="RegeneratePassword");
            Assert.Same(model.Regenerate,reset.Command);
            Assert.Null(reset.FocusVisualStyle);
            Assert.Same(ownPin.Parent,copy.Parent);
            Assert.Same(copy.Parent,reset.Parent);
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth),(int)Math.Ceiling(panel.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(panel);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create(Path.Combine(output,"dropdown-fixture.png")))png.Save(file);
            Assert.All(list.Items.Cast<PartnerEntry>(),p=>Assert.Equal(8,p.Id.Length));
            var item=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseUpEvent});Pump();
            Assert.False(popup.IsOpen);Assert.Equal(entry.Id,model.RemoteId);Assert.Empty(secret.Text);Assert.Empty(model.RemotePassword);
            Assert.Null(typeof(MainViewModel).GetField("client",Private)!.GetValue(model));Assert.Empty(model.Sessions);

            var session=new RemoteSession(new string('A',24),"2000 0011",Dispatcher.CurrentDispatcher,_=>Task.CompletedTask,CancellationToken.None);
            Assert.Equal(entry.Id,session.ConnectionId);model.Sessions.Add(session);bool restored=false;model.RestoreViewer=_=>restored=true;
            typeof(MainWindow).GetMethod("SelectRecentPartner",Private)!.Invoke(window,[entry]);
            Assert.False(restored);Assert.False(session.CanControl); // History never connects/restores without Enter/click.
            var vault=new RememberedCredentialStore(new LocalStore(profile));
            var submitted=(Dictionary<RemoteSession,string>)typeof(MainViewModel).GetField("submittedCredentials",Private)!.GetValue(model)!;
            submitted[session]="7891";
            typeof(MainWindow).GetMethod("RememberPartner",Private)!.Invoke(window,[session]);Assert.False(vault.TryGet(entry.Id,out _));
            // Synthetic first-presentation state only: never native capture.
            typeof(RemoteSession).GetField("presenting",Private)!.SetValue(session,true);
            typeof(MainWindow).GetMethod("RememberPartner",Private)!.Invoke(window,[session]);Assert.True(vault.TryGet(entry.Id,out _));Assert.Empty(submitted);
            typeof(MainWindow).GetMethod("SelectRecentPartner",Private)!.Invoke(window,[entry]);
            Assert.Equal("7891",secret.Text);Assert.Equal("7891",model.RemotePassword);Assert.False(restored);
            // Simulate an online enrollment so the Connect command is enabled.
            var enrollment=typeof(MainViewModel).GetField("enrollment",Private)!;
            enrollment.SetValue(model,new Enrollment(new string('A',24),"1234",DateTimeOffset.UtcNow.AddMinutes(1),DateTimeOffset.UtcNow.AddMinutes(2),"h","fixture-h","v","fixture-v","12345678",true));
            Assert.True(model.Connect.CanExecute(null));
            model.ApplyRemoteCredential(new("23456789","6789"),true);Pump();
            Assert.Contains("Enter",model.Status);Assert.Null(typeof(MainViewModel).GetField("client",Private)!.GetValue(model));
            enrollment.SetValue(model,null);
            typeof(MainWindow).GetMethod("ClearRecentPartners",Private)!.Invoke(window,[window,new RoutedEventArgs()]);
            Assert.Empty(store.Load());Assert.False(vault.TryGet(entry.Id,out _));Assert.Empty(secret.Text);
        } finally {window.Close();var until=DateTime.UtcNow.AddSeconds(5);while(!closed&&DateTime.UtcNow<until){Pump();Thread.Sleep(5);}Assert.True(closed);}
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent){for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var nested in Descendants(child))yield return nested;}}
}
