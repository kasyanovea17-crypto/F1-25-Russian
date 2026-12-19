// Offline UI-only tests. This host never calls Run, ScanCare or an installer.
// It feeds synthetic results directly to the same WinForms routing code as the launcher.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class PitWindowTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Profile = "PROFILE game=1.27 records=56134 text=0.15.6 channel=stable";
    static string output, frames;
    static int checks, layouts, images;
    static Form host;
    static object ink;
    static IntPtr originalHandle;

    static void Need(bool ok, string label) {
        if (!ok) throw new InvalidOperationException(label);
        ++checks;
    }
    static FieldInfo Info(object obj, string name) {
        var field = obj.GetType().GetField(name, All);
        if (field == null) throw new MissingFieldException(obj.GetType().FullName, name);
        return field;
    }
    static object Read(object obj, string name) { return Info(obj, name).GetValue(obj); }
    static void Write(object obj, string name, object value) { Info(obj, name).SetValue(obj, value); }
    static object Call(object obj, string name, params object[] args) {
        var method = obj.GetType().GetMethod(name, All);
        if (method == null) throw new MissingMethodException(obj.GetType().FullName, name);
        return method.Invoke(obj, args);
    }
    static bool Open { get { return (bool)ink.GetType().GetProperty("PitOpen",All).GetValue(ink,null); } }
    static string Page { get { return (string)Read(host,"currentPage"); } }
    static bool Busy { get { return (bool)Read(host,"busy"); } }
    static bool Installed { get { return (bool)Read(host,"installed"); } }
    static Control Pit { get { return (Control)Read(ink,"pit"); } }
    static Button Primary { get { return (Button)Read(Pit,"primary"); } }
    static Button Back { get { return (Button)Read(Pit,"back"); } }
    static CheckBox Confirmed { get { return (CheckBox)Read(Pit,"confirmed"); } }
    static void OneWindow() {
        Need(Application.OpenForms.Count == 1 && host.Handle == originalHandle, "Second top-level window");
        Need((bool)Read(host,"testing"), "Must remain in offline mode");
    }
    static void CheckState(string page, bool active) {
        Application.DoEvents();
        OneWindow();
        Need(Page == page, "Expected " + page + ", got " + Page);
        Need(Open == active, "Pit state not synchronized: " + Page);
        if (active) {
            Need(Pit.Visible && Pit.FindForm() == host, "Invisible or detached pit panel");
            Need(!((Control)Read(host,"shade")).Visible, "Modal over pit screen");
        }
    }
    static void Render(string file) {
        using (var image = new Bitmap(host.ClientSize.Width,host.ClientSize.Height,PixelFormat.Format32bppArgb)) {
            host.DrawToBitmap(image,host.ClientRectangle);
            image.Save(file,ImageFormat.Png);
        }
        ++images;
    }
    static void Snap(string name) { Render(Path.Combine(output,name+".png")); }
    static void Time(double seconds) {
        if (Open) {
            Write(Pit,"previewTime",seconds);
            Pit.Invalidate();
        }
    }
    static void SizeAt(int scale) {
        host.ClientSize = new Size(960*scale/100,640*scale/100);
        Application.DoEvents();
        var root = (Control)ink;
        Need(root.ClientSize == host.ClientSize,"Launcher dimensions at "+scale);
        OneWindow();
    }
    static void Layouts(string label) {
        Time(1.15);
        foreach (int scale in new[]{100,125,150,175,200}) {
            SizeAt(scale);
            Control panel = Pit;
            var bounds = panel.RectangleToScreen(panel.ClientRectangle);
            var area = host.RectangleToScreen(host.ClientRectangle);
            Need(area.Contains(bounds) && bounds.Width == area.Width &&
                 bounds.Bottom == area.Bottom && bounds.Height >= area.Height*9/10,
                 "Panel overflow / incorrect size: " + label + " " + scale + " " + bounds);
            var targets = new List<Rectangle>();
            foreach (Control c in new Control[]{Confirmed,Back,Primary}) {
                if (!c.Visible) continue;
                var box = c.Parent.RectangleToScreen(c.Bounds);
                Need(bounds.Contains(box), c.Text+" clipped at "+scale);
                Need(box.Height >= 24*scale/100 && box.Width >= 48*scale/100, "Small target "+c.Text);
                foreach (var r in targets) Need(!r.IntersectsWith(box), "Overlap: "+label+" "+scale+" "+c.Text);
                targets.Add(box);
            }
            if (Page == "confirm") Need(targets.Count == 3, "Missing checkbox or actions");
            if (Page == "success") Need(Primary.Visible && Primary.Enabled, "No return from success");
            if (Page == "progress") Need(!Primary.Visible || !Primary.Enabled, "Action during progress");
            if (scale == 100 || ((label == "run" || label == "prep") && (scale == 125 || scale == 200)))
                Snap(label+(scale == 100 ? "" : "-"+scale));
            ++layouts;
        }
        SizeAt(100);
    }
    static object Begin(string action) {
        Need(!Busy && (bool)Read(host,"testing"),"Busy or non-test host");
        var work = Call(host,"BeginPit",action);
        Need(work != null,"Pit route unavailable for "+action);
        Write(host,"busy",true);
        Call(host,"RefreshControls");
        Call(host,"ShowPage","progress");
        CheckState("progress",true);
        return work;
    }
    static void Result(string action, int code, string log, string expectedGame = null) {
        Call(host,"ApplyResult",action,code,log,expectedGame,null);
        Application.DoEvents();
        Need(!Busy,"Busy lock not released");
    }
    static void Escape() {
        if (!(bool)Call(ink,"Shortcut",Keys.Escape))
            Call(host,"OnKeyDown",new KeyEventArgs(Keys.Escape));
        Application.DoEvents();
    }
    static void Approval(bool yes) {
        Confirmed.Checked = yes;
        Application.DoEvents();
        Need(((CheckBox)Read(host,"ready")).Checked == yes,"Checkbox state differs");
        Need(((Button)Read(host,"install")).Enabled == yes && Primary.Enabled == yes,"Commit gate differs");
    }
    static void Confirm() {
        Begin("prepare");
        Result("prepare",0,Profile);
        CheckState("confirm",true);
        Need(!Installed && (bool)Read(host,"prepared"),"Preparation is not installation");
    }
    static void CheckBusy() {
        Escape();
        CheckState("progress",true);
        var closing = new FormClosingEventArgs(CloseReason.UserClosing,false);
        Call(host,"OnFormClosing",closing);
        Need(closing.Cancel && Busy,"Closing must be blocked during work");
        int before = (int)Read(ink,"tab");
        Call(ink,"Shortcut",Keys.Control|Keys.Tab);
        Call(ink,"Shortcut",Keys.H);
        Need((int)Read(ink,"tab")==before && Open, "Background navigation intercepted key");
        Call(ink,"Activate","options");
        Call(ink,"Activate","menu");
        Call(ink,"Shortcut",Keys.Control|Keys.Oemcomma);
        Call(ink,"Shortcut",Keys.F10);
        CheckState("progress",true);
        Need(Busy && (string)Read(ink,"garagePage")=="","Settings interrupted busy operation");
    }
    static void CheckFlow() {
        SizeAt(100);
        Snap("home");
        var scan = Begin("scan");
        Write(scan,"Step",1);
        Time(.7); Snap("scan");
        Write(host,"busy",false);
        Call(host,"ShowPage","install");
        CheckState("install",false);
        var prepare = Begin("prepare");
        CheckBusy();
        foreach(int detail in new[]{0,1,2}) {
            Write(prepare,"Detail",detail);
            Time(.85);
            Snap("prepare-"+detail);
        }
        Result("prepare",0,Profile);
        CheckState("confirm",true);
        Need(!Confirmed.Checked && !Primary.Enabled,"Initial confirmation gate");
        Need(host.AcceptButton != Primary && !Primary.Focused,"Unsafe default action");
        Time(1.15);
        Snap("prep-unchecked");
        Approval(true);
        Layouts("prep");
        Approval(false);
        Escape(); CheckState("install",false);
        Call(host,"PrimaryAction");
        CheckState("confirm",true);
        Back.PerformClick(); CheckState("install",false);
        Need(!Installed && !Busy,"Cancel triggered installation");
        Call(host,"PrimaryAction");
        CheckState("confirm",true);
        Approval(true);
        var install = Begin("install");
        CheckBusy();
        Write(install,"Step",1);
        Layouts("run");
        Write(install,"Step",2);
        Layouts("backup");
        Result("install",0,Profile);
        CheckState("success",true);
        Need(Installed && (bool)Read(host,"prepared"),"Success without profile");
        Layouts("done");
        Primary.PerformClick(); CheckState("install",false);
        Call(ink,"PickTab",2);
        Need((int)Read(ink,"tab")==2,"Status tab");
        Snap("status");
        Call(ink,"PickTab",0);
        Snap("updates");
        Call(host,"PrimaryAction");
        CheckState("updates",false);
        Escape(); CheckState("install",false);
    }
    static void NegativeCases() {
        var path = (TextBox)Read(host,"path");
        path.Text = @"C:\F1RU-UI-Test-2";
        Need(!Installed && !(bool)Read(host,"prepared") && !((CheckBox)Read(host,"ready")).Checked,
             "Changing the folder retained prior consent");
        Confirm();
        Need(!Confirmed.Checked && !Primary.Enabled, "New path already authorized");
        Approval(true);
        Begin("install");
        Result("install",1,Profile+"\r\nОШИБКА: Тестовая ошибка установки.");
        CheckState("error",false);
        Need(!Installed && !(bool)Read(host,"prepared"),"Failed install reported as success");
        Snap("error");
        Escape();
        Begin("prepare");
        Result("prepare",1223,"");
        CheckState("error",false);
        Need(!Installed,"Cancelled request marked installed");
        Snap("cancelled");
        Escape();
        Begin("prepare");
        Result("prepare",0,Profile,path.Text+"-old");
        CheckState("install",false);
        Need(!Installed && !(bool)Read(host,"prepared"), "Stale path promoted to success");
    }
    static void MoreCases() {
        var voice=(ComboBox)Read(host,"voice");
        voice.SelectedIndex=1;
        Write(ink,"platform","EA app");
        Confirm();
        Need(Pit.AccessibleDescription.Contains("Japanese"),"Wrong language displayed");
        Time(1); Snap("ea-japanese");
        Approval(true);
        Back.PerformClick();
        Need(!((CheckBox)Read(host,"ready")).Checked,"Cancel retained prior consent");
        Call(host,"PrimaryAction");
        CheckState("confirm",true);
        Approval(true);
        var job=Begin("install");
        Write(job,"CopyWarning",true);
        Result("install",0,Profile);
        CheckState("success",true);
        Time(1);
        Snap("warning");
        Back.PerformClick();
        CheckState("log",false); Escape();
        voice.SelectedIndex=0;
        Write(ink,"platform","Steam / EA app");
        Confirm(); Time(1); Snap("both");
        Call(ink,"Shortcut",Keys.Control|Keys.Tab);
        CheckState("install",false);
        var panel=(Control)Read(ink,"radio");
        Need(panel.Visible&&!Pit.Visible&&panel.FindForm()==host,"Radio and pit overlap");
        Call(ink,"PickTab",0);
        Write(ink,"platform","Steam");
        // Exercise live timer delivery as well as deterministic renders.
        Write(ink,"paused",false);
        Write(Pit,"previewTime",-1d);
        Begin("prepare");
        var timer=(Timer)Read(Pit,"timer");
        Need(timer.Enabled,"Live animation clock did not start");
        SizeAt(200);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(watch.ElapsedMilliseconds<370) {
            Application.DoEvents();
            System.Threading.Thread.Sleep(10);
        }
        Need(watch.ElapsedMilliseconds<4000,"UI pump blocked");
        Need((float)Read(Pit,"previousAngle")>0,"No moving wheel in live mode");
        SizeAt(100);
        Result("prepare",0,Profile);
        Escape();
        Need(!timer.Enabled,"Clock remained active after leaving Pit");
        Write(ink,"paused",true);
        Begin("prepare");
        Time(1);
        Snap("reduced");
        Need((float)Read(Pit,"previousAngle")==0f,"Should respect reduced motion");
        Result("prepare",0,Profile);
        Escape();
        Write(ink,"paused",false);
        ((TextBox)Read(host,"path")).Text=@"D:\F1RU-UI-Test\SteamApps\common\F1 25";
        Write(ink,"platform","Steam");
        Confirm();
        Approval(true);
        Call(ink,"Activate","options");
        CheckState("settings",false);
        Need(!((CheckBox)Read(host,"ready")).Checked,"Opening settings retained consent");
        Escape();
        CheckState("install",false);
        Confirm();
        Approval(true);
        Begin("install");
        Result("install",0,Profile);
        CheckState("success",true);
        Call(ink,"Activate","options");
        CheckState("settings",false);
        Need(Installed && ((TextBox)Read(ink,"draftPath")).Visible,"Settings unavailable after installation");
        Escape();
        CheckState("install",false);
        Console.WriteLine("PIT_SETTINGS_PASS busy=blocked confirmation=reset success=settings escape=ok");
        Console.WriteLine("PIT_LIVE_PASS scale=200% idle_timer=off radio=ok languages=2 motion=ok");
    }
    static void Film() {
        if (frames == null) return;
        Directory.CreateDirectory(frames);
        SizeAt(100);
        object work = null;
        int start = 0;
        for (int i=0;i<200;i++) {
            switch(i) {
                case 0: work=Begin("prepare"); break;
                case 5: Write(work,"Detail",1); break;
                case 12: Write(work,"Detail",2); break;
                case 16:
                    Result("prepare",0,Profile);
                    CheckState("confirm",true);
                    Approval(false);
                    start=i; break;
                case 32: Approval(true); break;
                case 51: work=Begin("install"); Write(work,"Step",1); start=i; break;
                case 117: Write(work,"Step",2); break;
                case 138: Result("install",0,Profile); CheckState("success",true); start=i; break;
                case 164: Primary.PerformClick(); CheckState("install",false); Call(ink,"PickTab",2); break;
                case 182: Call(ink,"PickTab",0); break;
            }
            Time((i-start)/20.0);
            OneWindow();
            Render(Path.Combine(frames,i.ToString("D4")+".png"));
        }
        Console.WriteLine("PIT_FILM_PASS frames=200 fps=20 size=960x640 top_level=1");
    }
    [STAThread] static int Main(string[] args) {
        try {
            if (args.Length != 2 && args.Length != 3) return 2;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls=true;
            output = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(output);
            if (args.Length==3) frames = Path.GetFullPath(args[2]);
            var asm = Assembly.LoadFrom(Path.GetFullPath(args[0]));
            asm.GetType("SupportDiagnostics",true).GetMethod("InitializeForTests",All|BindingFlags.Static)
               .Invoke(null,new object[]{Path.GetDirectoryName(Path.GetFullPath(args[0])),Path.Combine(output,"diagnostic")});
            using (host=(Form)Activator.CreateInstance(asm.GetType("Launcher",true),All,null,new object[]{true},null)) {
                Need((bool)Read(host,"testing"),"Not a test host");
                Call(host,"OpenInk");
                ink=Read(host,"ink");
                host.Opacity=0;
                host.ShowInTaskbar=false;
                host.Show();
                originalHandle=host.Handle;
                Application.DoEvents();
                CheckFlow();
                NegativeCases();
                MoreCases();
                Film();
                host.Close();
            }
            Console.WriteLine("PIT_UI_PASS checks="+checks+" layouts="+layouts+" scales=5 images="+images+
                " top_level=1 error=ok cancel=ok stale=ok backend_calls=0 game_writes=0");
            return 0;
        } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
