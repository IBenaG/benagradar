using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Astra;

internal static class Paint
{
    internal static SolidColorBrush Color(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
    public static readonly Brush Mint = Color("#55F1E1"), Amber = Color("#FFBA6D"), Ice = Color("#DBEEFF"),
        Ink = Color("#EB091421"), Shadow = Color("#D405101A"), Dim = Color("#84A0BA"), Rail = Color("#2A4052");
    private static readonly Typeface Font = new(new FontFamily("Segoe UI"), FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
    public static FormattedText Text(string text, double size, Brush color, double dpi) =>
        new(text, CultureInfo.GetCultureInfo("tr-TR"), FlowDirection.LeftToRight, Font,size,color,dpi);
    public static void Line(DrawingContext dc, Pen pen, double x, double y, double x2, double y2) =>
        dc.DrawLine(pen,new Point(x,y),new Point(x2,y2));

    public static Pen Stroke(Brush brush, double width) =>
        new(brush,width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
}

public sealed class Meter : FrameworkElement
{
    private int left, right;
    public void Set(float l, float r)
    {
        static int Seg(float v) => v <= 0 ? 0 : Math.Clamp((int)Math.Ceiling((Math.Log10(v)*20+76)*22/76),0,22);
        int a = Seg(l), b = Seg(r);
        if (a == left && b == right) return;
        left = a; right = b;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, y = ActualHeight/2;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (int sign in new [] {-1,1})
        {
            bool isLeft = sign == -1;
            Brush brush = isLeft ? Paint.Mint : Paint.Amber;
            var text = Paint.Text(isLeft ? "SOL" : "SAĞ",12,brush,dpi);
            dc.DrawText(text,new Point(isLeft ? 0 : w-text.Width,y-text.Height/2));
            double spacing = (w/2-48)/22;
            for (int i=0; i<22; i++)
            {
                bool lit = i < (isLeft ? left : right);
                double x = w/2+sign*(9+(i+0.5)*spacing);
                dc.DrawRoundedRectangle(lit ? brush : Paint.Rail,null,new Rect(x-spacing*0.36, y-5, spacing*0.72,10),1.6,1.6);
            }
        }
        Paint.Line(dc,new Pen(Paint.Dim,1),w/2,y-6,w/2,y+6);
    }
}

public sealed class RadarView : FrameworkElement
{
    private Frame frame;
    private long now;
    private bool guide, types, center;
    private int duration;
    private double scale;
    internal bool IsOverlay;
    private DrawingGroup? dial;
    private static readonly Geometry Wave = Geometry.Parse("M-8,-2 L-8,2 M-4,-5 L-4,5 M0,-8 L0,8 M4,-3 L4,3 M8,-5 L8,5");
    private static readonly Geometry Round = Geometry.Parse("M-8,4 L1,-5 Q4,-8 9,-9 Q8,-3 6,-1 L-3,8 Z M-6,2 L-1,6 M1,-5 L6,-1");
    private static readonly Geometry Foot = Geometry.Parse("M-7,3 C-10,-7 -2,-10 -2,-2 L-2,2 Z M-7,5 L-2,4 L-2,7 Q-5,11 -7,8 Z M2,-2 C0,-10 8,-13 8,-5 L7,-1 Z M2,0 L7,1 L7,4 Q4,7 2,4 Z");

    internal void Update(Frame value,long time,int hold,double zoom,bool showTypes,bool showCenter,bool standby=false)
    {
        now = time;
        frame = value;
        duration = hold;
        scale = zoom;
        types = showTypes;
        center = showCenter;
        guide = standby;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.PushTransform(new TranslateTransform(w/2,h/2));
        if (!IsOverlay)
        {
            dial ??= DrawDial();
            dc.DrawDrawing(dial);
        }
        double s = IsOverlay ? scale : Math.Min(1.0, 0.87 * scale);
        dc.PushTransform(new ScaleTransform(s,s));
        var demoCue = new Cue(now,0.48f,SoundKind.Generic,Angle:25,Timed:true);
        if(center) DrawCursor(dc,guide ? demoCue with {Angle=0} : frame.Cursor);
        else
        {
            DrawMarker(dc,guide ? demoCue : frame.Left,-1);
            DrawMarker(dc,guide ? demoCue with { Angle=70 } : frame.Right,1);
        }
        dc.Pop();
        dc.Pop();
    }

    private static DrawingGroup DrawDial()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var grid = new Pen(Paint.Color("#132F4A61"),1);
            var main = new Pen(Paint.Color("#355A7489"),1);
            var sub = new Pen(Paint.Color("#453F637D"),1);
            var tick = new Pen(Paint.Color("#6881A0B2"),1.2);
            for (int i=-10; i<=10; i++) Paint.Line(dc,grid,i*24,-144,i*24,144);
            for (int i=-6; i<=6; i++) Paint.Line(dc,grid,-240,i*24,240,i*24);
            foreach (int radius in new[] {43,84,124,142})
                dc.DrawEllipse(null,radius==124?main:sub,new Point(),radius,radius);
            for (int i=0; i<96; i++)
            {
                double angle = i*Math.PI/48;
                double x = Math.Sin(angle), y = Math.Cos(angle);
                int r = i%8 == 0 ? 114 : i%4 == 0 ? 117 : 120;
                Paint.Line(dc,i%8==0?tick:main,x*r,y*r,x*124,y*124);
            }
            foreach (int side in new[]{-1,1})
            {
                Paint.Line(dc,main,side*18,0,side*237,0);
                Paint.Line(dc,main,0,side*18,0,side*139);
                var reticle = Paint.Stroke(Paint.Ice,1.6);
                Paint.Line(dc,reticle,side*5,0,side*11,0);
                Paint.Line(dc,reticle,0,side*5,0,side*11);
                foreach (int dy in new[]{-1,1})
                {
                    Paint.Line(dc,tick,side*228,dy*118,side*228,dy*130);
                    Paint.Line(dc,tick,side*216,dy*130,side*228,dy*130);
                }
            }
            dc.DrawEllipse(Paint.Ice,null,new Point(),1.3,1.3);
            dc.DrawEllipse(null,tick,new Point(),23,23);
        }
        group.Freeze();
        return group;
    }

    private static Point Polar(double radius,double degrees)
    {
        double rad = degrees * Math.PI/180;
        return new Point(radius*Math.Sin(rad),-radius*Math.Cos(rad));
    }

    private static StreamGeometry Arc(double radius, double start, double end)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(Polar(radius,start),false,false);
            c.ArcTo(Polar(radius,end),new Size(radius,radius),0,false,
                end>start ? SweepDirection.Clockwise : SweepDirection.Counterclockwise,true,false);
        }
        g.Freeze();
        return g;
    }

    private static readonly Geometry Pointer = Geometry.Parse("M0,-100 L11,-74 L0,-80 L-11,-74 Z");
    private static readonly Geometry Core = Geometry.Parse("M0,-93 L4,-82 L0,-84 L-4,-82 Z");
    private static readonly Geometry[] GuideArcs=[Arc(75,0,-90),Arc(75,0,90)];

    private void DrawCursor(DrawingContext dc,Cue cue)
    {
        double opacity=cue.Opacity(now,duration);
        if(opacity<=0) return;
        double a=Math.Clamp(cue.Angle,-90,90);
        int zone=Math.Abs(a)<=15 ? 0 : Math.Sign(a);
        Brush accent=zone==0?Paint.Ice:zone<0?Paint.Mint:Paint.Amber;
        dc.PushOpacity(opacity);
        dc.DrawGeometry(null,Paint.Stroke(Paint.Shadow,6),Arc(75,-90,90));
        dc.PushOpacity(0.80);
        dc.DrawGeometry(null,Paint.Stroke(Paint.Mint,2),Arc(75,-90,-17));
        dc.DrawGeometry(null,Paint.Stroke(Paint.Ice,3),Arc(75,-13,13));
        dc.DrawGeometry(null,Paint.Stroke(Paint.Amber,2),Arc(75,17,90));
        for(int i=-90;i<=90;i+=15)
        {
            var start=Polar(Math.Abs(i)<=15 ? 63 : 69,i);
            var end=Polar(79,i);
            dc.DrawLine(Paint.Stroke(Paint.Shadow,4),start,end);
            dc.DrawLine(Paint.Stroke(Paint.Ice,1.7),start,end);
        }
        dc.Pop();
        var mark=Arc(65,Math.Max(-90,a-9),Math.Min(90,a+9));
        dc.DrawGeometry(null,Paint.Stroke(Paint.Shadow,8),mark);
        dc.DrawGeometry(null,Paint.Stroke(accent,4),mark);
        dc.PushTransform(new RotateTransform(a));
        dc.DrawGeometry(accent,Paint.Stroke(Paint.Shadow,2.5),Pointer);
        dc.DrawGeometry(zone==0?Paint.Ink:Brushes.White,null,Core);
        dc.Pop();
        string side=zone<0?"SOL":zone>0?"SAĞ":"ORTA";
        int step=cue.Timed||zone==0 ? 5:15;
        int value=(int)Math.Round(Math.Abs(a)/step)*step;
        string extra=types ? cue.Kind switch {SoundKind.Shot=>"   ATIŞ?",SoundKind.Step=>"   ADIM?",_=>""} : "";
        var label=Paint.Text($"{side} ≈{value}°{extra}",15,accent,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double width=label.Width+46;
        double x=Polar(104,a).X, y=-118;
        dc.DrawRoundedRectangle(Paint.Ink,new Pen(accent,1.2),new Rect(x-width/2,y-16,width,32),9,9);
        dc.DrawText(label,new Point(x-label.Width/2+11,y-label.Height/2));
        dc.PushTransform(new TranslateTransform(x-width/2+17,y));
        if(types && cue.Kind==SoundKind.Step) dc.DrawGeometry(accent,null,Foot);
        else dc.DrawGeometry(null,Paint.Stroke(accent,2),types && cue.Kind==SoundKind.Shot?Round:Wave);
        dc.Pop();
        dc.Pop();
    }

    private static void DrawBearing(DrawingContext dc, Brush accent,int side,double bearing,float strength)
    {
        var arc=GuideArcs[side<0 ? 0 : 1];
        dc.PushOpacity(0.64);
        dc.DrawGeometry(null,Paint.Stroke(Paint.Shadow,4.4),arc);
        dc.DrawGeometry(null,Paint.Stroke(Paint.Dim,1.5),arc);
        var dim=Paint.Stroke(Paint.Shadow,3.4);
        var tick=Paint.Stroke(Paint.Ice,1.4);
        for(int i=0;i<=90;i+=15)
        {
            var a=Polar(i%30==0 ? 67:71,i*side);
            var b=Polar(78,i*side);
            dc.DrawLine(dim,a,b);
            dc.DrawLine(tick,a,b);
        }
        dc.Pop();
        double half=6+strength*5;
        var line=Arc(67,side*Math.Max(0,bearing-half),side*Math.Min(90,bearing+half));
        dc.DrawGeometry(null,Paint.Stroke(Paint.Shadow,8),line);
        dc.DrawGeometry(null,Paint.Stroke(accent,4),line);
        dc.PushTransform(new RotateTransform(side*bearing));
        dc.DrawGeometry(accent,Paint.Stroke(Paint.Shadow,2.4),Pointer);
        dc.DrawGeometry(Brushes.White,null,Core);
        dc.Pop();
    }

    private void DrawMarker(DrawingContext dc,Cue cue,int side)
    {
        float opacity = cue.Opacity(now,duration);
        if (opacity <= 0) return;
        bool neutral = side == 0;
        Brush accent = neutral ? Paint.Ice : side < 0 ? Paint.Mint : Paint.Amber;
        dc.PushOpacity(guide ? 0.8 : opacity * (neutral ? 0.82 : 1.0));
        double bearing=neutral ? 0 : Math.Clamp(cue.Angle,7,90);
        if (!neutral) DrawBearing(dc,accent,side,bearing,cue.Strength);
        SoundKind kind = types ? cue.Kind : SoundKind.Generic;
        string name = side < 0 ? "SOL" : side > 0 ? "SAĞ" : "ORTA";
        if (cue.Depth == Depth.Front) name += " ÖN";
        if (cue.Depth == Depth.Back) name += " ARKA";
        if (!neutral && cue.Depth == Depth.Unknown)
        {
            int step=cue.Timed?5:15;
            int displayed=Math.Clamp((int)Math.Round(bearing/step)*step,step,90);
            name+=$" ≈{displayed}°";
        }
        string? extra = kind == SoundKind.Step ? "ADIM?" : kind == SoundKind.Shot ? "ATIŞ?" : null;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var title = Paint.Text(name,16,accent,dpi);
        var label = extra == null ? null : Paint.Text(extra,12.5,Brushes.White,dpi);
        double width = Math.Max(title.Width,label?.Width ?? 0)+54;
        Point tip=Polar(100,side*bearing);
        double x = neutral ? 0 : tip.X+side*(15+width/2), y = neutral ? 100 : tip.Y*0.95;
        double height = extra == null ? 36 : 53;
        dc.DrawRoundedRectangle(Paint.Ink,new Pen(accent,1.1),new Rect(x-width/2,y-height/2,width,height),10,10);
        double textX = x + (side < 0 ? -13 : 13);
        dc.DrawText(title,new Point(textX-title.Width/2,y-title.Height/2-(extra==null?0:8)));
        if (label != null) dc.DrawText(label,new Point(textX-label.Width/2,y));
        double iconX = x + (side < 0 ? 1 : -1)*(width/2-19);
        dc.PushTransform(new TranslateTransform(iconX,y));
        if (kind == SoundKind.Step) dc.DrawGeometry(accent,null,Foot);
        else dc.DrawGeometry(null,Paint.Stroke(accent,2.1),kind == SoundKind.Shot ? Round : Wave);
        dc.Pop();
        dc.Pop();
    }
}
