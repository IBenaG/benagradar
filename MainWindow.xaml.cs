using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Astra;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer render = new(DispatcherPriority.Render);
    private readonly DispatcherTimer save = new() { Interval=TimeSpan.FromMilliseconds(350) };
    private readonly Overlay overlay = new();
    private readonly AudioMonitor? monitor;
    private readonly bool inspect;
    private Settings options = new();
    private bool loading = true, closing, dirty = true, activeFrame, mono, previewInitialized;
    private MonitorState? previous;
    private long startDemo;
    private Analyzer? demo;
    private SignalGenerator? generator;
    private readonly float[] demoAudio = new float[960];
    private int demoTime;
    private IntPtr hwnd;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd,int id);

    public MainWindow(bool inspect)
    {
        this.inspect = inspect;
        InitializeComponent();
        double ratio = Math.Min(1,Math.Min((SystemParameters.WorkArea.Width-14)/1000,(SystemParameters.WorkArea.Height-12)/702));
        Width = 1000 * ratio;
        Height = 702 * ratio;
        Sources.ItemsSource = Source.List();
        Positions.ItemsSource = new[] {"Nişangâhın iki yanı","Üst orta","Sol üst","Sağ üst"};
        LoadOptions(inspect ? new Settings() : Settings.Read());
        if (!inspect) monitor = new AudioMonitor(options.Input,options.Sensitivity);
        save.Tick += (_,_)=>SaveOptions();
        render.Tick += (_,_)=>Tick();
        render.Interval = TimeSpan.FromMilliseconds(35);
        Loaded += (_,_) =>
        {
            if (inspect) { Inspect(); return; }
            Tick();
            render.Start();
        };
        StateChanged += (_,_) =>
        {
            dirty = true;
            if (WindowState == WindowState.Normal && demo != null) EndDemo(false);
        };
        IsVisibleChanged += (_,_)=>dirty = true;
        Activated += (_,_)=>dirty = true;
        Deactivated += (_,_)=>dirty = true;
        PreviewKeyDown += (_,e) => { if (e.Key == Key.Escape && HelpPanel.IsVisible) CloseHelp(this,new RoutedEventArgs()); };
        Closed += (_,_) =>
        {
            closing = true;
            render.Stop();
            if (save.IsEnabled) SaveOptions();
            UnregisterHotKey(hwnd,1);
            UnregisterHotKey(hwnd,2);
            overlay.Close();
            monitor?.Dispose();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        hwnd = new WindowInteropHelper(this).Handle;
        if (inspect) return;
        HwndSource.FromHwnd(hwnd)?.AddHook(OnMessage);
        const uint mods = 0x4003; // Ctrl + Alt + no-repeat
        if (!RegisterHotKey(hwnd,1,mods,0x77)) HotHide.Text = "Kısayol kullanımda";
        if (!RegisterHotKey(hwnd,2,mods,0x78)) HotPanel.Text = "Kısayol kullanımda";
    }

    private IntPtr OnMessage(IntPtr handle,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if (msg != 0x0312) return IntPtr.Zero;
        if (w.ToInt32() == 1)
        {
            if (demo != null) EndDemo(true);
            else { Enabled.IsChecked = Enabled.IsChecked != true; Changed(this,new RoutedEventArgs()); }
            handled = true;
        }
        if (w.ToInt32() == 2) { RestorePanel(); handled = true; }
        return IntPtr.Zero;
    }

    private void LoadOptions(Settings s)
    {
        loading = true;
        var inputs = (List<Source>)Sources.ItemsSource;
        if (!string.IsNullOrEmpty(s.Input) && inputs.TrueForAll(d=>d.Key != s.Input))
        {
            inputs.Add(new Source(s.Input,"Bağlı olmayan ses çıkışı"));
            Sources.Items.Refresh();
        }
        Sources.SelectedItem = inputs.FirstOrDefault(a=>a.Key == s.Input) ?? inputs[0];
        Positions.SelectedIndex = Math.Clamp(s.Position,0,3);
        Sensitivity.Value = s.Sensitivity;
        MarkerSize.Value = s.Size;
        Hold.Value = s.Hold;
        Enabled.IsChecked = s.Enabled;
        Types.IsChecked = s.Types;
        Middle.IsChecked = s.Middle;
        OnlyTypes.IsChecked = s.OnlyTypes;
        loading = false;
        ReadOptions();
    }

    private void ReadOptions()
    {
        OnlyTypes.IsEnabled = Types.IsChecked == true;
        OnlyTypes.Opacity = OnlyTypes.IsEnabled ? 1 : 0.45;
        if (!OnlyTypes.IsEnabled) OnlyTypes.IsChecked=false;
        options = new Settings((Sources.SelectedItem as Source)?.Key ?? "auto",
            Positions.SelectedIndex,(int)Sensitivity.Value,(int)MarkerSize.Value,(int)Hold.Value,
            Enabled.IsChecked == true,Types.IsChecked == true,Middle.IsChecked == true,OnlyTypes.IsChecked==true);
        SenseValue.Text = $"%{options.Sensitivity}";
        SizeValue.Text = $"%{options.Size}";
        TimeValue.Text = $"{options.Hold} ms";
        monitor?.Configure(options.Input,options.Sensitivity);
        dirty = true;
    }

    private void SaveOptions()
    {
        save.Stop();
        if (!inspect && !options.Write()) Footer.Text = "Ayarlar kaydedilemedi";
    }

    private void Changed(object sender,RoutedEventArgs e)
    {
        if (loading) return;
        ReadOptions();
        save.Stop();
        save.Start();
        if (IsLoaded && !inspect) Tick();
    }
    private void Reset(object sender,RoutedEventArgs e)
    {
        LoadOptions(new Settings());
        Changed(sender,e);
    }

    private void Tick()
    {
        long now = Environment.TickCount64;
        var state = monitor?.State ?? new MonitorState(Mode.Waiting,"PUBG veya CS2 bekleniyor","Oyunu açtığında otomatik bağlanır.");
        if (demo != null)
        {
            if (now-startDemo >= SignalGenerator.Duration) EndDemo(true);
            else
            {
                while (demoTime <= now-startDemo)
                {
                    generator!.Fill(demoAudio,demoTime);
                    demo.Push(demoAudio,startDemo+demoTime);
                    demoTime += 10;
                }
            }
        }

        var data = demo?.Snapshot ?? state.Audio?.Analyzer.Snapshot ?? default;
        var opt = options;
        if (opt.OnlyTypes)
        {
            static Cue Named(Cue c) => c.Kind == SoundKind.Generic ? default : c;
            data = data with { Left=Named(data.Left), Middle=Named(data.Middle), Right=Named(data.Right),Cursor=Named(data.Cursor) };
        }
        bool recent = now-data.Updated <= 170;
        bool equal = recent && data.Mono;
        bool visible = opt.Middle ? data.Cursor.Opacity(now,opt.Hold)>0 :
            data.Left.Opacity(now,opt.Hold) > 0 || data.Right.Opacity(now,opt.Hold) > 0;
        bool minimized = WindowState == WindowState.Minimized;
        bool active = demo != null || state.Mode == Mode.Listening;
        var interval = TimeSpan.FromMilliseconds(active ? 12 : 140);
        if (render.Interval != interval) render.Interval = interval;
        if (!minimized)
        {
            if (dirty || previous != state || equal != mono)
            {
                Status.Text = state.Title;
                Detail.Text = state.Detail;
                Detail.ToolTip = state.Detail;
                Light.Fill = state.Mode == Mode.Error ? Brushes.Salmon : state.Mode == Mode.Listening ? Paint.Mint : Paint.Amber;
                Caption.Text = !opt.Enabled ? "Gösterge gizli  ·  Ctrl + Alt + F8 ile aç" :
                    equal ? "Kanallar aynı  ·  Windows mono ses ayarını kontrol et" :
                    active ? "Yaklaşık yan açı  ·  Ön / arka belirsiz" : "0° merkez  ·  90° tam yan  ·  Açılar tahminidir";
                mono = equal;
                previous = state;
            }
            if (dirty || visible || activeFrame || !previewInitialized)
            {
                Preview.Update(data,now,opt.Hold,opt.Size/100.0,opt.Types,opt.Middle,!active);
                previewInitialized = true;
            }
            Levels.Set(recent ? data.LevelL : 0,recent ? data.LevelR : 0);
        }
        if (visible && (demo != null || (opt.Enabled && (minimized || !IsActive))))
            overlay.Update(data,now,opt);
        else if (overlay.IsVisible) overlay.Hide();
        activeFrame = visible;
        dirty = false;
    }

    private void TestOverlay(object sender,RoutedEventArgs e)
    {
        demo = new Analyzer(SignalGenerator.Rate,new Layout(2,3)) { Sensitivity=options.Sensitivity,PubgHrtf=true };
        generator = new SignalGenerator();
        demoTime = 0;
        startDemo = Environment.TickCount64;
        WindowState = WindowState.Minimized;
        Tick();
    }
    private void EndDemo(bool restore)
    {
        generator = null;
        demo = null;
        overlay.Hide();
        dirty = true;
        if (restore) RestorePanel();
    }
    internal void RestorePanel()
    {
        if (closing) return;
        if (demo != null) EndDemo(false);
        WindowState = WindowState.Normal;
        Activate();
        dirty = true;
    }
    private void MoveWindow(object sender,MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
    private void Minimize(object sender,RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Exit(object sender,RoutedEventArgs e) => Close();
    private void ShowHelp(object sender,RoutedEventArgs e) => HelpPanel.Visibility = Visibility.Visible;
    private void CloseHelp(object sender,RoutedEventArgs e) => HelpPanel.Visibility = Visibility.Collapsed;

    // Generate isolated window renders for UI regression checks without screen capture.
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(System.Drawing.Point pos);
    private async void Inspect()
    {
        Tick();
        void Export(string name)
        {
            Surface.UpdateLayout();
            var bmp = new RenderTargetBitmap(1000,702,96,96,PixelFormats.Pbgra32);
            bmp.Render(Surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(name+".png");
            encoder.Save(f);
        }
        Export("settings");
        Status.Text = "Sessiz deneme";
        Light.Fill = Paint.Mint;
        Detail.Text = "Sinyal testi";
        var t = Environment.TickCount64;
        var sample = new Frame(new(t,0.55f,SoundKind.Step,Angle:25,Timed:true),default,
            new(t,0.97f,SoundKind.Shot,Angle:75,Timed:true),0,0,t,false,new(t,0.8f,SoundKind.Step,Angle:7,Timed:true));
        Preview.Update(sample,t,550,1,true,true);
        Levels.Set(0.018f,0.23f);
        Export("test");
        HelpPanel.Visibility = Visibility.Visible;
        Export("help");
        if (Environment.GetCommandLineArgs().Contains("--verify-overlay"))
        {
            var prev = GetForegroundWindow();
            overlay.Update(sample,t,options);
            await Task.Delay(140);
            var window = new WindowInteropHelper(overlay).Handle;
            int style = GetWindowLongW(window,-20);
            var point = overlay.PointToScreen(new Point(overlay.ActualWidth/2+10,overlay.ActualHeight/2-85));
            var test = WindowFromPoint(new System.Drawing.Point((int)point.X,(int)point.Y));
            var passed = overlay.IsVisible && (style & 0x080800a8) == 0x080800a8 &&
                window != GetForegroundWindow() && test != window;
            var bmp = new RenderTargetBitmap(798,414,144,144,PixelFormats.Pbgra32);
            bmp.Render(overlay.View);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create("overlay.png");
            encoder.Save(file);
            overlay.Hide();
            File.WriteAllText("overlay-check.txt",$"PASS={passed}  style=0x{style:X8}  focusUnchanged={prev == GetForegroundWindow()}  passThrough={test != window}  visibleSize={overlay.ActualWidth}x{overlay.ActualHeight}  probe={point}");
        }
        Close();
    }
}
