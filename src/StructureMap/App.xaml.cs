using System.IO;
using System.Windows;

namespace StructureMap;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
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
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ProjectPicker? picker = null;
        if (e.Args.Length == 0)
        {
            picker = new ProjectPicker(StructureMap.MainWindow.Library);
            if (picker.ShowDialog() != true) { Shutdown(); return; }
        }
        var window = new MainWindow();
        if (picker?.Document is { } document) window.SetDocument(document,picker.SavedPath);
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
        if (e.Args.Length == 1) window.OpenPath(e.Args[0]);
    }
}
