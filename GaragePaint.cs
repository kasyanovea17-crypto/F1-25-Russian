using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed partial class Launcher {
    sealed partial class InkHome {
        Color GarageRed {get{return light?Color.FromArgb(189,9,27):Color.FromArgb(255,83,95);}}
        Color Good {get{return light?Color.FromArgb(1,113,77):Color.FromArgb(85,220,164);}}
        Color Gold {get{return light?Color.FromArgb(138,77,0):Color.FromArgb(255,191,68);}}
        void PaintGarage(Graphics g) {
            Fill(g,Bar,0,56,960,584);
            switch(garagePage) {
                case "settings":PaintSettings(g);break;
                case "voice":PaintLanguage(g);break;
                case "clinic":PaintReport(g);break;
            }
        }
        static void Paragraph(Graphics g,string text,Color c,int x,int y,int w,int h,float size) {
            using(var f=new Font("Segoe UI",size,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var b=new SolidBrush(c))
            using(var fmt=new StringFormat{Trimming=StringTrimming.EllipsisWord,FormatFlags=StringFormatFlags.LineLimit})
                g.DrawString(text,f,b,new RectangleF(x,y,w,h),fmt);
        }
        static void Outline(Graphics g,Color edge,int x,int y,int w,int h,int radius) {
            using(var path=Shape.Round(new Rectangle(x,y,w,h),radius))
            using(var pen=new Pen(edge,1))g.DrawPath(pen,path);
        }
        void GarageKeycap(Graphics g,string action,string text,string what,int x,int y,int w,int h,string icon) {
            string k="garage."+action;
            bool over=hot==k;
            Round(g,press==k?Edge:over?Active:Bar,x,y,w,h,7);
            Outline(g,over?Fg:Edge,x,y,w,h,7);
            int offset=icon==""?0:23;
            if(icon=="back"){
                Line(g,Fg,1.65f,x+30,y+h/2,x+18,y+h/2);
                Line(g,Fg,1.65f,x+24,y+h/2-6,x+18,y+h/2,x+24,y+h/2+6);
            }else if(icon=="refresh"){
                using(var p=new Pen(Fg,1.65f))g.DrawArc(p,x+w/2-7,y+h/2-7,14,14,-39,277);
                Line(g,Fg,1.65f,x+w/2+2,y+h/2-4,x+w/2+6,y+h/2-4,x+w/2+6,y+h/2-8);
            }else if(icon=="folder")Icon(g,"folder",x+w/2,y+h/2,Fg);
            else if(icon=="log")BoardIcon(g,"log",x+24,y+h/2,Fg);
            if(text!="")Label(g,text,Fg,x+offset,y,w-offset,h,14,true,true);
            Hit(k,what,x,y,w,h);
        }
        void GaragePrimary(Graphics g,string action,string label,int x,int y,int w,int h) {
            BoardCTA(g,action,label,x,y,w,h,true,true);
        }
        void Choices(Graphics g,int x,int y,int w,int selected,bool names,bool banner,bool enabled) {
            string left=names?"ru":"english",right=names?"orig":"japanese";
            Color frame=banner?Color.FromArgb(49,51,61):Active;
            Color selectedBg=banner?Color.White:Fg;
            Round(g,frame,x,y,w,44,8);
            Outline(g,banner?Color.FromArgb(74,76,85):Edge,x,y,w,44,8);
            for(int i=0;i<2;i++){
                string item=i==0?left:right,k="garage."+item,
                    label=names?(i==0?"По-русски":"В оригинале"):(i==0?"Английский":"Японский");
                bool active=selected==i;
                int sx=x+3+i*((w-6)/2),width=(w-6)/2;
                if(active||hot==k)Round(g,active?selectedBg:banner?Color.FromArgb(61,63,74):Edge,sx,y+3,width,38,6);
                Color fg=active?(banner?Onyx:Bar):banner?Color.FromArgb(220,223,231):Fg;
                if(active)Icon(g,"check",sx+22,y+22,fg);
                int offset=active?15:0;
                Label(g,label,fg,sx+offset,y+1,width-offset,41,14.5f,true,true);
                if(enabled)Hit(k,(names?"Имена и названия: ":"Язык голосов: ")+label+(active?" · выбрано":""),sx,y,width,44);
            }
            if(!enabled)Round(g,Color.FromArgb(93,Bar),x,y,w,44,8);
        }
        void GarageFooter(Graphics g,string label,string primary,string note) {
            Fill(g,Edge,0,553,960,1);
            GarageKeycap(g,"back",garagePage=="settings"?"Отмена":"Назад","Вернуться · Esc",48,574,133,46,"back");
            if(garagePage=="clinic"&&!checking){
                GarageKeycap(g,"log","Журнал и отчёт","Открыть журнал и сохранить отчёт",198,574,191,46,"log");
                if(garageHint!="")Paragraph(g,garageHint,Gold,402,568,234,64,13);
                else Label(g,note,Faint,402,572,230,50,13,false,true);
            }else Label(g,note,Faint,201,570,436,54,13.7f,false);
            if(primary!="")GaragePrimary(g,primary,label,650,568,262,58);
        }

        // A cropped view of the same ink illustration anchors the settings,
        // while form fields and live edits stay on an untextured background.
        void SettingsHero(Graphics g) {
            var st=g.Save();
            g.SetClip(new Rectangle(0,56,960,142),CombineMode.Intersect);
            Fill(g,Color.FromArgb(249,248,246),0,56,960,142);
            double t=SceneTime;
            float phase=t<0?0:(float)Math.Sin(t*.85);
            var picture=g.Save();
            using(var mask=new GraphicsPath()){
                mask.AddPolygon(new[]{new Point(392,56),new Point(960,56),new Point(960,198),new Point(298,198)});
                g.SetClip(mask,CombineMode.Intersect);
            }
            g.TranslateTransform(233+phase*6,-77+phase*2);
            g.ScaleTransform(.79f,.79f);
            GarageArt.Car(g,paper,0,0,t,1);
            g.Restore(picture);
            using(var fade=new LinearGradientBrush(new Point(280,68),new Point(473,68),
                Color.FromArgb(249,248,246),Color.FromArgb(0,249,248,246)))
                g.FillRectangle(fade,280,56,192,142);
            Stripes(g,48,83,3,12);
            Label(g,"Г А Р А Ж     /     F1 25",PitBlack,94,76,286,24,12,true);
            Label(g,"Параметры",PitBlack,45,97,362,55,38,true);
            Label(g,"Игра, перевод и интерфейс",PitGray,48,150,328,28,15,false);
            g.Restore(st);
        }
        void SettingsToggle(Graphics g,string action,string label,string icon,int x,int w,bool value) {
            string k="garage."+action;
            if(k==hot)Round(g,Active,x,477,w,55,7);
            Icon(g,icon,x+22,504,Fg);
            Label(g,label,Fg,x+41,482,w-103,43,15,true);
            Toggle(g,x+w-48,504,value);
            Hit(k,label+(value?" · включено":" · выключено"),x,477,w,55);
        }
        void PaintSettings(Graphics g) {
            SettingsHero(g);
            Label(g,"Папка F1 25",Fg,48,209,178,33,17,true);
            string help=garageHint!=""?garageHint:"Укажите папку с F1_25.exe и game.dat.";
            Label(g,help,pathInvalid?GarageRed:Faint,223,211,697,32,13.7f,false);
            Round(g,Active,48,248,785,46,7);
            Outline(g,pathInvalid?GarageRed:draftPath!=null&&draftPath.Focused?Fg:Edge,48,248,785,46,7);
            Hit("garage.path","Путь к установленной игре",48,248,785,46);
            GarageKeycap(g,"folder","","Выбрать папку игры",845,248,67,46,"folder");
            Fill(g,Edge,48,313,864,1);
            Label(g,"Имена и названия",Fg,48,324,419,28,17,true);
            Label(g,!app.translation.Enabled?"Сначала завершите обновление перевода.":draftNames==0?
                "Пилоты, команды и трассы на русском.":"Как в игре. Остальной текст на русском.",Faint,48,350,434,25,14,false);
            Choices(g,492,327,420,draftNames,true,false,app.translation.Enabled);
            Fill(g,Edge,48,389,864,1);
            Label(g,"Язык голосов",Fg,48,400,419,28,17,true);
            Label(g,draftVoice==0?"Для русского инженера нужен English в клиенте.":"Для японской дорожки выберите Japanese в клиенте.",Faint,48,426,439,25,14,false);
            Choices(g,492,403,420,draftVoice,false,false,true);
            Fill(g,Edge,48,465,864,1);
            SettingsToggle(g,"sound","Звуки интерфейса",soundOn?"sound":"mute",38,429,soundOn);
            Fill(g,Edge,480,488,1,32);
            SettingsToggle(g,"motion","Анимации",paused?"play":"pause",493,431,!paused);
            GarageFooter(g,"Готово","save","Звук и анимации меняются сразу.");
        }
        static void VoiceGlyph(Graphics g,string action,int x,int y,Color c) {
            var state=g.Save();
            g.TranslateTransform(x,y);
            using(var p=new Pen(c,1.85f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                if(action=="radio"){
                    g.DrawArc(p,-12,-12,24,24,180,180);
                    g.DrawArc(p,-9,-9,18,18,206,128);
                    using(var r=Shape.Round(new Rectangle(-12,-1,5,10),2))g.DrawPath(p,r);
                    using(var r=Shape.Round(new Rectangle(7,-1,5,10),2))g.DrawPath(p,r);
                    g.DrawBezier(p,10,9,10,13,5,13,0,13);g.DrawLine(p,0,13,-2,13);
                }else if(action=="commands"){
                    using(var r=Shape.Round(new Rectangle(-5,-13,10,18),5))g.DrawPath(p,r);
                    g.DrawArc(p,-9,-10,18,18,0,180);g.DrawLine(p,0,9,0,13);g.DrawLine(p,-4,13,4,13);
                    g.DrawLine(p,3,-7,5,-7);g.DrawLine(p,3,-3,5,-3);
                }else{
                    g.DrawBezier(p,-12,7,-14,-6,-9,-12,1,-12);
                    g.DrawBezier(p,1,-12,9,-12,13,-5,13,6);
                    g.DrawLines(p,new[]{new Point(13,6),new Point(-8,12),new Point(-12,7),new Point(-2,3),
                        new Point(0,-2),new Point(-11,-2)});
                    g.DrawEllipse(p,3,-3,4,4);g.DrawLine(p,-1,7,9,4);
                }
            }
            g.Restore(state);
        }
        void VoiceOption(Graphics g,string action,string text,string hint,int x) {
            string k="garage."+action;
            bool over=hot==k;
            if(over)Round(g,Active,x,380,273,148,8);
            VoiceGlyph(g,action,x+31,410,GarageRed);
            Icon(g,"arrow",x+(over?252:245),410,over?GarageRed:Faint);
            Label(g,text,Fg,x+15,435,254,32,17.4f,true);
            Paragraph(g,hint,Faint,x+16,469,243,52,14);
            Hit(k,text+". "+hint,x,380,273,148);
        }
        void PaintLanguage(Graphics g) {
            if(garageHero==null)garageHero=RadioInk.Hero();
            var st=g.Save();
            g.TranslateTransform(0,56);Fill(g,RadioInk.Banner,0,0,960,208);
            GarageArt.Headset(g,garageHero,SceneTime,-1);
            Stripes(g,48,26,3,12);
            Label(g,"Р А Д И О     /     F1 25",Color.FromArgb(220,222,230),94,19,333,25,12.5f,true);
            Label(g,"Язык и команды",Color.White,45,42,475,58,38,true);
            Label(g,"Язык голосов в лаунчере",RadioInk.Muted,48,100,404,26,15,false);
            Choices(g,48,138,425,app.voice.SelectedIndex,false,true,true);
            g.Restore(st);
            var f=facts??new GarageFacts();
            string wanted=GarageChecks.Language(app.SelectedVoice);
            string title,note;Color c=Good;
            if(!f.Valid){title="Не выбрана папка F1 25";note="Укажите папку игры, чтобы сверить язык.";c=Gold;}
            else if(f.DifferentFolder){title="В Steam выбрана другая установка";note="Сверьте папку с клиентом перед заменой файлов.";c=Gold;}
            else if(f.Configured==""){title="Язык в клиенте не подтверждён";note="В свойствах F1 25 выберите "+wanted+" и дождитесь загрузки.";c=Gold;}
            else {
                title="Steam   /   "+GarageChecks.Language(f.Configured);
                if(f.Configured!=app.SelectedVoice){c=Gold;note=app.SelectedVoice=="english"?
                    "Для русского инженера выберите English в Steam.":
                    "Для русского инженера выберите «Английский» в лаунчере.";}
                else if(f.Mounted!=""&&f.Mounted!=f.Configured){c=Gold;note="Сейчас загружен "+GarageChecks.Language(f.Mounted)+". Дождитесь обновления.";}
                else if(f.Configured=="english")note="Язык подходит для русской озвучки инженера.";
                else{c=Gold;note="Для русского инженера нужен English в клиенте и лаунчере.";}
            }
            using(var b=new SolidBrush(c))g.FillEllipse(b,49,296,9,9);
            Label(g,title,Fg,70,283,545,31,17.5f,true);
            Label(g,garageHint!=""?garageHint:note,Faint,70,313,545,26,14,false);
            bool folder=!f.Valid||f.DifferentFolder;
            string client=folder?"Выбрать папку":f.Client=="Steam"?"Открыть Steam":"Как сменить язык";
            GarageKeycap(g,folder?"settings":"client",client,client,647,289,204,44,"");
            GarageKeycap(g,"refresh","","Обновить сведения о языке",864,289,48,44,"refresh");
            Fill(g,Edge,48,363,864,1);
            Fill(g,Edge,330,390,1,129);Fill(g,Edge,628,390,1,129);
            VoiceOption(g,"radio","Голос инженера","Прослушать, установить или вернуть оригинал",32);
            VoiceOption(g,"commands","Голосовые команды","Настроить распознавание команд на русском",344);
            VoiceOption(g,"max","Голос Макса","Попробовать тестовую русскую озвучку",643);
            GarageFooter(g,"Проверить всё","clinic","Озвучка не меняет язык текста и субтитров.");
        }

        void Telemetry(Graphics g) {
            double time=SceneTime;
            var s=g.Save();
            g.SetClip(new Rectangle(493,56,467,130),CombineMode.Intersect);
            using(var stripe=new SolidBrush(Color.FromArgb(31,33,41)))g.FillPolygon(stripe,new[]{
                new Point(565,56),new Point(965,56),new Point(965,186),new Point(501,186)});
            using(var pen=new Pen(Color.FromArgb(35,172,185,212),1)){
                for(int j=0;j<20;j++)g.DrawLine(pen,571+23*j,60,507+23*j,187);
                for(int j=0;j<6;j++)g.DrawLine(pen,570-j*12,58+25*j,960,58+25*j);
            }
            float pos=time<0?780:540+(float)((time*152)%487);
            using(var shade=new LinearGradientBrush(new PointF(pos-112,0),new PointF(pos,0),
                    Color.FromArgb(0,255,40,60),Color.FromArgb(58,255,40,60))){
                g.FillRectangle(shade,pos-111,56,111,130);
            }
            Line(g,Color.FromArgb(130,246,47,63),1.1f,pos,56,pos,186);
            using(var p=new Pen(Color.FromArgb(164,193,204,221),1.3f)){
                var track=new PointF[110];
                for(int j=0;j<track.Length;j++){
                    float x=550+j*4;
                    float y=(float)(134+12*Math.Sin(.052*x)+10*Math.Cos(.073*x)-21*Math.Sin(.025*x));
                    track[j]=new PointF(x,y);
                }
                g.DrawLines(p,track);
            }
            using(var p=new Pen(Color.FromArgb(251,32,52),2.7f){LineJoin=LineJoin.Round}){
                var track=new[]{new Point(535,148),new Point(596,148),new Point(618,126),new Point(634,142),
                    new Point(651,142),new Point(687,86),new Point(706,134),new Point(722,116),
                    new Point(761,116),new Point(783,88),new Point(811,142),new Point(832,137),
                    new Point(874,82),new Point(905,137),new Point(969,112)};
                g.DrawLines(p,track);
                using(var b=new SolidBrush(Color.White))foreach(var i in new[]{2,5,9,12}){
                    float radius=3+Math.Max(0,1-Math.Abs(pos-track[i].X)/46)*3;
                    g.FillEllipse(b,track[i].X-radius,track[i].Y-radius,radius*2,radius*2);
                }
            }
            g.Restore(s);
        }
        Color Grade(int level) {
            return level==0?Good:level==1?Faint:level==2?Gold:GarageRed;
        }
        void ResultLine(Graphics g,int i) {
            var row=results.Rows[i];string k="garage.row"+i;
            int y=203+i*55;
            bool chosen=diagnosticRow==i;
            if(chosen||k==hot){
                Round(g,chosen?Active:Color.FromArgb(96,Edge),38,y,413,53,7);
                if(chosen)Round(g,Red,38,y+9,4,35,2);
            }
            Color marking=Grade(row.Level);
            using(var p=new Pen(marking,1.5f))g.DrawEllipse(p,55,y+17,19,19);
            if(row.Level==0)Icon(g,"check",64.5f,y+26,marking);
            else if(row.Level==1)Line(g,marking,1.4f,61,y+26,68,y+26);
            else {
                Line(g,marking,1.65f,64.5f,y+22,64.5f,y+27);
                Fill(g,marking,63.6f,y+30,1.8f,1.8f);
            }
            Label(g,row.Name,Fg,88,y+3,282,23,14.7f,true);
            Label(g,row.Caption,Faint,88,y+25,327,23,13.5f,false);
            Chevron(g,429,y+26,chosen?GarageRed:Faint);
            Hit(k,row.Name+". "+row.Caption+". "+row.Code,38,y,413,53);
        }
        void Answer(Graphics g,string value,string title,int x,int w) {
            string keyId="garage.answer-"+value;
            bool selected=heard==value;
            if(selected||keyId==hot)Round(g,selected?Fg:Active,x,480,w,41,7);
            Outline(g,selected?Fg:Edge,x,480,w,41,7);
            Label(g,title,selected?Bar:Fg,x,480,w,41,13.5f,true,true);
            Hit(keyId,"Ответ инженера: "+title,x,480,w,41);
        }
        void ResultDetail(Graphics g) {
            var row=results.Rows[diagnosticRow];
            Color grade=Grade(row.Level);
            string code=row.Code;
            float len=Math.Max(72,code.Length*9+26);
            Round(g,Color.FromArgb(light?26:33,grade),494,216,(int)len,29,5);
            Label(g,code,grade,494,216,len,29,13.6f,true,true);
            Label(g,row.Name,Faint,507+len,216,294,29,14,false);
            ParagraphTitle(g,row.Caption,492,259,429,62,21);
            int start=CaptionLong(g,row.Caption,427,21)?326:305;
            Paragraph(g,row.Advice,Fg,493,start,415,469-start,15);
            if(diagnosticRow==5&&row.Code!="—"){
                Answer(g,"ru","Русский",494,126);
                Answer(g,"en","Английский",631,142);
                Answer(g,"silent","Нет звука",784,128);
            }else if(row.Action!="")GarageKeycap(g,"fix",row.Button,row.Button,494,476,256,46,"");
        }
        static bool CaptionLong(Graphics g,string text,int width,float size) {
            using(var f=new Font("Segoe UI",size,FontStyle.Bold,GraphicsUnit.Pixel))return g.MeasureString(text,f).Width>width;
        }
        void ParagraphTitle(Graphics g,string text,int x,int y,int w,int h,float size) {
            using(var f=new Font("Segoe UI",size,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var b=new SolidBrush(Fg))g.DrawString(text,f,b,new RectangleF(x,y,w,h));
        }
        void PaintReport(Graphics g) {
            Fill(g,RadioInk.Banner,0,56,960,130);
            Telemetry(g);
            Stripes(g,48,84,3,12);
            Label(g,"Д И А Г Н О С Т И К А     /     F1 25",RadioInk.Muted,94,78,333,24,12.5f,true);
            string title=checking||results==null?"Проверяем игру":results.Caption;
            Label(g,title,Color.White,44,102,485,52,34,true);
            if(checking||results==null) {
                string detail=scanPercent<10?"Установка F1 25":scanPercent<22?"Выбранный язык и путь игры":
                    scanPercent<46?"Аудиобанки и резервная копия":"Файлы перевода и шрифта";
                Label(g,detail,Fg,46,252,830,58,26,true);
                Label(g,"Сверяем файлы на диске. Игра и настройки не меняются.",Faint,48,313,853,40,16,false);
                int lit=scanPercent*68/100;
                for(int i=0;i<68;i++){
                    int x=49+i*12;
                    if(i<lit)Stripes(g,x,389,1,14);else Fill(g,Edge,x+2,389,7,14);
                }
                Label(g,scanPercent+" %",Fg,49,415,314,48,21,true);
                GarageFooter(g,"","","Проверка выполняется на этом компьютере.");
            }else{
                for(int i=0;i<results.Rows.Count;i++)ResultLine(g,i);
                Fill(g,Edge,469,211,1,313);
                ResultDetail(g);
                string note=results.Problems>0?"Замечаний: "+results.Problems:"Файлы игры не менялись";
                GarageFooter(g,"Проверить всё","again",note);
            }
        }
    }
}
