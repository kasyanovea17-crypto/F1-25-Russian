// All units are logical WinForms pixels. Time affects only cosmetic motion.
// The circumference, car and percentage only advance on a worker event.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal static class RaceMotion
{
    static readonly Color Red=Color.FromArgb(235,20,44),Ink=Color.FromArgb(20,21,27);
    static float Unit(double x){return (float)Math.Max(0,Math.Min(1,x));}
    static float Ease(double v){float x=Unit(v);return x*x*(3-2*x);}
    static void Paint(Graphics g,Color c,float x,float y,float w,float h)
    {using(var b=new SolidBrush(c))g.FillRectangle(b,x,y,w,h);}
    static void Circle(Graphics g,Color c,float x,float y,float r)
    {using(var b=new SolidBrush(c))g.FillEllipse(b,x-r,y-r,2*r,2*r);}
    static void Shape(Graphics g,Color c,params float[] xy)
    {
        var points=new PointF[xy.Length/2];
        for(int i=0;i<points.Length;i++)points[i]=new PointF(xy[i*2],xy[i*2+1]);
        using(var b=new SolidBrush(c))g.FillPolygon(b,points);
    }
    static int Grain(int i,int n)
    {
        unchecked{
            uint x=(uint)(i*7817+n*17189+417);
            x^=x>>16;x*=0x7feb352d;x^=x>>15;x*=0x846ca68b;x^=x>>16;
            return (int)(x&255);
        }
    }
    internal static bool RacePage(string name){
        return name=="updates"||name=="error"||name=="success"||name=="progress";
    }
    internal static void Frame(Graphics g,string name,int width)
    {
        if(!RacePage(name))return;
        var state=g.Save();
        try{
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=width/(name=="updates"?680f:name=="error"?560f:520f);
            g.ScaleTransform(scale,scale);
            Color color=name=="error"?Color.FromArgb(255,198,48):name=="success"?Color.FromArgb(49,198,151):Red;
            for(int i=0;i<3;i++){
                float x=24+10*i;
                Shape(g,color,x,44,x+8,29,x+15,29,x+7,44);
            }
            if(name=="updates"){
                for(int j=0;j<6;j++)for(int i=0;i<42;i++){
                    float alpha=(1-Math.Abs(j-2.5f)*.27f)*(i/42f);
                    Circle(g,Color.FromArgb((int)(alpha*100),179,185,202),350+i*6-j*1.45f,23+j*5,1.0f);
                }
                Paint(g,Theme.Line,24,57,632,1);
                Paint(g,Theme.Line,24,342,632,1);
            }
            if(name=="error"){
                Paint(g,Color.FromArgb(17,19,23),24,97,512,128);
                Paint(g,color,24,97,3,128);
            }
        }finally{g.Restore(state);}
    }
    internal static void Reveal(Graphics g,Image paper,double progress)
    {
        if(progress>=1){g.DrawImage(paper,new Rectangle(0,0,960,640));return;}
        var save=g.Save();
        try
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Paint(g,Color.FromArgb(247,245,241),0,0,960,640);
            using(var mask=new GraphicsPath(FillMode.Winding))
            {
                // A row is a broad brush pass with uneven bristles and pigment
                // droplets, not a straight alpha wipe. Coordinates stay fixed as
                // the edge moves so that speckles never flicker between frames.
                for(int row=0;row<17;row++)
                {
                    float y=row*55-44;
                    double delay=.026*Math.Abs(9-row)+.0006*Grain(row,3);
                    float edge=-240+1540*Ease((progress-delay)/.6);
                    Color pigment=row==7||row==9||row==10||row==12?Red:Ink;
                    var path=new PointF[26];
                    path[0]=new PointF(-8,y-7);
                    for(int i=0;i<24;i++)
                    {
                        float px=edge+(Grain(row,i)-128)*.42f;
                        path[i+1]=new PointF(px,y-.23f*px-7+i*3);
                        if(i%3==0)
                        {
                            float x=px+Grain(i,row)*.45f,py=y-.23f*x+i*3;
                            Shape(g,pigment,px-57,py+11,x,py-1,x-19,py+6,px-45,py+19);
                            float r=.6f+Grain(i+25,row)*.019f;
                            Circle(g,pigment,x+17,py-7,r);
                        }
                    }
                    path[25]=new PointF(-8,y+65);mask.AddPolygon(path);
                }
                g.SetClip(mask,CombineMode.Intersect);
                g.DrawImage(paper,new Rectangle(0,0,960,640));
            }
        }finally{g.Restore(save);}
    }
    internal static void Ring(Graphics g,float x,float y,float radius,double complete,int stages,double t,bool still)
    {
        float part=Unit(complete),d=radius*2;
        using(var shadow=new Pen(Color.FromArgb(116,11,12,18),8))
        using(var line=new Pen(Color.FromArgb(186,247,247,249),4))
        using(var hot=new Pen(Red,5))
        {
            g.DrawEllipse(shadow,x-radius,y-radius,d,d);
            g.DrawEllipse(line,x-radius,y-radius,d,d);
            if(part>0)g.DrawArc(hot,x-radius,y-radius,d,d,-90,part*360);
        }
        for(int i=0;i<stages;i++)
        {
            double a=i*2*Math.PI/stages;
            float cx=x+(float)Math.Sin(a)*radius,cy=y-(float)Math.Cos(a)*radius;
            Circle(g,Ink,cx,cy,6.5f);
            Circle(g,(double)i/stages<=part?Red:Color.White,cx,cy,4.2f);
        }
        double angle=part*Math.PI*2;
        float ex=x+(float)Math.Sin(angle)*radius,ey=y-(float)Math.Cos(angle)*radius;
        if(!still&&part<1)Circle(g,Color.FromArgb(68,255,57,59),ex,ey,11+(float)(2*Math.Sin(6*t)));
        Circle(g,Red,ex,ey,6.2f);Circle(g,Color.White,ex,ey,3);
    }
    // Small instrument for the radio, fonts and package operations. Progress
    // is a completed milestone; the spoke rotation is never used as a clock.
    internal static void Wheel(Graphics g,float x,float y,float diameter,double t,double stage,bool still)
    {
        var saved=g.Save();
        try{
            float z=diameter/76;
            g.TranslateTransform(x,y);g.ScaleTransform(z,z);
            Circle(g,Color.FromArgb(53,56,68),0,0,36);
            Circle(g,Color.FromArgb(9,10,16),0,0,31);
            using(var p=new Pen(Color.FromArgb(215,30,49),4))g.DrawArc(p,-23,-23,46,46,-24,74);
            Circle(g,Color.FromArgb(35,37,46),0,0,18);
            var hub=g.Save();
            if(!still)g.RotateTransform((float)(235*t%360));
            using(var p=new Pen(Color.FromArgb(205,210,224),2.5f))
            using(var d=new Pen(Color.FromArgb(136,141,162),1.1f)){
                for(int i=0;i<8;i++){
                    g.DrawLine(p,3,-4,21,-2);g.DrawLine(d,5,1,21,4);g.RotateTransform(45);
                }
                g.DrawEllipse(d,-20,-20,40,40);
            }
            g.Restore(hub);Circle(g,Red,0,0,7);Circle(g,Ink,0,0,4);
            using(var pen=new Pen(Red,4.2f))
                if(stage>0)g.DrawArc(pen,-34,-34,68,68,-90,360*Unit(stage));
            for(int k=0;k<4;k++){
                Circle(g,Color.White,0,-34,1.7f);g.RotateTransform(90);
            }
        }finally{g.Restore(saved);}
    }
    internal static void Lights(Graphics g,float x,float y,float scale,double t,bool still)
    {
        var save=g.Save();
        try {
            g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
            bool on=!still&&t<1.08;
            Paint(g,Ink,5,-5,260,10);
            for(int i=0;i<5;i++){
                float cx=25+i*55;
                using(var box=RadioInk.Round(new RectangleF(cx-23,-35,46,70),9))
                using(var brush=new SolidBrush(Ink))g.FillPath(brush,box);
                Circle(g,Color.FromArgb(6,6,10),cx,0,20);
                Circle(g,on?Color.FromArgb(174,0,18):Color.FromArgb(44,47,54),cx,0,17);
                if(on){
                    Circle(g,Color.FromArgb(48,252,38,34),cx,0,25);
                    Circle(g,Color.FromArgb(254,31,37),cx,0,15);
                }
                for(int r=-2;r<=2;r++)for(int c=-2;c<=2;c++)
                    if(c*c+r*r<=5)Circle(g,on?Color.FromArgb(255,147,97):Color.FromArgb(68,71,78),
                                            cx+c*5.3f,r*5.3f,1.55f);
                Paint(g,Color.FromArgb(83,85,90),cx-12,-29,24,1.5f);
                Paint(g,on?Red:Color.FromArgb(78,200,151),cx-11,27,22,2.5f);
            }
        }finally{g.Restore(save);}
    }
    internal static void Yellow(Graphics g,float x,float y,float size,double t)
    {
        var save=g.Save();
        try{
            g.TranslateTransform(x,y);g.ScaleTransform(size/100,size/100);
            g.RotateTransform(-12,MatrixOrder.Prepend);
            using(var pole=new Pen(Color.FromArgb(136,141,154),4))g.DrawLine(pole,0,0,0,87);
            Circle(g,Color.FromArgb(216,217,220),0,0,3);
            for(int i=0;i<76;i++)
            {
                double a=6.3*i/76-5.6*t;
                float wave=(float)((i/76.0)*Math.Sin(a)*9-4*Math.Sin(i*.073));
                int c=(int)(206+26*Math.Cos(a));
                Paint(g,Color.FromArgb(255,c,25),i+1,wave+3,1.6f,44+wave*.2f);
            }
        }finally{g.Restore(save);}
    }
    internal static void Telemetry(Graphics g,RectangleF rect,double t,bool dark)
    {
        var save=g.Save();
        try{
            g.SetClip(rect,CombineMode.Intersect);g.TranslateTransform(rect.Left,rect.Top);
            float w=rect.Width,h=rect.Height;
            Color grid=dark?Color.FromArgb(64,162,166,176):Color.FromArgb(60,119,124,140);
            using(var pen=new Pen(grid,1)){
                for(int i=0;i<=16;i++)g.DrawLine(pen,i*w/16,0,i*w/16,h);
                for(int i=0;i<=3;i++)g.DrawLine(pen,0,i*h/3,w,i*h/3);
            }
            for(int j=0;j<2;j++)
            {
                var points=new PointF[141];
                for(int i=0;i<points.Length;i++)
                {
                    double u=i/140d+t*.19, phase=2*Math.PI*(u*2.35+j*.42);
                    double v=.5+.26*Math.Sin(phase)+.125*Math.Cos(phase*3.6)+.06*Math.Cos(phase*7.2);
                    if(j==1)v=1-v;
                    points[i]=new PointF(w*i/140f,h*(float)(.075+v*.85));
                }
                using(var p=new Pen(j==1?Red:dark?Color.FromArgb(171,190,218):Color.FromArgb(83,94,116),j==1?2.25f:1.4f))g.DrawLines(p,points);
            }
            float scan=w*(float)((.72+t*.4)%1);
            using(var beam=new LinearGradientBrush(new PointF(scan-w*.19f,0),new PointF(scan,0),
                      Color.Transparent,Color.FromArgb(55,236,25,49)))g.FillRectangle(beam,scan-w*.19f,0,w*.19f,h);
            Paint(g,Red,scan-1,0,2,h);
        }finally{g.Restore(save);}
    }
    static readonly PointF[] Circuit=Road();
    static PointF[] Road()
    {
        using(var road=new GraphicsPath())
        {
            road.AddLine(46,52,210,52);
            road.AddBezier(210,52,229,52,239,42,252,40);
            road.AddLine(252,40,280,38);road.AddBezier(280,38,301,36,304,13,284,9);
            road.AddLine(284,9,247,4);road.AddBezier(247,4,224,1,217,30,199,30);
            road.AddLine(199,30,183,30);road.AddBezier(183,30,170,30,171,6,152,6);
            road.AddLine(152,6,109,6);road.AddBezier(109,6,95,6,84,29,72,29);
            road.AddLine(72,29,50,29);road.AddBezier(50,29,29,29,24,0,7,15);
            road.AddBezier(7,15,-6,29,14,52,46,52);
            road.Flatten(null,.15f);return road.PathPoints;
        }
    }
    internal static PointF CarAt(double fraction,out float angle)
    {
        float length=0;
        for(int i=1;i<Circuit.Length;i++)length+=Distance(Circuit[i],Circuit[i-1]);
        float left=Unit(fraction)*length;
        for(int i=1;i<Circuit.Length;i++)
        {
            PointF a=Circuit[i-1],b=Circuit[i];
            float d=Distance(a,b);
            if(d<.0001f)continue;
            if(left<=d||i==Circuit.Length-1){
                angle=(float)(180*Math.Atan2(b.Y-a.Y,b.X-a.X)/Math.PI);
                return new PointF(a.X+(b.X-a.X)*left/d,a.Y+(b.Y-a.Y)*left/d);
            }
            left-=d;
        }
        angle=0;return Circuit[0];
    }
    static float Distance(PointF a,PointF b){float dx=a.X-b.X,dy=a.Y-b.Y;return (float)Math.Sqrt(dx*dx+dy*dy);}
    internal static void Track(Graphics g,float x,float y,float scale,double fraction,bool dark)
    {
        var save=g.Save();
        try{
            g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);
            using(var shadow=new Pen(dark?Color.FromArgb(64,68,80):Color.FromArgb(169,173,180),8))
            using(var route=new Pen(dark?Color.FromArgb(31,34,43):Color.FromArgb(240,241,244),4.6f))
            using(var dash=new Pen(dark?Color.FromArgb(153,158,169):Color.FromArgb(143,147,151),.85f)){
                shadow.LineJoin=route.LineJoin=LineJoin.Round;dash.DashPattern=new[]{4f,5f};
                g.DrawLines(shadow,Circuit);g.DrawLines(route,Circuit);g.DrawLines(dash,Circuit);
            }
            for(int i=0;i<3;i++)for(int j=0;j<4;j++)
                Paint(g,(i+j)%2==0?Color.White:Color.Black,40+i*2.5f,47+j*2.5f,2.5f,2.5f);
            float rotation;
            PointF car=CarAt(fraction,out rotation);
            if(fraction>0)using(var trace=new Pen(Red,2.7f))
            {
                var path=new PointF[141];
                for(int i=0;i<path.Length;i++){float ignored;path[i]=CarAt(fraction*i/140,out ignored);}
                g.DrawLines(trace,path);
            }
            g.TranslateTransform(car.X,car.Y);g.RotateTransform(rotation);
            Circle(g,Color.FromArgb(60,255,34,37),0,0,13);
            for(int k=-1;k<=1;k+=2)
            {
                Paint(g,Color.Black,-9,k*4.8f-1.8f,5.5f,3.6f);
                Paint(g,Color.Black,5,k*4.8f-1.6f,4.3f,3.2f);
                Paint(g,Color.FromArgb(230,237,240),-8,k*5-1,3.5f,1.4f);
                Paint(g,Color.FromArgb(230,237,240),6,k*5-1,2.5f,1.4f);
            }
            Paint(g,Color.White,-12,-6,2,12);Paint(g,Color.White,10,-6,2,12);
            Shape(g,Color.White,-10,-2,-3,-4,4,-2,11,-1,11,1,4,2,-3,4,-10,2);
            Shape(g,Red,-10,-1,-3,-3,4,-1,10,0,-3,3,-10,1);
            Circle(g,Ink,1,0,1.9f);
        }finally{g.Restore(save);}
    }
}

