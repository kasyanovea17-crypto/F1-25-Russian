// F1 25 · Ink Live. Only the home surface is custom painted. Commands are routed to
// the existing native installer, profile checks, diagnostics and dialogs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Threading;
using System.Windows.Forms;

sealed partial class Launcher {
    InkHome ink;
    Rectangle inkNormal;
    bool inkMax;
    void OpenInk() {
        if (ink != null) return;
        header.Visible=footer.Visible=journal.Visible=help.Visible=false;
        ink=new InkHome(this);
        Controls.Add(ink); ink.BringToFront(); shade.BringToFront();
        shade.Anchor=AnchorStyles.Left | AnchorStyles.Top;
        Text="Формула на русском  ·  Karsvein  ·  0.33.2-r6";
        Activated+=delegate { ink.PlayIfVisible(); };
        VisibleChanged+=delegate { ink.PlayIfVisible(); };
        SizeChanged+=delegate { ArrangeInk(); };
        path.TextChanged+=delegate { ink.LocationChangedByUser(); };
        translation.SelectedIndexChanged+=delegate { ink.Invalidate(); };
        Shown+=delegate { ArrangeInk();ink.Focus(); };
        ArrangeInk();
    }
    void ArrangeInk() {
        if (ink==null || ink.IsDisposed || WindowState==FormWindowState.Minimized) {
            if(ink!=null&&!ink.IsDisposed) ink.PlayIfVisible();
            return;
        }
        ink.Bounds=ClientRectangle;
        shade.Bounds=ClientRectangle;
        foreach(var p in pages.Values)if(p.Parent==shade)
            p.Location=new Point(Math.Max(0,(ClientSize.Width-p.Width)/2),Math.Max(0,(ClientSize.Height-p.Height)/2));
        ink.PlayIfVisible();
    }
    void ToggleInkMax() {
        if (ink==null||busy||overlayOpen) return;
        if(inkMax) {inkMax=false;Bounds=inkNormal;}
        else {inkNormal=Bounds;inkMax=true;Bounds=Screen.FromControl(this).WorkingArea;}
        ArrangeInk();
    }
    void RefreshInk() {
        if(ink==null || ink.IsDisposed)return;
        bool returning=!ink.Enabled&&!overlayOpen;
        ink.Enabled=!overlayOpen;
        if(returning&&ink.tab==1)ink.Probe();
        if(!overlayOpen) {AcceptButton=null;if(!ink.Focused&&Visible&&ContainsFocus)ink.Focus();}
        ink.PlayIfVisible();ink.Invalidate();
    }
    void InkVoice(bool installNow, bool max) {
        if(busy||testing)return;
        string game=path.Text.Trim();
        if(String.IsNullOrWhiteSpace(game)||!Directory.Exists(game)){ShowPage("settings");return;}
        ink.Hold=true; ink.PlayIfVisible();
        try {
            if(max) {
                using(var w=new MaxVoiceWindow(home,game)){
                    w.ShowDialog(this);
                    if(!string.IsNullOrWhiteSpace(w.LastReport))logBox.Text=lastLog=w.LastReport;
                }
            } else {
                using(var w=new EngineerVoiceWindow(home,game)){
                    if(installNow)w.RequestInstallOnOpen();
                    w.ShowDialog(this);
                    if(!string.IsNullOrWhiteSpace(w.LastReport))logBox.Text=lastLog=w.LastReport;
                }
            }
        }catch(Exception ex){
            RecordUiFailure("ink.voice",ex);
            lastLog=logBox.Text=StartupDiagnostics.Message(ex);
            SetStatus("Не удалось открыть озвучку",lastLog,accent); ShowPage("error");
        }finally{ink.Hold=false;ink.Probe();RefreshInk();}
    }

