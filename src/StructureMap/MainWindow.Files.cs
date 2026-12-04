using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using StructureMap.Core;

namespace StructureMap;

public partial class MainWindow
{
    private string? _importedFrom;
    private DateTime? _savedAt;
    private (DateTime LastWrite,long Length)? _savedStamp;

    private static (DateTime LastWrite,long Length)? SavedStamp(string? path)
    {
        if(path is null) return null;
        var info=new FileInfo(path);
        return info.Exists ? (info.LastWriteTimeUtc,info.Length) : null;
    }

    private void RecordSavedFile(string? path)
    {
        _savedStamp=SavedStamp(path);
        _savedAt=_savedStamp?.LastWrite.ToLocalTime();
    }

    private void RefreshFileStatus()
    {
        var active = _file;
        var dirty = _session.Dirty;
        bool missing = active is not null && !File.Exists(active);
        var state = missing ? UiStrings.T("原保存文件已找不到") :
            active is null ? (_importedFrom is not null ? UiStrings.T("导入副本 · 未保存") : UiStrings.T("尚未保存")) :
            dirty ? UiStrings.T("有未保存修改") :
            _savedAt is DateTime at ? UiStrings.F("已保存 {0}",at.ToString("HH:mm:ss")) : UiStrings.T("已保存");
        FileLocationButton.Content=state;
        FileLocationButton.Foreground=active is null || dirty || missing ? GraphPainter.MarkupInk(0) : GraphPainter.Accent;
        var location=active is not null ? active :
            _importedFrom is not null ? UiStrings.F("导入来源（不会覆盖）：{0}",_importedFrom) : "";
        FileLocationButton.ToolTip=state+(location.Length==0 ? "" : "\n"+location)+
            (active is null ? "\n"+UiStrings.F("首次保存到：{0}",Library.Root) : "")+
            "\n"+UiStrings.T("点击查看保存和定位选项");
        SaveButton.ToolTip=UiStrings.T("保存 (Ctrl+S)")+"\n"+(active ?? Library.Root);
    }

    private bool Save(bool asNew)
    {
        CanvasView.Focus();
        var path=_file;
        if (asNew)
        {
            var dialog=new SaveFileDialog { Title=UiStrings.T("另存为项目文件"), DefaultExt=".structmap",
                AddExtension=true, OverwritePrompt=true, Filter=UiStrings.T("结构图文件 (*.structmap)|*.structmap"),
                FileName=ProjectLibrary.SafeSegment(_session.Document.Title)+".structmap",
                InitialDirectory=path is not null ? Path.GetDirectoryName(path) :
                    Directory.Exists(Library.Root) ? Library.Root : null };
            if (dialog.ShowDialog(this)!=true) return false;
            path=dialog.FileName;
        }
        try
        {
            if (!asNew && path is not null && (_savedStamp is null || SavedStamp(path)!=_savedStamp))
            { ShowError(UiStrings.T("保存目标已被其他程序修改或移走。请另存为，避免覆盖原文件。")); return false; }
            if (path is not null && FindOpen(path) is { } other && other!=this)
            { ShowError(UiStrings.T("这个文件正在另一个窗口中编辑。请选择不同的文件。")); return false; }
            var saved=SaveDocumentFile(_session,path);
            _file=saved;
            _importedFrom=null;
            RecordSavedFile(saved);
            RefreshStatus();
            return true;
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException)
        { ShowError(UiStrings.T("保存失败。当前修改没有丢失。")+"\n\n"+ex.Message); return false; }
    }

    internal static string SaveDocumentFile(EditSession session,string? path,ProjectLibrary? library=null)
    {
        if (path is null) path=(library??Library).Save(session.Document);
        else
        {
            path=Path.GetFullPath(path);
            if (!string.Equals(Path.GetExtension(path),".structmap",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(UiStrings.T("请选择 .structmap 项目文件。"));
            DocumentFile.Write(path,session.Document);
        }
        session.MarkSaved();
        return path;
    }

    private void ProjectFileMenuClick(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu { PlacementTarget=FileLocationButton, Placement=PlacementMode.Top };
        Add(UiStrings.T("保存 (Ctrl+S)"),()=>Save(false));
        Add(UiStrings.T("另存为项目文件"),()=>Save(true));
        menu.Items.Add(new Separator());
        Add(UiStrings.T("在文件夹中显示"),()=>ProjectFilesUi.Reveal(this,_file!,select:true),_file is not null);
        Add(UiStrings.T("复制项目文件路径"),()=>ProjectFilesUi.CopyPath(this,_file!),_file is not null);
        Add(UiStrings.T("打开项目库文件夹"),()=>ProjectFilesUi.Reveal(this,Library.Root,select:false),
            Directory.Exists(Library.Root));
        menu.IsOpen=true;
        void Add(string title,Action action,bool enabled=true)
        {
            var item=new MenuItem { Header=title, IsEnabled=enabled };
            item.Click+=(_,_)=>action();
            menu.Items.Add(item);
        }
    }
}

internal static class ProjectFilesUi
{
    internal static void Reveal(Window owner,string path,bool select)
    {
        try
        {
            var full=Path.GetFullPath(path);
            if (select && !File.Exists(full) || !select && !Directory.Exists(full))
                throw new FileNotFoundException(UiStrings.F("找不到文件或文件夹：{0}",full));
            if (select)
                Process.Start(new ProcessStartInfo("explorer.exe","/select,\""+full+"\"") { UseShellExecute=true });
            else Process.Start(new ProcessStartInfo(full) { UseShellExecute=true });
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        { DialogUi.Error(owner,ex.Message); }
    }

    internal static void CopyPath(Window owner,string path)
    {
        try { Clipboard.SetText(path); }
        catch(System.Runtime.InteropServices.ExternalException ex) { DialogUi.Error(owner,ex.Message); }
    }
}
