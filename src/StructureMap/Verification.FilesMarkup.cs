using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using StructureMap.Core;

namespace StructureMap;

internal static partial class Verification
{
    internal static void VerifyFilesAndMarkup(string output)
    {
        Directory.CreateDirectory(output);
        var external=Path.Combine(output,"source outside library.structmap");
        var doc=DiagramDocument.Empty();
        doc.Title="Release verification · Render flow";
        var page=doc.Pages[0];
        var first=new DiagramNode { Title="Prepared geometry", X=160, Y=155 };
        var second=new DiagramNode { Title="Output", X=490, Y=150 };
        page.Nodes.AddRange([first,second]);
        var edge=page.Connect(first.Id,second.Id);
        DocumentFile.Write(external,doc);
        var original=File.ReadAllBytes(external);
        var window=new MainWindow(confirmClose:false);
        Layout(window);
        window.OpenPath(external);
        Require(Equals(window.FileLocationButton.Content,UiStrings.T("导入副本 · 未保存")),"External import save status.");
        Require(window.FileLocationButton.ToolTip?.ToString()?.Contains(external)==true,"Import origin isn't shown.");
        var canvas=window.CanvasView;
        canvas.Snap=false;
        canvas.SmartAlign=false;
        canvas.Mode=Tool.Region;
        var start=canvas.ToScreen(new(120,100));
        var finish=canvas.ToScreen(new(735,281));
        Require(canvas.BeginPrimary(start,false),"Region cannot be drawn.");
        canvas.EndPointer(finish);
        var frame=canvas.Page!.Nodes.Single(n=>n.Kind==NodeKind.Region);
        Require(frame.Bounds.Contains(new(200,200)) && frame.Bounds.Contains(new(600,230)),"Frame failed to enclose nodes.");
        var point=canvas.ToScreen(new(230,175));
        Require(canvas.BeginPrimary(point,false),"A frame's interior swallowed an underlying click.");
        canvas.EndPointer(point);
        Require(canvas.Nodes.SetEquals([first.Id]),"An underlying node was not selectable.");
        var top=canvas.ToScreen(new(frame.X+60,frame.Y+14));
        var moved=top+new Pt(42,24);
        Require(canvas.BeginPrimary(top,false),"Frame heading did not start a drag.");
        canvas.EndPointer(moved);
        Require(canvas.Page.Nodes.Single(n=>n.Id==first.Id).X>first.X,"Moving the frame did not carry its contents.");
        Require(canvas.Page.Edges.Single().Id==edge.Id,"Markup changed a connection.");
        window.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(canvas.Page!.Nodes.Single(n=>n.Id==first.Id).X==first.X,"Undo did not restore the group drag.");
        canvas.Mode=Tool.Annotation;
        canvas.BeginPrimary(canvas.ToScreen(new(415,400)),false);
        var annotation=canvas.Page!.Nodes.Single(n=>n.Kind==NodeKind.Annotation);
        annotation.Title="Verify group notes";
        annotation.Notes="Alpha pass\nSecond line remains on canvas.\n関係は維持 / 连线不改变";
        annotation.MarkupColor=2;
        window.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var status=window.FileLocationButton.ToolTip?.ToString()??"";
        var local=MainWindow.Library.List().First(p=>p.Title==doc.Title).Path;
        Require(File.Exists(local)&&status.Contains(local),"Project did not save to the shown destination.");
        Require(window.FileLocationButton.Content?.ToString()?.StartsWith(UiStrings.F("已保存 {0}",""),StringComparison.Ordinal)==true,
            "Successful save did not display a confirmation.");
        Require(original.SequenceEqual(File.ReadAllBytes(external)),"Import overwrote the original file.");
        var saved=DocumentFile.Read(local);
        Require(saved.Pages[0].Nodes.Any(n=>n.Kind==NodeKind.Region) && saved.Pages[0].Nodes.Single(n=>n.Kind==NodeKind.Annotation).MarkupColor==2,
            "Markups did not survive re-open.");
        var next=new EditSession(saved);
        next.Document.Title="Renamed";
        next.Commit();
        var invalid=Path.Combine(output,"nonexistent destination","new.structmap");
        bool failed=false;
        try { MainWindow.SaveDocumentFile(next,invalid); }
        catch(IOException) { failed=true; }
        Require(failed && next.Dirty && DocumentFile.Read(local).Title==doc.Title,"An unsuccessful save marked edits saved or replaced an original.");
        var copy=Path.Combine(output,"selected save folder", "Saved project.structmap");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        Require(MainWindow.SaveDocumentFile(next,copy)==copy && !next.Dirty && DocumentFile.Read(copy).Title=="Renamed",
            "Saving at a chosen location did not round-trip.");
        window.SetDocument(DocumentFile.Read(copy),copy);
        Require(window.FileLocationButton.ToolTip?.ToString()?.Contains(copy)==true,"Reopened path not shown.");
        canvas.Mode=Tool.Rectangle;
        var at=canvas.ToScreen(new(35,560));
        canvas.BeginPrimary(at,false); canvas.EndPointer(at+new Pt(143,61));
        Require(Equals(window.FileLocationButton.Content,UiStrings.T("有未保存修改")),"Existing file did not show dirty state.");
        window.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(DocumentFile.Read(copy).Pages[0].Nodes.Any(n=>n.Kind==NodeKind.TextBox),"Ctrl+S equivalent didn't update the bound external file.");
        var image=Path.Combine(output,"markup.svg");
        var png=Path.Combine(output,"markup.png");
        DiagramExport.Write(image,saved.Pages[0],true);
        DiagramExport.Write(png,saved.Pages[0],false);
        var xml=XDocument.Load(image);
        Require(xml.Descendants().Any(x=>x.Name.LocalName=="text" && x.Value=="Alpha pass") &&
            xml.Descendants().Any(x=>x.Name.LocalName=="text" && x.Value.Contains("Second line")),"SVG omitted multiline annotation text.");
        var md=DiscussionExport.Build(saved);
        Require(md.Contains("Alpha pass") && !md.Split("flowchart TD")[1].Split("~~~")[0].Contains("Verify group notes"),
            "Markdown omitted annotative text or included it as a flow node.");
        File.WriteAllText(Path.Combine(output,"files-markup.txt"),
            $"PASS {UiStrings.Language}: region drag, underlying selection, group undo, multiline annotation, clipboard-ready schema, import preserved, actual save destination, external reopen, failed save dirty, SVG/PNG/Markdown");
    }
}