    sealed class InkHome:Control {
        readonly Launcher app;
        readonly Image paper,brush,brand;
        readonly ToolTip tip = new ToolTip {InitialDelay=480, ReshowDelay=130,AutoPopDelay=7500};
        InkMovie movie;
        bool paused,light,hidden,keyboard;
        public bool Hold;
        string platform,hot="",key="",press="",error="";
        int generation,title=1;
        internal int tab;
        EngineerBankStatus sound;
        bool checking;
        readonly string prefs;
        ContextMenuStrip menu;
        readonly List<Target> hits=new List<Target>();
        sealed class Target {public RectangleF Box; public string Id,Name;}
        static readonly Color Red=Color.FromArgb(230,9,20),Onyx=Color.FromArgb(16,17,21);
        Color Bar{get{return light?Color.FromArgb(251,251,252):Onyx;}}
        Color Fg{get{return light?Onyx:Color.White;}}
        Color Faint{get{return light?Color.FromArgb(69,73,83):Color.FromArgb(191,195,206);}}
        Color Active{get{return light?Color.FromArgb(231,232,236):Color.FromArgb(33,35,40);}}
        Color Edge{get{return light?Color.FromArgb(191,195,201):Color.FromArgb(63,65,72);}}
        static Image LoadBitmap(string dir,string file) {
            using(var img=Image.FromFile(Path.Combine(dir,file)))
                return new Bitmap(img);
        }
        public InkHome(Launcher form) {
            app=form;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable|ControlStyles.Opaque,true);
            TabStop=true; AccessibleName="Формула на русском";AccessibleRole=AccessibleRole.Pane;
            var media=Path.Combine(app.home,"assets","ink");
            paper=LoadBitmap(media,"first.jpg");brush=LoadBitmap(media,"race-lettering.png");brand=LoadBitmap(media,"brand.png");
            prefs=Path.Combine(Path.GetDirectoryName(app.folderPreferencePath),"ink-ui.txt");
            paused=!SystemInformation.IsMenuAnimationEnabled;
            if(!app.testing)try{
                if(File.Exists(prefs)&&new FileInfo(prefs).Length<32){
                    string x=File.ReadAllText(prefs).Trim();
                    if(x.Length==3&&x[0]>='1'&&x[0]<='3'){
                        title=x[0]-'0'; light=x[1]=='L';paused=x[2]=='P';
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            platform=app.testing?"Steam":app.ClientName;
            if(!app.testing)movie=new InkMovie(Path.Combine(media,"live.mp4"),delegate{if(!IsDisposed&&Visible&&!Hold&&!app.overlayOpen)Invalidate();});
            MouseDown+=Down;MouseUp+=Up;MouseMove+=MoveOver;
            MouseLeave+=delegate{hot="";tip.SetToolTip(this,null);Invalidate();};
            MouseDoubleClick+=delegate(object s, MouseEventArgs e){ if(!hidden&&At(e.Location)==null&&e.Button==MouseButtons.Left)app.ToggleInkMax();};
        }
        public void PlayIfVisible(){
            if(movie!=null)movie.Play(!paused&&!Hold&&!app.overlayOpen&&Visible&&app.Visible&&app.WindowState!=FormWindowState.Minimized);
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                if(movie!=null){movie.Dispose();movie=null;}
                if(menu!=null)menu.Dispose();
                tip.Dispose();paper.Dispose();brush.Dispose();brand.Dispose();
            }
            base.Dispose(disposing);
        }
        void Save(){
            if(app.testing)return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(prefs));
                File.WriteAllText(prefs,title.ToString()+(light?"L":"D")+(paused?"P":"M"));
            } catch(Exception ex){app.RecordUiFailure("ink.appearance",ex);}
        }
        public void LocationChangedByUser(){
            generation++;sound=null;checking=false;error="";platform=app.ClientName;
            if(tab==1&&!app.overlayOpen)Probe();Invalidate();
        }
        public void Probe(){
            int id=++generation; string root=app.path.Text.Trim();
            sound=null;error="";checking=false;
            if(app.testing){sound=new EngineerBankStatus{CanInstall=true,Message="Дополнительный пакет"};Invalidate();return;}
            if(String.IsNullOrEmpty(root)){error="Выберите папку игры";Invalidate();return;}
            checking=true;Invalidate();
            ThreadPool.QueueUserWorkItem(delegate{
                EngineerBankStatus status=null;Exception issue=null;
                try{status=EngineerBanks.Inspect(root);}
                catch(Exception ex){issue=ex;}
                try{
                    if(!IsDisposed&&IsHandleCreated)BeginInvoke((Action)delegate{
                        if(IsDisposed||id!=generation||root!=app.path.Text.Trim())return;
                        checking=false;error=issue==null?"":"Проверить файлы";sound=status;Invalidate();
                        if(issue!=null)app.RecordUiFailure("ink.voice.status",issue);
                    });
                }catch(InvalidOperationException){}
            });
        }
        void PickTab(int n){
            tab=n;keyboard=false;hot=key=press="";
            if(n==1)Probe();Invalidate();
        }
        bool CanDownload {get{return sound!=null&&sound.CanInstall&&!sound.Installed&&!sound.GameRunning;}}
        void Activate(string id){
            if(hidden){hidden=false;Invalidate();return;}
            if(id=="pause"){paused=!paused;PlayIfVisible();Save();}
            else if(id=="min")app.WindowState=FormWindowState.Minimized;
            else if(id=="close")app.Close();
            else if(id=="hide")hidden=true;
            else if(id=="full")app.ToggleInkMax();
            else if(id=="options")Options();
            else if(id=="translation")PickTab(0);
            else if(id=="voice")PickTab(1);
            else if(id=="status")PickTab(2);
            else if(!app.busy){
                if(id=="path"||id=="names")app.ShowPage("settings");
                else if(id=="browse")app.BrowseFolder();
                else if(id=="ru"||id=="orig"){if(app.translation.Enabled)app.translation.SelectedIndex=id=="ru"?0:1;}
                else if(id=="run")app.PrimaryAction();
                else if(id=="engineer"||id=="summary")app.InkVoice(false,false);
                else if(id=="max")app.InkVoice(false,true);
                else if(id=="download"&&!checking)app.InkVoice(CanDownload,false);
                else if(id=="voices")app.ShowPage("voice");
                else if(id=="state")app.ShowPage("care");
                else if(id=="care"||id=="log"||id=="updates")app.ShowPage(id);
            }
            Invalidate();
        }
        void Options(){
            if(menu!=null)menu.Dispose();
            menu=new ContextMenuStrip {Font=app.Font,BackColor=Theme.Surface,ForeColor=Theme.Ink,Renderer=new DarkMenuRenderer(),ShowImageMargin=false,Padding=new Padding(5)};
            AddChoice("Параметры игры",delegate{app.ShowPage("settings");});
            AddChoice("Озвучка и голосовые команды",delegate{app.ShowPage("voice");});
            AddChoice("Состояние игры и шрифты",delegate{app.ShowPage("care");});
            AddChoice("Журнал и отчёт",delegate{app.ShowPage("log");});
            AddChoice("Обновления",delegate{app.ShowPage("updates");});
            AddChoice("Вернуть оригинал",delegate{app.ShowPage("restore");});
            menu.Items.Add(new ToolStripSeparator());
            AddChoice(light?"Тёмные панели":"Светлые панели",delegate{light=!light;Save();Invalidate();});
            string[] variants={"Формула на русском","Русская версия","Боксы, приём!"};
            for(int i=1;i<=3;i++){int j=i;AddChoice((title==j?"✓  ":"     ")+j+"   "+variants[i-1],delegate{title=j;Save();Invalidate();});}
            menu.Items.Add(new ToolStripSeparator());
            AddChoice("Инструкция",delegate{app.ShowPage("help");});AddChoice("О проекте и контакты",delegate{app.ShowPage("about");});
            menu.Show(this,new Point(Width-12,(int)(Height*56f/640)),ToolStripDropDownDirection.BelowLeft);
        }
        void AddChoice(string name, Action run){
            var i=new ToolStripMenuItem(name){Padding=new Padding(11,5,11,5)};
            i.Click+=delegate{if(!app.busy)run();};menu.Items.Add(i);
        }
        float Factor{get{return Math.Min(Width/960f,Height/640f);}}
        float LeftPad{get{return (Width-960*Factor)*.5f;}}
        float TopPad{get{return (Height-640*Factor)*.5f;}}
        Target At(Point p){
            if(Factor<0.01f)return null;
            float x=(p.X-LeftPad)/Factor,y=(p.Y-TopPad)/Factor;
            for(int i=hits.Count-1;i>=0;i--)if(hits[i].Box.Contains(x,y))return hits[i];
            return null;
        }
        void MoveOver(object sender,MouseEventArgs e){
            Target z=At(e.Location);string next=z==null?"":z.Id;
            if(next==hot)return;
            keyboard=false;hot=next;Cursor=z==null?Cursors.Default:Cursors.Hand;
            tip.SetToolTip(this,z==null?null:z.Name);Invalidate();
        }
        void Down(object sender,MouseEventArgs e){
            if(e.Button==MouseButtons.Right&&!hidden){Options();return;}
            if(e.Button!=MouseButtons.Left)return;
            Focus();keyboard=false;var z=At(e.Location);press=z==null?"":z.Id;
            if(z==null&&!hidden&&!app.inkMax)app.DragWindow(this,e);Invalidate();
        }
        void Up(object sender,MouseEventArgs e){
            if(e.Button!=MouseButtons.Left)return;
            var z=At(e.Location);var p=press;press="";
            if(hidden)Activate("show");else if(z!=null&&p==z.Id)Activate(z.Id);
        }
        public bool Shortcut(Keys k){
            if(app.overlayOpen||app.busy||(menu!=null&&menu.Visible))return false;
            if(hidden){if(k==Keys.H||k==Keys.Escape){Activate("show");return true;}return false;}
            switch(k){
                case Keys.D1:case Keys.D2:case Keys.D3:title=(int)k-(int)Keys.D0;Save();Invalidate();return true;
                case Keys.H:Activate("hide");return true;
                case Keys.Space:Activate("pause");return true;
                case Keys.F:case Keys.F11:Activate("full");return true;
                case Keys.Escape:if(app.inkMax)Activate("full");else PickTab(0);return true;
                case Keys.Enter:Activate(keyboard&&key!=""?key:(tab==0?"run":tab==1?"download":"care"));return true;
                case Keys.Tab:case Keys.Tab|Keys.Shift:
                    if(hits.Count==0)return true;
                    int pos=hits.FindIndex(delegate(Target t){return t.Id==key;});
                    int diff=k==Keys.Tab?1:-1;
                    if(pos<0&&diff<0)pos=0;
                    var h=hits[(pos+diff+hits.Count)%hits.Count];
                    key=h.Id;keyboard=true;AccessibleDescription=h.Name;Invalidate();return true;
            }
            return false;
        }
        void Hit(string id,string name,float x,float y,float w,float h){
            hits.Add(new Target{Id=id,Name=name,Box=new RectangleF(x,y,w,h)});
        }
        static void Fill(Graphics g,Color c,float x,float y,float w,float h){
            using(var b=new SolidBrush(c))g.FillRectangle(b,x,y,w,h);
        }
        static void Round(Graphics g,Color c,int x,int y,int w,int h,int r){
            using(var path=Shape.Round(new Rectangle(x,y,w,h),r))using(var b=new SolidBrush(c))g.FillPath(b,path);
        }
        static void Line(Graphics g,Color c,float weight,params float[] xy){
            using(var p=new Pen(c,weight){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                for(int i=0;i+3<xy.Length;i+=2)g.DrawLine(p,xy[i],xy[i+1],xy[i+2],xy[i+3]);
            }
        }
        static void Label(Graphics g,string text,Color c,float x,float y,float w,float h,float size,bool bold,bool center=false,bool italic=false){
            using(var f=new Font("Segoe UI",size,(bold?FontStyle.Bold:0)|(italic?FontStyle.Italic:0),GraphicsUnit.Pixel))
            using(var b=new SolidBrush(c))
            using(var fmt=new StringFormat{Alignment=center?StringAlignment.Center:StringAlignment.Near,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
                g.DrawString(text,f,b,new RectangleF(x,y,w,h),fmt);
        }
        static void Icon(Graphics g,string kind,float x,float y,Color c){
            var st=g.Save();g.TranslateTransform(x,y);
            using(var p=new Pen(c,1.4f){LineJoin=LineJoin.Round}){
                switch(kind){
                case "translation":
                    Line(g,c,1.3f,-7,-5,1,-5);Line(g,c,1.3f,-3,-7,-3,-5);
                    Line(g,c,1.3f,-1,-5,-3,-1,-6,2);Line(g,c,1.3f,-5,-3,-1,1);
                    Line(g,c,1.3f,0,6,3.5f,-2,7,6); Line(g,c,1.3f,1.4f,3,5.6f,3);break;
                case "voice":for(int j=-2;j<=2;j++){int a=j==0?6:Math.Abs(j)==1?4:1; Line(g,c,1.25f,j*3,-a,j*3,a);}break;
                case "status":g.DrawArc(p,-6,-6,12,12,148,244);Line(g,c,1.4f,0,1,3,-2);break;
                case "pause":Fill(g,c,-4,-5,2.4f,10);Fill(g,c,1.6f,-5,2.4f,10);break;
                case "play":using(var b=new SolidBrush(c))g.FillPolygon(b,new Point[]{new Point(-4,-6),new Point(6,0),new Point(-4,6)});break;
                case "hide":Line(g,c,1.35f,-6,-6,6,6);g.DrawArc(p,-6,-4,12,8,85,104);g.DrawArc(p,-6,-4,12,8,259,100);g.DrawArc(p,-2,-2,4,4,225,180);break;
                case "options":for(int i=0;i<8;i++){Line(g,c,2,0,5,0,6);g.RotateTransform(45);}g.DrawEllipse(p,-4.8f,-4.8f,9.6f,9.6f);g.DrawEllipse(p,-1.6f,-1.6f,3.2f,3.2f);break;
                case "min":Line(g,c,1.15f,-5,2,5,2);break;
                case "full":for(int i=0;i<4;i++){Line(g,c,1.2f,-5,-2,-5,-5,-2,-5);g.RotateTransform(90);}break;
                case "close":Line(g,c,1.35f,-4,-4,4,4);Line(g,c,1.35f,4,-4,-4,4);break;
                case "folder":Line(g,c,1.3f,-7,6,-7,-5,-2,-5,0,-3,6,-3,6,-1);Line(g,c,1.3f,-7,6,-5,-1,7,-1,5,6,-7,6);break;
                case "arrow":Line(g,c,2,-6,0,7,0);Line(g,c,2,0,-7,7,0,0,7);break;
                case "check":Line(g,c,1.6f,-4,0,-1,3,5,-3);break;
                case "info":g.DrawEllipse(p,-5,-5,10,10);Line(g,c,1.3f,0,0,0,2);Fill(g,c,-.7f,-3,1.4f,1.4f);break;
                }
            }
            g.Restore(st);
        }
        void Header(Graphics g){
            Fill(g,Bar,0,0,960,56);
            if(light)using(var white=new ImageAttributes()){
                white.SetColorMatrix(new ColorMatrix(new[]{new float[]{251f/255,0,0,0,0},new float[]{0,251f/255,0,0,0},new float[]{0,0,252f/255,0,0},new float[]{0,0,0,1,0},new float[]{0,0,0,0,1}}));
                g.DrawImage(brand,new Rectangle(31,18,103,20),0,0,brand.Width,brand.Height,GraphicsUnit.Pixel,white);
            }
            else using(var ia=new ImageAttributes()){
                ia.SetColorMatrix(new ColorMatrix(new[]{new float[]{16f/255-1,0,0,0,0},new float[]{0,17f/255-1,0,0,0},new float[]{0,0,21f/255-1,0,0},new float[]{0,0,0,1,0},new float[]{1,1,1,0,1}}));
                g.DrawImage(brand,new Rectangle(31,18,103,20),0,0,brand.Width,brand.Height,GraphicsUnit.Pixel,ia);
            }
            Line(g,Red,1.4f,144,35,149,21);
            Label(g,"K A R S V E I N",Fg,159,15,122,26,12.5f,true,false,true);
            string[] nav={"translation","voice","status"},names={"Перевод","Озвучка","Статус"};
            for(int i=0;i<3;i++){
                int x=322+108*i;string k=nav[i];bool chosen=tab==i;
                if(chosen||hot==k) {
                    using(var b=new SolidBrush(chosen?Active:Color.FromArgb(85,Edge)))g.FillPolygon(b,new Point[]{new Point(x+8,0),new Point(x+114,0),new Point(x+100,56),new Point(x-6,56)});
                    if(chosen)Fill(g,Red,x-6,54,106,2);
                }
                Icon(g,k,x+22,28,chosen?Red:Faint);Label(g,names[i],chosen?Fg:Faint,x+35,10,77,35,14,true);
                Hit(k,names[i],x,0,106,56);
            }
            string[] tools={"pause","hide","options","min","full","close"};
            string[] desc={paused?"Продолжить · Пробел":"Пауза · Пробел","Скрыть панели · H. Щелчок возвращает панели","Параметры и оформление","Свернуть","Развернуть · F","Закрыть"};
            for(int i=0;i<6;i++){
                int x=748+i*34+(i>2?10:0);string k=tools[i];
                if(hot==k)Round(g,k=="close"?Red:Active,x-15,12,30,32,5);
                Icon(g,i==0&&paused?"play":k,x,28,hot==k?k=="close"?Color.White:Fg:Faint);
                Hit(k,desc[i],x-16,8,32,40);
            }
            Fill(g,Edge,833,19,1,18);
        }

        void TitleArt(Graphics g){
            var s=g.Save();
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            if(title==1)g.DrawImage(brush,new Rectangle(26,65,394,131));
            else {
                g.TranslateTransform(47,75);
                using(var skew=new Matrix(1,0,-.2f,1,0,0))g.MultiplyTransform(skew);
                if(title==2){
                    Heavy(g,"РУССКАЯ",Color.Black,0,-5,60);
                    Heavy(g,"ВЕРСИЯ",Red,34,45,60);
                }else{
                    Label(g,"К О М А Н Д Н О Е    Р А Д И О",Red,3,9,300,28,15,true);
                    Heavy(g,"Боксы, приём!",Onyx,-1,25,45);
                }
            }
            g.Restore(s);
        }
        static void Heavy(Graphics g,string text,Color color,int x,int y,float size){
            using(var f=new Font("Segoe UI Black",size,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var b=new SolidBrush(color))g.DrawString(text,f,b,x,y,StringFormat.GenericTypographic);
        }
        void Platform(Graphics g){
            if(platform=="Steam"){
                using(var b=new SolidBrush(Fg))g.FillEllipse(b,54,549,30,30);
                Line(g,Bar,4,54,564,65,569,74,560);
                using(var b=new SolidBrush(Bar)){g.FillEllipse(b,68,554,12,12);g.FillEllipse(b,61,565,8,8);}
                using(var p=new Pen(Fg,1.1f)){g.DrawEllipse(p,70,556,8,8);g.DrawArc(p,62,566,6,6,230,245);}
            }else{
                using(var p=new Pen(Fg,1.5f))g.DrawEllipse(p,54,549,30,30);
                if(platform=="EA app")Label(g,"EA",Fg,54,548,30,30,14,true,true,true);
                else Icon(g,"folder",69,564,Fg);
            }
            string full=app.path.Text.Trim(),shortPath=full;
            if(full.Length>29)shortPath=full.Substring(0,Math.Min(10,full.Length))+"…"+full.Substring(full.Length-16);
            if(String.IsNullOrEmpty(shortPath))shortPath="Выбрать папку игры";
            Label(g,platform,Fg,96,541,161,24,15.5f,true);
            float dx=platform=="Steam"?157:platform=="EA app"?162:224;
            Line(g,hot=="path"?Red:Faint,1.25f,dx-3,553,dx,556,dx+3,553);
            Label(g,shortPath,hot=="path"?Fg:Faint,96,564,176,22,12,false);
            Hit("path","Параметры игры · "+full,47,531,222,66);
            if(hot=="browse")Round(g,Active,274,546,34,34,5);
            Icon(g,"folder",291,563,hot=="browse"?Fg:Faint);
            Hit("browse","Выбрать папку игры",272,542,38,44);
            Fill(g,Edge,319,539,1,50);
        }
        void ActionButton(Graphics g,string id,string label,bool enabled,string descr){
            Color c=enabled?(press==id?Color.FromArgb(176,4,12):hot==id?Color.FromArgb(255,28,32):Red):Color.FromArgb(82,85,94);
            using(var p=new GraphicsPath()){
                p.AddLine(658,531,909,531);p.AddArc(903,531,12,12,270,90);
                p.AddLine(915,537,915,591);p.AddArc(903,585,12,12,0,90);
                p.AddLine(909,597,650,597);p.AddArc(644,585,12,12,90,100);p.CloseFigure();
                using(var b=new SolidBrush(c))g.FillPath(b,p);
            }
            string t=label.ToUpperInvariant();
            float sz=t.Length>19?14:t.Length>15?15:16;
            Label(g,t,Color.White,666,537,208,53,sz,true,false,true);
            Icon(g,"arrow",hot==id&&enabled?891:888,564,Color.White);
            if(enabled)Hit(id,descr,656,531,259,66);
        }
        void Segment(Graphics g,string id,string caption,int x,bool selected){
            if(selected||hot==id)Round(g,selected?Fg:Edge,x,560,139,25,5);
            if(selected)Icon(g,"check",x+35,573,Bar);
            Label(g,caption,selected?Bar:Faint,x+(selected?16:0),559,selected?121:139,26,12.2f,true,true);
            Hit(id,caption,x,557,139,32);
        }
        void TranslationBar(Graphics g){
            Platform(g);
            Label(g,"Имена и названия",Faint,338,537,128,17,11.5f,true);
            Icon(g,"info",454,545,Faint);Hit("names","Выбрать, переводить ли имена и названия",339,531,145,25);
            Round(g,Edge,340,558,284,30,7);Round(g,Active,341,559,282,28,6);
            Segment(g,"ru","По-русски",342,app.translation.SelectedIndex==0);
            Segment(g,"orig","В оригинале",483,app.translation.SelectedIndex==1);
            string caption=app.installed&&!app.PendingUpdate?"Обновления":app.prepare.Text;
            ActionButton(g,"run",caption,!app.busy,app.statusTitle.Text+" · "+app.statusText.Text);
        }
        void Tool(Graphics g,string id,string name,string icon,int x,int w){
            Round(g,hot==id?Edge:Active,x,545,w,38,7);
            Icon(g,icon,x+20,564,Faint);
            Label(g,name,Fg,x+34,545,w-37,37,13,true);
            Hit(id,name,x,545,w,38);
        }
        void VoiceBar(Graphics g){
            if(hot=="engineer")Round(g,Active,46,531,287,66,8);
            Icon(g,"voice",69,564,Red);
            Label(g,"Русский инженер",Fg,90,539,228,24,16,true);
            Label(g,"7 218 реплик  ·  163 МБ  ·  English",Faint,90,563,230,24,12,false);
            Hit("engineer","Проверка, установка и возврат озвучки инженера",46,531,287,66);
            Fill(g,Edge,340,539,1,50);
            string status=checking?"Проверяем файлы…":sound==null?(error==""?"Проверить файлы":error):
                sound.Installed?"Озвучка установлена":sound.GameRunning?"Закройте игру":CanDownload?"Готово к загрузке":"Нужна проверка";
            string desc=sound==null?status:sound.Message;
            Label(g,status,Fg,360,535,267,27,14,true);
            Hit("summary",desc,355,530,278,31);
            Label(g,"Голос Макса",hot=="max"?Fg:Faint,360,566,105,22,12,true);
            Hit("max","Голос Макса",357,562,105,30);
            Fill(g,Edge,460,570,1,15);
            Label(g,"Язык и команды",hot=="voices"?Fg:Faint,477,566,143,22,12,true);
            Hit("voices","Язык игры и голосовые команды",472,562,155,30);
            string action=CanDownload?"Скачать и установить":checking?"Проверка…":sound!=null&&sound.Installed?"Управлять озвучкой":"Проверить озвучку";
            ActionButton(g,"download",action,!app.busy&&!checking,CanDownload?"Скачать пакет с GitHub и установить в выбранную игру":desc);
        }
        void StatusBar(Graphics g){
            Icon(g,"status",66,564,Red);
            Label(g,app.statusTitle.Text,Fg,87,539,253,25,15,true);
            Label(g,app.statusText.Text,Faint,87,563,253,24,12,false);
            Hit("state",app.statusTitle.Text+" · "+app.statusText.Text,46,531,299,65);
            Tool(g,"log","Журнал","info",354,117);Tool(g,"updates","Обновления","arrow",480,149);
            ActionButton(g,"care","Состояние игры",!app.busy,"Сравнение файлов, шрифты и восстановление");
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.Clear(Bar);hits.Clear();float scale=Factor;
            if(scale<.01f)return;
            var s=g.Save();
            try{
                g.TranslateTransform(LeftPad,TopPad);g.ScaleTransform(scale,scale);
                g.SetClip(new Rectangle(0,0,960,640));
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.InterpolationMode=InterpolationMode.Bilinear;
                Image img=movie==null?null:movie.Frame;
                g.DrawImage(img??paper,new Rectangle(0,0,960,640));
                if(hidden)return;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                Header(g);TitleArt(g);
                Round(g,Color.FromArgb(38,0,0,0),35,522,893,91,13);
                Round(g,Bar,34,519,892,90,12);
                if(tab==0)TranslationBar(g);else if(tab==1)VoiceBar(g);else StatusBar(g);
                if(keyboard)foreach(var h in hits)if(h.Id==key)using(var pen=new Pen(Fg,1.5f)){
                    var box=h.Box;box.Inflate(-2,-2);g.DrawRectangle(pen,box.X,box.Y,box.Width,box.Height);
                }
            }finally{g.Restore(s);}
        }
        void SavePreview(string dir,string name,int width,int height){
            Size=new Size(width,height);
            using(var b=new Bitmap(width,height))using(var g=Graphics.FromImage(b))
            using(var args=new PaintEventArgs(g,ClientRectangle)){
                OnPaint(args);b.Save(Path.Combine(dir,name+".png"),ImageFormat.Png);
            }
        }
        public void Test(string dir){
            if(!app.testing)throw new InvalidOperationException();
            Directory.CreateDirectory(dir);
            app.path.Text=@"D:\Games\F1 25";platform="Steam";paused=false;
            SavePreview(dir,"home",960,640);
            var targets=new HashSet<string>();
            for(int k=0;k<hits.Count;k++){
                Shortcut(Keys.Tab);
                if(!targets.Add(key))throw new InvalidOperationException("Duplicate Tab target "+key);
            }
            if(!targets.Contains("run"))throw new InvalidOperationException("Run unreachable");
            if(At(new Point(828,564)).Id!="run"||At(new Point(485,24)).Id!="voice")throw new InvalidOperationException("Home");
            Activate("orig");if(app.translation.SelectedIndex!=1)throw new InvalidOperationException("Translation");
            Activate("ru");Activate("voice");SavePreview(dir,"voice",960,640);
            if(!CanDownload||At(new Point(864,568)).Id!="download")throw new InvalidOperationException("Voice");
            sound.Installed=true;
            if(CanDownload)throw new InvalidOperationException("Duplicate install");
            SavePreview(dir,"installed",960,640);
            Activate("status");Shortcut(Keys.D3);SavePreview(dir,"status",960,640);
            if(At(new Point(390,565)).Id!="log")throw new InvalidOperationException("Log");
            Shortcut(Keys.D2);light=true;PickTab(0);SavePreview(dir,"light",1536,1024);
            if(At(new Point(1230,901)).Id!="run")throw new InvalidOperationException("Scale");
            Shortcut(Keys.H);SavePreview(dir,"hidden",960,640);
            if(hits.Count!=0)throw new InvalidOperationException("Hidden");
            Shortcut(Keys.H);Shortcut(Keys.Space);
            if(hidden||!paused)throw new InvalidOperationException("Shortcuts");
            app.ShowPage("settings");if(!app.overlayOpen||Shortcut(Keys.Space))throw new InvalidOperationException("Settings");
            app.ShowPage("install");if(app.overlayOpen)throw new InvalidOperationException("Return");
            foreach(var page in new[]{"settings","voice","care","log","updates","restore","help","about"}){
                app.ShowPage(page);
                if(!app.overlayOpen||app.currentPage!=page)throw new InvalidOperationException("Menu "+page);
                app.ShowPage("install");
            }
        }
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
        if(ink!=null&&ink.Shortcut(keyData))return true;
        return base.ProcessCmdKey(ref msg,keyData);
    }
    int InkTest(string dir){
        try{
            OpenInk();ink.Test(dir);
            File.WriteAllText(Path.Combine(dir,"check.txt"),"INK_UI_PASS tabs=3 themes=2 titles=3 game_writes=0",System.Text.Encoding.UTF8);return 0;
        }catch(Exception ex){File.WriteAllText(dir+".error.txt",ex.ToString());return 1;}
    }
}
