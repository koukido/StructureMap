using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using StructureMap.Core;

namespace StructureMap;

internal sealed class ProjectPicker : Window
{
    private readonly ProjectLibrary _library;
    private readonly string? _active;
    private readonly ListBox _list = new() { DisplayMemberPath = nameof(StoredProject.Caption), MinHeight=170 };
    private readonly TextBlock _message = new() { Foreground = GraphPainter.Muted, TextWrapping=TextWrapping.Wrap, Margin=new(0,0,0,10) };
    private readonly Button _open;
    private readonly Button _delete;
    public DiagramDocument? Document { get; private set; }
    public string? SavedPath { get; private set; }
    internal bool LanguageChanged { get; private set; }

    public ProjectPicker(ProjectLibrary library, string? active = null, bool reloadLanguage = false)
    {
        _library = library;
        _active = active;
        Title = UiStrings.T("项目库");
        Width = 590;
        Height = 410;
        MinWidth = 500;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = UiLanguage.Font;
        Background = GraphPainter.ColorOf("#F5F7FA");
        var panel = new DockPanel { Margin=new(20) };
        var top = new StackPanel();
        var heading=new DockPanel();
        var language=new Button { Content=UiStrings.T("语言"),Margin=new(8,0,0,0) };
        language.Click+=(_,_)=>UiLanguage.ShowMenu(language,this,reloadLanguage ? _ =>
        {
            LanguageChanged=true;
            DialogResult=false;
        } : null);
        DockPanel.SetDock(language,Dock.Right);
        heading.Children.Add(language);
        heading.Children.Add(new TextBlock { Text=UiStrings.T("项目库"),FontSize=21,FontWeight=FontWeights.SemiBold });
        top.Children.Add(heading);
        top.Children.Add(new TextBlock { Text=library.Root,TextTrimming=TextTrimming.CharacterEllipsis,
            ToolTip=library.Root, Foreground=GraphPainter.Muted, Margin=new(0,6,0,13) });
        top.Children.Add(_message);
        DockPanel.SetDock(top,Dock.Top);
        panel.Children.Add(top);

        var commands = new WrapPanel { Margin=new(0,14,0,0) };
        DockPanel.SetDock(commands,Dock.Bottom);
        commands.Children.Add(DialogUi.Button(UiStrings.T("新建项目"),() => Choose(DiagramDocument.Empty(),null)));
        commands.Children.Add(DialogUi.Button(UiStrings.T("查看示例"),() => Choose(Sample.Create(),null)));
        commands.Children.Add(DialogUi.Button(UiStrings.T("导入文件"),Import));
        _delete = DialogUi.Button(UiStrings.T("删除"),Delete);
        commands.Children.Add(_delete);
        _open = DialogUi.Button(UiStrings.T("打开"),Open);
        _open.IsDefault = true;
        commands.Children.Add(_open);
        panel.Children.Add(commands);
        AutomationProperties.SetName(_list,UiStrings.T("最近保存的项目"));
        _list.SelectionChanged += (_,_) => UpdateCommands();
        _list.MouseDoubleClick += (_,e) => { if (ItemsControl.ContainerFromElement(_list,e.OriginalSource as DependencyObject) is ListBoxItem) Open(); };
        panel.Children.Add(_list);
        Content = panel;
        Reload();
    }

    private StoredProject? Selected => _list.SelectedItem as StoredProject;
    private bool IsOpenProject(StoredProject project) => string.Equals(project.Path,_active,StringComparison.OrdinalIgnoreCase);

