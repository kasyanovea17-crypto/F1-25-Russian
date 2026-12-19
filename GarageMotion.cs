// Garage · all artwork and animation use the existing images carried in the
// launcher. No second window, capture of the desktop, audio input or game hook.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Media;
using System.Windows.Forms;

internal sealed class GarageFeedback : IDisposable {
    readonly SoundPlayer[] players=new SoundPlayer[3];
    readonly MemoryStream[] waves=new MemoryStream[3];
    int playing=-1;
    static double Ping(double t,double hz,double decay) {
        if(t<=0)return 0;
        return Math.Min(1,t/.0025)*Math.Exp(-t/decay)*Math.Sin(2*Math.PI*t*hz);
    }
    // 0 mechanical tap, 1 radio acknowledgement, 2 completed check.
    internal static byte[] Wave(int kind) {
        const int rate=48000;
        int n=kind==0?2800:kind==1?6020:10560;
        using(var data=new MemoryStream())
        using(var w=new BinaryWriter(data)){
            w.Write(0x46464952);w.Write(36+n*2);w.Write(0x45564157);w.Write(0x20746d66);
            w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);
            w.Write((short)2);w.Write((short)16);w.Write(0x61746164);w.Write(n*2);
            var r=new Random(2957);
            for(int i=0;i<n;i++){
                double t=i/(double)rate;
                double tap=(r.NextDouble()-.5)*Math.Exp(-t/.004)*Math.Min(1,t/.0005)+
                    Ping(t,366,.010)*.57+Ping(t,1700,.006)*.15;
                double sample=kind==0?tap:kind==1?tap*.62+Ping(t,612,.028)*.36+Ping(t-.033,918,.021)*.24:
                    Ping(t,640,.045)*.43+Ping(t-.065,960,.042)*.36;
                w.Write((short)(5700*sample*Math.Min(1,(n-i)/420.0)));
            }
            w.Flush();return data.ToArray();
        }
    }
    internal void Cue(int index) {
        if(players[index]==null){
            waves[index]=new MemoryStream(Wave(index),false);
            players[index]=new SoundPlayer(waves[index]);
            players[index].Load();
        }
        players[index].Play();playing=index;
    }
    internal void Stop(){
        int last=playing;playing=-1;
        if(last>=0)players[last].Stop();
    }
    public void Dispose() {
        try{Stop();}catch(InvalidOperationException){}
        for(int i=0;i<players.Length;i++){
            if(players[i]!=null)players[i].Dispose();
            if(waves[i]!=null)waves[i].Dispose();
        }
    }
}

