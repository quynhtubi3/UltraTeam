using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ThreeTView.Desktop.Views;

public sealed class UnreadDisc:FrameworkElement {
    public static readonly DependencyProperty LabelProperty=DependencyProperty.Register(nameof(Label),typeof(string),typeof(UnreadDisc),new FrameworkPropertyMetadata("",FrameworkPropertyMetadataOptions.AffectsRender));
    public string Label {get=>(string)GetValue(LabelProperty);set=>SetValue(LabelProperty,value);}
    private static readonly System.Windows.Media.Brush Fill=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(180,35,52));
    static UnreadDisc(){Fill.Freeze();}
    protected override void OnRender(System.Windows.Media.DrawingContext dc){
        var center=new Point(RenderSize.Width/2,RenderSize.Height/2);
        var radius=Math.Min(center.X,center.Y);
        dc.DrawEllipse(Fill,null,center,radius,radius);
        var text=new System.Windows.Media.FormattedText(Label,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new System.Windows.Media.Typeface(new System.Windows.Media.FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),10,System.Windows.Media.Brushes.White,System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var ink=text.BuildGeometry(new Point());
        if(ink.Bounds.IsEmpty)return;
        dc.PushTransform(new System.Windows.Media.TranslateTransform(center.X-ink.Bounds.Left-ink.Bounds.Width/2,center.Y-ink.Bounds.Top-ink.Bounds.Height/2));
        dc.DrawGeometry(System.Windows.Media.Brushes.White,null,ink);dc.Pop();
    }
}
public partial class ChatHoverPreview : UserControl {
    private readonly DispatcherTimer hover = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Window? owner;
    private bool followLatest;

    public ChatHoverPreview() {
        InitializeComponent();
        hover.Tick += (_, _) => {
            hover.Stop();
            Preview.IsOpen = IsVisible && (Anchor.IsMouseOver || Card.IsMouseOver);
        };
        Loaded += (_, _) => {
            owner = Window.GetWindow(this);
            if (owner != null) owner.Deactivated += Dismiss;
        };
        Unloaded += (_, _) => {
            if (owner != null) owner.Deactivated -= Dismiss;
            owner = null;
            Dismiss(this, EventArgs.Empty);
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Dismiss(this, EventArgs.Empty); };
        DataContextChanged += (_, _) => Dismiss(this, EventArgs.Empty);
    }

    private void Dismiss(object? sender, EventArgs e) {
        hover.Stop();
        Preview.IsOpen = false;
    }

    private void EnterPreview(object sender, MouseEventArgs e) {
        hover.Stop();
        if (!Preview.IsOpen) hover.Start();
    }

    private void LeavePreview(object sender, MouseEventArgs e) {
        hover.Stop();
        if (Preview.IsOpen) hover.Start();
    }

    private void SuppressTabTip(object sender, ToolTipEventArgs e) => e.Handled = true;

    private void Opened(object? sender, EventArgs e) {
        followLatest = true;
        Transcript.UpdateLayout();
        Transcript.ScrollToTop();
    }

    private void TranscriptChanged(object sender, ScrollChangedEventArgs e) {
        if (!Preview.IsOpen) return;
        if (e.ExtentHeightChange != 0 && followLatest) Transcript.ScrollToTop();
        else followLatest = Transcript.VerticalOffset <= 1;
    }
}
