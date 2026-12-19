// F1 25 · Ink Live. Home, radio and Pit Stop share one window. Commands are routed to
// the existing native installer, profile checks, diagnostics and dialogs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

sealed partial class Launcher {
    InkHome ink;
    void OpenInk() {
        if (ink != null) return;
        header.Visible=footer.Visible=journal.Visible=help.Visible=false;
        ink=new InkHome(this);
        Controls.Add(ink); ink.BringToFront(); shade.BringToFront();
        shade.Anchor=AnchorStyles.Left | AnchorStyles.Top;
        MaximizeBox=false;
        Text="Формула на русском  ·  Karsvein  ·  0.33.2-r9.1  ·  Гараж";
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
    void RefreshInk() {
        if(ink==null || ink.IsDisposed)return;
        bool returning=!ink.Enabled&&!overlayOpen;
        ink.Enabled=!overlayOpen;
        if(ink.PitOpen)ink.SyncPit();
        if(returning&&ink.tab==1&&!ink.GarageOpen)ink.ResumeRadio();
        if(returning)ink.RefreshBoardData();
        if(!overlayOpen) {AcceptButton=null;if(!ink.ContainsFocus&&Visible&&ContainsFocus)ink.Focus();}
        ink.PlayIfVisible();ink.Invalidate();
    }
    void InkMaxVoice() {
        if(busy||testing)return;
        string game=path.Text.Trim();
        if(String.IsNullOrWhiteSpace(game)||!Directory.Exists(game)){ShowPage("settings");return;}
        try {
            using(var w=new MaxVoiceWindow(home,game)){
                w.ShowDialog(this);
                if(!string.IsNullOrWhiteSpace(w.LastReport))logBox.Text=lastLog=w.LastReport;
            }
        }catch(Exception ex){
            RecordUiFailure("ink.voice",ex);
            lastLog=logBox.Text=StartupDiagnostics.Message(ex);
            SetStatus("Не удалось открыть озвучку",lastLog,accent); ShowPage("error");
        }finally{RefreshInk();}
    }
    // Even the explicit offline preview uses the real launcher frame and tab.
    internal void PreviewRadio(string example) {
        if(!testing)throw new InvalidOperationException();
        path.Text=home;
        OpenInk();
        ink.Example=example;
        Shown+=delegate {ShowPage("install");ink.PickTab(1);};
    }

    sealed partial class InkHome:Control {
        readonly Launcher app;
        readonly Image paper,brush,brand;
        readonly ToolTip tip = new ToolTip {InitialDelay=480, ReshowDelay=130,AutoPopDelay=7500};
        InkMovie movie;
        bool paused,light,hidden,keyboard;
        string platform,hot="",key="",press="";
        internal int tab;
        internal string Example="supported";
        EngineerVoicePanel radio;
        internal bool CanClose(){return radio==null||radio.CanLeave();}
        bool Locked {get{return radio!=null&&(radio.OperationActive||radio.Asking);}}
        readonly string prefs;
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
                    if(x.Length==4&&x[0]=='G'){
                        soundOn=x[3]!='0';x=x.Substring(1,2);
                    }
                    if(x.Length==3){
                        if(x[0]=='!'||x[0]=='+')soundOn=x[0]=='+';
                        x=x.Substring(1); // r8 also ignores this prefix
                    }
                    if(x.Length==2 && (x[0]=='L'||x[0]=='D') && (x[1]=='P'||x[1]=='M')){
                        light=x[0]=='L';paused=x[1]=='P';
                    }
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            platform=app.testing?"Steam":app.ClientName;
            if(!app.testing)movie=new InkMovie(Path.Combine(media,"live.mp4"),delegate{if(!IsDisposed&&Visible&&!PitOpen&&!GarageOpen&&tab!=1&&!app.overlayOpen)Invalidate();});
            boardTimer.Tick+=BoardTick;
            garageClock.Tick+=MotionTick;
            MouseDown+=Down;MouseUp+=Up;MouseMove+=MoveOver;
            MouseLeave+=delegate{mouseX=mouseY=0;hot="";tip.SetToolTip(this,null);Invalidate();};
        }
        public void PlayIfVisible(){
            if(pit!=null)pit.SyncMotion();
            SyncGarageMotion();
            if(movie!=null)movie.Play(!PitOpen&&!GarageOpen&&!paused&&tab!=1&&!app.overlayOpen&&Visible&&app.Visible&&app.WindowState!=FormWindowState.Minimized);
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                CloseMotion();
                if(movie!=null){movie.Dispose();movie=null;}
                inkSweep.Stop();inkSweep.Dispose();
                boardTimer.Dispose();
                tip.Dispose();paper.Dispose();brush.Dispose();brand.Dispose();
            }
            base.Dispose(disposing);
        }
        void Save(){
            if(app.testing)return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(prefs));
                File.WriteAllText(prefs,(soundOn?"+":"!")+(light?"L":"D")+(paused?"P":"M"));
            } catch(Exception ex){app.RecordUiFailure("ink.appearance",ex);}
        }
        protected override CreateParams CreateParams {
            get {var cp=base.CreateParams;cp.Style|=0x02000000;return cp;} // WS_CLIPCHILDREN
        }
        protected override void OnResize(EventArgs e){
            base.OnResize(e);
            FinishCut();ArrangeRadio();ArrangePit();ArrangeEditor();
        }
        void ArrangeRadio(){
            if(radio==null||Factor<=0)return;
            int x=(int)Math.Round(LeftPad),y=(int)Math.Round(TopPad+56*Factor);
            radio.Bounds=Rectangle.FromLTRB(x,y,Width-x,Height-(int)Math.Round(TopPad));
        }
        public void LocationChangedByUser(){
            platform=app.ClientName;
            RefreshBoardData();
            if(tab==1&&!GarageOpen&&!app.overlayOpen&&!Locked)ResumeRadio();
            Invalidate();
        }
        void ForgetRadio(){
            if(radio==null)return;
            var previous=radio;radio=null;
            previous.Visible=false;
            Controls.Remove(previous);previous.Dispose();
        }
        bool EnsureRadio(){
            string dir=app.path.Text.Trim();
            if(!app.testing&&(dir.Length==0||!Directory.Exists(dir))){
                ForgetRadio();tab=0;PlayIfVisible();
                app.ShowPage("settings");
                app.settingsPathError.Text="Сначала выберите папку установленной F1 25.";
                app.settingsPathError.Visible=true;
                return false;
            }
            if(radio!=null&&!app.testing&&!String.Equals(radio.DirectoryName,dir,StringComparison.OrdinalIgnoreCase))
                ForgetRadio();
            bool existing=radio!=null;
            if(!existing){
                radio=app.testing?EngineerVoicePanel.CreatePreview(app.home,Example):new EngineerVoicePanel(app.home,dir);
                radio.Visible=false;
                radio.OpenMax=app.InkMaxVoice;
                radio.Feedback=Sound;
                radio.ConnectChecks(delegate{OpenGarage("clinic");});
                radio.OpenCommands=delegate{app.ShowPage("voice");};
                radio.ReportReady=delegate(string summary){
                    if(!app.IsDisposed && !app.Disposing)app.logBox.Text=app.lastLog=summary;
                };
                ArrangeRadio();
                Controls.Add(radio);
            }
            radio.FreezeAnimations(paused);
            radio.Visible=true;
            if(existing)radio.Recheck();
            return true;
        }
        public void ResumeRadio(){
            if(tab!=1||GarageOpen||app.overlayOpen)return;
            try {EnsureRadio();}
            catch(Exception ex){
                ForgetRadio();tab=0;
                app.RecordUiFailure("ink.radio",ex);
                app.lastLog=app.logBox.Text=StartupDiagnostics.Message(ex);
                app.SetStatus("Не удалось открыть озвучку",app.lastLog,app.accent);
                app.ShowPage("error");
            }
            PlayIfVisible();Invalidate();
        }
        internal void PickTab(int n){
            if(PitOpen||app.busy||app.overlayOpen||n<0||n>2)return;
            if(!GarageOpen&&tab==1 && n==1 && radio!=null){radio.FocusFirst();return;}
            if(n==2){app.ShowPage("care");return;}
            if(tab==1 && radio!=null && !radio.CanLeave())return;
            if(GarageOpen||n!=tab||BoardVisible)StartCut();
            if(GarageOpen)CloseGarage();
            if(BoardVisible)DismissBoard(n==0);
            tab=n;hidden=keyboard=false;hot=key=press="";
            hits.Clear();tip.SetToolTip(this,null);Cursor=Cursors.Default;
            PlayIfVisible();
            if(n==1)ResumeRadio();
            else if(radio!=null){radio.Visible=false;Focus();}
            Invalidate();
        }
        void Activate(string id){
            if(PitOpen && id!="min"){
                if(app.busy)return;
                if(id=="translation"||id=="voice"||id=="status"||id=="options"||id=="menu")app.ShowPage("install");
                else if(id!="close")return;
            }
            if((id=="options"||id=="menu")&&(app.busy||app.overlayOpen||Locked))return;
            if(tab==1&&id=="hide")return;
            if(id=="sound"){SetVolume(!soundOn);return;}
            if(id!="garage.sound"&&id!="min"&&id!="close"&&id!="show")
                Sound(id=="voice"||id=="translation"||id=="status"||id=="garage.clinic"||id=="board.compare"?1:0);
            if(id.StartsWith("garage.",StringComparison.Ordinal)){GarageCommand(id.Substring(7));return;}
            if(hidden){hidden=false;Invalidate();return;}
            if(id.StartsWith("board.",StringComparison.Ordinal)){BoardCommand(id);return;}
            if(id=="pause")SetAnimation(paused);
            else if(id=="min")app.WindowState=FormWindowState.Minimized;
            else if(id=="close")app.Close();
            else if(id=="hide")hidden=true;
            else if(id=="options")OpenSettings();
            else if(id=="menu")ToggleMenu();
            else if(id=="translation")PickTab(0);
            else if(id=="voice")PickTab(1);
            else if(id=="notice.close")DismissVersion();
            else if(id=="notice"){DismissVersion();PickTab(2);}
            else if(id=="status")PickTab(2);
            else if(!app.busy){
                if(id=="path"||id=="names")OpenSettings();
                else if(id=="browse")app.BrowseFolder();
                else if(id=="ru"||id=="orig"){if(app.translation.Enabled)app.translation.SelectedIndex=id=="ru"?0:1;}
                else if(id=="run")app.PrimaryAction();
            }
            Invalidate();
        }
        // The gear and Ctrl+, always mean the same thing. A second click
        // must not close the form or discard the path being edited.
        void OpenSettings(){
            if(app.busy||app.overlayOpen||Locked)return;
            if(garagePage=="settings"&&draftPath!=null){draftPath.Focus();return;}
            app.ShowPage("settings");
        }
        void ToggleMenu(){
            if(Locked||app.busy||app.overlayOpen||PitOpen)return;
            if(boardPage=="menu"||boardPage=="about")DismissBoard(true);
            else ShowBoard("menu");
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
        static readonly RectangleF GearBox=new RectangleF(828,6,36,44);
        static readonly RectangleF MenuBox=new RectangleF(650,6,65,44);
        bool OverBlockedTool(Point point){
            if(hidden||Factor<.01f||(!app.busy&&!Locked))return false;
            var pt=new PointF((point.X-LeftPad)/Factor,(point.Y-TopPad)/Factor);
            return GearBox.Contains(pt)||MenuBox.Contains(pt);
        }
        void MoveOver(object sender,MouseEventArgs e){
            GarageMouse(e);
            Target z=At(e.Location);
            bool blocked=OverBlockedTool(e.Location);
            string next=blocked?"unavailable":z==null?"":z.Id;
            if(next==hot)return;
            keyboard=false;hot=next;Cursor=blocked?Cursors.No:z==null?Cursors.Default:Cursors.Hand;
            string hint=app.busy?"Дождитесь завершения операции.":radio!=null&&radio.Asking?
                "Сначала ответьте на запрос в разделе «Озвучка».":"Дождитесь завершения операции с озвучкой.";
            tip.SetToolTip(this,blocked?hint:z==null?null:z.Name);Invalidate();
        }
        void Down(object sender,MouseEventArgs e){
            if(OverBlockedTool(e.Location)){press="";return;}
            if(e.Button==MouseButtons.Right&&!hidden){if(!PitOpen)ToggleMenu();return;}
            if(e.Button!=MouseButtons.Left)return;
            Focus();keyboard=false;var z=At(e.Location);press=z==null?"":z.Id;
            if(z==null&&!hidden&&(!GarageOpen||e.Y<TopPad+56*Factor) && (!BoardVisible||e.Y<TopPad+351*Factor) && (tab!=1||e.Y<TopPad+56*Factor))app.DragWindow(this,e);Invalidate();
        }
        void Up(object sender,MouseEventArgs e){
            if(e.Button!=MouseButtons.Left)return;
            var z=At(e.Location);var p=press;press="";
            if(hidden)Activate("show");else if(z!=null&&p==z.Id)Activate(z.Id);
        }
        public bool Shortcut(Keys k){
            if(app.overlayOpen||app.busy)return false;
            if(k==(Keys.Control|Keys.Oemcomma)&&!Locked){OpenSettings();return true;}
            if(k==Keys.F10&&!Locked){
                if(hidden){hidden=false;Invalidate();}
                Activate("menu");return true;
            }
            if(PitOpen){
                if(k==Keys.Escape){app.ShowPage("install");return true;}
                if(k!=(Keys.Control|Keys.Tab)&&k!=(Keys.Control|Keys.Shift|Keys.Tab))return false;
                app.ShowPage("install");
            }
            if(k==(Keys.Control|Keys.Tab)||k==(Keys.Control|Keys.Shift|Keys.Tab)){
                PickTab((tab+((k&Keys.Shift)!=0?2:1))%3);return true;
            }
            if(k==Keys.F5&&!Locked){
                if(!GarageOpen||garagePage!="settings"){
                    if(garagePage!="clinic"||!checking){Sound(1);OpenGarage("clinic");}
                    return true;
                }
            }
            if(GarageOpen)return GarageKey(k);
            if(tab==1){
                if(k==Keys.Escape){if(radio==null||!radio.HandleEscape())PickTab(0);return true;}
                if(radio!=null&&!radio.ContainsFocus&&(k==Keys.Tab||k==(Keys.Shift|Keys.Tab))){
                    radio.FocusFirst();return true;
                }
                // Real controls handle Tab, Space, Enter and text selection themselves.
                return false;
            }
            if(hidden){if(k==Keys.H||k==Keys.Escape){Activate("show");return true;}return false;}
            switch(k){
                case Keys.H:Activate("hide");return true;
                case Keys.Space:Activate("pause");return true;
                case Keys.Escape:
                    if(boardPage=="about")ShowBoard("menu");else PickTab(0);
                    return true;
                case Keys.Enter:
                    if(keyboard&&key!=""&&hits.Exists(delegate(Target t){return t.Id==key;}))Activate(key);
                    else if(!BoardVisible&&!keyboard)Activate("run");
                    return true;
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
                case "sound":case "mute":
                    Line(g,c,1.4f,-8,-2,-5,-2,-1,-6,-1,6,-5,2,-8,2,-8,-2);
                    if(kind=="sound"){g.DrawArc(p,-3.5f,-3.7f,7.5f,7.5f,-52,104);g.DrawArc(p,-6.5f,-7,14,14,-43,86);}
                    else{Line(g,c,1.4f,3,-2.5f,8,2.5f);Line(g,c,1.4f,8,-2.5f,3,2.5f);}break;
                case "pause":Fill(g,c,-4,-5,2.4f,10);Fill(g,c,1.6f,-5,2.4f,10);break;
                case "play":using(var b=new SolidBrush(c))g.FillPolygon(b,new Point[]{new Point(-4,-6),new Point(6,0),new Point(-4,6)});break;
                case "hide":Line(g,c,1.35f,-6,-6,6,6);g.DrawArc(p,-6,-4,12,8,85,104);g.DrawArc(p,-6,-4,12,8,259,100);g.DrawArc(p,-2,-2,4,4,225,180);break;
                case "options":for(int i=0;i<8;i++){Line(g,c,2,0,5,0,6);g.RotateTransform(45);}g.DrawEllipse(p,-4.8f,-4.8f,9.6f,9.6f);g.DrawEllipse(p,-1.6f,-1.6f,3.2f,3.2f);break;
                case "min":Line(g,c,1.15f,-5,2,5,2);break;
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
                int x=322+108*i;string k=nav[i];bool chosen=tab==i&&garagePage!="settings"&&(boardPage==""||boardPage=="care");
                if(chosen||hot==k) {
                    using(var b=new SolidBrush(chosen?Active:Color.FromArgb(85,Edge)))g.FillPolygon(b,new Point[]{new Point(x+8,0),new Point(x+114,0),new Point(x+100,56),new Point(x-6,56)});
                    if(chosen)Fill(g,Red,x-6,54,106,2);
                }
                Color inactive=app.busy?Color.FromArgb(114,Faint):Faint;
                Icon(g,k,x+22,28,chosen?Red:inactive);Label(g,names[i],chosen?Fg:inactive,x+35,10,77,35,14,true);
                if(!app.busy)Hit(k,names[i],x,0,106,56);
            }
            bool toolsReady=!app.busy&&!Locked;
            bool menuOpen=boardPage=="menu"||boardPage=="about";
            if(menuOpen||hot=="menu")Round(g,Active,650,12,65,32,6);
            Color menuInk=!toolsReady?Color.FromArgb(105,Faint):menuOpen?Red:hot=="menu"?Fg:Faint;
            Label(g,"Меню",menuInk,646,9,57,37,13.5f,true,true);
            int slope=menuOpen?-2:2;
            Line(g,menuInk,1.45f,701,28-slope,705,28+slope,709,28-slope);
            if(toolsReady)Hit("menu","Меню · F10 или правая кнопка мыши",MenuBox.X,MenuBox.Y,MenuBox.Width,MenuBox.Height);
            string[] tools={"pause","hide","options","min","close"};
            string[] desc={(paused?"Продолжить":"Пауза")+(tab==1||GarageOpen?"":" · Пробел"),"Скрыть панели · H. Щелчок возвращает панели","Параметры игры · Ctrl+,","Свернуть","Закрыть"};
            if(!PitOpen){
                if(hot=="sound")Round(g,Active,723,12,30,32,5);
                Icon(g,soundOn&&!brokenSound?"sound":"mute",738,28,hot=="sound"?Fg:Faint);
                if(!app.busy)Hit("sound",soundOn?"Отключить звуки интерфейса":"Включить звуки интерфейса",722,8,32,40);
            }
            for(int i=PitOpen?2:0;i<tools.Length;i++){
                if(i==1&&(tab==1||GarageOpen))continue;
                int x=774+i*36+(i>2?10:0);string k=tools[i];
                bool gear=k=="options"&&garagePage=="settings";
                if(hot==k||gear)Round(g,k=="close"?Red:Active,x-15,12,30,32,5);
                bool enabled=k=="options"?toolsReady:!app.busy||k=="min";
                Icon(g,i==0&&paused?"play":k,x,28,!enabled?Color.FromArgb(105,Faint):gear?Red:hot==k?k=="close"?Color.White:Fg:Faint);
                if(enabled&&k=="options")Hit(k,desc[i],GearBox.X,GearBox.Y,GearBox.Width,GearBox.Height);
                else if(enabled)Hit(k,desc[i],x-16,8,32,40);
            }
            Fill(g,Edge,869,19,1,18);
        }

        void TitleArt(Graphics g){
            var s=g.Save();
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(brush,new Rectangle(26,65,394,131));
            g.Restore(s);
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
            if(full.Length>24){
                string tail=full.TrimEnd('\\','/');
                int end=tail.LastIndexOfAny(new[]{'\\','/'});
                if(end>0){
                    int dir=tail.LastIndexOfAny(new[]{'\\','/'},end-1);
                    if(dir<0||tail.Length-dir>20)dir=end;
                    shortPath=(full[1]==':'?full.Substring(0,3):"")+"…"+tail.Substring(dir);
                }
            }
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
                p.AddLine(652,525,909,525);p.AddArc(903,525,14,14,270,90);
                p.AddLine(917,532,917,593);p.AddArc(903,586,14,14,0,90);
                p.AddLine(910,600,634,600);p.CloseFigure();
                using(var b=new SolidBrush(c))g.FillPath(b,p);
                if(enabled)Flag(g,p,917,525);
            }
            string t=label.ToUpperInvariant();
            float sz=t.Length>19?14:t.Length>15?15:16;
            Label(g,t,Color.White,666,537,208,53,sz,true,false,true);
            Icon(g,"arrow",hot==id&&enabled?891:888,564,Color.White);
            if(enabled)Hit(id,descr,650,525,267,75);
        }
        void Segment(Graphics g,string id,string caption,int x,bool selected){
            // Equal 140x32 halves with a 2 px inset; centre the visible ink of
            // the entire group, not the label in a second, shifted rectangle.
            const int w=140, h=32, y=557;
            const float checkWidth=10f, gap=7f;
            if(selected||hot==id)Round(g,selected?Fg:Edge,x,y,w,h,5);
            Color ink=selected?Bar:Faint;
            using(var glyphs=new GraphicsPath())
            using(var family=new FontFamily("Segoe UI"))
            using(var style=StringFormat.GenericTypographic)
            using(var fill=new SolidBrush(ink)){
                glyphs.AddString(caption,family,(int)FontStyle.Bold,12.6f,PointF.Empty,style);
                var bounds=glyphs.GetBounds();
                float advance=selected?checkWidth+gap:0;
                float left=x+(w-bounds.Width-advance)*.5f;
                float center=y+h*.5f;
                using(var shift=new Matrix()){
                    shift.Translate(left+advance-bounds.Left,center-bounds.Height*.5f-bounds.Top);
                    glyphs.Transform(shift);
                }
                if(selected)Line(g,ink,1.7f,left,center,left+3.5f,center+3.2f,left+checkWidth,center-3.2f);
                g.FillPath(fill,glyphs);
            }
            Hit(id,caption,x,y-2,w,h+4);
        }
        void TranslationBar(Graphics g){
            Platform(g);
            Label(g,"Имена и названия",Faint,338,532,128,17,12.5f,true);
            Icon(g,"info",462,541,Faint);Hit("names","Выбрать, переводить ли имена и названия",339,528,145,25);
            Round(g,Edge,340,555,284,36,7);Round(g,Active,341,556,282,34,6);
            Segment(g,"ru","По-русски",342,app.translation.SelectedIndex==0);
            Segment(g,"orig","В оригинале",482,app.translation.SelectedIndex==1);
            string caption=app.installed&&!app.PendingUpdate?"Обновления":app.prepare.Text;
            ActionButton(g,"run",caption,!app.busy,app.statusTitle.Text+" · "+app.statusText.Text);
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
                if(GarageOpen){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    Header(g);PaintGarage(g);
                    if(keyboard)foreach(var h in hits)if(h.Id==key)using(var pen=new Pen(light?Onyx:Color.White,1.7f)){
                        var box=h.Box;box.Inflate(-2,-2);g.DrawRectangle(pen,box.X,box.Y,box.Width,box.Height);
                    }
                    return;
                }
                if(tab==1||PitOpen){
                    // Only the shared titlebar belongs to Ink here. No old hit targets,
                    // poster, video or action bar below the active child panel.
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    Header(g);
                    return;
                }
                Image img=movie==null?null:movie.Frame;
                lastPoster=seconds.Elapsed.TotalSeconds;
                GarageArt.Car(g,img??paper,leanX,leanY,SceneTime,InkProgress);
                if(hidden)return;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                Header(g);TitleArt(g);
                if(BoardVisible)DrawBoardAt(g,BoardTime);
                else DrawHomeDock(g);
                if(keyboard)foreach(var h in hits)if(h.Id==key)using(var pen=new Pen(Fg,1.5f)){
                    var box=h.Box;box.Inflate(-2,-2);g.DrawRectangle(pen,box.X,box.Y,box.Width,box.Height);
                }
            }finally{g.Restore(s);}
        }
        void SavePreview(string dir,string name,int width,int height){
            Size=new Size(width,height);
            using(var b=new Bitmap(width,height))using(var g=Graphics.FromImage(b))
            using(var args=new PaintEventArgs(g,ClientRectangle)){
                OnPaint(args);
                if(tab==1&&!GarageOpen&&radio!=null){
                    using(var pane=new Bitmap(radio.Width,radio.Height)){
                        radio.DrawToBitmap(pane,radio.ClientRectangle);
                        if(!radio.Controls[0].Visible)throw new InvalidOperationException("Radio body not rendered");
                        g.DrawImageUnscaled(pane,radio.Location);
                    }
                }
                b.Save(Path.Combine(dir,name+".png"),ImageFormat.Png);
            }
        }
        public void Test(string dir){
            if(!app.testing)throw new InvalidOperationException();
            Directory.CreateDirectory(dir);
            app.path.Text=@"D:\Games\F1 25";platform="Steam";paused=false;
            // A real but invisible testing host creates native handles for the child panel.
            app.ShowInTaskbar=false;app.Opacity=0;
            app.Show();Application.DoEvents();app.ShowPage("install");
            SavePreview(dir,"home",960,640);
            var targets=new HashSet<string>();
            for(int k=0;k<hits.Count;k++){
                Shortcut(Keys.Tab);
                if(!targets.Add(key))throw new InvalidOperationException("Duplicate Tab target "+key);
            }
            if(!targets.Contains("run"))throw new InvalidOperationException("Run unreachable");
            keyboard=false;key=""; // Show both names settings without keyboard focus in the snapshots.
            if(At(new Point(828,564)).Id!="run"||At(new Point(485,24)).Id!="voice")throw new InvalidOperationException("Home");
            Activate("orig");if(app.translation.SelectedIndex!=1)throw new InvalidOperationException("Translation");
            if(Shortcut(Keys.F)||Shortcut(Keys.F11)||Shortcut(Keys.D1)||Shortcut(Keys.D2)||Shortcut(Keys.D3)||app.MaximizeBox)
                throw new InvalidOperationException("Unexpected layout shortcut");
            foreach(int width in new[]{960,1200,1440,1920}){
                Activate("orig");SavePreview(dir,"orig-"+width,width,width*2/3);
                Activate("ru");SavePreview(dir,"ru-"+width,width,width*2/3);
                var a=hits.Find(delegate(Target t){return t.Id=="ru";});
                var b=hits.Find(delegate(Target t){return t.Id=="orig";});
                if(a.Box.Right!=b.Box.Left||a.Box.Size!=b.Box.Size||a.Box.Top!=b.Box.Top)
                    throw new InvalidOperationException("Segment alignment");
            }
            Activate("voice");SavePreview(dir,"voice",960,640);
            if(radio==null||radio.Parent!=this||radio.Top!=56||At(new Point(864,568))!=null)
                throw new InvalidOperationException("Voice must occupy the tab");
            if(Shortcut(Keys.Enter)||Shortcut(Keys.Space)||Shortcut(Keys.H))
                throw new InvalidOperationException("Launcher consumed a radio key");
            foreach(string example in new[]{"installed","cleanup","downloading"}){
                ForgetRadio();Example=example;ResumeRadio();
                SavePreview(dir,example,960,640);
                if(radio==null||Controls.Count!=1||radio.Bottom!=640)
                    throw new InvalidOperationException("Duplicate radio content");
            }
            boardPreview=1f;
            Activate("status");SavePreview(dir,"status",960,640);
            if(boardPage!="care"||At(new Point(414,565)).Id!="board.log")throw new InvalidOperationException("Board journal");
            Activate("options");SavePreview(dir,"settings-gear",960,640);
            if(garagePage!="settings"||app.overlayOpen||draftPath==null||!draftPath.Visible)
                throw new InvalidOperationException("Settings gear did not open the editor");
            Shortcut(Keys.Escape);
            if(boardPage!="care")throw new InvalidOperationException("Settings did not return to status");
            Activate("menu");SavePreview(dir,"menu",960,640);
            Activate("board.about");SavePreview(dir,"about",960,640);
            if(boardPage!="about"||app.overlayOpen)throw new InvalidOperationException("Board about");
            light=true;PickTab(0);SavePreview(dir,"light",1536,1024);
            if(At(new Point(1230,901)).Id!="run")throw new InvalidOperationException("Scale");
            Shortcut(Keys.H);SavePreview(dir,"hidden",960,640);
            if(hits.Count!=0)throw new InvalidOperationException("Hidden");
            Shortcut(Keys.H);Shortcut(Keys.Space);
            if(hidden||!paused)throw new InvalidOperationException("Shortcuts");
            app.ShowPage("settings");if(app.overlayOpen||garagePage!="settings"||app.shade.Visible||draftPath==null)throw new InvalidOperationException("Settings");
            app.ShowPage("install");if(app.overlayOpen)throw new InvalidOperationException("Return");
            foreach(var b in new[]{"care","about"}){
                app.ShowPage(b);
                if(app.overlayOpen||boardPage!=b||app.shade.Visible)throw new InvalidOperationException("Board "+b);
                Activate("board.close");
            }
            boardPreview=null;
            foreach(var page in new[]{"settings","voice","log","updates","restore","help"}){
                app.ShowPage(page);
                bool embedded=page=="settings"||page=="voice";
                if(GarageOpen!=embedded||app.overlayOpen==embedded||app.shade.Visible==embedded||app.currentPage!=page)
                    throw new InvalidOperationException("Menu "+page);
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
            File.WriteAllText(Path.Combine(dir,"check.txt"),"INK_UI_PASS tabs=3 themes=2 titles=1 maximize=0 scales=4 game_writes=0",System.Text.Encoding.UTF8);return 0;
        }catch(Exception ex){File.WriteAllText(dir+".error.txt",ex.ToString());return 1;}
    }
}