internal static class GarageArt {
    // The existing drawing of the engineer has the microphone pivot at (764,132)
    // and ear cup at (831,115) on our 960x208 canvas. A small overscan leaves
    // the edges covered during the damped tilt. The LEDs follow the clip's RMS.
    static readonly float[] Levels=TeamRadio.Envelope(159);
    internal static void Headset(Graphics g,Bitmap hero,double time,double position) {
        bool live=time>=0;
        double t=live?time:0;
        float a=(float)Math.Sin(t*1.56),b=(float)Math.Sin(t*1.11);
        float drive=position<0||position>=1?0:Levels[Math.Min(158,(int)(position*159))]/30f;
        var container=g.Save();
        g.SetClip(new Rectangle(378,0,582,208),CombineMode.Intersect);
        var s=g.Save();
        g.TranslateTransform(769+a*4,111+b*4.0f);
        g.RotateTransform(a*1.05f);
        g.ScaleTransform(1.038f,1.038f);
        g.TranslateTransform(-769,-111);
        g.DrawImage(hero,new Rectangle(102,-9,858,224),0,0,hero.Width,hero.Height,GraphicsUnit.Pixel);
        if(live){
            var clip=g.Save();
            using(var cup=new GraphicsPath()){
                cup.AddEllipse(778,41,104,150);
                g.SetClip(cup,CombineMode.Intersect);
            }
            float x=652+(float)(.5+.5*Math.Sin(t*.91))*335;
            using(var shine=new LinearGradientBrush(new PointF(x,88),new PointF(x+59,112),Color.Transparent,Color.White)){
                shine.InterpolationColors=new ColorBlend{Colors=new[]{Color.FromArgb(0,228,239,255),Color.FromArgb(56,210,228,255),Color.FromArgb(0,217,247,255)},Positions=new[]{0f,.53f,1f}};
                g.FillPolygon(shine,new[]{new PointF(x-5,3),new PointF(x+102,3),new PointF(x+27,192),new PointF(x-81,192)});
            }
            g.Restore(clip);
            float pulse=.45f+.38f*(float)Math.Sin(t*3.7)+.6f*drive;
            using(var pen=new Pen(Color.FromArgb((int)(80+110*pulse),254,36,60),1.7f)){
                g.DrawArc(pen,748,116,32,32,(float)(t*62%360),154);
                g.DrawArc(pen,748,116,32,32,(float)(t*62%360)+172,53);
            }
            Glow(g,765,132,21,84*pulse);
            Glow(g,836,121,29,110*pulse);
            Glow(g,579,162,15,104*pulse);
            using(var p=new Pen(Color.FromArgb((int)(138+Math.Min(108,70*pulse+50*drive)),255,45,59),3.6f)){
                p.StartCap=p.EndCap=LineCap.Round;
                for(int i=0;i<3;i++){
                    float mid=829+i*7,cy=118+1.8f*i;
                    float h=(i==2?14:i==1?8:5)+4.4f*(float)(1+Math.Sin(5*t+i*1.83))*(.5f+drive);
                    g.DrawLine(p,mid+.34f*h,cy-h,mid-.34f*h,cy+h);
                }
            }
        }
        g.Restore(s);
        Color banner=RadioInk.Banner;
        using(var fade=new LinearGradientBrush(new Point(379,0),new Point(518,0),banner,Color.FromArgb(0,banner)))
            g.FillRectangle(fade,379,0,139,208);
        using(var edge=new SolidBrush(banner))g.FillRectangle(edge,378,0,2,208);
        g.Restore(container);
    }
    static void Glow(Graphics g,float x,float y,float size,float alpha) {
        using(var path=new GraphicsPath()){
            path.AddEllipse(x-size,y-size,size*2,size*2);
            using(var b=new PathGradientBrush(path)){
                b.CenterColor=Color.FromArgb((int)Math.Min(255,Math.Max(0,alpha)),255,15,40);
                b.SurroundColors=new[]{Color.FromArgb(0,255,0,17)};g.FillPath(b,path);
            }
        }
    }

