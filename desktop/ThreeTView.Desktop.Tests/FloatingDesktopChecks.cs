using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using ThreeTView.Desktop.Services;
using ThreeTView.Desktop.Views;
using ThreeTView.Desktop.ViewModels;
using Xunit;
namespace ThreeTView.Desktop.Tests;
// Runs inside the existing single STA fixture. Never enrolls/captures/injects.
internal static class FloatingDesktopChecks {
    public static void Run(string root){
        var output=Path.Combine(root,"artifacts/desktop/floating-ui");Directory.CreateDirectory(output);
        var before=Path.Combine(root,".tools/floating-main-before.xaml");
        if(File.Exists(before))CaptureXaml(before,Path.Combine(output,"main-before.png"));
        var current=Path.Combine(root,"desktop/ThreeTView.Desktop/MainWindow.xaml");
        var xml=XDocument.Load(current);XNamespace ns="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        Assert.Equal("624",xml.Root!.Attribute("Width")!.Value);Assert.Equal("Height",xml.Root.Attribute("SizeToContent")!.Value);
        Assert.DoesNotContain(xml.Descendants(),e=>e.Attributes().Any(a=>a.Value is "MainStatus" or "ConnectionPath" or "ConnectionProgress"));
        var copy=xml.Descendants(ns+"Button").Where(e=>e.Attribute("Style")?.Value=="{StaticResource CopyIcon}").ToArray();Assert.Empty(copy);
        var combined=Assert.Single(xml.Descendants(ns+"Button"),e=>e.Attribute("Command")?.Value=="{Binding CopyCredentials}");Assert.Single(combined.Descendants(ns+"Path"));
        Assert.DoesNotContain(xml.Descendants(ns+"CheckBox"),e=>e.Attribute("IsChecked")?.Value=="{Binding ShowPassword}");
        CaptureXaml(current,Path.Combine(output,"main-after.png"));
        DirectFilesAndDisplaysTests.OleSurfaceAcceptsFileCopiesOnlyAndReleasesRegistration();
        var profile=Path.Combine(root,".tools/floating-preferences-"+Guid.NewGuid().ToString("N"));
        // Start unpinned for the collapse checks, then exercise both pin states.
        new DockPreferences{Edge="left",Expanded=false,Pinned=false,Topmost=false,AutoCollapse=false,Y=.4}.Save(profile);
        var dock=new SharingWindow(null,preferencesRoot:profile);dock.Show();Pump();
        try{
            Assert.True(dock.Topmost);Assert.False(dock.IsExpanded);Assert.Null(dock.Owner);
            var compact=(Button)dock.FindName("CompactToggle");
            foreach(int percent in new[]{100,110,115,120,125,130,140,150,160,175,180,200,225,250,275,300,325,350,375,400,425,450,475,500}){
                // Use the shipping button template at fractional DPI without changing Windows settings.
                var factor=Math.Round(percent*.96)/96;
                var rootVisual=new Border{UseLayoutRounding=true};
                var button=new Button{Template=compact.Template,Padding=new Thickness(0)};
                rootVisual.Child=button;
                button.ApplyTemplate();
                VisualTreeHelper.SetRootDpi(rootVisual,new DpiScale(factor,factor));
                foreach(var width in new[]{32d,72d,32d}){
                    var size=new Size(Math.Round(width*factor)/factor,Math.Round(42*factor)/factor);
                    rootVisual.Measure(size);rootVisual.Arrange(new Rect(size));rootVisual.UpdateLayout();
                    Assert.Equal(factor,VisualTreeHelper.GetDpi(button).DpiScaleX,5);
                    foreach(double px in new[]{.5,Math.Round(width*factor)/2,Math.Round(width*factor)-.5})
                        Assert.True(VisualTreeHelper.HitTest(button,new Point(px/factor,size.Height/2))!=null,$"Scale {percent} width {width} px {px} actual {button.ActualWidth}");
                }
            }
            foreach(var x in new[]{.1,compact.ActualWidth/2,compact.ActualWidth-.1}){
                var hit=compact.InputHitTest(new Point(x,compact.ActualHeight/2));
                Assert.NotNull(hit);
            }
            // A real foreground change while pumping is a *new* deactivation,
            // unlike the simulated queued callback below. Count only stable opens.
            int deactivations=0,stableOpens=0;
            dock.Deactivated+=(_,_)=>++deactivations;
            for(int i=0;i<8 && stableOpens<4;i++){
                // A delayed deactivation from the compact state must not undo a fresh open.
                typeof(SharingWindow).GetMethod("OnDockDeactivated",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(dock,[dock,EventArgs.Empty]);
                compact.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(dock.IsExpanded,$"Compact click {i} did not open chat");
                int beforePump=deactivations;
                Pump();
                if(deactivations!=beforePump && !dock.IsActive){
                    Assert.False(dock.IsExpanded);
                    continue;
                }
                Assert.True(dock.IsExpanded,$"Chat collapsed after click {i}, active={dock.IsActive}");
                Assert.True(dock.ActualWidth>compact.ActualWidth);
                dock.CollapsePanel();Pump();Assert.False(dock.IsExpanded);
                ++stableOpens;
            }
            Assert.Equal(4,stableOpens);
            dock.ExpandChat();Pump();Capture(dock,Path.Combine(output,"dock-expanded.png"));
            var pin=(Button)dock.FindName("PinButton");
            System.Windows.Shapes.Path Glyph(Button button){
                Assert.Equal(20d,button.ActualWidth);
                Assert.Equal(20d,button.ActualHeight);
                var glyph=Assert.IsType<System.Windows.Shapes.Path>(button.Template.FindName("Glyph",button));
                Assert.Equal(button.Name=="CloseDockButton"?1.1:0.9,glyph.StrokeThickness);
                return glyph;
            }
            Assert.Equal(35d,Assert.IsType<RotateTransform>(Glyph(pin).RenderTransform).Angle);
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));dock.CollapsePanel();Assert.True(dock.IsExpanded);
            Pump();
            Assert.Equal(0d,Assert.IsType<RotateTransform>(Glyph(pin).RenderTransform).Angle);
            Assert.NotNull(Glyph(pin).Fill);
            var minus=(Button)dock.FindName("PanelToggle");
            var close=(Button)dock.FindName("CloseDockButton");
            Assert.Equal(0d,Glyph(minus).Data.Bounds.Height);
            Assert.Equal(6d,Glyph(close).Data.Bounds.Width);
            Assert.Equal(6d,Glyph(close).Data.Bounds.Height);
            Assert.True(minus.IsEnabled);Assert.True(close.IsEnabled);
            // Briefly prevent replacement of this synthetic profile. The click
            // must still collapse immediately and persist after the reader exits.
            Assert.True(DockPreferences.Load(profile).Expanded);
            using(var reader=File.Open(Path.Combine(profile,"dock-ui.json"),FileMode.Open,FileAccess.Read,FileShare.Read)){
                minus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(dock.IsExpanded);
                Assert.True(DockPreferences.Load(profile).Expanded);
            }
            Pump();
            Assert.False(DockPreferences.Load(profile).Expanded);
            Assert.False(dock.IsExpanded);Assert.True(dock.IsVisible);
            dock.ExpandChat();close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Assert.False(dock.IsVisible);dock.ExpandChat();Pump();
            pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dock.CollapsePanel();Pump();Capture(dock,Path.Combine(output,"dock-compact.png"));
            Assert.True(dock.Topmost);Assert.False(DockPreferences.Load(profile).Expanded);Assert.Equal("right",DockPreferences.Load(profile).Edge);
        }finally{dock.CloseFromEngine();}
        var restored=new SharingWindow(null,preferencesRoot:profile);restored.Show();Pump();Assert.True(restored.Topmost);Assert.False(restored.IsExpanded);restored.CloseFromEngine();
        var partners=new PartnerStore(new LocalStore(profile));partners.Connected("12345678");partners.Connected("87654321");
        string selected="";var history=new PartnersWindow(partners,id=>selected=id);history.Show();Pump();
        try{
            ((TextBox)history.FindName("Search")).Text="1234";Pump();var list=(ListBox)history.FindName("Partners");Assert.Single(list.Items);list.SelectedIndex=0;
            typeof(PartnersWindow).GetMethod("Choose",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(history,[history,new RoutedEventArgs()]);Assert.Equal("12345678",selected);
        }finally{history.Close();}
    }
    private static void CaptureXaml(string path,string output){
        var xml=XDocument.Load(path);XNamespace x="http://schemas.microsoft.com/winfx/2006/xaml";
        xml.Root!.Attribute(x+"Class")?.Remove();
        foreach(var node in xml.DescendantsAndSelf())foreach(var attribute in node.Attributes().Where(a=>a.Name.LocalName is "Click" or "PasswordChanged" or "TextChanged").ToArray())attribute.Remove();
        XNamespace ns="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        foreach(var image in xml.Descendants(ns+"Image"))image.SetAttributeValue("Source","pack://application:,,,/3TViewer;component/Assets/Reference3TSoft.png");
        xml.Root.Attribute("Icon")?.Remove();
        var window=(Window)XamlReader.Parse(xml.ToString());
        var model=new MainViewModel(Path.Combine(Path.GetTempPath(),"unused-floating-snapshot"),Dispatcher.CurrentDispatcher);window.DataContext=model;
        var first=model.ShowCopyFeedback("old");
        var second=model.ShowCopyFeedback("new");
        Assert.False(first.IsEnabled);
        Assert.Equal(TimeSpan.FromSeconds(30),second.Interval);
        model.ExpireCopyFeedback(first);
        Assert.Equal("new",model.CopyFeedback);
        model.ExpireCopyFeedback(second);
        Assert.Empty(model.CopyFeedback);
        try{window.Show();Pump();Capture(window,output);}finally{window.Close();model.DisposeAsync().AsTask().GetAwaiter().GetResult();}
    }
    private static IEnumerable<XElement> DescendantsAndSelf(this XDocument xml)=>xml.Root!.DescendantsAndSelf();
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static void Capture(Window window,string path){window.UpdateLayout();var content=(FrameworkElement)window.Content;var dpi=VisualTreeHelper.GetDpi(window);var bitmap=new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth*dpi.DpiScaleX),(int)Math.Ceiling(content.ActualHeight*dpi.DpiScaleY),96*dpi.DpiScaleX,96*dpi.DpiScaleY,PixelFormats.Pbgra32);var background=new DrawingVisual();using(var drawing=background.RenderOpen())drawing.DrawRectangle((Brush)Application.Current.Resources["Page"],null,new Rect(0,0,content.ActualWidth,content.ActualHeight));bitmap.Render(background);bitmap.Render(content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(path);encoder.Save(file);}
}
