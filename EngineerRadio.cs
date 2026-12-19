// Native "Radio" view for the engineer voice dialog. No network, cache or game access.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

internal static class RadioInk
{
    internal static readonly Color Surface = Color.FromArgb(22,23,29);
    internal static readonly Color Footer = Color.FromArgb(20,21,26);
    internal static readonly Color Line = Color.FromArgb(48,49,57);
    internal static readonly Color Border = Color.FromArgb(72,75,86);
    internal static readonly Color White = Color.FromArgb(247,247,249);
    internal static readonly Color Muted = Color.FromArgb(183,185,198);
    internal static readonly Color Idle = Color.FromArgb(160,163,176);
    internal static readonly Color Red = Color.FromArgb(217,27,51);
    internal static readonly Color Coral = Color.FromArgb(255,100,111);
    internal static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    internal static string MB(long n)
    {
        return (n / 1048576.0).ToString("0.0", Russian) + " МБ";
    }

    internal static Rectangle Bounds(float scale, int x, int y, int w, int h)
    {
        return Rectangle.FromLTRB((int)Math.Round(x*scale), (int)Math.Round(y*scale),
            (int)Math.Round((x+w)*scale), (int)Math.Round((y+h)*scale));
    }

    internal static GraphicsPath Round(RectangleF box, float radius)
    {
        GraphicsPath path = new GraphicsPath();
        float d = Math.Min(2*radius, Math.Min(box.Width,box.Height));
        path.AddArc(box.Left,box.Top,d,d,180,90);
        path.AddArc(box.Right-d,box.Top,d,d,270,90);
        path.AddArc(box.Right-d,box.Bottom-d,d,d,0,90);
        path.AddArc(box.Left,box.Bottom-d,d,d,90,90);
        path.CloseFigure();
        return path;
    }

    internal static void Setup(Graphics g,float factor)
    {
        g.ScaleTransform(factor,factor);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    }

