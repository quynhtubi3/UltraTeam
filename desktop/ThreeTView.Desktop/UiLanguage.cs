using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ThreeTView.Desktop;

internal static partial class UiLanguage
{
    internal static readonly string[] Codes = ["vi","en","zh-Hans","zh-Hant","ko","ja"];
    internal static readonly string[] Names = ["Tiếng Việt","English","简体中文","繁體中文","한국어","日本語"];
    internal static int Index { get; private set; }

    internal static int ReadIndex(string root)
    {
        try
        {
            var code = File.ReadAllText(Path.Combine(root,"language.txt")).Trim();
            return Math.Max(0, Array.IndexOf(Codes,code));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    internal static void Save(string root, int index)
    {
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root,"language.txt"),Codes[index]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Session only */ }
    }

    internal static void Load(string root) => Apply(ReadIndex(root));

    internal static void Apply(int index)
    {
        Index = index;
        var app = Application.Current;
        if (!app.Resources.Contains("UiTranslator")) app.Resources["UiTranslator"] = new LabelTranslator();
        for (int i=0;i<Rows.Length;i++) app.Resources["Ui"+i] = Rows[i][index];
        foreach (var window in app.Windows.OfType<Window>())
        {
            Refresh(window);
            // Before a window has a visual tree its content is only a logical child.
            if (VisualTreeHelper.GetChildrenCount(window)==0 && window.Content is FrameworkElement content)
                Refresh(content);
        }
    }

    // Refresh only status labels. Never rebind editable fields or the session data context.
    private static void Refresh(DependencyObject node)
    {
        void Update(DependencyProperty property)
        {
            var expr = BindingOperations.GetBindingExpression(node,property);
            if (expr?.ParentBinding.Converter is LabelTranslator) expr.UpdateTarget();
        }
        if (node is TextBlock) Update(TextBlock.TextProperty);
        if (node is TextBox { IsReadOnly:true }) Update(TextBox.TextProperty);
        if (node is FrameworkElement) Update(System.Windows.Automation.AutomationProperties.NameProperty);
        if (node is ContentControl) Update(ContentControl.ContentProperty);
        if (node is FrameworkElement) Update(FrameworkElement.ToolTipProperty);
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            Refresh(VisualTreeHelper.GetChild(node,i));
    }

    private static class Catalog
    {
        internal static readonly Dictionary<string,string[]> Labels = Rows.ToDictionary(row=>row[0],StringComparer.Ordinal);
    }

    internal static string Text(string key) =>
        Catalog.Labels.TryGetValue(key,out var row) ? row[Index] : key;

    internal static string Count(string key,int count) =>
        key=="3TViewer ({0} máy)" && Index==1 && count==1 ? "3TViewer (1 PC)" :
        key=="{0} tệp" && Index==1 && count==1 ? "1 file" : string.Format(Text(key),count);

    internal static string TranslateVideoStats(string stats) => Index==0 ? stats : stats
        .Replace("luồng giải mã",Text("luồng giải mã"))
        .Replace("luồng mã hóa",Text("luồng mã hóa"))
        .Replace("RTT chẩn đoán",Text("RTT chẩn đoán"));

    private sealed class LabelTranslator : IValueConverter
    {
        public object Convert(object value,Type targetType,object parameter,CultureInfo culture) =>
            parameter is "VideoStats" && value is string stats ? TranslateVideoStats(stats) :
            parameter is "Files" && value is int count ? Count("{0} tệp",count) :
            parameter is "RefreshOnly" ? value :
            value is string s ? Text(s) : value;
        public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture) => Binding.DoNothing;
    }
}
