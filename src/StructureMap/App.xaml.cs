using System.IO;
using System.Windows;
using StructureMap.Core;

namespace StructureMap;

public partial class App : Application
{
    private LivePipe? _pipe;
    internal EditQueue? Edits { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        UiLanguage.Load();
        if (e.Args is ["--verify-files-markup",var filesOutput])
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            Directory.CreateDirectory(filesOutput);
            try { Verification.VerifyFilesAndMarkup(filesOutput); Shutdown(0); }
            catch(Exception ex) { File.WriteAllText(Path.Combine(filesOutput,"files-markup-failure.txt"),ex.ToString()); Shutdown(1); }
            return;
        }
        if (e.Args.Length == 2 && (e.Args[0] is "--demo-send" or "--queue-blender") && int.TryParse(e.Args[1],out var pid))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SendDemo(pid,e.Args[0] == "--queue-blender");
            return;
        }
        if (e.Args is ["--verify", var output])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { Verification.Run(output); Shutdown(0); }
            catch (Exception ex)
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "failure.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }
        if (e.Args is ["--verify-language", var locale, var languageOutput])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { Verification.VerifyLanguage(locale,languageOutput); Shutdown(0); }
            catch (Exception error)
            {
                Directory.CreateDirectory(languageOutput);
                File.WriteAllText(Path.Combine(languageOutput,"language-failure.txt"),error.ToString());
                Shutdown(1);
            }
            return;
        }
        if (e.Args is ["--verify-pacing",var pacingOutput])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = VerifyPacing(pacingOutput);
            return;
        }
        if (e.Args.Length>=3 && e.Args[0]=="--export-discussion")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { DiscussionExport.WriteSavedProjects(e.Args[1],e.Args.Skip(2)); Shutdown(0); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
                ArgumentException or System.Text.Json.JsonException)
            { Console.Error.WriteLine(error.Message); Shutdown(1); }
            return;
        }
        if (e.Args is ["--verify-port-pair",var leftTest,var rightTest,var report])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Directory.CreateDirectory(report);
            try { Verification.VerifyPortPair(leftTest,rightTest,report); Shutdown(0); }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(report,"port-pair-failure.txt"),error.ToString());
                Shutdown(1);
            }
            return;
        }
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (e.Args is ["--compare",var leftPath,var rightPath])
        {
            try
            {
                var a = Path.GetFullPath(leftPath);
                var b = Path.GetFullPath(rightPath);
                if (string.Equals(a,b,StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException(UiStrings.T("并排打开时请选择两个不同的项目。"));
                var first = DocumentFile.Read(a);
                var second = DocumentFile.Read(b);
                var left = new MainWindow();
                var right = new MainWindow();
                var library = StructureMap.MainWindow.Library;
                left.SetDocument(first,library.Manages(a) ? a : null);
                right.SetDocument(second,library.Manages(b) ? b : null);
                MainWindow = left;
                ShutdownMode = ShutdownMode.OnLastWindowClose;
                StructureMap.MainWindow.Tile(left,right);
                left.Show(); right.Show();
                Edits = new();
                _pipe = new(Dispatcher,Edits.Handle);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                MessageBox.Show(error.Message,UiStrings.T("不能并排打开项目"),MessageBoxButton.OK,MessageBoxImage.Warning);
                Shutdown(1);
            }
            return;
        }
        if (e.Args is ["--live-demo"] or ["--live-authoring"])
        {
            var left = new MainWindow();
            var right = new MainWindow();
            left.SetDocument(BlenderDemo.Blank("Cycles"),null);
            right.SetDocument(BlenderDemo.Blank("EEVEE"),null);
            left.EnableLive(true);
            right.EnableLive(true);
            MainWindow = left;
            ShutdownMode = ShutdownMode.OnLastWindowClose;
            StructureMap.MainWindow.Tile(left,right);
            if (e.Args[0] == "--live-demo") _ = new BlenderDemoSession(left,right);
            else
            {
                var plan = BlenderDemo.Build([left.DemoTarget.Page,right.DemoTarget.Page]);
                left.SetLiveLayout(plan.Layouts[0]);
                right.SetLiveLayout(plan.Layouts[1]);
            }
            left.Show();
            right.Show();
            Edits = new();
            if (e.Args[0] == "--live-authoring") Edits.Publish();
            _pipe = new(Dispatcher,Edits.Handle);
            return;
        }
        ProjectPicker? picker = null;
        if (e.Args.Length == 0)
        {
            do
            {
                picker = new ProjectPicker(StructureMap.MainWindow.Library,reloadLanguage:true);
                if (picker.ShowDialog() == true) break;
                if (!picker.LanguageChanged) { Shutdown(); return; }
            } while (picker.LanguageChanged);
        }
        var window = new MainWindow();
        if (picker?.Document is { } document) window.SetDocument(document,picker.SavedPath,picker.ImportedPath);
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        window.Show();
        Edits = new();
        _pipe = new(Dispatcher,Edits.Handle);
        if (e.Args is ["--new"]) window.SetDocument(DiagramDocument.Empty(),null);
        else if (e.Args.Length == 1) window.OpenPath(e.Args[0]);
    }

    private async Task SendDemo(int pid,bool queued)
    {
        try { await BlenderDemo.Run(pid,queued); Shutdown(0); }
        catch (Exception error)
        {
            // Separate sender, never overwrite or restart the running editor.
            MessageBox.Show(error.Message,UiStrings.T("实时演示未完成"),MessageBoxButton.OK,MessageBoxImage.Warning);
            Shutdown(1);
        }
    }

    private async Task VerifyPacing(string output)
    {
        try { await Verification.VerifyPacing(output); Shutdown(0); }
        catch (Exception error)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"pacing-failure.txt"),error.ToString());
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipe?.Dispose();
        base.OnExit(e);
    }
}