    internal static void Word(Graphics g,string label,float x,float y,float w,float h,
                              float size,bool bold,Color color,StringAlignment align=StringAlignment.Near,
                              bool wrap=false,string family="Segoe UI")
    {
        if (String.IsNullOrEmpty(label) || w<=0 || h<=0) return;
        using (var f=new Font(family,size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using (var brush=new SolidBrush(color))
        using (var fmt=new StringFormat())
        {
            fmt.Alignment=align;
            fmt.LineAlignment=StringAlignment.Center;
            fmt.Trimming=StringTrimming.EllipsisCharacter;
            if (!wrap) fmt.FormatFlags=StringFormatFlags.NoWrap;
            // Preserve the normal overhang padding for accents and the italic edge of digits.
            g.DrawString(label,f,brush,new RectangleF(x-size*.14f,y,w+size*.28f,h),fmt);
        }
    }

    internal static void Emblem(Graphics g,float x,float y)
    {
        using (var red=new SolidBrush(Color.FromArgb(255,51,69)))
        for(int n=0;n<3;n++)
        {
            float a=x+n*8;
            g.FillPolygon(red,new[]{new PointF(a,y+12),new PointF(a+6,y),new PointF(a+11,y),new PointF(a+5,y+12)});
        }
    }

    internal static Bitmap Hero()
    {
        using(Stream stream=typeof(RadioInk).Assembly.GetManifestResourceStream("F1RU.EngineerRadio.png"))
        {
            if(stream==null)throw new InvalidDataException("Не найдено оформление окна озвучки.");
            using(var raw=new Bitmap(stream))
            {
                if(raw.Width!=1992 || raw.Height!=519)throw new InvalidDataException("Неверный размер иллюстрации гарнитуры.");
                return new Bitmap(raw);
            }
        }
    }

    internal static readonly Color Banner=Color.FromArgb(28,29,35);

    // 960 x 584 content viewport. The launcher owns the only window chrome.
    internal static void Header(Graphics g,Bitmap hero,bool original,bool preview,double time,double playhead)
    {
        using(var ink=new SolidBrush(Banner))g.FillRectangle(ink,0,0,960,208);
        GarageArt.Headset(g,hero,time,playhead);
        Emblem(g,48,26);
        Word(g,"F1 25    /    Р А Д И О",85,19,245,26,12.4f,true,Muted);
        if(preview)Word(g,"ДЕМО",255,19,96,26,12.4f,true,Coral);
        Word(g,"Голос инженера",46,46,408,53,38,true,White);
        Word(g,original?"Английский":"Русский",48,101,128,27,15,true,White);
        Word(g,original?"·    2 аудиобанка":"·    7 218 реплик    ·    2 аудиобанка",original?154:121,101,278,27,15,false,Muted);
        using(var edge=new Pen(Line,1))g.DrawLine(edge,0,207.5f,960,207.5f);
    }

    internal static void Symbol(Graphics g, string id, float x,float y,Color tint)
    {
        var saved=g.Save();
        try {
            g.TranslateTransform(x,y);
            using(var p=new Pen(tint,1.5f))
            using(var b=new SolidBrush(tint))
            {
                p.StartCap=p.EndCap=LineCap.Round;
                p.LineJoin=LineJoin.Round;
                switch(id) {
                case "info":
                    g.DrawEllipse(p,-7.5f,-7.5f,15,15);
                    g.DrawLine(p,0,-.6f,0,3.7f);g.FillEllipse(b,-1,-4.4f,2,2);break;
                case "journal":
                    using(var path=Round(new RectangleF(-5.8f,-7.1f,12.3f,14.2f),1.6f))g.DrawPath(p,path);
                    for(int n=-4;n<=4;n+=4){g.DrawLine(p,-7.8f,n,-4.2f,n);g.DrawLine(p,-.7f,n,n==4?1.6f:3.7f,n);}break;
                case "back":
                    g.DrawLines(p,new[]{new PointF(-1,-5),new PointF(-6,0),new PointF(-1,5)});
                    g.DrawLine(p,-6,0,7,0);break;
                case "download":
                    g.DrawLine(p,0,-7,0,2);
                    g.DrawLines(p,new[]{new PointF(-4,-1),new PointF(0,3),new PointF(4,-1)});
                    g.DrawLines(p,new[]{new PointF(-7,3),new PointF(-7,7),new PointF(7,7),new PointF(7,3)});break;
                case "listen":
                    g.FillPolygon(b,new[]{new PointF(-4,-6),new PointF(6,0),new PointF(-4,6)});break;
                case "stop":
                    using(var path=Round(new RectangleF(-4.8f,-4.8f,9.6f,9.6f),1.3f))g.FillPath(b,path);break;
                case "refresh":
                    g.DrawArc(p,-6,-6,12,12,192,308);g.DrawLine(p,-6,-1,-6,-5);g.DrawLine(p,-6,-1,-2,-1);break;
                case "speed":
                    g.DrawArc(p,-7,-5.5f,14,14,145,250);g.DrawLine(p,0,2.5f,3.2f,-1.8f);
                    g.FillEllipse(b,-1.4f,1,2.8f,2.8f);g.DrawLine(p,0,-4,0,-3);break;
                case "time":
                    g.DrawEllipse(p,-6.5f,-6.5f,13,13);g.DrawLine(p,0,-3.5f,0,0);g.DrawLine(p,0,0,3,1.8f);break;
                case "check":
                    p.Width=1.9f;
                    g.DrawLines(p,new[]{new PointF(-4.3f,0),new PointF(-1.5f,3),new PointF(4.6f,-3.5f)});break;
                }
            }
        }finally{g.Restore(saved);}
    }
}

// Keyboard and UI Automation still see real WinForms buttons.
internal sealed class RadioAction : Button
{
    internal string Glyph, Kind;
    internal float Zoom=1;
    bool hot, pressed;
    internal RadioAction(string title,string glyph,string kind)
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
                 ControlStyles.ResizeRedraw,true);
        Text=title; Glyph=glyph; Kind=kind;
        AccessibleRole=AccessibleRole.PushButton;
        UseMnemonic=false;
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=0;
        BackColor=RadioInk.Footer;
        SetStyle(ControlStyles.Opaque,true);
        Cursor=Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=pressed=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=e.Button==MouseButtons.Left;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;
        // Flat buttons reuse WinForms' buffered surface. Paint ALL pixels, including
        // outside the rounded path, before drawing the current button or glyph.
        g.Clear(BackColor);
        RadioInk.Setup(g,Zoom);
        float w=Width/Zoom, h=Height/Zoom;
        bool primary=Kind=="primary", outlined=Kind=="outline"||Kind=="cancel";
        bool hover=Enabled&&hot;
        Color fg=!Enabled?RadioInk.Idle:primary||outlined||hover?RadioInk.White:RadioInk.Muted;
        if(Kind=="cancel"&&hover)fg=RadioInk.Coral;
        Color bg=primary?(hover?Color.FromArgb(240,36,59):RadioInk.Red):
            hover?Color.FromArgb(41,42,52):Color.Transparent;
        if(pressed&&Enabled)bg=primary?Color.FromArgb(187,20,44):Color.FromArgb(49,51,64);
        using(var path=RadioInk.Round(new RectangleF(.6f,.6f,w-1.2f,h-1.2f),6))
        {
            if(bg.A!=0)using(var brush=new SolidBrush(bg))g.FillPath(brush,path);
            if(outlined)using(var pen=new Pen(hover?fg:RadioInk.Border,1.1f))g.DrawPath(pen,path);
            if(Focused&&ShowFocusCues)using(var pen=new Pen(RadioInk.White,1.7f))g.DrawPath(pen,path);
        }
        bool iconOnly=Kind=="icon";
        bool icon=!String.IsNullOrEmpty(Glyph);
        if(iconOnly)RadioInk.Symbol(g,Glyph,w/2,h/2,fg);
        else {
            float px=Kind=="link"?13.7f:14;
            float left=0;
            if(icon)
            {
                float textWidth;
                using(var font=new Font("Segoe UI",px,FontStyle.Bold,GraphicsUnit.Pixel))
                    textWidth=g.MeasureString(Text,font,300,StringFormat.GenericTypographic).Width;
                float x=Math.Max(12,(w-textWidth-26)/2+9);
                RadioInk.Symbol(g,Glyph,x,h/2,fg);
                left=25;
            }
            RadioInk.Word(g,Text,left,0,w-left,h,px,true,fg,StringAlignment.Center);
        }
    }
}