    // A moving softbox is clipped to the paint, tyres and rear wing, never to
    // the header, lettering or navigation. Coordinates refer to first.jpg.
    internal static void Car(Graphics g,Image art,float px,float py,double t,double progress) {
        if(progress<1||t<0){RaceMotion.Reveal(g,art,progress);return;}
        var save=g.Save();
        g.SetClip(new RectangleF(0,0,960,640),CombineMode.Intersect);
        // Overscan remains at least two source pixels even at maximum travel.
        g.TranslateTransform(px*12.0f-15.0f,py*6.0f-9.0f);
        g.ScaleTransform(1.03125f,1.03125f);
        g.DrawImage(art,new Rectangle(0,0,960,640));
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float sweep=(float)(520+665*Math.Sin(.73*t-.93))+175*px;
        using(var body=new GraphicsPath(FillMode.Winding)){
            body.AddPolygon(new[]{new Point(82,353),new Point(187,307),new Point(300,267),new Point(443,244),
                new Point(572,257),new Point(570,183),new Point(630,170),new Point(744,231),new Point(790,245),
                new Point(758,321),new Point(545,371),new Point(406,397),new Point(207,333),new Point(124,365)});
            body.AddEllipse(293,288,164,160);body.AddEllipse(781,222,133,130);
            body.AddPolygon(new[]{new Point(721,177),new Point(738,154),new Point(926,145),new Point(899,206),new Point(806,225)});
            body.AddPolygon(new[]{new Point(142,429),new Point(212,378),new Point(274,363),new Point(281,418),new Point(157,439)});
            g.SetClip(body,CombineMode.Intersect);
        }
        using(var shine=new LinearGradientBrush(new PointF(sweep-150,253),new PointF(sweep+150,329),Color.Transparent,Color.White)){
            Color clear=Color.FromArgb(0,216,235,255);
            shine.InterpolationColors=new ColorBlend{Colors=new[]{clear,Color.FromArgb(26,165,212,252),
                Color.FromArgb(63,232,243,255),Color.FromArgb(18,238,241,255),clear,Color.FromArgb(32,203,226,255),clear},
                Positions=new[]{0,.35f,.48f,.56f,.59f,.63f,1}};
            g.FillPolygon(shine,new[]{new PointF(sweep-110,124),new PointF(sweep+185,124),new PointF(sweep+109,455),new PointF(sweep-190,455)});
        }
        using(var rail=new GraphicsPath()){
            rail.AddBezier(91,354,326,241,392,255,549,256);
            rail.StartFigure();rail.AddBezier(571,190,657,160,620,219,790,244);
            rail.StartFigure();rail.AddBezier(451,392,546,372,683,346,757,318);
            rail.StartFigure();rail.AddLine(733,163,908,149);
            using(var reflection=new LinearGradientBrush(new PointF(-40,0),new PointF(1002,0),Color.Transparent,Color.White)){
                float u=Math.Max(.13f,Math.Min(.87f,(float)(.50+.35*px+.17*Math.Sin(1.28*t))));
                Color clear=Color.FromArgb(0,206,229,255);
                reflection.InterpolationColors=new ColorBlend{Colors=new[]{clear,clear,Color.FromArgb(225,226,248,255),clear,clear},Positions=new[]{0,u-.123f,u,u+.123f,1}};
                using(var p=new Pen(reflection,2.4f))g.DrawPath(p,rail);
            }
        }
        foreach(var rim in new[]{new Rectangle(350,330,94,101),new Rectangle(816,251,83,89)}){
            float ang=(float)(t*36+px*58)%360;
            using(var p=new Pen(Color.FromArgb(119,225,238,255),1.6f)){
                g.DrawArc(p,rim,ang,38);g.DrawArc(p,rim,ang+177,19);
            }
        }
        g.Restore(save);
    }
}