    private void Reload()
    {
        try
        {
            var list = _library.List();
            _list.ItemsSource = list;
            _message.Text = list.Count==0 ? UiStrings.T("还没有保存的项目") : UiStrings.T("最近保存");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _message.Text=e.Message; }
        UpdateCommands();
    }
    private void UpdateCommands()
    {
        _open.IsEnabled = Selected is not null;
        _delete.IsEnabled = Selected is { } project && !IsOpenProject(project);
    }
    private void Choose(DiagramDocument doc,string? path)
    {
        Document = doc;
        SavedPath = path;
        DialogResult = true;
    }
    private void Open() { if (Selected is { } project) Read(project.Path,true); }
    private void Import()
    {
        var dialog = new OpenFileDialog { Title=UiStrings.T("导入结构图项目"),CheckFileExists=true,
            Filter=UiStrings.T("结构图项目 (*.structmap;*.json)|*.structmap;*.json") };
        if (dialog.ShowDialog(this)==true) Read(dialog.FileName,false);
    }
    private void Read(string path,bool managed)
    {
        try { Choose(DocumentFile.Read(path),managed ? path : null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        { DialogUi.Error(this,e.Message); }
    }
    private void Delete()
    {
        if (Selected is not { } entry || IsOpenProject(entry)) return;
        if (MessageBox.Show(this,UiStrings.F("确定从项目库永久删除「{0}」吗？\n\n{1}", entry.Title, entry.Path),
            UiStrings.T("删除项目"),MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        try { _library.Delete(entry.Path); Reload(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        { DialogUi.Error(this,e.Message); }
    }
}

internal sealed class ExportPicker : Window
{
    private readonly List<(DiagramPage Page, CheckBox Check)> _pages = [];
    private readonly CheckBox _png = new() { Content=UiStrings.T("当前画面 PNG"),IsChecked=true,Margin=new(0,0,14,7) };
    private readonly CheckBox _svg = new() { Content=UiStrings.T("当前画面 SVG"),Margin=new(0,0,14,7) };
    private readonly CheckBox _json = new() { Content="JSON",Margin=new(0,0,18,0) };
    private readonly CheckBox _discussion = new() { Content=UiStrings.T("AI 讨论资料（Markdown）"),Margin=new(0,0,12,7) };
    private readonly Button _confirm;
    public ExportFormats Formats { get; private set; }
    public Guid[] Pages { get; private set; } = [];

    public ExportPicker(DiagramDocument document, Guid current, string destination)
    {
        Title=UiStrings.T("批量导出");
        Width=510; Height=470; MinWidth=460; MinHeight=380;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        FontFamily=UiLanguage.Font;
        Background=GraphPainter.ColorOf("#F5F7FA");
        var panel=new DockPanel { Margin=new(20) };
        var header=new StackPanel();
        header.Children.Add(new TextBlock { Text=UiStrings.T("导出格式"),FontWeight=FontWeights.SemiBold,FontSize=16 });
        var formats=new WrapPanel { Margin=new(0,12,0,4) };
        foreach (var box in new[] { _png,_svg,_discussion,_json })
        {
            formats.Children.Add(box);
            box.Click+=(_,_)=>Update();
        }
        _discussion.Click += (_,_) =>
        {
            if (_discussion.IsChecked==true) _png.IsChecked=_svg.IsChecked=_json.IsChecked=false;
            Update();
        };
        header.Children.Add(formats);
        header.Children.Add(new TextBlock { Text=UiStrings.T("AI 资料包含完整子图；下方图页选择只用于 JSON。"),Foreground=GraphPainter.Muted,
            TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,10) });
        header.Children.Add(new TextBlock { Text=UiStrings.T("JSON 图页"),FontWeight=FontWeights.SemiBold,FontSize=16 });
        var select=new StackPanel { Orientation=Orientation.Horizontal,Margin=new(0,8,0,8) };
        select.Children.Add(DialogUi.Button(UiStrings.T("当前页"),()=>Select(p=>p.Id==current)));
        select.Children.Add(DialogUi.Button(UiStrings.T("全部图页"),()=>Select(_=>true)));
        select.Children.Add(DialogUi.Button(UiStrings.T("清除选择"),()=>Select(_=>false)));
        header.Children.Add(select);
        DockPanel.SetDock(header,Dock.Top);
        panel.Children.Add(header);

        var footer = new StackPanel { Margin = new(0,10,0,0) };
        footer.Children.Add(new TextBlock { Text=destination,ToolTip=destination,
            TextTrimming=TextTrimming.CharacterEllipsis,Foreground=GraphPainter.Muted,Margin=new(0,0,0,9) });
        var actions = new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right };
        var cancel = DialogUi.Button(UiStrings.T("取消"),()=>DialogResult=false);
        cancel.IsCancel=true;
        actions.Children.Add(cancel);
        _confirm=DialogUi.Button(UiStrings.T("导出"),Confirm);
        _confirm.IsDefault=true;
        actions.Children.Add(_confirm);
        footer.Children.Add(actions);
        DockPanel.SetDock(footer,Dock.Bottom);
        panel.Children.Add(footer);
        var list = new StackPanel { Margin = new(8) };
        foreach (var page in document.Pages)
        {
            var box = new CheckBox { Content=new TextBlock { Text=page.Title,TextWrapping=TextWrapping.Wrap },
                IsChecked=page.Id==current,Margin=new(4,5,4,5) };
            box.Click+=(_,_)=>Update();
            list.Children.Add(box);
            _pages.Add((page,box));
        }
        panel.Children.Add(new Border { Background=System.Windows.Media.Brushes.White,BorderBrush=GraphPainter.ColorOf("#DFE5E9"),
            BorderThickness=new(1),Child=new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto } });
        Content=panel;
        Update();
    }

    private void Select(Func<DiagramPage,bool> match)
    {
        foreach (var (page,box) in _pages) box.IsChecked = match(page);
        Update();
    }
    private void Update() => _confirm.IsEnabled = _png.IsChecked==true || _svg.IsChecked==true || _discussion.IsChecked==true ||
        (_json.IsChecked==true && _pages.Any(p=>p.Check.IsChecked==true));

    private void Confirm()
    {
        Pages = _pages.Where(p=>p.Check.IsChecked==true).Select(p=>p.Page.Id).ToArray();
        Formats = (_png.IsChecked==true ? ExportFormats.ViewPng : 0)
                | (_svg.IsChecked==true ? ExportFormats.ViewSvg : 0)
                | (_discussion.IsChecked==true ? ExportFormats.Discussion : 0)
                | (_json.IsChecked==true && Pages.Length>0 ? ExportFormats.Json : 0);
        if (Formats != 0) DialogResult=true;
    }
}

internal static class DialogUi
{
    public static Button Button(string caption, Action action)
    {
        var b = new Button { Content=caption,Padding=new(10,4,10,4),Margin=new(0,0,7,0) };
        b.Click+=(_,_)=>action();
        return b;
    }

    public static void Error(Window owner,string error) =>
        MessageBox.Show(owner,error,UiStrings.T("操作未完成"),MessageBoxButton.OK,MessageBoxImage.Warning);
}
