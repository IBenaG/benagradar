using System.IO;
using System.Text.Json;
using System.Windows;

namespace Astra;

public partial class App : Application
{
    private EventWaitHandle? wake;
    private RegisteredWaitHandle? listener;
    private Mutex? instance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool inspect = e.Args.Contains("--inspect");
        if (!inspect)
        {
            instance = new Mutex(true, @"Local\AstraSoundRadar_1", out bool first);
            wake = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\AstraSoundRadar_UI_1");
            if (!first) { wake.Set(); Shutdown(); return; }
        }
        var window = new MainWindow(inspect);
        MainWindow = window;
        if (wake != null)
            listener = ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>Dispatcher.BeginInvoke(window.RestorePanel),null,-1,false);
        if(!inspect && e.Args.Contains("--minimized"))
        {
            window.ShowActivated=false;
            window.WindowState=WindowState.Minimized;
        }
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        wake?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}

internal sealed record Settings(string Input="auto",int Position=0,int Sensitivity=68,int Size=100,
    int Hold=550,bool Enabled=true,bool Types=true,bool Middle=true,bool OnlyTypes=false)
{
    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AstraSoundRadar");
    private static string FileName => Path.Combine(Folder,"settings.json");
    public static Settings Read()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName)) ?? new(); }
        catch { return new(); }
    }
    public bool Write()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(this));
            File.Move(FileName+".tmp", FileName,true);
            return true;
        }
        catch { return false; }
    }
}