internal enum RadioPhase
{
    Inspect, Ready, Cache, Download, Verify, Backup, Consent, Install,
    Done, Restore, Clean, Restored, Cancel, Stopped, Error, Locked, Missing
}

// Use monotonic readings from the transfer thread. Do not synthesize an ETA
// from an initial burst, a cache hit or a stalled connection.
internal sealed class RadioRate
{
    readonly long limit;
    double last, sample, average;
    long bytes, sampled;
    bool initialized;
    internal RadioRate(long total){limit=total;}
    internal void Reset(){last=sample=average=0;bytes=sampled=0;initialized=false;}
    internal void Observe(long value,double now)
    {
        value=Math.Min(limit,Math.Max(0,value));
        if(!initialized || value<bytes || now<last)
        {
            last=sample=now;
            bytes=sampled=value;
            average=0;initialized=true;
            return;
        }
        if(value<=bytes)return;
        if(now-last>3.0){sampled=bytes;sample=last;average=0;}
        last=now;bytes=value;
        double dt=now-sample;
        if(dt<.45)return;
        double speed=(bytes-sampled)/dt;
        average=average>0?average*.66+speed*.34:speed;
        sample=now;sampled=bytes;
    }
    internal bool Stalled(double now){return initialized && bytes<limit && now-last>3.0;}
    internal string Speed(double now)
    {
        if(average<=0||Stalled(now)||bytes==limit)return "";
        if(average<1024*1024*.1)return Math.Max(1,Math.Round(average/1024)).ToString("0",RadioInk.Russian)+" КБ/с";
        return (average/1048576.0).ToString("0.0",RadioInk.Russian)+" МБ/с";
    }
    internal string Left(double now)
    {
        if(average<=0||Stalled(now)||bytes==limit)return "";
        double s=Math.Max(1,Math.Ceiling((limit-bytes)/average));
        return "Ещё "+(s<60?s.ToString("0")+" с":s<3600?Math.Ceiling(s/60).ToString("0")+" мин":"> 1 ч");
    }
}


