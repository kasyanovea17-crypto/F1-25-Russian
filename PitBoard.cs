// The pit board is part of InkHome's single, double-buffered canvas, not a Form.
// Only the reveal is timed. Checks, repairs and online results are owned by Launcher.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed partial class Launcher {
    bool RouteBoard(string page) {
        if(ink==null||ink.IsDisposed)return false;
        // A manual comparison can finish while a legacy modal was previously on top.
        if(page=="progress"&&busy&&ink.BoardChecking){
            ink.RepaintBoard();
            return true;
        }
        if(page!="care"&&page!="about")return false;
        if(!ink.CanShowBoard())return true;
        foreach(var p in pages)if(p.Key!="install")p.Value.Visible=false;
        currentPage="install";overlayOpen=false;shade.Visible=false;returnFocus=null;
        ink.ShowBoard(page);
        RefreshControls();
        return true;
    }

    sealed partial class InkHome {
        const int BoardDuration=430;
        readonly Timer boardTimer=new Timer{Interval=16};
        readonly System.Diagnostics.Stopwatch boardClock=new System.Diagnostics.Stopwatch();
        readonly string buildCaption=SupportDiagnostics.BuildLabel();
        string boardPage="",boardFrom="",boardTranslation="",boardNotice="";
        float? boardPreview;
        bool boardBlocked,boardChecking;
        DateTime noticeUntil;
        bool BoardVisible {get{return boardPage!=""||(boardFrom!=""&&BoardTime<1);}}
        internal bool BoardChecking {get{return boardPage=="care"&&boardChecking;}}
        float BoardTime {
            get {
                if(app.testing&&boardPreview.HasValue)return boardPreview.Value;
                if(paused||!boardClock.IsRunning)return 1;
                return Math.Min(1f,(float)boardClock.Elapsed.TotalMilliseconds/BoardDuration);
            }
        }
        internal bool CanShowBoard(){return tab!=1||radio==null||radio.CanLeave();}
        internal void RepaintBoard(){
            // Invalidate actionable targets immediately, before the next paint.
            if(app.busy){hits.Clear();hot=press=key="";keyboard=false;tip.SetToolTip(this,null);}
            if(!paused&&app.busy&&BoardChecking)boardTimer.Start();
            Invalidate();
        }
        void BoardTick(object sender,EventArgs e){
            if(boardNotice!=""&&DateTime.UtcNow>=noticeUntil)boardNotice="";
            if(BoardTime>=1&&boardNotice==""&&(!BoardChecking||!app.busy||paused)){
                boardTimer.Stop();
                boardClock.Reset();
                boardFrom="";
            }
            if(!IsDisposed&&Visible&&!app.overlayOpen)Invalidate();
        }
        void StartBoard(string page,bool motion){
            string previous=boardPage;
            boardPage=page;
            tab=page=="care"?2:0;
            boardTimer.Stop();boardClock.Reset();
            boardNotice="";boardChecking=false;
            boardFrom=motion?previous:"";
            if(motion&&!paused&&page!=previous){
                boardClock.Restart();
                boardTimer.Start();
            }
            hidden=keyboard=false;hot=key=press="";
            hits.Clear();tip.SetToolTip(this,null);Cursor=Cursors.Default;
            AccessibleDescription=page=="care"?"Состояние игры":page=="about"?"О проекте":page=="menu"?"Меню":"Перевод";
            PlayIfVisible();Invalidate();
        }
        internal void RefreshBoardData(){
            if(boardPage!="care")return;
            boardBlocked=app.PendingUpdate;
            boardTranslation=app.detectedProfile!=null?app.detectedProfile.TextVersion:Updates.LocalVersion(app.home);
        }
        internal void ShowBoard(string page){
            if(page=="menu"&&!CanShowBoard())return;
            if(page!=boardPage){StartCut();if(GarageOpen)CloseGarage();}
            if(radio!=null)radio.Visible=false;
            StartBoard(page,true);
            RefreshBoardData();
            Focus();
        }
        void DismissBoard(bool motion){
            if(boardPage==""&&!BoardVisible)return;
            StartBoard("",motion);
        }
        void Notice(string message){
            boardNotice=message;noticeUntil=DateTime.UtcNow.AddSeconds(3);
            boardTimer.Start();Invalidate();
        }
        void BoardCommand(string id){
            if(app.busy||app.overlayOpen||boardPage=="")return;
            if(id=="board.close"){DismissBoard(true);return;}
            string action=id.Substring(6);
            if(boardPage=="menu"){
                switch(action){
                case "light":light=!light;Save();Invalidate();break;
                case "care":case "about":case "settings":case "voice":case "log":
                case "updates":case "restore":case "help":app.ShowPage(action);break;
                }
            }else if(boardPage=="about"){
                switch(action){
                case "back":ShowBoard("menu");break;
                case "github":app.OpenContact(TextUpdate.Repository);break;
                case "telegram":app.OpenContact(TelegramUrl);break;
                case "steam":app.OpenContact(SteamUrl);break;
                case "mail":app.OpenContact(MailUrl);break;
                case "copy":
                    if(!app.testing&&buildCaption.StartsWith("ID комплекта: ",StringComparison.Ordinal)){
                        try{Clipboard.SetText(buildCaption.Substring("ID комплекта: ".Length).Trim());Notice("ID скопирован");}
                        catch(System.Runtime.InteropServices.ExternalException){Notice("Буфер занят");}
                    }
                    break;
                }
            }else if(boardPage=="care"){
                switch(action){
                case "auto":
                    app.autoProfiles.Checked=!app.autoProfiles.Checked;
                    app.SaveAutoProfiles();
                    break;
                case "profiles":if(!app.onlineBusy){app.CheckProfiles();tip.SetToolTip(this,app.onlineState.Text);}break;
                case "text":app.ShowPage("updates");break;
                case "log":app.ShowPage("log");break;
                case "details":
                    app.ShowPage("log");
                    if(CurrentScan){
                        app.logBox.Text=app.careSummary.Text;
                        app.logBox.Select(0,0);app.logBox.ScrollToCaret();
                        app.JournalHint("Последнее сравнение этой папки. Ctrl+F — поиск, F3 — следующее совпадение.");
                    }
                    break;
                case "compare":OpenGarage("clinic");break;
                case "fonts":case "repair":
                    if(app.path.Text.Trim().Length==0){app.ShowPage("settings");break;}
                    if(app.PendingUpdate){app.ShowPage("updates");break;}
                    boardChecking=true;
                    try{
                        if(action=="fonts")app.ChooseCareFonts();
                        else app.ScanCare(false,action=="repair");
                    }finally{if(!app.busy)boardChecking=false;}
                    break;
                }
            }
            Invalidate();
        }
        bool CurrentScan {
            get{return !String.IsNullOrEmpty(app.careGame)&&
                String.Equals(app.careGame,app.path.Text.Trim(),StringComparison.OrdinalIgnoreCase);}
        }
        static float Ease(float t){
            t=Math.Max(0,Math.Min(t,1));float inv=1-t;return 1-inv*inv*inv;
        }
        void DockBase(Graphics g,int top){
            Round(g,Color.FromArgb(48,0,0,0),32,top+4,902,615-top,13);
            Round(g,Bar,30,top,900,614-top,12);
            Stripes(g,55,top,5,4);
        }
        void DrawHomeDock(Graphics g){
            DockBase(g,511);
            TranslationBar(g);
            DrawVersionNotice(g);
        }
        // All content uses the final 960 x 640 coordinates. A single clip and
        // transform moves the whole group, so rows never collide during a switch.
        void DrawBoardAt(Graphics g,float t){
            bool close=boardPage=="",swap=!close&&boardFrom!=""&&boardPage!=boardFrom;
            if(close&&t>=1){DrawHomeDock(g);return;}
            float shown=close?1-Ease(t):swap?1:Ease(t);
            int top=511-(int)Math.Round(160*shown);
            DockBase(g,top);
            var saved=g.Save();
            int keep=hits.Count;
            try{
                g.SetClip(new Rectangle(34,top+5,892,606-top),CombineMode.Intersect);
                if((close&&t>=.38f)||(!close&&!swap&&t<.075f)){
                    float offset=close?1-Ease((t-.38f)/.62f):t/.075f;
                    g.TranslateTransform(0,offset*85);
                    TranslationBar(g);
                }else{
                    string page=close?boardFrom:boardPage;
                    if(swap){
                        if(t<.32f){page=boardFrom;g.TranslateTransform(0,265*Ease(t/.32f));}
                        else g.TranslateTransform(0,265*(1-Ease((t-.32f)/.68f)));
                    }else g.TranslateTransform(0,(top-351)+(close?t*200:32*(1-shown)));
                    if(page=="care")PaintCare(g);
                    else if(page=="menu")PaintMenu(g);
                    else if(page=="about")PaintAbout(g);
                    if(!app.busy){
                        if(hot=="board.close")Round(g,Active,880,366,34,34,7);
                        Line(g,Faint,1.5f,892,378,902,388);Line(g,Faint,1.5f,892,388,902,378);
                        Hit("board.close","На главную · Esc",879,365,36,36);
                    }
                }
            }finally{
                // Don't allow clicks on the outgoing page or through the moving dock.
                if(t<1||app.busy)hits.RemoveRange(keep,hits.Count-keep);
                g.Restore(saved);
            }
        }
        void BoardTitle(Graphics g,string title,string caption){
            Label(g,title,Fg,53,371,340,35,23,true);
            Label(g,caption.ToUpperInvariant(),Faint,55,406,333,20,11.5f,true);
        }
        void BoardRow(Graphics g,string name,string desc,int x,int y,int w,int h,bool filled=false,bool enabled=true){
            string id="board."+name;
            if(filled||(hot==id&&enabled))Round(g,hot==id?(press==id?Active:Edge):Active,x,y,w,h,7);
            if(enabled&&!app.busy)Hit(id,desc,x,y,w,h);
        }
        void BoardCTA(Graphics g,string name,string caption,int x,int y,int w,int h,bool enabled=true,bool garage=false){
            string id=(garage?"garage.":"board.")+name;
            Color bg=!enabled?Edge:press==id?Color.FromArgb(176,4,12):hot==id?Color.FromArgb(255,28,32):Red;
            using(var p=new GraphicsPath()){
                p.AddLine(x+15,y,x+w-7,y);p.AddArc(x+w-14,y,14,14,270,90);
                p.AddLine(x+w,y+7,x+w,y+h-7);p.AddArc(x+w-14,y+h-14,14,14,0,90);
                p.AddLine(x+w-7,y+h,x,y+h);p.CloseFigure();
                using(var b=new SolidBrush(bg))g.FillPath(b,p);
                if(enabled)Flag(g,p,x+w,y);
            }
            Color fg=enabled?Color.White:Fg;
            Label(g,caption.ToUpperInvariant(),fg,x+27,y,w-69,h,15.5f,true,false,true);
            if(enabled){
                Icon(g,"arrow",x+w-(hot==id?28:33),y+h*.5f,fg);
                Hit(id,caption,x+10,y,w-10,h);
            }else if(!paused){
                float phase=(Environment.TickCount&0x7fffffff)%1200/1200f;
                using(var p=new Pen(fg,2))g.DrawArc(p,x+w-41,y+h/2-8,16,16,phase*360,260);
            }
        }
        void Toggle(Graphics g,int x,int cy,bool on){
            Round(g,on?Red:Color.FromArgb(97,102,115),x,cy-10,34,20,10);
            using(var b=new SolidBrush(Color.White))g.FillEllipse(b,x+(on?17:3),cy-7,14,14);
        }
        static void Chevron(Graphics g,int x,int cy,Color c){Line(g,c,1.35f,x-3,cy-4,x+1,cy,x-3,cy+4);}
        static void BoardIcon(Graphics g,string kind,int x,int y,Color c){
            var s=g.Save();g.TranslateTransform(x,y);
            using(var p=new Pen(c,1.4f){LineJoin=LineJoin.Round}){
                switch(kind){
                case "settings":
                    Line(g,c,1.4f,-7,-4,-4,-4);Line(g,c,1.4f,0,-4,7,-4);g.DrawEllipse(p,-4,-6,4,4);
                    Line(g,c,1.4f,-7,4,0,4);Line(g,c,1.4f,4,4,7,4);g.DrawEllipse(p,0,2,4,4);break;
                case "voice":g.DrawArc(p,-7,-7,14,14,180,180);g.DrawRectangle(p,-7,0,3,5);
                    g.DrawRectangle(p,4,0,3,5);Line(g,c,1.4f,5,5,4,7,0,7);break;
                case "care":Icon(g,"status",0,0,c);break;
                case "help":Icon(g,"info",0,0,c);break;
                case "log":g.DrawRectangle(p,-5,-7,11,14);
                    for(int i=-4;i<=4;i+=4)Line(g,c,1.4f,-7,i,-4,i);Line(g,c,1.3f,-1,-3,3,-3);Line(g,c,1.3f,-1,0,2,0);break;
                case "restore":g.DrawArc(p,-6,-6,12,12,210,288);Line(g,c,1.5f,-7,-7,-6,-2,-2,-3);Line(g,c,1.3f,0,-3,0,0,3,2);break;
                case "updates":g.DrawArc(p,-6,-6,12,12,205,127);g.DrawArc(p,-6,-6,12,12,25,127);
                    Line(g,c,1.4f,2,-2,6,-2,6,-6);Line(g,c,1.4f,-2,2,-6,2,-6,6);break;
                case "about":for(int i=-7;i<=2;i+=9)for(int j=-7;j<=2;j+=9)g.DrawRectangle(p,i,j,5,5);break;
                case "light":g.DrawEllipse(p,-4,-4,8,8);for(int i=0;i<8;i++){Line(g,c,1.4f,0,6,0,8);g.RotateTransform(45);}break;
                case "text":Line(g,c,1.4f,-6,-9,2,-9,7,-4,7,9,-6,9,-6,-9);
                    Line(g,c,1.4f,2,-9,2,-4,7,-4);Line(g,c,1.4f,-3,0,4,0);Line(g,c,1.4f,-3,4,3,4);break;
                case "fonts":Line(g,c,1.5f,-8,-5,-8,-8,4,-8,4,-5);Line(g,c,1.5f,-2,-8,-2,7);Line(g,c,1.5f,-5,7,1,7);
                    Line(g,c,1.4f,2,-1,2,-3,10,-3,10,-1); Line(g,c,1.4f,6,-3,6,7);Line(g,c,1.4f,4,7,8,7);break;
                case "profiles":Line(g,c,1.5f,0,-9,8,-5,7,3,4,7,0,9,-4,7,-7,3,-8,-5,0,-9);
                    Line(g,c,1.5f,-3,0,-1,2,4,-3);break;
                case "repair":Line(g,c,1.5f,7,-3,4,0,1,0,-5,7,-7,5,-1,-1,-1,-4,2,-7,2,-3,4,-2,7,-3);break;
                case "copy":g.DrawRectangle(p,-2,-3,8,10);Line(g,c,1.4f,-5,3,-6,3,-6,-7,2,-7,2,-6);break;
                }
            }
            g.Restore(s);
        }

        static readonly string[] MenuCommands={
            "settings","voice","care","log","updates","restore","light","help","about"
        };
        static readonly string[] MenuTitles={
            "Параметры игры","Озвучка и голосовые команды","Состояние игры и шрифты",
            "Журнал и отчёт","Обновления","Вернуть оригинал","Светлые панели",
            "Инструкция","О проекте и контакты"
        };
        void PaintMenu(Graphics g){
            Label(g,"Меню",Fg,53,371,127,42,24,true);
            Label(g,"ЛАУНЧЕР    /    "+TextUpdate.LauncherVersion,Faint,183,379,518,31,11.5f,true);
            Fill(g,Edge,56,441,848,1);
            for(int i=0;i<MenuCommands.Length;i++){
                int x=48+292*(i/3),cy=471+50*(i%3);
                string name=MenuCommands[i],label=MenuTitles[i];
                bool active=hot=="board."+name;
                BoardRow(g,name,label,x,cy-22,280,44);
                BoardIcon(g,name,x+15,cy,active?Red:Faint);
                Label(g,label,Fg,x+31,cy-17,227,34,13.6f,true);
                if(name=="light")Toggle(g,x+239,cy,light);
                else Chevron(g,x+267,cy,active?Fg:Faint);
            }
        }

        void CareCell(Graphics g,string command,string title,string value,string description,int x,bool enabled){
            bool active=hot=="board."+command;
            Color primary=enabled?Fg:Faint;
            BoardRow(g,command,description,x,450,271,56,false,enabled);
            BoardIcon(g,command,x+18,478,active?Red:Faint);
            Label(g,title,primary,x+41,455,204,23,14,true);
            Label(g,value,Faint,x+41,478,204,20,13,false);
            if(enabled)Chevron(g,x+256,477,active?Fg:Faint);
        }
        void StatusMark(Graphics g,bool ok,bool alert){
            Color mark=ok?(light?Color.FromArgb(10,115,85):Color.FromArgb(91,249,194)):
                alert?(light?Color.FromArgb(168,76,0):Color.FromArgb(255,184,78)):Faint;
            using(var pen=new Pen(mark,1.3f)){
                if(BoardChecking&&app.busy&&!paused)
                    g.DrawArc(pen,403,375,37,37,(Environment.TickCount&0x7fffffff)%1100*360f/1100,265);
                else g.DrawEllipse(pen,403,375,37,37);
            }
            if(ok)Line(g,mark,2.1f,414,394,419,399,430,388);
            else if(alert){Line(g,mark,2.1f,421.5f,385,421.5f,395);Fill(g,mark,420,399,3,3);}
            else Icon(g,"status",422,394,mark);
        }
        void PaintCare(Graphics g){
            bool scan=CurrentScan,hasPath=app.path.Text.Trim().Length>0;
            var data=scan?app.careSnapshot:null;
            bool installed=app.installed&&app.detectedProfile!=null;
            string profile=app.detectedProfile!=null?app.detectedProfile.GameVersion:data!=null?data.Profile:"";
            string caption="F1 25   /   "+(profile!=""?profile:platform);
            if(profile!=""&&profile.Length<10)caption+="   /   "+platform;
            BoardTitle(g,"Состояние игры",caption);
            bool ok=false,alert=false;
            string title="Ожидает проверки",detail="Сравните файлы выбранной папки с профилем.";
            if(app.busy){
                title=app.statusTitle.Text;detail="Дождитесь завершения операции.";
            }else if(boardBlocked){
                title="Обновление прервано";detail="Откройте «Текст перевода» и восстановите пакет.";alert=true;
            }else if(!hasPath){
                title="Папка не выбрана";detail="Укажите, где установлена F1 25.";
            }else if(scan&&(app.careFailed||data==null)){
                title="Проверка не завершена";detail="Откройте результат, чтобы увидеть причину.";alert=true;
            }else if(data!=null){
                if(data.Unknown>0){
                    title="Проверены не все файлы";detail="Не проверено: "+data.Unknown+". Нажмите для подробностей.";alert=true;
                }else if(data.VersionChanged){
                    title="Версия F1 25 изменилась";
                    detail=data.Matches?"Текст и шрифты на месте. Открыть сравнение":
                        data.TranslationReset?"Нужно вернуть перевод. Открыть сравнение":"Проверьте перевод. Открыть сравнение";
                    alert=!data.Matches;ok=data.Matches;
                }else if(data.Changed>0){
                    title="Есть изменения";detail="Изменено файлов: "+data.Changed+". Открыть сравнение";alert=true;
                }else if(data.Stock){
                    title="Оригинальные файлы";detail="Перевод можно установить на вкладке «Перевод».";
                }else if(data.Matches){
                    title="Всё в порядке";detail="Файлы перевода совпадают с комплектом.";ok=true;
                }else{
                    title="Нужна проверка";detail="Открыть результаты сравнения файлов";alert=true;
                }
            }else if(installed){
                title="Перевод установлен";detail="Сравните файлы после установки.";
            }
            if(scan&&!app.busy&&!boardBlocked){
                BoardRow(g,"details","Открыть последнее сравнение",393,363,478,64);
                Chevron(g,854,394,Faint);
            }
            StatusMark(g,ok,alert);
            Label(g,title,Fg,453,368,386,28,18,true);
            Label(g,detail,Faint,453,395,394,23,13,false);
            Fill(g,Edge,56,443,848,1);Fill(g,Edge,56,512,848,1);
            CareCell(g,"text","Текст перевода",boardTranslation,"Открыть обновления перевода",48,true);
            CareCell(g,"fonts","Шрифт",data==null?"Выбрать шрифт":data.Font,"Шрифты и предпросмотр",337,!boardBlocked);
            string online=app.onlineState.Text;
            string profileText=app.onlineBusy?"Проверяем…":online.StartsWith("Без подключения")?"Проверить профили":online;
            CareCell(g,"profiles","Профили GitHub",profileText,"Проверить подписанные профили. "+online,626,!app.onlineBusy);
            BoardRow(g,"auto","Проверять подписанные профили на GitHub при запуске",48,541,321,46);
            Toggle(g,56,564,app.autoProfiles.Checked);
            Label(g,"Проверять профили при запуске",Fg,98,546,268,36,13.5f,false);
            BoardRow(g,"log","Журнал и отчёт",378,541,113,46);
            BoardIcon(g,"log",401,564,Faint);Label(g,"Журнал",Fg,418,545,72,38,13.5f,true);
            BoardRow(g,"repair","Исправить проблемы",502,541,131,46,true,!boardBlocked&&hasPath);
            BoardIcon(g,"repair",525,564,Faint);Label(g,"Исправить",boardBlocked||!hasPath?Faint:Fg,542,545,90,38,13.5f,true);
            BoardCTA(g,"compare",app.busy?"Выполняется…":"Проверить всё",645,532,270,65,!app.busy);
        }

        void ContactButton(Graphics g,string command,string caption,string url,int glyph,int x,int w,bool primary){
            int y=546;
            BoardRow(g,command,caption+" · "+url,x,y,w,47,true);
            bool active=hot=="board."+command;
            if(primary){
                using(var p=Shape.Round(new Rectangle(x,y,w,47),7)){
                    using(var b=new SolidBrush(active?Color.FromArgb(255,27,33):Red))g.FillPath(b,p);
                    Flag(g,p,x+w,y);
                }
                Line(g,Color.White,1.6f,x+w-34,576,x+w-21,563);
                Line(g,Color.White,1.6f,x+w-32,563,x+w-21,563,x+w-21,574);
            }
            Glyphs.Draw(g,glyph,16,new Rectangle(x+13,y+11,23,25),primary?Color.White:Faint);
            Label(g,caption,primary?Color.White:Fg,x+40,y,w-42,46,13.5f,true);
        }
        void PaintAbout(Graphics g){
            BoardTitle(g,"О проекте","Формула на русском");
            Round(g,Active,403,371,49,49,8);
            Label(g,"K",Fg,407,373,29,42,25,true,true,true);
            Line(g,Red,4,432,405,442,388);
            Label(g,"Karsvein",Fg,464,368,387,30,20,true);
            Label(g,"Автор русского перевода и лаунчера",Faint,464,398,387,24,13,false);
            Fill(g,Edge,56,440,848,1);Fill(g,Edge,56,490,848,1);
            Label(g,"Лаунчер",Faint,54,451,67,28,13,false);
            Label(g,TextUpdate.LauncherVersion+"-r9",Fg,115,451,81,28,13.5f,true);
            const string prefix="ID комплекта: ";
            if(buildCaption.StartsWith(prefix,StringComparison.Ordinal)){
                BoardRow(g,"copy","Скопировать ID комплекта",191,446,238,38);
                string value=boardNotice!=""?boardNotice:buildCaption.Substring(prefix.Length);
                Label(g,"ID комплекта",Faint,196,451,94,28,13,false);
                Label(g,value,Fg,290,451,111,28,13,true);
                BoardIcon(g,"copy",408,465,Faint);
            }else Label(g,buildCaption,Faint,196,451,244,28,13,false);
            Label(g,"Версии F1 25",Faint,444,451,95,28,13,false);
            Label(g,"1.18 · 1.20 · 1.24 · 1.26 · 1.27",Fg,538,451,363,28,14,true);
            Label(g,"Русский текст, субтитры и шрифты для F1 25. Примечания — в EDITORIAL_NOTES.json.",Faint,54,497,849,28,13,false);
            ContactButton(g,"github","GitHub · код и релизы",TextUpdate.Repository,0xf3ed,56,272,true);
            ContactButton(g,"telegram","Telegram",TelegramUrl,0xf5b3,379,120,false);
            ContactButton(g,"steam","Steam",SteamUrl,0xf6c1,511,101,false);
            ContactButton(g,"mail","Почта",MailUrl,0xf32c,624,99,false);
            BoardCTA(g,"back","В меню",735,542,180,55);
        }
    }
}
