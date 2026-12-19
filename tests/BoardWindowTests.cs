// Real WinForms form, but always in its offline test configuration. Only navigate;
// never press the installer, repair, font chooser, online or external link buttons.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class BoardWindowTests {
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static Form form;
    static Control ink;
    static IntPtr initialHandle;
    static int checks, layouts, images;
    static string folder;
    static readonly Size BaseSize = new Size(960, 640);

    static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidOperationException(reason);
        ++checks;
    }
    static FieldInfo Field(object o, string name) {
        var f = o.GetType().GetField(name, Members);
        if (f == null) throw new MissingFieldException(o.GetType().FullName, name);
        return f;
    }
    static object Read(object o, string name) { return Field(o, name).GetValue(o); }
    static object Call(object o, string name, params object[] args) {
        var m = o.GetType().GetMethod(name, Members);
        if (m == null) throw new MissingMethodException(o.GetType().FullName, name);
        return m.Invoke(o, args);
    }
    static void WaitForMotion() {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 550) {
            Application.DoEvents();
            System.Threading.Thread.Sleep(8);
        }
        Application.DoEvents();
    }
    static string Page { get { return (string)Read(ink, "boardPage") ?? ""; } }
    static void SameWindow(string page) {
        Require((bool)Read(form, "testing") && !(bool)Read(form, "busy"), "Unexpected non-test or busy form");
        Require(form.Handle == initialHandle && Application.OpenForms.Count == 1, "Unexpected top-level window");
        Require(ink.Visible && ink.Enabled && ink.FindForm() == form, "Board is not hosted by Ink");
        Require(!(bool)Read(form, "overlayOpen") && !((Control)Read(form,"shade")).Visible, "Modal over board");
        Require(Page == page, "Expected board '" + page + "', got '" + Page + "'");
        foreach (Control child in ink.Controls) Require(!child.Visible, "Child covers board: " + child.GetType().Name);
    }
    static void Paint(string snapshot) {
        using (var bmp = new Bitmap(form.ClientSize.Width, form.ClientSize.Height, PixelFormat.Format32bppArgb)) {
            form.DrawToBitmap(bmp, form.ClientRectangle);
            if (snapshot != null) {
                Require(bmp.Size == BaseSize, "Not a 960x640 snapshot");
                bmp.Save(Path.Combine(folder, snapshot + ".png"), ImageFormat.Png);
                ++images;
            }
        }
    }
    static Point Center(RectangleF rect) {
        float scale = Math.Min(ink.Width / 960f, ink.Height / 640f);
        return Point.Round(new PointF((ink.Width - 960 * scale) / 2 + (rect.Left + rect.Width / 2) * scale,
                                      (ink.Height - 640 * scale) / 2 + (rect.Top + rect.Height / 2) * scale));
    }
    static Dictionary<string,RectangleF> Targets() {
        var boxes = new Dictionary<string,RectangleF>();
        foreach (object h in (IEnumerable)Read(ink,"hits")) {
            string id = (string)Read(h, "Id");
            var r = (RectangleF)Read(h, "Box");
            Require(!String.IsNullOrWhiteSpace(id) && !boxes.ContainsKey(id), "Duplicate target: " + id);
            Require(!String.IsNullOrWhiteSpace((string)Read(h, "Name")), "Empty label: " + id);
            Require(r.Width > 0 && r.Height > 0 && new RectangleF(0,0,960,640).Contains(r), "Clipped: " + id + " " + r);
            foreach (var previous in boxes) {
                Require(!previous.Value.IntersectsWith(r), "Hit overlap: " + previous.Key + " " + previous.Value + " / " + id + " " + r);
            }
            var at = Call(ink, "At", Center(r));
            Require(at != null && (string)Read(at, "Id") == id, "Wrong mapped target: " + id + " at " + ink.ClientSize);
            boxes.Add(id, r);
        }
        return boxes;
    }
    static void Layouts(string page, string snapshot, params string[] required) {
        WaitForMotion();
        foreach (int percent in new[] {100, 125, 150, 175, 200}) {
            form.ClientSize = new Size(960 * percent / 100, 640 * percent / 100);
            Application.DoEvents();
            SameWindow(page);
            Require(ink.Size == form.ClientSize, "Ink size differs from host");
            Paint(percent == 100 ? snapshot : null);
            var boxes = Targets();
            foreach (string id in required) Require(boxes.ContainsKey("board." + id), "Missing " + page + " target: board." + id);
            foreach (string id in new[] {"run","ru","orig","browse","path","names","updates","state","care"})
                Require(!boxes.ContainsKey(id), "Stale underlying target: " + id);
            ++layouts;
        }
        form.ClientSize = BaseSize;
        Application.DoEvents();
        Paint(null);
    }
    static void Click(string id) {
        Paint(null);
        var boxes = Targets();
        Require(boxes.ContainsKey(id), "Cannot click " + id + " on " + Page);
        Point pt = Center(boxes[id]);
        var e = new MouseEventArgs(MouseButtons.Left, 1, pt.X, pt.Y, 0);
        Call(ink, "OnMouseMove", e);
        Call(ink, "OnMouseDown", e);
        Call(ink, "OnMouseUp", e);
        Application.DoEvents();
    }
    static void Key(Keys key) {
        Require((bool)Call(ink, "Shortcut", key), "Unhandled " + key + " on " + Page);
        Application.DoEvents();
    }
    static void Keyboard(string id) {
        Paint(null);
        var boxes = Targets();
        var seen = new HashSet<string>();
        for (int i = 0; i < boxes.Count; ++i) {
            Key(Keys.Tab);
            string key = (string)Read(ink, "key");
            Require(boxes.ContainsKey(key) && seen.Add(key), "Invalid Tab cycle: " + key);
            if (key != id) continue;
            Key(Keys.Enter);
            return;
        }
        throw new InvalidOperationException("Tab cannot reach " + id);
    }
    static void TestStates(){
        Field(ink,"paused").SetValue(ink,true);
        Call(ink,"Activate","status");
        SameWindow("care");
        var path=(TextBox)Read(form,"path");
        string old=path.Text;
        var check=(CheckBox)Read(form,"autoProfiles");
        Click("board.auto");Require(check.Checked,"Auto-profile switch did not turn on");
        Click("board.auto");Require(!check.Checked,"Auto-profile switch did not turn off");
        var evidence=new Dictionary<string,object>{{"archive","localized"},{"russianFont","match"},
            {"russianFontSmall","match"},{"languageEnglishSlot","russian"},{"languageJapaneseSlot","russian"},{"profile","1.27"}};
        Type snapshot=Field(form,"careSnapshot").FieldType;
        Field(form,"careGame").SetValue(form,old);
        ((TextBox)Read(form,"careSummary")).Text="Сравнение тестовой папки";
        foreach(int changed in new[]{0,2}){
            Field(form,"careSnapshot").SetValue(form,Activator.CreateInstance(snapshot,Members,null,new object[]{evidence,changed,0},null));
            Paint(changed==0?"verified":"changed");
            Require(Targets().ContainsKey("board.details"),"Missing comparison details");
        }
        Click("board.details");
        Require(((TextBox)Read(form,"logBox")).Text=="Сравнение тестовой папки","Comparison details do not match");
        Call(form,"ShowPage","install");SameWindow("care");
        path.Text=old+"-B";
        Paint(null);Require(!Targets().ContainsKey("board.details"),"Stale scan reused for another folder");
        path.Text=old;
        Field(ink,"boardChecking").SetValue(ink,true);
        Field(form,"busy").SetValue(form,true);
        Call(form,"RefreshControls");
        Call(form,"ShowPage","progress");
        Paint(null);
        Require(!(bool)Read(form,"overlayOpen"),"Old progress window over the board");
        foreach(string target in Targets().Keys)Require(target=="min","Actionable controls during comparison: "+target);
        Field(form,"busy").SetValue(form,false);
        Call(form,"ShowPage","care");
        SameWindow("care");
        Field(form,"previewPending").SetValue(form,true);
        Call(form,"ShowPage","care");Paint(null);
        var blocked=Targets();
        Require(!blocked.ContainsKey("board.repair")&&!blocked.ContainsKey("board.fonts"),"Pending recovery not respected");
        Field(form,"previewPending").SetValue(form,false);
        Call(ink,"Activate","menu");
        foreach(var n in new[]{"settings","voice","log","updates","restore","help"}){
            Click("board."+n);
            bool embedded=n=="voice"||n=="settings";
            Require((bool)Read(form,"overlayOpen")!=embedded&&(string)Read(form,"currentPage")==n&&
                ((Control)Read(form,"shade")).Visible!=embedded,"Menu routed to wrong page: "+n);
            if(embedded)Require((string)Read(ink,"garagePage")==n&&(string)Read(ink,"boardPage")=="",
                "Legacy overlay visible over "+n);
            Call(form,"ShowPage","install");SameWindow("menu");
        }
        Click("board.about");Key(Keys.Escape);SameWindow("menu");
        Key(Keys.Escape);SameWindow("");
        Field(ink,"paused").SetValue(ink,false);
        Call(ink,"Activate","status");
        Field(ink,"boardPreview").SetValue(ink,.45f);Paint(null);
        foreach(var target in Targets().Keys)Require(target!="run"&&!target.StartsWith("board."),"Click-through during animation");
        Field(ink,"boardPreview").SetValue(ink,1f);
        Click("board.close");SameWindow("");
        Field(ink,"boardPreview").SetValue(ink,null);
    }
    static void TestNavigation() {
        form.ClientSize = BaseSize;
        Field(ink,"paused").SetValue(ink, false);
        Application.DoEvents();
        SameWindow("");
        Click("status");
        Layouts("care", "status", "close","fonts","log","compare","repair","auto","profiles","text");
        Click("board.log");
        WaitForMotion();
        Require((string)Read(form, "currentPage") == "log" && (bool)Read(form,"overlayOpen"), "Journal not opened");
        Call(form, "ShowPage", "install");
        WaitForMotion();
        if (Page != "") { Click("board.close"); WaitForMotion(); }
        SameWindow("");
        Click("menu");
        Layouts("menu", "menu", "close", "light", "care", "about");
        Click("board.about");
        Layouts("about", "about", "close", "back");
        Click("board.back");
        WaitForMotion();
        SameWindow("menu");
        Click("board.light");
        WaitForMotion();
        SameWindow("menu");
        Require((bool)Read(ink, "light"), "Light palette not engaged");
        Paint("menu-light");
        Click("board.light");
        WaitForMotion();
        Require(!(bool)Read(ink, "light"), "Dark palette not restored");
        Keyboard("board.care");
        WaitForMotion();
        SameWindow("care");
        Key(Keys.Escape);
        WaitForMotion();
        SameWindow("");
        Call(ink,"Activate","menu");
        WaitForMotion();
        SameWindow("menu");
        Click("board.close");
        WaitForMotion();
        SameWindow("");
        Paint(null);
        foreach (string id in Targets().Keys) Require(!id.StartsWith("board."), "Leaked target: " + id);
        Field(ink,"paused").SetValue(ink, true);
        Call(ink, "Activate", "status");
        WaitForMotion();
        SameWindow("care");
        Click("board.close");
        WaitForMotion();
        SameWindow("");
    }
    // A gear click is a mouse event on the rendered title bar. Never replace it
    // with ShowPage("settings"): that would also pass on the broken r9 route.
    static void CheckEditor() {
        var editor=Read(ink,"draftPath") as TextBox;
        Require((string)Read(ink,"garagePage")=="settings"&&(string)Read(form,"currentPage")=="settings",
            "Settings page is not active");
        Require(Page==""&&!(bool)Read(form,"overlayOpen")&&!((Control)Read(form,"shade")).Visible,"Settings overlay");
        Require(editor!=null&&editor.Visible&&editor.Enabled&&editor.Parent==ink,"No editable folder");
        Require(Application.OpenForms.Count==1&&form.Handle==initialHandle,"Extra form");
        Paint(null);
        var boxes=Targets();
        Require(boxes.ContainsKey("garage.save")&&boxes.ContainsKey("garage.folder")&&!boxes.ContainsKey("run")&&
            !boxes.ContainsKey("board.settings")&&!boxes.ContainsKey("board.close"),"Hidden targets in editor");
    }
    static void GearTest(string expected) {
        Require(expected=="menu"||expected=="settings","Unknown gear expectation");
        form.ClientSize=BaseSize;
        Field(ink,"paused").SetValue(ink,false);
        Field(ink,"light").SetValue(ink,true);
        ((TextBox)Read(form,"path")).Text=@"C:\Program Files (x86)\Steam\steamapps\common\F1 25";
        Application.DoEvents();WaitForMotion();
        SameWindow("");Paint("home");
        var targets=Targets();
        Require(targets.ContainsKey("options")&&targets["options"].Contains(846,28),"Wrong gear location");
        Click("options");WaitForMotion();Paint("after-gear");
        string page=(string)Read(ink,"garagePage");
        string landed=page!=""?page:Page;
        Require(landed==expected,"Gear expected "+expected+", got "+landed);
        if(expected=="settings"){
            CheckEditor();
            Require(targets.ContainsKey("menu"),"The menu has no separate button");
            Key(Keys.Escape);WaitForMotion();SameWindow("");
            Click("menu");WaitForMotion();
        }
        SameWindow("menu");Paint("menu");
        Click("board.settings");WaitForMotion();CheckEditor();
        Click("garage.back");WaitForMotion();SameWindow("menu");
        Click("board.close");WaitForMotion();SameWindow("");
        Key(Keys.Control|Keys.Oemcomma);CheckEditor();
        Key(Keys.Escape);WaitForMotion();SameWindow("");
        Console.WriteLine("GEAR_PASS click="+landed+" menu_item=settings ctrl_comma=settings escape=ok forms=1");
    }
    [STAThread] static int Main(string[] args) {
        try {
            if (args.Length != 2 && args.Length != 3) return 2;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true;
            string path = Path.GetFullPath(args[0]);
            folder = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(folder);
            Assembly assembly = Assembly.LoadFrom(path);
            assembly.GetType("SupportDiagnostics", true).GetMethod("InitializeForTests", Members | BindingFlags.Static)
                    .Invoke(null, new object[] {Path.GetDirectoryName(path), Path.Combine(folder, "diagnostic")});
            using (form = (Form)Activator.CreateInstance(assembly.GetType("Launcher", true), Members, null, new object[] {true}, null)) {
                Require((bool)Read(form,"testing"), "Expected offline test host");
                Call(form,"OpenInk");
                ink = (Control)Read(form,"ink");
                form.Opacity = 0;
                form.ShowInTaskbar = false;
                form.Show();
                initialHandle = form.Handle;
                if(args.Length==3)GearTest(args[2]);else{TestNavigation();TestStates();}
                form.Close();
            }
            if(args.Length==3)return 0;
            Console.WriteLine("BOARD_UI_PASS checks=" + checks + " layouts=" + layouts + " scales=5 images=" + images +
                              " top_level=1 keyboard=ok mouse=ok game_writes=0");
            return 0;
        } catch (Exception e) {
            Console.Error.WriteLine(e);
            return 1;
        }
    }
}