// Region-shaped brush. The old page is painted only inside the mask. The new
// content is already live under it. A click, resize or a second navigation can
// end the transition without queuing another popup or forwarding stale targets.
internal sealed class InkCurtain : Control {
    Bitmap frame;
    float phase;
    internal InkCurtain() {
        SetStyle(ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                 ControlStyles.OptimizedDoubleBuffer,true);
        TabStop=false;Enabled=false;Visible=false;
        AccessibleRole=AccessibleRole.None;
    }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;}
        base.WndProc(ref m);
    }
    internal void ShowFrame(Bitmap bmp,Rectangle bounds) {
        Finish();Bounds=bounds;frame=bmp;SetTime(0);BringToFront();Visible=true;
    }
    static float Edge(float p,float y,int k) {
        float x=1270*(p*p*(3-2*p))-132+(289-y)*.31f;
        return x+(float)(17*Math.Sin(k*.35)+11*Math.Cos(k*1.73)+8*Math.Sin(k*7.777));
    }
    static PointF[] Streaks(float p,float shift) {
        var points=new PointF[152];
        int n=0;
        for(int i=0;i<149;i++){
            float y=i*4-3;
            points[n++]=new PointF(Edge(p,y,i)+shift,y);
        }
        points[n++]=new PointF(1480,590);points[n++]=new PointF(1480,-4);points[n]=points[0];
        return points;
    }
    internal void SetTime(float t) {
        if(t>=1||frame==null){Finish();return;}
        phase=t;
        using(var path=new GraphicsPath()){
            path.AddPolygon(Streaks(t,0));
            using(var matrix=new Matrix(Width/960f,0,0,Height/584f,0,0))path.Transform(matrix);
            Region=new Region(path);
        }
        Invalidate();
    }
    internal void Finish() {
        Visible=false;
        if(frame!=null){frame.Dispose();frame=null;}
        if(Region!=null)Region=null;
    }
    internal static void PaintFrame(Graphics g,Bitmap old,float t,int w,int h) {
        var s=g.Save();
        g.ScaleTransform(w/960f,h/584f);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var mask=new GraphicsPath()){
            mask.AddPolygon(Streaks(t,0));g.SetClip(mask,CombineMode.Intersect);
        }
        if(old!=null)g.DrawImage(old,new Rectangle(0,0,960,584));
        using(var black=new SolidBrush(Color.FromArgb(15,16,19)))
        using(var red=new SolidBrush(Color.FromArgb(230,9,20)))
        using(var cream=new SolidBrush(Color.FromArgb(242,239,233))){
            for(int i=0;i<149;i++){
                float y=i*4-3,x=Edge(t,y,i);
                float strand=63+(i*59)%47;
                g.FillPolygon(black,new[]{new PointF(x-72,y+6),new PointF(x+strand,y-4),new PointF(x+strand-13,y+2),new PointF(x-18,y+11)});
                if((i>41&&i<84)||(i>108&&i<122)||i%7==0)g.FillPolygon(red,new[]{
                    new PointF(x+6,y+2),new PointF(x+strand+(i*19)%44,y-6),new PointF(x+strand-10,y-1),new PointF(x+4,y+7)});
                if(i%11==0)g.FillEllipse(black,x+strand+14,y+5,5,4);
                if(i%9==0)g.FillRectangle(cream,x+37,y,14+i%15,1);
            }
        }
        g.Restore(s);
    }
    protected override void OnPaint(PaintEventArgs e) {
        if(frame==null)return;
        PaintFrame(e.Graphics,frame,phase,Width,Height);
    }
    protected override void Dispose(bool disposing){
        if(disposing)Finish();
        base.Dispose(disposing);
    }
}

