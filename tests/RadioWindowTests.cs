// Offline WinForms integration tests against the compiled Launcher.exe.
// The optional last argument opens *only* the normal status view of an existing game.
// No method initiating an install/removal/download is called on that view.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

static class RadioWindowTests
{
    const BindingFlags All=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static Type voice;
    static Assembly app;
    static string output,home;
    static int checks,layouts;
    static void Need(bool b,string message){if(!b)throw new Exception(message);checks++;}
    static object Raw(object f,string name){return f.GetType().GetField(name,All).GetValue(f);}
    static Control Pane(Form f){
        if(f.GetType()==typeof(Form))return f.Controls[0];
        return (Control)Raw(Raw(f,"ink"),"radio");
    }
    static object Field(object f,string name){return Raw(f is Form?Pane((Form)f):f,name);}
    static object Prop(object f,string name){return f.GetType().GetProperty(name,All).GetValue(f,null);}
    static string Phase(Form f){return Prop(Field(f,"content"),"Phase").ToString();}
    static Button Btn(Form f,string id){return (Button)Field(f,id);}
    static object Invoke(object target,string name,params object[] args){
        return target.GetType().GetMethod(name,All).Invoke(target,args);
    }
    static void Call(object f,string method,params object[] args){Invoke(f is Form?Pane((Form)f):f,method,args);}
    static Form Example(string name)
    {
        var f=(Form)Activator.CreateInstance(app.GetType("Launcher",true),All,null,new object[]{true},null);
        Invoke(f,"PreviewRadio",name);
        Show(f);
        Need(Pane(f) is UserControl&&Pane(f).Visible,"not an embedded component");
        Need(Pane(f).FindForm()==f && Application.OpenForms.Count==1,"separate top-level engineer window");
        return f;
    }
    static void Show(Form f){
        f.ShowInTaskbar=false;f.Opacity=0;f.Show();Application.DoEvents();
    }
    static void Pump(int ms){
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<ms){Application.DoEvents();Thread.Sleep(5);}
    }
    static void Render(Form w,string label)
    {
        using(var shot=new Bitmap(w.ClientSize.Width,w.ClientSize.Height)){
            w.DrawToBitmap(shot,w.ClientRectangle);
            shot.Save(Path.Combine(output,label+".png"),ImageFormat.Png);
        }
    }
    static void CheckSteps(Form w,int scale){
        Type progress=Field(w,"content").GetType();
        using(var surface=new Bitmap(10,10))
        using(var graphics=Graphics.FromImage(surface))
        using(var font=new Font("Segoe UI",14.6f,FontStyle.Bold,GraphicsUnit.Pixel)){
            graphics.ScaleTransform(scale/100f,scale/100f);
            foreach(bool undo in new[]{false,true}){
                string[] labels=(string[])progress.GetField(undo?"RestoreSteps":"InstallSteps",All).GetValue(null);
                float[] widths=(float[])progress.GetMethod("StepWidths",All).Invoke(null,new object[]{graphics,undo});
                float used=0;
                for(int i=0;i<labels.Length;++i){
                    used+=widths[i];
                    Need(widths[i]-31>=graphics.MeasureString(labels[i],font).Width,"cropped step "+labels[i]);
                }
                Need(864-used>=18*(labels.Length-1),"step connectors too short");
            }
        }
    }
    static void CheckLayout(Form w,string name,int percent){
        Form host=w;
        host.ClientSize=new Size(960*percent/100,640*percent/100);
        Application.DoEvents();
        var panel=Pane(host);
        Need(panel.Left==0&&panel.Top==56*percent/100&&panel.Width==host.ClientSize.Width &&
            panel.Bottom==host.ClientSize.Height,name+" gap between header and panel or overflow");
        Need(Application.OpenForms.Count==1 && !host.MaximizeBox, "top-level window count or maximize");
        var buttons=new List<Button>();
        foreach(Control child in panel.Controls)
        {
            if(!child.Visible)continue;
            Need(panel.ClientRectangle.Contains(child.Bounds),name+" outside "+child.Text);
            var button=child as Button;
            if(button==null)continue;
            Need(button.Text.Length>0 && button.Height>=39*percent/100,name+" button target "+button.Text);
            foreach(Button previous in buttons)
                Need(!button.Bounds.IntersectsWith(previous.Bounds),name+" overlap "+previous.Text+" / "+button.Text);
            buttons.Add(button);
        }
        Need(buttons.Count>=3,name+" missing navigation");
        var body=(Control)Field(w,"content");
        if(body.Visible)
        {
            Need(!String.IsNullOrEmpty(body.AccessibleName) && body.AccessibleRole==AccessibleRole.ProgressBar,"accessible "+name);
            Need(body.Bottom<=498*percent/100+1,name+" body overflow");
        }
        layouts++;
    }
    static void Views(){
        foreach(string name in new[]{"downloading","verify","backup","install","installed","restore","restored",
              "supported","running","english","unsupported","cleanup","no-backup","diagnostics","info","legacy","consent","error","cancelled"})
        using(var f=Example(name)){
            foreach(int scale in new[]{100,125,150,175,200})
            {
                CheckLayout(f,name,scale);
                if(name=="downloading")CheckSteps(f,scale);
                if(scale==100 || (name=="downloading"&&(scale==125||scale==200)) || (scale==150&&name=="legacy"))
                    Render(f,name+(scale==100?"":"-"+scale));
            }
            if(name=="downloading"){
                Need(Btn(f,"apply").Enabled && Btn(f,"apply").Text=="Отменить загрузку","cancel transfer");
                Need(Btn(f,"diagnostics").Enabled,"journal unavailable");
                Btn(f,"diagnostics").PerformClick();
                Need(((TextBox)Field(f,"report")).Visible,"journal hidden");
                Need(((TextBox)Field(f,"report")).Text.Contains("42 %"),"incorrect journal percentage");
                Need(((TextBox)Field(f,"report")).Text.Contains("8,4 МБ/с"),"missing rate in the journal");
                Btn(f,"diagnostics").PerformClick();
                Btn(f,"info").PerformClick();
                Need(((TextBox)Field(f,"report")).Text.Contains("English"),"no language");
                Btn(f,"diagnostics").PerformClick();
                Need(((Control)Field(f,"content")).Visible,"back to wave");
                Btn(f,"apply").PerformClick();
                Need(Phase(f)=="Stopped" && !(bool)Field(f,"busy"),"cancel did not release");
            }
            if(name=="running"||name=="unsupported"||name=="no-backup")
                Need((int)Prop(Field(f,"content"),"Percent")<0 && !Btn(f,"apply").Visible,"premature success control");
            if(name=="installed")Need(Btn(f,"restore").Visible && Btn(f,"restore").Enabled && !Btn(f,"apply").Visible,"restore access");
            if(name=="running"||name=="unsupported")Need(!Btn(f,"apply").Visible && !Btn(f,"restore").Visible,"unavailable write action");
            if(name=="cleanup"||name=="legacy")Need(Btn(f,"apply").Enabled&&Btn(f,"restore").Enabled,"both actions");
            if(name=="error")Need(Btn(f,"apply").Text=="Повторить загрузку","retry action");
            f.Close();
        }
        using(var f=Example("supported")){
            // When opened at the system scale, the TextBox handle is created late.
            // Repeated layouts must not invalidate its original Font reference.
            var report=(TextBox)Field(f,"report");
            for(int i=0;i<6;i++){
                Call(f,"LayoutRadio");Call(f,"LayoutRadio");
                Need(report.Font.Height>0 && Object.ReferenceEquals(report.Font,Field(f,"journalFont")),"font disposed on layout");
                var toggle=Btn(f,i%2==0?"diagnostics":"info");
                toggle.PerformClick();
                Need(report.Visible && report.IsHandleCreated && report.Font.Height>0,"journal/help handle");
                Btn(f,"diagnostics").PerformClick();
                Need(!report.Visible,"report did not close");
            }
            f.Close();
        }
        foreach(string name in new[]{"cancel","remove","install"}){
            string question=name=="cancel"?"Отменить загрузку?":name=="install"?"Установить русского инженера?":"Вернуть английский голос?";
            string desc=name=="cancel"?"Незавершённая загрузка будет удалена. Озвучка в игре останется без изменений.":
                name=="install"?"Закройте F1 25. Сначала сохраним английскую озвучку, затем установим русскую. Если пакета нет в кэше, загрузим 162,9 МБ с GitHub Releases.":
                "Удалить русскую озвучку инженера и вернуть оригинальную английскую?\n\nПосле проверки обоих файлов лаунчер удалит свою рабочую копию и скачанный ZIP. Перевод текста, голос Макса и настройки сохранятся.";
            using(var f=Example("supported")){
                bool approved=false;
                Call(f,"Ask",question,desc,name=="cancel"?"Отменить загрузку":name=="install"?"Установить":"Вернуть оригинал",
                    (Action)delegate{approved=true;});
                Application.DoEvents();
                Need(Application.OpenForms.Count==1 && !((Control)Field(f,"content")).Visible,"confirmation must replace the body");
                Need(Btn(f,"decline").Visible && Btn(f,"approve").Visible && !Btn(f,"apply").Visible,"wrong inline actions");
                Need(!Btn(f,"approve").Focused,"non-destructive default");
                Render(f,"dialog-"+name);
                Btn(f,"decline").PerformClick();
                Need(!approved&&((Control)Field(f,"content")).Visible,"decline failed");
                f.Close();
            }
        }
        using(var host=Example("supported")){
            var ink=Raw(host,"ink");
            Control panel=Pane(host);
            for(int i=0;i<10;++i){
                Invoke(ink,"PickTab",i%2==0?2:0);Pump(10);
                Need(!panel.Visible,"radio not hidden on other tab");
                Invoke(ink,"PickTab",1);Pump(10);
                Need(panel==Pane(host)&&panel.Visible&&Application.OpenForms.Count==1,"duplicate tab or form");
                Need(Invoke(ink,"At",new Point(818,562))==null,"legacy footer still clickable");
                Need(Invoke(ink,"At",new Point(90,555))==null,"legacy status still clickable");
                Need(!((bool)Invoke(ink,"Shortcut",Keys.Enter)) && !((bool)Invoke(ink,"Shortcut",Keys.Space)),"parent steals keys");
            }
            Btn(host,"commands").PerformClick();Pump(30);
            Need(!(bool)Raw(host,"overlayOpen")&&!(bool)Raw(host,"busy")&&!panel.Visible&&
                 (string)Raw(ink,"garagePage")=="voice"&&!((Control)Raw(host,"shade")).Visible&&Application.OpenForms.Count==1,
                 "commands must replace the radio in the main window");
            Invoke(ink,"Activate","garage.radio");Pump(30);
            Need(!(bool)Raw(host,"overlayOpen")&&panel.Visible&&panel==Pane(host)&&Application.OpenForms.Count==1,"second entry point opened a window");
            Btn(host,"diagnostics").PerformClick();
            Invoke(ink,"Shortcut",Keys.Escape);
            Need(!((TextBox)Field(host,"report")).Visible && panel.Visible,"Escape from journal");
            Invoke(ink,"Shortcut",Keys.Escape);
            Need(!panel.Visible && (int)Raw(ink,"tab")==0,"Escape from voice tab");
            host.Close();
        }
        using(var f=Example("radio")){
            object p=Field(f,"content");
            int start=(int)Prop(p,"Percent");
            Pump(650);
            Need((int)Prop(p,"Percent")>start,"native timer did not advance");
            Call(f,"DemoAt",20.0);Need(Phase(f)=="Verify","verify");
            Call(f,"DemoAt",23.0);Need(Phase(f)=="Backup","backup");
            Call(f,"DemoAt",26.0);Need(Phase(f)=="Install","install");
            Call(f,"DemoAt",28.0);Need(Phase(f)=="Done","success");
            f.Close();
        }
        Console.WriteLine("NATIVE_VIEWS_PASS states=19 scales=5 layouts="+layouts+" journal=live timer=advancing inline_prompts=3 top_level=1 tab_switches=20");
    }

    // A deterministic, zero-filled source exercises the real size-limited stream copier.
    // It is never passed to the ZIP reader or an installer.
    sealed class Sample : Stream
    {
        readonly long length;
        long pos,next;
        public Sample(long size){length=size;next=size/4;}
        public override int Read(byte[] buffer,int offset,int count){
            if(pos>=length)return 0;
            int n=(int)Math.Min(length-pos,count);
            pos+=n;
            if(pos>=next){Thread.Sleep(120);next+=length/4;}
            return n;
        }
        public override bool CanRead{get{return true;}}
        public override bool CanWrite{get{return false;}}
        public override bool CanSeek{get{return false;}}
        public override long Length{get{return length;}}
        public override long Position{get{return pos;}set{throw new NotSupportedException();}}
        public override void Flush(){}
        public override long Seek(long offset,SeekOrigin origin){throw new NotSupportedException();}
        public override void SetLength(long value){throw new NotSupportedException();}
        public override void Write(byte[] b,int start,int n){throw new NotSupportedException();}
    }
    delegate void Copy(Stream a,Stream b,Action<string,long> progress,CancellationToken token);
    static void StreamTest()
    {
        var copy=(Copy)app.GetType("EngineerDownload",true).GetMethod("CopyBounded",All).CreateDelegate(typeof(Copy));
        long size=(long)app.GetType("EngineerBanks",true).GetField("PackBytes",All).GetRawConstantValue();
        using(var w=Example("downloading"))
        {
            object ui=Field(w,"content");
            var cts=(CancellationTokenSource)Field(w,"transfer");
            Call(w,"UpdateProgress",cts,"download",0L,0.0);
            var clock=Stopwatch.StartNew();
            int last=0,samples=0;
            using(var stream=new Sample(size)) copy(stream,Stream.Null,delegate(string stage,long bytes){
                Call(w,"UpdateProgress",cts,stage,bytes,clock.Elapsed.TotalSeconds);
                int value=(int)Prop(ui,"Percent");
                Need(value>=last&&value==bytes*100/size,"incorrect sampled progress");
                last=value;samples++;Application.DoEvents();
            },cts.Token);
            Need(samples>=4&&last==100,"actual byte stream never completed");
            bool interrupted=false,shortRead=false;
            using(var stop=new CancellationTokenSource()){
                try {using(var input=new Sample(size))copy(input,Stream.Null,delegate{stop.Cancel();},stop.Token);}
                catch(OperationCanceledException){interrupted=true;}
            }
            try {using(var input=new MemoryStream(new byte[15]))copy(input,Stream.Null,delegate{},CancellationToken.None);}
            catch(InvalidDataException){shortRead=true;}
            Need(interrupted&&shortRead,"transfer error not propagated");
            Console.WriteLine("STREAM_PASS bytes="+size+" progress=100 cancellation=ok truncated=blocked network=0 game_writes=0");
            w.Close();
        }
    }
    static string Hash(string path){
        using(var data=File.OpenRead(path))
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data));
    }
    static void ReadStatus(string root){
        string dir=Path.Combine(root,@"audio\2025\speech");
        string a=Path.Combine(dir,"en_engineer1.nfs"),b=Path.Combine(dir,"en_engineer1_startup.nfs");
        string sumA=Hash(a),sumB=Hash(b);
        var diag=app.GetType("SupportDiagnostics",true);
        diag.GetMethod("InitializeForTests",All).Invoke(null,new object[]{home,Path.Combine(output,"diagnostic")});
        using(var w=new Form{ClientSize=new Size(960,584),FormBorderStyle=FormBorderStyle.None}){
            var live=(Control)Activator.CreateInstance(voice,new object[]{home,root});
            w.Controls.Add(live);
            Show(w);
            var clock=Stopwatch.StartNew();
            while((bool)Field(w,"busy") && clock.Elapsed.TotalSeconds<30)Pump(10);
            Need(!(bool)Field(w,"busy"),"status timeout");
            Need((bool)Field(Field(w,"state"),"Original"),"English pair not confirmed");
            Need(Phase(w)=="Ready"||Phase(w)=="Locked","unexpected status "+Phase(w));
            Render(w,"local-status");
            Btn(w,"diagnostics").PerformClick();
            Need(((TextBox)Field(w,"report")).Text.Contains("Код: 0"),"status journal");
            Render(w,"local-log");
            Btn(w,"diagnostics").PerformClick();
            w.Close();
        }
        Need(Hash(a)==sumA&&Hash(b)==sumB,"engineer hashes changed");
        Console.WriteLine("READ_ONLY_PASS original=en banks=2 sha256_before_after=equal installed=false");
    }
    [STAThread]static int Main(string[] args){
        try {
            if(args.Length!=2&&args.Length!=3)return 2;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            home=Path.GetDirectoryName(Path.GetFullPath(args[0]));
            output=Path.GetFullPath(args[1]);
            Directory.CreateDirectory(output);
            app=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            voice=app.GetType("EngineerVoicePanel",true);
            Views();
            StreamTest();
            if(args.Length==3)ReadStatus(Path.GetFullPath(args[2]));
            Console.WriteLine("RADIO_TESTS_PASS checks="+checks);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
