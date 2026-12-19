// Native installer pages for the existing Ink window. Worker threads publish only
// milestones; no timer can declare success or advance the installer.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Launcher {
    internal sealed class PitWork {
        internal readonly string Action;
        internal volatile int Step, Detail;
        internal volatile int Gauge;
        internal volatile bool CopyWarning;
        internal PitWork(string action) { Action=action;Step=action=="install"?1:0; }
    }
    PitWork pitWork;
    PitWork BeginPit(string action) {
        return pitWork=ink!=null&&(action=="prepare"||action=="install"||action=="scan")
            ?new PitWork(action):null;
    }
    void InstallConfirmed() {
        if(testing||!prepared||!ready.Checked||busy||PendingUpdate||!install.Enabled)return;
        Run("install");
        // Synchronous preflight failures set a status instead of starting a worker.
        if(!busy&&ink!=null&&ink.PitOpen&&currentPage=="confirm")ShowPage("install");
    }
    bool RoutePit(string id) {
        if(ink==null||ink.IsDisposed)return false;
        bool confirm=id=="confirm"&&prepared&&detectedProfile!=null&&!PendingUpdate;
        bool progressPage=id=="progress"&&busy&&pitWork!=null;
        bool done=id=="success"&&installed&&detectedProfile!=null&&pitWork!=null&&pitWork.Action=="install";
        if(confirm||progressPage||done){
            try {
                if(confirm&&(currentPage!="confirm"||!ink.PitOpen))ready.Checked=false;
                currentPage=id;
                foreach(var page in pages)if(page.Key!="install")page.Value.Visible=false;
                overlayOpen=false;shade.Visible=false;returnFocus=null;
                ink.EnterPit(id,pitWork);
                RefreshControls();
                ink.FocusPit();
                return true;
            } catch(Exception ex) {
                RecordUiFailure("pit.open",ex);
            }
        }
        pitWork=null;
        bool clearConsent=ink.PitOpen&&currentPage=="confirm";
        ink.LeavePit();
        if(clearConsent)ready.Checked=false;
        return false;
    }

    sealed partial class InkHome {
        PitPage pit;
        internal bool PitOpen {get; private set;}
        internal void SyncPit(){if(PitOpen)pit.Sync();}
        internal void FocusPit(){if(PitOpen)pit.FocusInitial();}
        void ArrangePit(){
            if(pit==null||Factor<=0)return;
            int x=(int)Math.Round(LeftPad),y=(int)Math.Round(TopPad+56*Factor);
            pit.Bounds=Rectangle.FromLTRB(x,y,Width-x,Height-(int)Math.Round(TopPad));
        }
        internal void EnterPit(string id,PitWork work) {
            if(pit==null) {
                pit=new PitPage(app){Visible=false};
                Controls.Add(pit);
            }
            DismissBoard(false);
            if(radio!=null)radio.Visible=false;
            tab=0;hidden=keyboard=false;hot=key=press="";
            hits.Clear();tip.SetToolTip(this,null);Cursor=Cursors.Default;
            PitOpen=true;
            ArrangePit();
            pit.Bind(id,work,platform,paused);
            pit.Visible=true;pit.BringToFront();
            PlayIfVisible();Invalidate();
        }
        internal void LeavePit() {
            if(!PitOpen)return;
            PitOpen=false;pit.Visible=false;pit.ReleasePage();
            hot=key=press="";keyboard=false;hits.Clear();
            tip.SetToolTip(this,null);Cursor=Cursors.Default;
            PlayIfVisible();Invalidate();
            if(CanFocus)Focus();
        }
        static void Flag(Graphics g,GraphicsPath path,int right,int top) {
            var st=g.Save();
            try {
                g.SetClip(path,CombineMode.Intersect);
                g.TranslateTransform(right,top);
                using(var skew=new Matrix(1,0,-.33f,1,0,0))g.MultiplyTransform(skew);
                for(int row=0;row<7;row++)for(int col=-6;col<3;col++){
                    if(((row+col)&1)!=0)continue;
                    int a=Math.Min(35,5+(col+6)*5);
                    Fill(g,Color.FromArgb(a,45,0,15),col*13,row*13,13,13);
                }
            } finally {g.Restore(st);}
        }
        static void Stripes(Graphics g,int x,int y,int n,int h){
            int slant=(h+1)/2;
            using(var b=new SolidBrush(Color.FromArgb(235,18,38)))
                for(int i=0;i<n;i++,x+=12)g.FillPolygon(b,new[]{
                    new Point(x+slant,y),new Point(x+slant+8,y),new Point(x+8,y+h),new Point(x,y+h)});
        }
        static void SetupPaint(Graphics g,float sx,float sy) {
            g.ScaleTransform(sx,sy);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.InterpolationMode=InterpolationMode.Bilinear;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        }
        static readonly Color PitRed=Color.FromArgb(232,19,39),PitBlack=Color.FromArgb(21,22,27),
            PitGray=Color.FromArgb(78,85,102),PitGreen=Color.FromArgb(18,130,93),
            PitMuted=Color.FromArgb(195,201,213),PitLine=Color.FromArgb(213,214,218);

        sealed class PitCheck:CheckBox {
            internal PitCheck(){
                Text="Язык выбран, игра закрыта";AccessibleName=Text;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque,true);
                AutoSize=false;TabStop=true;Cursor=Cursors.Hand;
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                var owner=Parent as PitPage;
                if(owner!=null)owner.DrawUnderCheck(g,Bounds);
                else g.Clear(Color.White);
                SetupPaint(g,Width/404f,Height/52f);
                bool hover=ClientRectangle.Contains(PointToClient(MousePosition));
                Round(g,Checked?PitRed:hover?PitBlack:PitGray,5,14,24,24,5);
                if(!Checked)Round(g,Color.White,7,16,20,20,3);
                else Line(g,Color.White,2.1f,11,26,15,30,23,21);
                Label(g,Text,PitBlack,40,0,359,52,16,true);
                if(ShowFocusCues&&Focused)
                    using(var pen=new Pen(PitGray,1){DashStyle=DashStyle.Dot})g.DrawRectangle(pen,1,7,306,38);
            }
        }
        sealed class PitButton:Button {
            readonly bool main;
            internal PitButton(bool mainButton) {
                main=mainButton;UseVisualStyleBackColor=false;AutoSize=false;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque,true);
                FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;g.Clear(Onyx);
                bool hover=Enabled&&ClientRectangle.Contains(PointToClient(MousePosition));
                int w=main?288:164;
                SetupPaint(g,Width/(float)w,Height/58f);
                if(main) {
                    using(var p=new GraphicsPath()){
                        p.AddLine(17,0,281,0);p.AddArc(274,0,14,14,270,90);
                        p.AddLine(288,7,288,51);p.AddArc(274,44,14,14,0,90);p.AddLine(281,58,0,58);
                        p.CloseFigure();
                        Color c=!Enabled?Color.FromArgb(61,64,74):hover&&Capture?Color.FromArgb(191,8,25):hover?Color.FromArgb(255,35,48):PitRed;
                        using(var b=new SolidBrush(c))g.FillPath(b,p);
                        if(Enabled)Flag(g,p,w,0);
                    }
                    var fg=Enabled?Color.White:PitMuted;
                    Label(g,Text,fg,27,0,214,58,16.5f,true);
                    Icon(g,"arrow",hover?260:255,29,fg);
                } else {
                    var fg=hover?Color.White:PitMuted;
                    if(hover)Round(g,Color.FromArgb(36,37,43),1,4,154,50,6);
                    if(Text=="Отмена"){
                        Line(g,fg,1.6f,20,23,14,29,20,35);
                        Line(g,fg,1.6f,14,29,28,29);
                    }else {
                        using(var p=new Pen(fg,1.2f))g.DrawRectangle(p,16,22,11,14);
                        for(int i=0;i<3;i++)Line(g,fg,1,14,25+4*i,18,25+4*i);
                        Line(g,fg,1,20,26,24,26);Line(g,fg,1,20,29,23,29);
                    }
                    Label(g,Text,fg,38,0,123,58,16.5f,true);
                }
                if(ShowFocusCues&&Focused)
                    using(var pen=new Pen(Color.White,1.2f){DashStyle=DashStyle.Dot})
                        g.DrawRectangle(pen,main?20:5,5,w-(main?26:11),47);
            }
        }

        sealed class PitPage:UserControl {
            readonly Launcher app;
            readonly Timer timer=new Timer{Interval=33};
            readonly Stopwatch clock=new Stopwatch();
            readonly PitCheck confirmed=new PitCheck{TabIndex=0};
            readonly PitButton back=new PitButton(false){TabIndex=2};
            readonly PitButton primary=new PitButton(true){TabIndex=1};
            readonly PrivateFontCollection fonts=new PrivateFontCollection();
            FontFamily display;
            IntPtr fontMemory;
            Bitmap surface,brake,rotor,lightMap,layer;
            string page="",client="";
            bool still,syncing;
            int lastStep=-1,lastDetail=-1;
            float previousAngle,stopAngle;
            PitWork work;
            // The window test freezes a timestamp only in Launcher(true).
            internal double previewTime=-1;
            double Seconds{get{return app.testing&&previewTime>=0?previewTime:clock.Elapsed.TotalSeconds;}}
            bool Running{get{return page=="progress"&&work!=null;}}
            bool Scan{get{return work!=null&&work.Action=="scan";}}
            internal PitPage(Launcher owner){
                app=owner;
                AutoScaleMode=AutoScaleMode.None;
                SetStyle(ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                    ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
                TabStop=false;AccessibleRole=AccessibleRole.Pane;
                try {
                    surface=Picture("base");brake=Picture("brake");
                    rotor=Picture("rotor");lightMap=Picture("light");
                    using(var stream=Resource("font.ttf")){
                        byte[] data;
                        using(var reader=new BinaryReader(stream))data=reader.ReadBytes(checked((int)stream.Length));
                        fontMemory=Marshal.AllocCoTaskMem(data.Length);
                        Marshal.Copy(data,0,fontMemory,data.Length);
                        fonts.AddMemoryFont(fontMemory,data.Length);
                        display=fonts.Families[0];
                    }
                    Controls.AddRange(new Control[]{confirmed,primary,back});
                    confirmed.CheckedChanged+=delegate {
                        if(!syncing&&page=="confirm"&&!app.busy&&app.ink.PitOpen)
                            app.ready.Checked=confirmed.Checked;
                    };
                    primary.Click+=delegate {
                        if(app.busy||!app.ink.PitOpen)return;
                        if(page=="confirm"&&confirmed.Checked)app.InstallConfirmed();
                        else if(page=="success")app.ShowPage("install");
                    };
                    back.Click+=delegate {
                        if(!app.busy&&app.ink.PitOpen)app.ShowPage(page=="success"?"log":"install");
                    };
                    timer.Tick+=Tick;
                }catch{Dispose();throw;}
            }
            static Stream Resource(string name){
                var stream=typeof(Launcher).Assembly.GetManifestResourceStream("F1RU.Pit.pit-"+name);
                if(stream==null)throw new FileNotFoundException("Не найден ресурс оформления: "+name);
                return stream;
            }
            static Bitmap Picture(string name) {
                using(var s=Resource(name+".png"))
                using(var img=Image.FromStream(s)){
                    var copy=new Bitmap(img.Width,img.Height,PixelFormat.Format32bppPArgb);
                    try{
                        using(var g=Graphics.FromImage(copy))g.DrawImageUnscaled(img,0,0);
                        return copy;
                    }catch{copy.Dispose();throw;}
                }
            }
            protected override void Dispose(bool disposing){
                if(disposing){
                    timer.Stop();timer.Dispose();clock.Stop();
                    DropCache();
                    if(surface!=null)surface.Dispose();
                    if(brake!=null)brake.Dispose();
                    if(rotor!=null)rotor.Dispose();
                    if(lightMap!=null)lightMap.Dispose();
                    if(display!=null)display.Dispose();
                    fonts.Dispose();
                    if(fontMemory!=IntPtr.Zero){Marshal.FreeCoTaskMem(fontMemory);fontMemory=IntPtr.Zero;}
                }
                base.Dispose(disposing);
            }
            void DropCache(){
                if(layer!=null){layer.Dispose();layer=null;}
            }
            Rectangle Box(int x,int y,int w,int h){
                double sx=Width/960d,sy=Height/584d;
                return Rectangle.FromLTRB((int)Math.Round(x*sx),(int)Math.Round(y*sy),
                    (int)Math.Round((x+w)*sx),(int)Math.Round((y+h)*sy));
            }
            protected override void OnResize(EventArgs e){
                base.OnResize(e);DropCache();
                if(confirmed==null||Width==0||Height==0)return;
                confirmed.Bounds=Box(41,338,404,52);
                back.Bounds=Box(35,506,164,58);
                primary.Bounds=Box(636,506,288,58);
            }
            internal void DrawUnderCheck(Graphics g,Rectangle bounds) {
                if(layer!=null)g.DrawImageUnscaled(layer,-bounds.Left,-bounds.Top);
                else g.Clear(Color.FromArgb(249,249,248));
            }
            internal void Bind(string id,PitWork job,string platform,bool paused){
                bool change=page!=id||work!=job;
                stopAngle=Running?previousAngle:0;
                page=id;work=job;still=paused;
                client=platform=="Steam"||platform=="EA app"?platform:"Steam или EA app";
                if(change){
                    clock.Restart();lastStep=lastDetail=-1;
                    DropCache();
                }
                SuspendLayout();
                try {
                    confirmed.Visible=page=="confirm";
                    primary.Visible=back.Visible=!Running;
                    primary.Text=page=="success"?"На главный экран":"Установить перевод";
                    back.Text=page=="success"?"Журнал":"Отмена";
                    AccessibleName=Running?Activity():page=="success"?"Перевод установлен":"Перед установкой";
                    AccessibleDescription=Running?Info():page=="success"?VersionText():VoiceTitle(app.SelectedVoice);
                    Sync();
                } finally {ResumeLayout();}
                SyncMotion();Invalidate();
            }
            internal void FocusInitial(){
                if(page=="confirm"&&confirmed.CanFocus)confirmed.Focus();
                else if(page=="success"&&primary.CanFocus)primary.Focus();
                else if(Parent!=null&&Parent.CanFocus)Parent.Focus();
            }
            internal void Sync(){
                syncing=true;
                try {
                    confirmed.Checked=app.ready.Checked;
                    confirmed.Enabled=app.ready.Enabled&&app.prepared&&!app.PendingUpdate;
                    back.Enabled=!app.busy;
                    primary.Enabled=!app.busy&&(page=="success"||(page=="confirm"&&app.install.Enabled&&confirmed.Checked));
                } finally {syncing=false;}
            }
            internal void ReleasePage(){
                clock.Reset();timer.Stop();work=null;page="";previousAngle=stopAngle=0;
                DropCache();
            }
            protected override void OnVisibleChanged(EventArgs e){
                base.OnVisibleChanged(e);SyncMotion();
            }
            internal void SyncMotion(){
                if(app==null||IsDisposed||Disposing)return;
                if((app.testing&&previewTime>=0)||!Visible||page==""||!app.Visible||app.WindowState==FormWindowState.Minimized){
                    clock.Stop();timer.Stop();return;
                }
                clock.Start();timer.Interval=still?150:33;
                timer.Enabled=Running||(!still&&Seconds<(page=="success"?1.35:.65));
            }
            void Tick(object sender,EventArgs e){
                if(!Visible||app.WindowState==FormWindowState.Minimized){SyncMotion();return;}
                if(app.testing&&previewTime>=0){timer.Stop();return;}
                if(Running&&(lastStep!=work.Step||lastDetail!=work.Detail)){
                    AccessibleDescription=Info();
                    DropCache();Invalidate();return;
                }
                if(!Running&&Seconds>=(page=="success"?1.35:.65))timer.Stop();
                if(!still){
                    Invalidate(Box(490,16,466,466));
                    if(Running)Invalidate(Box(38,312,410,144));
                    if(page=="success")Invalidate(Box(143,88,306,116));
                }
            }
            string Activity(){return Scan?"Проверка игры":work.Action=="prepare"?"Проверка файлов":"Установка перевода";}
            string Info(){
                if(Scan)return work.Step==0?"Сравниваем файлы игры":"Проверяем резервную копию";
                if(work.Step==2)return "Проверяем резервную копию";
                if(work.Step==1)return "Устанавливаем русский текст";
                return work.Detail==2?"Сравниваем файлы игры":work.Detail==1?"Проверяем совместимость":"Проверяем каталог версий";
            }
            string VersionText(){
                var profile=app.detectedProfile;
                return profile==null?"":profile.DisplayGame+"     /     Перевод  "+profile.TextVersion;
            }
            float WheelAngle(double t){
                if(still)return 0;
                if(Running){
                    // Ease in, then keep a constant angular speed independent of the frame rate.
                    return (float)((112*(t-.24*(1-Math.Exp(-t/.24))))%360);
                }
                if(t>=.62||stopAngle==0)return 0;
                double u=1-t/.62;
                // Settle by the shortest arc instead of accelerating through an extra lap.
                return (float)((stopAngle>180?stopAngle-360:stopAngle)*u*u*u);
            }
            protected override void OnPaint(PaintEventArgs e){
                if(page==""||Width<=0||Height<=0){e.Graphics.Clear(Onyx);return;}
                int step=Running?work.Step:0,detail=Running?work.Detail:0;
                if(layer==null||lastStep!=step||lastDetail!=detail){
                    DropCache();
                    layer=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
                    using(var canvas=Graphics.FromImage(layer)){
                        canvas.Clear(Onyx);
                        SetupPaint(canvas,Width/960f,Height/584f);
                        canvas.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        canvas.DrawImage(surface,new Rectangle(0,0,960,485));
                        canvas.DrawImage(brake,new Rectangle(492,18,462,462));
                        if(Running)Progress(canvas,step);
                        else if(page=="confirm")Preparation(canvas);
                        else Completion(canvas);
                    }
                    lastStep=step;lastDetail=detail;
                }
                var g=e.Graphics;double t=Seconds;
                g.DrawImageUnscaled(layer,0,0);
                var saved=g.Save();
                try {
                    SetupPaint(g,Width/960f,Height/584f);
                    if(Running)Meter(g,step,still?0:t);
                    previousAngle=WheelAngle(t);
                    var rot=g.Save();
                    g.TranslateTransform(723,249);g.RotateTransform(previousAngle);
                    g.DrawImage(rotor,new Rectangle(-231,-231,462,462));g.Restore(rot);
                    g.DrawImage(lightMap,new Rectangle(492,18,462,462));
                    if(Running||page=="success"){
                        double value=Running?Math.Max(step/(Scan?2d:3d),work.Gauge*.001):1;
                        RaceMotion.Ring(g,723,249,221,value,Scan?2:3,t,still);
                    }
                    if(Running&&(Scan||work.Action=="prepare"))
                        RaceMotion.Telemetry(g,new RectangleF(46,395,382,52),still?0:t,false);
                    if(page=="success")RaceMotion.Lights(g,151,146,.99f,t,still);
                } finally {
                    g.Restore(saved);
                    // Leave a message-pump gap after a slow high-DPI paint.
                    if(timer.Enabled){timer.Stop();SyncMotion();}
                }
            }

            void PageTag(Graphics g,string title){
                Stripes(g,46,50,3,14);
                Label(g,title,PitBlack,94,43,121,28,13,true);
                int x=title=="ГОТОВО"?167:title=="ПРОВЕРКА"?185:title=="УСТАНОВКА"?194:201;
                Label(g,"/ ",Color.FromArgb(166,170,178),x,43,18,28,13,false);
                Label(g,"F1 25",PitGray,x+18,43,154,28,13,true);
            }
            // Position actual glyph bounds to keep the display face clear of the wheel.
            static void Type(Graphics g,string text,FontFamily family,Color color,
                             float x,float y,float width,float height,bool condensed){
                using(var letters=new GraphicsPath())
                using(var fmt=StringFormat.GenericTypographic)
                using(var brush=new SolidBrush(color)){
                    var style=family.IsStyleAvailable(FontStyle.Bold)?FontStyle.Bold:FontStyle.Regular;
                    letters.AddString(text,family,(int)style,60,PointF.Empty,fmt);
                    var b=letters.GetBounds();
                    if(b.Width<=0||b.Height<=0)return;
                    float sx=Math.Min(width/b.Width,height/b.Height),sy=condensed?height/b.Height:sx;
                    using(var m=new Matrix(sx,0,0,sy,x-b.Left*sx,y-b.Top*sy))letters.Transform(m);
                    g.FillPath(brush,letters);
                }
            }
            void Headline(Graphics g,string text,int y){
                Type(g,text,display,PitBlack,47,y,418,31,false);
            }
            static void Dot(Graphics g,Color c,float x,float y,float r){
                using(var b=new SolidBrush(c))g.FillEllipse(b,x-r,y-r,2*r,2*r);
            }
            static void TickMark(Graphics g,Color c,float x,float y,float size) {
                Line(g,c,size*.16f,x-size*.48f,y,x-size*.17f,y+size*.30f,x+size*.5f,y-size*.37f);
            }
            void Preparation(Graphics g) {
                PageTag(g,"ПОДГОТОВКА");
                Headline(g,"Перед установкой",115);
                string language=app.SelectedVoice=="japanese"?"Japanese":"English";
                if(client=="Steam или EA app"){
                    Label(g,"Закройте игру. В Steam или EA app выберите",PitGray,44,168,425,27,17.5f,false);
                    Label(g,language+" и дождитесь загрузки файлов.",PitGray,44,194,425,27,17.5f,false);
                }else{
                    Label(g,"Закройте игру. В "+client+" выберите "+language+" и",PitGray,44,168,430,27,17.5f,false);
                    Label(g,"дождитесь загрузки языковых файлов.",PitGray,44,194,430,27,17.5f,false);
                }
                Fill(g,PitLine,46,256,382,1);Fill(g,PitLine,46,319,382,1);
                Line(g,PitBlack,1.55f,49,285,53,285,58,281,58,295,53,291,49,291,49,285);
                using(var p=new Pen(PitBlack,1.55f)){
                    g.DrawArc(p,55,283,9,10,-60,120);g.DrawArc(p,50,280,18,16,-55,110);
                }
                Label(g,"Озвучка",PitBlack,76,262,136,52,16.5f,true);
                using(var f=new Font("Segoe UI",16.5f,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var b=new SolidBrush(PitBlack))
                using(var fmt=new StringFormat{Alignment=StringAlignment.Far,LineAlignment=StringAlignment.Center})
                    g.DrawString(VoiceTitle(app.SelectedVoice),f,b,new RectangleF(203,262,228,52),fmt);
            }
            void Completion(Graphics g) {
                PageTag(g,"ГОТОВО");
                Dot(g,Color.FromArgb(222,244,236),83,146,44);
                Dot(g,PitGreen,83,146,37);TickMark(g,Color.White,83,146,27);
                Headline(g,"Перевод установлен",218);
                Label(g,VersionText(),PitBlack,44,267,415,30,16,true);
                Label(g,"Запустите игру через "+client+".",PitGray,44,304,425,30,17.5f,false);
                if(work!=null&&work.CopyWarning){
                    var amber=Color.FromArgb(154,73,0);
                    Fill(g,amber,46,365,3,46);
                    Label(g,"Дополнительная копия не создана.",amber,57,359,374,28,16,true);
                    Label(g,"Подробности — в журнале.",PitGray,57,384,368,28,16,false);
                }
            }
            void Progress(Graphics g,int step) {
                PageTag(g,Scan||work.Action=="prepare"?"ПРОВЕРКА":"УСТАНОВКА");
                Headline(g,Activity(),115);
                using(var f=new FontFamily("Segoe UI")){
                    Type(g,"0"+(step+1),f,PitBlack,48,188,128,94,true);
                    Type(g,Scan?"/ 02":"/ 03",f,PitRed,190,241,98,41,false);
                }
                Dot(g,PitRed,50,366,4.5f);
                Label(g,Info(),PitGray,63,349,385,34,17,true);
                string[] stages=Scan?new[]{"Файлы игры","Копия"}:new[]{"Проверка","Перевод","Копия"};
                for(int i=0;i<stages.Length;i++){
                    int x=59+i*(Scan?221:188);
                    if(i>0)Fill(g,i<=step?PitRed:Color.FromArgb(59,61,68),x-64,534,39,2);
                    if(i==step){
                        Dot(g,Color.FromArgb(78,18,27),x,535,20);
                        Dot(g,PitRed,x,535,14.5f);
                    }else{
                        using(var p=new Pen(i<step?Color.FromArgb(71,158,130):Color.FromArgb(99,104,115),1.1f))
                            g.DrawEllipse(p,x-14,521,28,28);
                    }
                    if(i<step)TickMark(g,Color.FromArgb(93,227,182),x,535,13);
                    else Label(g,(i+1).ToString(),i==step?Color.White:PitMuted,x-13,520,26,30,15,true,true);
                    Label(g,stages[i],i==step?Color.White:PitMuted,x+23,514,Scan?134:99,42,15.5f,true);
                }
                Fill(g,Color.FromArgb(53,54,61),698,515,1,40);
                using(var p=new Pen(PitMuted,1.4f)){
                    g.DrawRectangle(p,733,533,11,9);g.DrawArc(p,735,527,7,9,180,180);
                    g.DrawLine(p,738.5f,536,738.5f,539);
                }
                Label(g,"Не закрывайте лаунчер.",PitMuted,758,512,194,23,13.8f,false);
                Label(g,"Игра не запустится сама.",PitMuted,758,533,194,23,13.8f,false);
            }
            void Meter(Graphics g,int step,double t) {
                // Independent stage groups. Only a real worker milestone fills one.
                int count=Scan?2:3,n=Scan?16:10;
                float dx=Scan?11.8f:12.4f,span=390f/count;
                for(int j=0;j<count;j++){
                    for(int i=0;i<n;i++){
                        float x=44+j*span+i*dx;
                        double wave=.5+.5*Math.Cos((i/(double)n-t*.82)*Math.PI*2);
                        var color=j<step?PitRed:j>step?Color.FromArgb(213,214,218)
                            :Color.FromArgb(232,still?72:26+(int)(116*wave),still?97:46+(int)(109*wave));
                        using(var b=new SolidBrush(color))
                            g.FillPolygon(b,new[]{new PointF(x+4,322),new PointF(x+dx+1,322),
                                new PointF(x+dx-3,334),new PointF(x,334)});
                    }
                }
            }
        }
    }
}