sealed partial class Launcher {
    sealed partial class InkHome {
        readonly Timer garageClock=new Timer{Interval=27};
        readonly Stopwatch seconds=new Stopwatch(),cutTimer=new Stopwatch();
        readonly GarageFeedback clicks=new GarageFeedback();
        InkCurtain curtain;
        bool soundOn=true,brokenSound;
        float mouseX,mouseY,leanX,leanY;
        double lastTick;
        internal double PreviewTime=-1;
        internal double SceneTime {get{
            if(paused)return -1;
            return app.testing?PreviewTime:seconds.Elapsed.TotalSeconds;
        }}
        internal void SetView(float x,float y,double t) {
            if(!app.testing)throw new InvalidOperationException();
            leanX=x;leanY=y;PreviewTime=t;
            if(radio!=null)radio.AnimateHero(t);
        }
        void GarageMouse(MouseEventArgs e) {
            if(paused||Factor<=0||BoardVisible||GarageOpen||PitOpen||tab==1)return;
            mouseX=Math.Max(-1,Math.Min(1,((e.X-LeftPad)/Factor-480)/465));
            mouseY=Math.Max(-1,Math.Min(1,((e.Y-TopPad)/Factor-336)/275));
        }
        void Sound(int n) {
            if(!soundOn||brokenSound||app.testing||IsDisposed||!app.Visible)return;
            try{clicks.Cue(n);}
            catch(Exception ex){brokenSound=true;app.RecordUiFailure("garage.sound",ex);}
        }
        void SetVolume(bool on) {
            soundOn=on;brokenSound=false;
            if(!soundOn)try{clicks.Stop();}catch(Exception ex){app.RecordUiFailure("garage.mute",ex);}
            else Sound(1);
            Save();Invalidate();
        }
        void SetAnimation(bool enable) {
            paused=!enable;
            if(paused){boardClock.Reset();boardFrom="";mouseX=mouseY=leanX=leanY=0;FinishCut();}
            if(radio!=null){radio.FreezeAnimations(paused);radio.AnimateHero(SceneTime);}
            PlayIfVisible();Save();Invalidate();
        }
        void MotionTick(object sender,EventArgs e) {
            if(paused||app.overlayOpen||!Visible||!app.Visible||app.WindowState==FormWindowState.Minimized){
                SyncGarageMotion();return;
            }
            double t=seconds.Elapsed.TotalSeconds;
            float f=1-(float)Math.Exp(-11*Math.Max(0,t-lastTick));lastTick=t;
            leanX+=f*(mouseX-leanX);leanY+=f*(mouseY-leanY);
            if(cutTimer.IsRunning){
                double progress=cutTimer.Elapsed.TotalMilliseconds/435.0;
                if(progress>=1){FinishCut();SyncGarageMotion();}
                else curtain.SetTime((float)progress);
            }
            if(GarageOpen){
                if(garagePage=="voice"||garagePage=="clinic"||garagePage=="settings")
                    Invalidate(Viewport(0,56,960,garagePage=="clinic"&&checking?584:208));
            }else if(tab==1&&radio!=null&&radio.Visible)radio.AnimateHero(t);
            else if(!PitOpen&&!BoardVisible&&(movie==null||movie.Frame==null||t-lastPoster>.052))
                Invalidate(Viewport(0,56,960,584));
        }
        double lastPoster;
        void SyncGarageMotion() {
            if(garageClock==null||IsDisposed||Disposing)return;
            bool live=!paused&&!app.testing&&!app.overlayOpen&&!PitOpen&&Visible&&app.Visible&&app.WindowState!=FormWindowState.Minimized;
            if(!live)FinishCut();
            if(live&&!seconds.IsRunning){lastTick=seconds.Elapsed.TotalSeconds;seconds.Start();}
            if(!live)seconds.Stop();
            garageClock.Enabled=live&&(!BoardVisible||cutTimer.IsRunning);
        }
        Rectangle Viewport(float x,float y,float width,float height) {
            return Rectangle.FromLTRB((int)Math.Round(LeftPad+Factor*x),(int)Math.Round(TopPad+Factor*y),
                (int)Math.Round(LeftPad+Factor*(x+width)),(int)Math.Round(TopPad+Factor*(y+height)));
        }
        void FinishCut() {
            if(cutTimer==null)return;
            cutTimer.Reset();if(curtain!=null&&!curtain.IsDisposed)curtain.Finish();
        }
        void StartCut() {
            if(app.testing||paused||!Visible||app.overlayOpen||PitOpen||!IsHandleCreated||Factor<.2f||
               app.WindowState==FormWindowState.Minimized||Width>4096||Height>3072)return;
            CaptureCut();
        }
        void CaptureCut() {
            FinishCut();
            Bitmap copy=null;
            try {
                var area=Viewport(0,56,960,584);
                using(var full=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb)){
                    DrawToBitmap(full,ClientRectangle);
                    copy=full.Clone(area,PixelFormat.Format32bppPArgb);
                }
                if(curtain==null){
                    curtain=new InkCurtain();Controls.Add(curtain);
                }
                curtain.ShowFrame(copy,area);
                copy=null;cutTimer.Restart();garageClock.Start();
            } catch(Exception ex) {
                FinishCut();
                app.RecordUiFailure("garage.transition",ex);
            } finally{if(copy!=null)copy.Dispose();}
        }
        void CloseMotion() {
            FinishCut();garageClock.Stop();garageClock.Dispose();clicks.Dispose();
            if(garageHero!=null){garageHero.Dispose();garageHero=null;}
            CancelScan();DropEditor();
        }
    }
}