internal sealed class SignalStrip : Control
{
    internal bool Pause;
    internal double? PreviewTime {get;set;}
    internal string Kind;
    internal double Fraction;
    readonly System.Diagnostics.Stopwatch clock=new System.Diagnostics.Stopwatch();
    readonly Timer timer=new Timer{Interval=40};
    internal SignalStrip(string kind,Rectangle area)
    {
        Kind=kind;Bounds=area;
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint,true);
        AccessibleRole=AccessibleRole.Graphic;
        AccessibleName=kind=="error"?"Жёлтый флаг":kind=="success"?"Стартовые огни":"Прогресс";
        timer.Tick+=delegate{
            if(!Visible||Pause||(Kind=="success"&&clock.Elapsed.TotalSeconds>=1.3))timer.Stop();
            Invalidate();
        };
        VisibleChanged+=delegate{
            if(Visible){clock.Restart();if(!Pause&&SystemInformation.IsMenuAnimationEnabled)timer.Start();}
            else{clock.Reset();timer.Stop();}
        };
    }
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        bool still=Pause||!SystemInformation.IsMenuAnimationEnabled;
        double t=still?0:(PreviewTime??clock.Elapsed.TotalSeconds);
        if(Kind=="error")RaceMotion.Yellow(g,4,11,Height*.83f,t);
        else if(Kind=="success")RaceMotion.Lights(g,0,Height*.5f,Math.Min(Height/80f,Width/280f),t,still);
        else if(Kind=="download"){
            float z=Math.Min(Width/326f,Height/78f);
            RaceMotion.Track(g,(Width-300*z)/2,12*z,z,Fraction,true);
        }
        else if(Kind=="install")RaceMotion.Wheel(g,Width*.5f,Height*.5f,Height*.92f,t,Fraction,still);
        else RaceMotion.Telemetry(g,new RectangleF(0,4,Width,Height-8),t,true);
    }
}
