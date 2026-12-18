using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Astra;

internal sealed class Overlay : Window
{
    private readonly RadarView radar = new() {IsOverlay = true};
    private IntPtr hwnd;
    private const int ExStyle = -20;
    private const int Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;
    private long refresh;
    private Settings? current;
    private Rect display;

    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr handle,int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr handle,int index,int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr handle,IntPtr insertAfter,
        int x,int y,int w,int h,uint flags);

    internal Overlay()
    {
        Title = "ASTRA • Gösterge";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        IsHitTestVisible = false;
        Content = radar;
        SourceInitialized += (_,_) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongW(hwnd,ExStyle,GetWindowLongW(hwnd,ExStyle) | Transparent | ToolWindow | NoActivate);
        };
    }

    internal void Update(Frame frame,long now,Settings opt)
    {
        var screen = new Rect(0,0,SystemParameters.PrimaryScreenWidth,SystemParameters.PrimaryScreenHeight);
        double scale = Math.Min(opt.Size/100.0,Math.Min(screen.Width/544,screen.Height/340));
        if (current != opt || display != screen)
        {
            Width = Math.Ceiling(532*scale);
            Height = Math.Ceiling(276*scale);
            Left = opt.Position switch { 2 => 8, 3 => screen.Width-Width-8, _ => (screen.Width-Width)/2 };
            Top = opt.Position == 0 ? (screen.Height-Height)/2 :
                Math.Clamp(screen.Height*0.19-Height/2,8,screen.Height-Height-8);
            current = opt;
            display = screen;
        }
        radar.Update(frame,now,opt.Hold,scale,opt.Types,opt.Middle);
        if (!IsVisible) { Show(); refresh = 0; }
        if (now >= refresh)
        {
            SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,0x13); // no move/size/activation
            refresh = now + 1300;
        }
    }
    internal RadarView View => radar;
}
