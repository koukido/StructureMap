using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StructureMap;

public partial class MainWindow
{
    internal static string BuildVersion { get; } = typeof(MainWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ??
        typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "未编号";

    private void ShowVersionClick(object sender,RoutedEventArgs e)
    {
        using var source = typeof(MainWindow).Assembly.GetManifestResourceStream("StructureMap.ChangeLog.md");
        using var reader = source is null ? null : new StreamReader(source);
        var notes = reader?.ReadToEnd() ?? "此版本没有更新记录。";
        var text = new TextBlock { Text=notes,TextWrapping=TextWrapping.Wrap,Padding=new(22,17,22,22),
            FontFamily=new FontFamily("Microsoft YaHei UI, Segoe UI"),FontSize=13 };
        var dialog = new Window
        {
            Owner=this, Title=$"StructureMap v{BuildVersion} · 版本记录",
            WindowStartupLocation=WindowStartupLocation.CenterOwner, Width=620, Height=420,
            Content=new ScrollViewer { Content=text, VerticalScrollBarVisibility=ScrollBarVisibility.Auto }
        };
        dialog.ShowDialog();
    }
}