// The only animated area is the wave, not the whole form. The cursor reflects
// received bytes; an activity sweep is used when a step has no byte counter.
internal sealed class RadioProgress : Control
{
    const int Bars=159;
    static readonly float[] Profile=TeamRadio.Envelope(Bars);
    internal double Playhead=-1;
    internal bool PauseMotion;
    internal double Completion=-1;
    internal void Celebrate(double seconds) {
        Completion=seconds;
        Invalidate(RadioInk.Bounds(Zoom,45,83,870,79));
    }
    internal void ListenAt(double pos) {
        Playhead=pos;
        Invalidate(RadioInk.Bounds(Zoom,45,83,870,79));
    }
    static readonly string[] InstallSteps={"Загрузка","Проверка","Резервная копия","Установка"};
    static readonly string[] RestoreSteps={"Возврат оригинала","Проверка файлов","Очистка"};
    // Reserve a full bold label for every step, not just the current one.
    // The circles then keep their positions as focus moves across the row.
    const float StepSize=14.6f,StepInset=31;
    internal static float[] StepWidths(Graphics g,bool undo)
    {
        string[] labels=undo?RestoreSteps:InstallSteps;
        float[] widths=new float[labels.Length];
        using(var regular=new Font("Segoe UI",StepSize,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var bold=new Font("Segoe UI",StepSize,FontStyle.Bold,GraphicsUnit.Pixel))
        for(int i=0;i<labels.Length;i++)
        {
            float label=Math.Max(g.MeasureString(labels[i],regular).Width,g.MeasureString(labels[i],bold).Width);
            widths[i]=StepInset+(float)Math.Ceiling(label);
        }
        return widths;
    }
    internal RadioPhase Phase { get; private set; }
    internal string Title { get; private set; }
    internal string Detail { get; private set; }
    internal string Note { get; private set; }
    internal string Amount { get; private set; }
    internal int Percent { get; private set; }
    internal string Speed { get; private set; }
    internal string Remaining { get; private set; }
    internal double Fraction {get;private set;}
    internal bool Undo { get; private set; }
    internal int Step { get; private set; }
    internal bool Failed {get{return Phase==RadioPhase.Error||Phase==RadioPhase.Missing;}}
    internal bool Working { get {
        return Phase==RadioPhase.Download||Phase==RadioPhase.Inspect||Phase==RadioPhase.Cache||
               Phase==RadioPhase.Verify||Phase==RadioPhase.Backup||Phase==RadioPhase.Install||
               Phase==RadioPhase.Consent||Phase==RadioPhase.Restore||Phase==RadioPhase.Clean||Phase==RadioPhase.Cancel;
    }}
    double instant;
    float Zoom {get{return (float)Width/960;}}
    readonly float[] heights=new float[Bars];
    internal RadioProgress()
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
                 ControlStyles.ResizeRedraw|ControlStyles.Opaque,true);
        AccessibleRole=AccessibleRole.ProgressBar;
        BackColor=RadioInk.Surface;
        TabStop=false;
        Speed=Remaining=Note=Detail=Amount=Title="";
        Percent=-1;Step=-1;
    }
    sealed class VoiceAccessible : ControlAccessibleObject
    {
        readonly RadioProgress owner;
        internal VoiceAccessible(RadioProgress p):base(p){owner=p;}
        public override string Value {
            get {return (owner.Percent<0?"":owner.Percent+" %. ")+owner.Amount+" "+owner.Speed+" "+owner.Remaining;}
        }
    }
    protected override AccessibleObject CreateAccessibilityInstance(){return new VoiceAccessible(this);}

    internal void ShowPhase(RadioPhase p,string title,string body,string amount,string right,bool removing=false)
    {
        int last=Step;
        Phase=p;Title=title;Detail=body??"";Amount=amount??"";Note=right??"";
        if(p!=RadioPhase.Error && p!=RadioPhase.Stopped)
            Undo=removing||p==RadioPhase.Restore||p==RadioPhase.Clean||p==RadioPhase.Restored;
        Speed=Remaining="";
        bool complete=p==RadioPhase.Done || p==RadioPhase.Restored;
        Percent=complete?100:p==RadioPhase.Download?0:-1;
        Fraction=complete?1:0;
        switch(p)
        {
            case RadioPhase.Download:case RadioPhase.Cache:case RadioPhase.Restore:Step=0;break;
            case RadioPhase.Verify:Step=1;break;
            case RadioPhase.Clean:case RadioPhase.Backup:Step=2;break;
            case RadioPhase.Consent:Step=Undo?0:2;break;
            case RadioPhase.Install:case RadioPhase.Restored:Step=3;break;
            case RadioPhase.Done:Step=4;break;
            case RadioPhase.Error:case RadioPhase.Cancel: Step=last;break;
            default:Step=-1;break;
        }
        AccessibleName=title;
        AccessibleDescription=Detail+" "+Note;
        if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.NameChange,-1);
        Invalidate();
    }

    internal void Transfer(long bytes,long size,string speed,string remaining,string note)
    {
        long n=Math.Max(0,Math.Min(size,bytes));
        int previous=Percent;
        Fraction=n/(double)size;
        Percent=(int)(100L*n/size);
        Amount=RadioInk.MB(n).Replace(" МБ","")+" из "+RadioInk.MB(size);
        Speed=speed; Remaining=remaining;Note=note;
        AccessibleDescription=Detail+" "+Note;
        if(IsHandleCreated && Percent!=previous)AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);
        Invalidate(RadioInk.Bounds(Zoom,46,6,868,196));
    }

    internal void Animate(double t)
    {
        instant=t;
        Invalidate(RadioInk.Bounds(Zoom,45,84,870,77));
    }

    void BarsAt(Graphics g,Pen pen)
    {
        pen.StartCap=pen.EndCap=LineCap.Round;
        for(int i=0;i<Bars;i++) {
            float x=50.2f+i*859.6f/(Bars-1);
            g.DrawLine(pen,x,122-heights[i],x,122+heights[i]);
        }
    }

    void Wave(Graphics g)
    {
        if(Playhead<0&&Completion>=0&&Completion<1.62&&!PauseMotion)
        {
            RaceMotion.Lights(g,361,122,.88f,Completion,false);return;
        }
        if(Playhead<0&&(Phase==RadioPhase.Inspect||Phase==RadioPhase.Verify||Phase==RadioPhase.Cache))
        {
            RaceMotion.Telemetry(g,new RectangleF(48,89,864,66),PauseMotion?0:instant,true);return;
        }
        if(Playhead<0&&Phase==RadioPhase.Download)
        {
            RaceMotion.Track(g,61,94,1.01f,Fraction,true);
            var transform=g.Save();g.TranslateTransform(362,0);g.ScaleTransform(.602f,1);
            SoundBars(g);g.Restore(transform);return;
        }
        if(Playhead<0&&(Phase==RadioPhase.Backup||Phase==RadioPhase.Install||Phase==RadioPhase.Restore))
        {
            RaceMotion.Wheel(g,83,122,72,instant,Phase==RadioPhase.Install?.75:Phase==RadioPhase.Backup?.5:1d/3,
                PauseMotion||!SystemInformation.IsMenuAnimationEnabled);
            var transform=g.Save();g.TranslateTransform(91,0);g.ScaleTransform(.899f,1);
            SoundBars(g);g.Restore(transform);return;
        }
        if(Playhead<0&&Failed)
        {
            RaceMotion.Yellow(g,64,104,55,PauseMotion?0:instant);
            var transform=g.Save();g.TranslateTransform(101,0);g.ScaleTransform(.887f,1);
            SoundBars(g);g.Restore(transform);return;
        }
        SoundBars(g);
    }
    void SoundBars(Graphics g)
    {
        bool listening=Playhead>=0;
        bool moving=!PauseMotion&&!listening&&Working && SystemInformation.IsMenuAnimationEnabled;
        double value=listening?Playhead:Fraction;
        double t=moving?instant:0;
        for(int i=0;i<Bars;i++)
        {
            double pulse=moving?1+.13*Math.Sin(t*5.25+i*.55)+.12*Math.Sin(t*10-i*.37):1;
            heights[i]=(float)Math.Min(34,Math.Max(1.3,Profile[i]*pulse));
        }
        using(var grey=new Pen(Color.FromArgb(66,69,81),3.1f))BarsAt(g,grey);
        if((listening||Percent>=0) && value>0)
        {
            var save=g.Save();
            float cursor=48+(float)value*864;
            g.SetClip(new RectangleF(48,84,cursor-48,76),CombineMode.Intersect);
            using(var shade=new LinearGradientBrush(new PointF(48,0),new PointF(912,0),
                Color.FromArgb(243,24,47),Color.FromArgb(255,131,121)))
            {
                var stops=new ColorBlend(3);
                stops.Colors=new[]{Color.FromArgb(243,24,47),Color.FromArgb(255,55,66),Color.FromArgb(255,131,121)};
                stops.Positions=new[]{0f,.86f,1f};shade.InterpolationColors=stops;
                using(var red=new Pen(shade,3.1f))BarsAt(g,red);
            }
            g.Restore(save);
            if(value<1)
            {
                using(var glow=new Pen(Color.FromArgb(62,255,196,198),5.8f))g.DrawLine(glow,cursor,86,cursor,158);
                using(var stripe=new Pen(Color.White,1.65f))g.DrawLine(stripe,cursor,86,cursor,158);
            }
        }
        else if(Working && Phase!=RadioPhase.Download)
        {
            // A travelling highlight has no fixed endpoint and cannot imply a made-up percentage.
            float center=moving?(float)(480-454*Math.Cos(2.8*t)):480;
            var saved=g.Save();
            g.SetClip(new RectangleF(center-116,84,232,76),CombineMode.Intersect);
            using(var flow=new LinearGradientBrush(new PointF(center-116,0),new PointF(center+116,0),
                Color.Transparent,Color.Transparent))
            {
                var stops=new ColorBlend(3);
                stops.Colors=new[]{Color.Transparent,RadioInk.Coral,Color.Transparent};
                stops.Positions=new[]{0f,.5f,1f};flow.InterpolationColors=stops;
                using(var pen=new Pen(flow,3.1f))BarsAt(g,pen);
            }
            g.Restore(saved);
        }
    }

    void Steps(Graphics g)
    {
        string[] labels=Undo?RestoreSteps:InstallSteps;
        float[] widths=StepWidths(g,Undo);
        float free=864;
        foreach(float width in widths)free-=width;
        float spacing=free/(labels.Length-1),left=48;
        for(int i=0;i<labels.Length;i++)
        {
            float x=left+11.5f;
            bool current=i==Step || (Phase==RadioPhase.Consent&&!Undo&&i==3);
            bool past=Step>i;
            if(i>0 && spacing>18)
            {
                using(var pen=new Pen(i<=Step?RadioInk.Coral:RadioInk.Border,1))
                    g.DrawLine(pen,left-spacing+6,226,left-12,226);
            }
            if (current)
            {
                using(var halo=new SolidBrush(Color.FromArgb(34,255,52,69)))g.FillEllipse(halo,x-15.5f,210.5f,31,31);
                using(var dot=new SolidBrush(RadioInk.Red))g.FillEllipse(dot,x-11.5f,214.5f,23,23);
            }
            else using(var pen=new Pen(past?RadioInk.Coral:RadioInk.Border,1.2f))
                    g.DrawEllipse(pen,x-11,215,22,22);
            if(past) RadioInk.Symbol(g,"check",x,226,RadioInk.Coral);
            else RadioInk.Word(g,Failed&&current?"!":(i+1).ToString(),x-10,215,20,22,12,current,
                     current?RadioInk.White:RadioInk.Idle,StringAlignment.Center);
            RadioInk.Word(g,labels[i],left+StepInset,212,widths[i]-StepInset,28,StepSize,current,
                current||Step==labels.Length?RadioInk.White:past?RadioInk.Muted:RadioInk.Idle);
            left+=widths[i]+spacing;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g=e.Graphics;
        using(var bg=new SolidBrush(RadioInk.Surface)) g.FillRectangle(bg,e.ClipRectangle);
        float z=Zoom;if(z<=0)return;
        RadioInk.Setup(g,z);
        if(e.ClipRectangle.Top<84*z)
        {
            float width=Percent<0?864:696;
            RadioInk.Word(g,Title,48,18,width,35,23f,true,Failed?RadioInk.Coral:RadioInk.White);
            RadioInk.Word(g,Detail,48,49,width,34,14.7f,false,RadioInk.Muted,StringAlignment.Near,true);
            if(Percent>=0)
            {
                RadioInk.Word(g,Percent.ToString(RadioInk.Russian),766,13,121,65,49,true,
                    RadioInk.White,StringAlignment.Far,false,"Bahnschrift");
                RadioInk.Word(g,"%",888,35,24,36,27,true,RadioInk.Coral,StringAlignment.Far,false,"Bahnschrift");
            }
        }
        if(e.ClipRectangle.Bottom>=84*z && e.ClipRectangle.Top<=161*z)Wave(g);
        if(e.ClipRectangle.Bottom>=161*z)
        {
            if(!String.IsNullOrEmpty(Amount))RadioInk.Word(g,Amount,48,162,320,34,15f,true,RadioInk.White);
            if(!String.IsNullOrEmpty(Speed))
            {
                float speedWidth,etaWidth;
                using(var f=new Font("Segoe UI",14.8f,FontStyle.Regular,GraphicsUnit.Pixel))
                {
                    speedWidth=(float)Math.Ceiling(g.MeasureString(Speed,f).Width);
                    etaWidth=(float)Math.Ceiling(g.MeasureString(Remaining,f).Width);
                }
                float etaLeft=912-etaWidth,speedLeft=etaLeft-40-speedWidth;
                RadioInk.Symbol(g,"speed",speedLeft-12,177,RadioInk.Muted);
                RadioInk.Word(g,Speed,speedLeft,162,speedWidth,31,14.8f,false,RadioInk.Muted,StringAlignment.Far);
                RadioInk.Symbol(g,"time",etaLeft-12,177,RadioInk.Muted);
                RadioInk.Word(g,Remaining,etaLeft,162,etaWidth,31,14.8f,false,RadioInk.Muted,StringAlignment.Far);
            }
            else if(!String.IsNullOrEmpty(Note))
                RadioInk.Word(g,Note,String.IsNullOrEmpty(Amount)?48:370,159,String.IsNullOrEmpty(Amount)?864:542,38,
                    14.5f,false,RadioInk.Muted,String.IsNullOrEmpty(Amount)?StringAlignment.Near:StringAlignment.Far,true);
        }
        if(e.ClipRectangle.Bottom>206*z){g.TranslateTransform(0,14); Steps(g);}
    }
}
