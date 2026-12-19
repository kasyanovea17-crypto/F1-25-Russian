// Offline test host. Compile with the package's exact .cs list, /main:GarageTests.
// Only private test directories are used for files. No user installation is edited.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

internal static class GarageTests {
    internal static int Count;
    internal static void Need(bool condition,string step) {
        if(!condition)throw new InvalidOperationException(step);
        Count++;
    }
    internal static GarageFacts GoodFacts() {
        var t=new Dictionary<string,object>{{"archive","localized"},{"russianFont","match"},{"russianFontSmall","match"},
            {"languageEnglishSlot","russian"},{"languageJapaneseSlot","russian"},{"profile","1.27"}};
        return new GarageFacts{Client="Steam",Configured="english",Mounted="english",Valid=true,
            AvailableBanks=3,SteamMatched=true,SameRunning=true,Text=new SupportDiagnostics.CareSnapshot(t,0,0),
            Banks=new EngineerBankStatus{PairName="Русский инженер · 7 218 реплик",PairId="ru21",Installed=true,BackupVerified=true}};
    }
    static void Rules() {
        var f=GoodFacts();
        var r=GarageChecks.Evaluate(f,"");
        Need(r.Rows.Count==6&&r.Focus==5&&r.Problems==0&&r.Rows[5].Code=="AIR-00","No automatic live claim");
        Need(GarageChecks.Evaluate(f,"ru").Rows[5].Code=="AIR-OK","Russian");
        Need(GarageChecks.Evaluate(f,"en").Rows[5].Code=="AIR-01","English");
        Need(GarageChecks.Evaluate(f,"silent").Rows[5].Code=="AIR-02","Silent");
        var cases=new Dictionary<string,Action<GarageFacts>>{
            {"DIR-01",a=>a.Valid=false},{"DIR-02",a=>a.DifferentFolder=true},{"DIR-03",a=>a.ManifestError=true},
            {"DIR-04",a=>{a.FoundOther=true;a.SameRunning=false;}},{"DIR-05",a=>a.ScanChanged=true},
            {"RUN-00",a=>a.SameRunning=false},{"RUN-02",a=>a.OtherRunning=true},{"RUN-03",a=>a.ProcessUnknown=true},
            {"RUN-04",a=>a.NewerAudio=true},{"LAN-01",a=>a.Configured="japanese"},{"LAN-02",a=>a.Mounted="german"},
            {"LAN-03",a=>a.Desired="japanese"},{"LAN-04",a=>a.SteamMatched=false},{"AUD-01",a=>a.AvailableBanks=2},
            {"AUD-02",a=>a.Banks=new EngineerBankStatus()},{"AUD-03",a=>a.Banks=new EngineerBankStatus{Original=true}},
            {"AUD-04",a=>a.Banks=new EngineerBankStatus{PairId="1596"}},
            {"AUD-05",a=>a.Banks.PendingChange=true},{"AUD-06",a=>a.AudioProblem="access"},
            {"AUD-07",a=>a.Banks.JournalInvalid=true},{"AUD-08",a=>a.Banks.NeedsOriginal=true},
            {"TXT-01",a=>a.Pending=true},{"TXT-02",a=>a.Text=null},{"SCAN-01",a=>a.ScanProblem="read"}
        };
        foreach(var c in cases){
            f=GoodFacts();c.Value(f);r=GarageChecks.Evaluate(f,"");
            Need(r.Rows.Exists(row=>row.Code==c.Key&&row.Advice.Length>8),c.Key);
            Need(r.Log(f).Contains(c.Key)&&r.Rows.Count==6,"Log "+c.Key);
        }
        f=GoodFacts();f.OtherRunning=true;f.Mounted="german";f.AvailableBanks=1;
        r=GarageChecks.Evaluate(f,"en");
        Need(r.Rows[r.Focus].Code=="RUN-02"&&r.Problems==4&&r.Rows[5].Advice.Contains("RUN-02"),"Priority");
        f=GoodFacts();f.Banks.PairId="en-alt";f.Banks.Installed=false;
        Need(GarageChecks.Evaluate(f,"").Rows[3].Code=="AUD-03","Legacy English");
        f=GoodFacts();f.Desired=f.Configured=f.Mounted="japanese";
        r=GarageChecks.Evaluate(f,"");
        Need(r.Rows[2].Action=="voice"&&r.Rows[2].Advice.Contains("English"),"Fix both language selections");
        f.Configured="english";
        Need(GarageChecks.Evaluate(f,"").Rows[2].Action=="voice","Select English while client updates");
        f=GoodFacts();f.SameRunning=false;
        f.ObserveOther(@"D:\Games\F1 25");f.ObserveOther(@"d:\games\F1 25\");
        Need(GarageChecks.Evaluate(f,"").Rows[1].Action=="offer-live","Only one other installation");
        Need(!GarageChecks.Evaluate(f,"").Log(f).ToLowerInvariant().Contains(@"d:\games"),"Private path in journal");
        f.ProcessUnknown=true;
        Need(GarageChecks.Evaluate(f,"").Rows[1].Action=="settings","Unknown active copy suppresses suggestion");
        f.ProcessUnknown=false;f.ObserveOther(@"E:\Games\F1 25");
        Need(f.MultipleRunningFolders&&f.LiveCandidate==""&&GarageChecks.Evaluate(f,"").Rows[1].Action=="settings",
             "Several game folders require manual selection");
        for(int i=0;i<3;i++){
            var wav=GarageFeedback.Wave(i);
            Need(wav.Length>4000&&BitConverter.ToInt32(wav,4)==wav.Length-8&&BitConverter.ToInt32(wav,24)==48000&&
                BitConverter.ToInt32(wav,40)==wav.Length-44,"Sound "+i);
            int peak=0;
            for(int j=44;j<wav.Length;j+=2)peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(wav,j)));
            Need(peak>420&&peak<10000&&BitConverter.ToInt16(wav,44)==0,"Range "+i);
        }
    }
    static string Snapshot(string dir) {
        var lines=new List<string>();
        foreach(string path in Directory.GetFiles(dir,"*",SearchOption.AllDirectories)){
            using(var s=File.OpenRead(path))using(var sha=SHA256.Create())
                lines.Add(path+":"+File.GetLastWriteTimeUtc(path).Ticks+":"+BitConverter.ToString(sha.ComputeHash(s)));
        }
        lines.Sort(StringComparer.Ordinal);return String.Join("\r\n",lines.ToArray());
    }
    internal static string Manifest(string install,string desired,string mounted) {
        return "// Test only, no actual Steam install\r\n\"AppState\" { \"appid\" \"3059520\" \"installdir\" \""+install+
            "\" \"buildid\" \"25700123\" \"Fake\" { \"language\" \"german\" } \"MountedConfig\" { \"language\" \""+
            mounted+"\" } \"UserConfig\" { \"language\" \""+desired+"\" } }";
    }
    static void Settings(string root,string game) {
        string dir=Path.Combine(root,"prefs");
        string path=Path.Combine(dir,"game-folder.txt"),voice=Path.Combine(dir,"voice-language.txt"),
            names=Path.Combine(dir,"text-variant.txt");
        GaragePreferences.Save(dir,game,null,null);
        Need(File.ReadAllText(path)==game&&!File.Exists(voice)&&!File.Exists(names),"Folder only");
        for(int i=0;i<2;i++){
            if(i!=0)GaragePreferences.Save(dir,game,"english",TranslationVariants.OriginalNames);
            var before=Snapshot(dir);
            bool blocked=false;
            using(var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                try{GaragePreferences.Save(dir,game+"-new","japanese",TranslationVariants.Russian);}
                catch(IOException){blocked=true;}
            }
            Need(blocked,"Blocked last setting");
            Need(File.ReadAllText(path)==game,"Folder kept on failure");
            Need(before==Snapshot(dir),"Preferences restored after blocked save "+i);
        }
        string other=game+"-次";
        GaragePreferences.Save(dir,other,"japanese",TranslationVariants.Russian);
        Need(TranslationVariants.Load(names)==TranslationVariants.Russian&&File.ReadAllText(voice)=="japanese"&&
             File.ReadAllText(path)==other&&Directory.GetFiles(dir).Length==3,"Successful settings change");
        var snap=Snapshot(dir);
        GaragePreferences.Save(dir,other,"japanese",TranslationVariants.Russian);
        Need(snap==Snapshot(dir),"No unnecessary writes");
        Console.WriteLine("GARAGE_PREFS_PASS locked_last_file=2 restored=2 encoding=ok no_op=ok");
    }
    static void Integration(string home,string root,string game,string stock,string zip) {
        string acf=Path.Combine(root,@"steamapps\appmanifest_3059520.acf");
        var banks=new[]{"en_engineer1_startup.nfs","en_engineer1.nfs"};
        string live=Path.Combine(game,@"audio\2025\speech");
        string inv=Path.Combine(root,"inv");
        Directory.CreateDirectory(live);
        string acfOk=Manifest("F1 25","english","english");
        File.WriteAllText(acf,acfOk);
        int total=0;
        Func<GarageFacts> collect=delegate {
            int before=0;string fingerprint=Snapshot(game);
            var x=GarageChecks.Collect(home,game,"english",false,inv,delegate{return false;},CancellationToken.None,
                delegate(int n){if(n<before||n>100)throw new Exception("Invalid progress");before=n;});
            Need(fingerprint==Snapshot(game)&&before==100&&x.ScanProblem==""&&x.Text!=null,"read-only scan "+x.Details);
            total++;return x;
        };
        var f=collect();
        Need(f.SteamMatched&&f.Configured=="english"&&f.Mounted=="english"&&f.Build=="25700123","metadata");
        Need(GarageChecks.Evaluate(f,"").Rows[3].Code=="AUD-01","no banks");
        File.WriteAllText(acf,Manifest("F1 25","english","japanese"));
        f=collect();Need(GarageChecks.Evaluate(f,"").Rows[2].Code=="LAN-02","mounted language");
        File.WriteAllText(acf,Manifest("F1 25","german","english"));
        f=collect();Need(GarageChecks.Evaluate(f,"").Rows[2].Code=="LAN-01","wrong user language");
        File.WriteAllText(acf,Manifest("Different","english","english"));
        f=collect();Need(f.DifferentFolder&&!f.SteamMatched&&f.Configured=="","manifest location");
        Need(f.SteamCandidate==""&&GarageChecks.Evaluate(f,"").Rows[0].Action=="settings","Missing Steam folder");
        string found=Path.Combine(root,@"steamapps\common\Different");
        Directory.CreateDirectory(found);
        File.WriteAllText(Path.Combine(found,"game.dat"),"fixture");
        File.WriteAllText(Path.Combine(found,"F1_25.exe"),"fixture");
        f=collect();
        Need(f.SteamCandidate==found&&GarageChecks.Evaluate(f,"").Rows[0].Action=="offer-steam","Steam offers verified folder");
        f.SameRunning=true;
        Need(f.SteamCandidate==""&&GarageChecks.Evaluate(f,"").Rows[0].Action=="settings","Live contradiction overrides metadata");
        foreach(string bad in new[]{acfOk.Replace("3059520","101"),acfOk.Replace("3059520","3059520\" \"appid\" \"3059520"),
          acfOk.Replace("\"UserConfig\"","\"MountedConfig\""),acfOk.Replace("\"F1 25\"","\"..\""),acfOk.Substring(0,30),new string(' ',1048577)}){
            File.WriteAllText(acf,bad);f=new GarageFacts();GarageChecks.Client(game,f);
            Need(f.ManifestError&&!f.SteamMatched&&f.Configured=="","invalid ACF");
        }
        File.WriteAllText(acf,acfOk);
        string ea=Path.Combine(root,"EA","F1 25");
        Directory.CreateDirectory(Path.Combine(ea,"_Installer"));
        foreach(string name in new[]{"F1_25.exe","game.dat"})File.Copy(Path.Combine(game,name),Path.Combine(ea,name));
        f=new GarageFacts();GarageChecks.Client(ea,f);
        Need(f.Client=="EA app"&&f.Configured==""&&GarageChecks.Evaluate(f,"").Rows[2].Code=="LAN-04","EA app is unknown");
        using(var cancel=new CancellationTokenSource()){
            bool canceled=false;
            try{
                GarageChecks.Collect(home,game,"english",false,inv,null,cancel.Token,delegate(int p){if(p>=22)cancel.Cancel();});
            }catch(OperationCanceledException){canceled=true;}
            Need(canceled,"scan cancellation");
        }
        string previousInventory=Snapshot(inv);
        f=GarageChecks.Collect(home,game,"english",false,inv,null,CancellationToken.None,delegate(int p){
            if(p==46)File.WriteAllText(acf,Manifest("F1 25","japanese","japanese")+" ");
        });
        Need(f.ScanChanged&&GarageChecks.Evaluate(f,"").Rows[0].Code=="DIR-05"&&Snapshot(inv)==previousInventory,"race during check");
        File.WriteAllText(acf,acfOk);
        File.WriteAllText(Path.Combine(live,banks[0]),"fixture");
        f=collect();Need(f.AvailableBanks==1&&GarageChecks.Evaluate(f,"").Rows[3].Advice.Contains(banks[1]),"specific missing file");
        File.WriteAllText(Path.Combine(live,banks[1]),"fixture");
        f=collect();Need(GarageChecks.Evaluate(f,"").Rows[3].Code=="AUD-02","unknown pair");
        if(!File.Exists(zip)||!File.Exists(Path.Combine(stock,banks[0])))throw new IOException("Test package or stock missing");
        foreach(string bank in banks)File.Copy(Path.Combine(stock,bank),Path.Combine(live,bank),true);
        f=collect();Need(f.Banks!=null&&f.Banks.Original&&GarageChecks.Evaluate(f,"").Rows[3].Code=="AUD-03","real stock pair");
        string beforeSwitch=Snapshot(game);
        if(f.Banks.GameRunning)throw new InvalidOperationException("Game is open; offline bank swap tests deferred.");
        var installed=EngineerBanks.Install(game,zip);
        Need(installed.Installed&&installed.BackupVerified,"offline install");
        f=collect();
        Need(f.Banks!=null&&f.Banks.Installed&&f.Banks.BackupVerified&&
             GarageChecks.Evaluate(f,"").Rows[3].Code=="AUD-OK","real installed pair");
        File.WriteAllText(acf,Manifest("F1 25","japanese","japanese"));
        f=collect();var diag=GarageChecks.Evaluate(f,"en");
        Need(f.Banks!=null&&f.Banks.Installed&&diag.Rows[diag.Focus].Code=="LAN-01"&&diag.Rows[5].Advice.Contains("LAN-01"),
            "reproduce installed but English at runtime without claiming playback");
        Need(EngineerBanks.Restore(game).Original,"offline restoration");
        f=collect();Need(f.Banks.Original&&GarageChecks.Evaluate(f,"").Rows[3].Code=="AUD-03","restored pair");
        foreach(string bank in banks){
            string actual=Path.Combine(live,bank);
            using(var s=File.OpenRead(actual))using(var sha=SHA256.Create())
                Need(beforeSwitch.Contains(":"+BitConverter.ToString(sha.ComputeHash(s))),"uninstall checksum");
        }
        Console.WriteLine("GARAGE_EVIDENCE_PASS scans="+total+" input=stock+7218+unknown+missing language=matched+pending+mismatch+unknown restore=SHA256_OK game_writes_by_check=0");
    }
    [STAThread] static int Main(string[] args) {
        try{
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            string root=Path.Combine(args[0],Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);Directory.CreateDirectory(args[1]);
            SupportDiagnostics.InitializeForTests(args[0],Path.Combine(root,"audit"));
            Rules();
            string game=Path.Combine(root,@"steamapps\common\F1 25");
            Directory.CreateDirectory(game);
            File.WriteAllText(Path.Combine(game,"game.dat"),"local-test");
            File.WriteAllText(Path.Combine(game,"F1_25.exe"),"local-test");
            Settings(root,game);
            Launcher.VerifyGarage(args[1],game);
            Console.WriteLine("GARAGE_UI_PASS checks="+Count+" scales=4 forms=1 preview=true");
            Integration(args[0],root,game,args[2],args[3]);
            Console.WriteLine("GARAGE_TESTS_PASS checks="+Count);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.ToString());return 1;}
    }
}

sealed partial class Launcher {
    internal static void VerifyGarage(string output,string game){
        using(var host=new Launcher(true)){
            host.OpenInk();
            host.ShowInTaskbar=false;host.Opacity=0;host.Show();Application.DoEvents();
            host.ShowPage("install");host.ink.ProveGarage(output,game);
            host.Close();
        }
    }
    sealed partial class InkHome {
        void Snapshot(string output,string name,int zoom) {
            Size=new Size(960*zoom/100,640*zoom/100);
            Application.DoEvents();if(garagePage=="settings")Focus();
            using(var bmp=new Bitmap(Width,Height)){
                DrawToBitmap(bmp,ClientRectangle);
                if(name!="")bmp.Save(Path.Combine(output,name+".png"),ImageFormat.Png);
            }
            GarageTests.Need(!app.overlayOpen&&!app.shade.Visible&&Application.OpenForms.Count==1,name+" overlay");
            GarageTests.Need(!GarageOpen||radio==null||!radio.Visible,name+" duplicate radio");
            var seen=new HashSet<string>();
            foreach(var t in hits){
                if(!seen.Add(t.Id))throw new Exception("Repeated button "+t.Id);
                var a=t.Box;
                if(a.Left<0||a.Right>960||a.Top<0||a.Bottom>640)throw new Exception(name+" bounds "+t.Id);
                foreach(var other in hits){
                    if(t!=other&&t.Box.IntersectsWith(other.Box))throw new Exception(name+" overlap "+t.Id+" / "+other.Id);
                }
                var point=new Point((int)(LeftPad+(a.X+a.Width/2)*Factor),(int)(TopPad+(a.Y+a.Height/2)*Factor));
                var target=At(point);
                if(target==null||target.Id!=t.Id)throw new Exception(name+" hit "+t.Id);
            }
            GarageTests.Need(!GarageOpen||!seen.Contains("run"),"No old dock");
        }
        void Touch(string id) {
            using(var b=new Bitmap(Width,Height))DrawToBitmap(b,ClientRectangle);
            var t=hits.Find(candidate=>candidate.Id==id);
            if(t==null)throw new Exception("No target "+id);
            var a=t.Box;
            int x=(int)(LeftPad+(a.X+a.Width/2)*Factor),y=(int)(TopPad+(a.Y+a.Height/2)*Factor);
            var e=new MouseEventArgs(MouseButtons.Left,1,x,y,0);
            OnMouseMove(e);OnMouseDown(e);OnMouseUp(e);hot="";
        }
        static void AwaitUi(Func<bool> condition) {
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(!condition()){
                if(clock.ElapsedMilliseconds>16000)throw new TimeoutException("Garage UI did not return");
                Application.DoEvents();Thread.Sleep(5);
            }
        }
        void ScanLifecycle(string game) {
            string steamapps=Path.GetDirectoryName(Path.GetDirectoryName(game));
            string audit=Path.Combine(Path.GetDirectoryName(steamapps),"ui-inventory");
            File.WriteAllText(Path.Combine(steamapps,"appmanifest_3059520.acf"),GarageTests.Manifest("F1 25","english","japanese"));
            Func<string> local=delegate{return audit;};
            using(var started=new ManualResetEventSlim(false))
            using(var release=new ManualResetEventSlim(false)){
                Func<bool> wait=delegate{started.Set();if(!release.Wait(20000))throw new TimeoutException();return false;};
                var older=RunScan(local,wait);
                AwaitUi(delegate{return started.IsSet&&scanPercent>=10;});
                GarageTests.Need(checking&&garagePage=="clinic"&&results==null,"Active async check");
                var newer=RunScan(local,delegate{return false;});
                try{
                    AwaitUi(delegate{return newer.IsCompleted;});newer.GetAwaiter().GetResult();
                    GarageTests.Need(!checking&&scanPercent==100&&results!=null&&results.Rows[2].Code=="LAN-02"&&
                        results.Rows[3].Code=="AUD-01"&&app.lastLog.Contains("[LAN-02]"),"Publication from UI thread");
                }finally{release.Set();}
                var current=results;string previous=app.lastLog;
                AwaitUi(delegate{return older.IsCompleted;});older.GetAwaiter().GetResult();
                GarageTests.Need(!checking&&current==results&&previous==app.lastLog,"Delayed scan did not overwrite result");
                started.Reset();release.Reset();
                var pending=RunScan(local,wait);
                AwaitUi(delegate{return started.IsSet;});
                try{Shortcut(Keys.Escape);}finally{release.Set();}
                AwaitUi(delegate{return pending.IsCompleted;});pending.GetAwaiter().GetResult();
                GarageTests.Need(!GarageOpen&&!checking&&scanCancel==null&&app.lastLog==previous,"Back cancels background work");
            }
            OpenGarage("clinic");
            Console.WriteLine("GARAGE_ASYNC_PASS progress=true stale=discarded cancel_on_back=true");
        }
        void TryGear(string output) {
            string oldPath=app.path.Text;
            foreach(bool theme in new[]{false,true}){
                light=theme;
                foreach(int scale in new[]{100,125,150,175,200}){
                    Snapshot(output,"",scale);
                    GarageTests.Need(hits.Exists(t=>t.Id=="menu")&&hits.Exists(t=>t.Id=="options"),"Separate menu and gear");
                    Touch("options");Snapshot(output,"",scale);
                    GarageTests.Need(garagePage=="settings"&&draftPath.Visible&&boardPage=="","One-click settings");
                    var editor=draftPath;
                    editor.Text=oldPath+"-draft";
                    Touch("options");
                    GarageTests.Need(draftPath==editor&&draftPath.Text==oldPath+"-draft","Second click discarded draft");
                    Shortcut(Keys.Escape);
                    GarageTests.Need(!GarageOpen&&app.path.Text==oldPath,"Esc cancelled settings");
                }
            }
            light=false;Size=new Size(960,640);
            GarageTests.Need(Shortcut(Keys.F10)&&boardPage=="menu","F10 opens menu");
            Touch("board.settings");GarageTests.Need(garagePage=="settings","Settings row");
            Touch("garage.back");GarageTests.Need(boardPage=="menu","Return to menu");
            Touch("board.close");
            OnMouseDown(new MouseEventArgs(MouseButtons.Right,1,370,264,0));
            GarageTests.Need(boardPage=="menu","Right-click menu retained");
            Touch("board.close");
            Touch("status");Touch("options");
            GarageTests.Need(garagePage=="settings"&&draftPath.Visible,"Gear from status");
            Shortcut(Keys.Escape);GarageTests.Need(boardPage=="care","Return to status");
            Touch("board.close");
            Console.WriteLine("SETTINGS_UI_PASS themes=2 scales=5 clicks=10 repeat=preserved f10=ok right_click=ok");
        }
        internal void ProveGarage(string output,string game) {
            app.path.Text=@"C:\Program Files (x86)\Steam\steamapps\common\F1 25";
            platform="Steam";paused=false;boardPreview=1;light=false;
            TryGear(output);
            SetView(-1,-.7f,.6);Snapshot(output,"car-left",100);
            SetView(1,.7f,1.9);Snapshot(output,"car-right",100);
            using(var b=new Bitmap(960,640))using(var g=Graphics.FromImage(b)){
                foreach(int dir in new[]{-1,1}){
                    g.Clear(Color.Magenta);GarageArt.Car(g,paper,dir,dir,.5,1);
                    foreach(int xpos in new[]{0,959})foreach(int ypos in new[]{0,639})
                        GarageTests.Need(b.GetPixel(xpos,ypos).ToArgb()!=Color.Magenta.ToArgb(),"Parallax overscan");
                }
            }
            Touch("voice");SetView(0,0,1);Snapshot(output,"headset",100);
            var saved=radio;
            Touch("options");GarageTests.Need(garagePage=="settings"&&!saved.Visible,"Gear from radio");
            Shortcut(Keys.Escape);GarageTests.Need(radio==saved&&saved.Visible&&tab==1,"Settings to same radio");
            app.ShowPage("voice");
            Touch("options");GarageTests.Need(garagePage=="settings"&&!saved.Visible,"Gear from language");
            Touch("garage.back");GarageTests.Need(garagePage=="voice"&&!saved.Visible,"Settings to language");
            facts=GarageTests.GoodFacts();
            foreach(int s in new[]{100,125,150,200}){
                Snapshot(output,s==100?"language":"language-"+s,s);
            }
            Touch("garage.japanese");GarageTests.Need(app.voice.SelectedIndex==1&&app.settingsVoice.SelectedIndex==1,"Voice sync");
            Touch("garage.english");
            Shortcut(Keys.Escape);
            GarageTests.Need(radio==saved&&radio.Visible&&!GarageOpen&&tab==1,"Return to same radio");
            Touch("translation");Touch("path");
            GarageTests.Need(garagePage=="settings"&&draftPath!=null,"Native input");
            Touch("garage.orig");
            foreach(int s in new[]{100,125,150,200}){
                Snapshot(output,s==100?"settings":"settings-"+s,s);
            }
            bool before=soundOn;
            Touch("garage.sound");GarageTests.Need(soundOn!=before,"Mute");
            Touch("sound");GarageTests.Need(soundOn==before,"Unmute");
            Touch("garage.motion");GarageTests.Need(paused&&SceneTime<0,"Pause");
            Touch("pause");GarageTests.Need(!paused,"Resume");
            draftPath.Text=@"Q:\<not a path>";Touch("garage.save");
            GarageTests.Need(pathInvalid&&garagePage=="settings"&&app.translation.SelectedIndex==0,"Invalid draft");
            Snapshot(output,"invalid",100);
            Touch("garage.back");GarageTests.Need(draftPath==null&&!GarageOpen&&app.translation.SelectedIndex==0,"Draft dismissed");
            Touch("names");draftPath.Text=game;Touch("garage.orig");Touch("garage.japanese");Touch("garage.save");
            GarageTests.Need(!GarageOpen&&app.path.Text==game&&app.translation.SelectedIndex==1&&app.voice.SelectedIndex==1,"Validated settings");
            Touch("status");Touch("board.compare");
            GarageTests.Need(garagePage=="clinic"&&results!=null&&results.Rows[0].Code=="DIR-01","Checks launched");
            Touch("options");GarageTests.Need(garagePage=="settings","Gear from check-all");
            Touch("garage.back");GarageTests.Need(garagePage=="clinic","Settings to check-all");
            ScanLifecycle(game);
            var f=GarageTests.GoodFacts();
            var other=Path.Combine(Path.GetDirectoryName(game),"F1 25 test");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other,"F1_25.exe"),"fixture");
            File.WriteAllText(Path.Combine(other,"game.dat"),"fixture");
            f.SameRunning=false;f.ObserveOther(other);ShowFindings(f);
            Snapshot(output,"different-installation",100);
            Touch("garage.fix");
            GarageTests.Need(garagePage=="settings"&&draftPath.Text==other&&app.path.Text==game,"Active path is only a suggestion");
            Touch("garage.back");
            GarageTests.Need(garagePage=="clinic"&&app.path.Text==game,"Cancel keeps existing installation");
            f=GarageTests.GoodFacts();f.DifferentFolder=true;f.SteamMatched=false;f.SteamFolder=other;f.SameRunning=false;
            ShowFindings(f);Touch("garage.fix");Touch("garage.save");
            GarageTests.Need(garagePage=="clinic"&&app.path.Text==other&&results!=null,"Confirm suggested Steam path and recheck");
            f=GarageTests.GoodFacts();f.SameRunning=false;f.ObserveOther(game+"-gone");ShowFindings(f);
            Touch("garage.fix");
            GarageTests.Need(draftPath.Text==other&&pathInvalid,"Race: path disappeared");
            Touch("garage.back");app.path.Text=game;
            f=GarageTests.GoodFacts();f.Mounted="japanese";ShowFindings(f);
            foreach(int s in new[]{100,125,150,200})Snapshot(output,s==100?"diagnostic":"diagnostic-"+s,s);
            Touch("garage.row5");Touch("garage.answer-en");Snapshot(output,"hearing",100);
            GarageTests.Need(results.Rows[5].Code=="AIR-01"&&app.lastLog.Contains("LAN-02"),"English test");
            heard="";ShowFindings(GarageTests.GoodFacts());
            Snapshot(output,"listen",100);
            Touch("garage.answer-ru");Snapshot(output,"done",100);
            GarageTests.Need(results.Problems==0&&results.Rows[5].Code=="AIR-OK","Confirmed by user");
            Touch("garage.row0");Touch("garage.fix");
            GarageTests.Need(garagePage=="settings","Select appropriate fix");
            Shortcut(Keys.Escape);GarageTests.Need(garagePage=="clinic","Return and rescan");
            Shortcut(Keys.Escape);GarageTests.Need(!GarageOpen&&boardPage=="care","Back to status");
            Touch("menu");Touch("board.voice");light=true;facts=GarageTests.GoodFacts();Snapshot(output,"language-light",100);
            Touch("garage.clinic");ShowFindings(GarageTests.GoodFacts());Snapshot(output,"diagnostic-light",100);
            Touch("garage.row0");Touch("garage.fix");draftPath.Text=@"D:\SteamLibrary\steamapps\common\F1 25";Snapshot(output,"settings-light",100);
            Shortcut(Keys.Control|Keys.Tab);
            GarageTests.Need(!GarageOpen&&draftPath==null&&tab==1&&radio==saved,"Ctrl+Tab");
            GarageTests.Need(Shortcut(Keys.F5)&&garagePage=="clinic"&&!saved.Visible,"Garage hotkey");
            GarageTests.Need(Shortcut(Keys.Escape)&&!GarageOpen&&saved.Visible,"Radio after F5");
            GarageTests.Need(Shortcut(Keys.Control|Keys.Oemcomma)&&draftPath!=null,"Settings shortcut");
            GarageTests.Need(Shortcut(Keys.Escape)&&!GarageOpen&&saved.Visible,"Radio after settings");
            light=false;SetView(.4f,0,1.3);
            CaptureCut();garageClock.Stop();
            GarageTests.Need(curtain!=null&&curtain.Visible&&!curtain.Enabled&&curtain.Parent==this&&cutTimer.IsRunning,
                    "In-place ink curtain");
            curtain.SetTime(.5f);
            GarageTests.Need(!curtain.Region.IsVisible(70,300)&&curtain.Region.IsVisible(900,300),"wipe reveal");
            FinishCut();GarageTests.Need(!curtain.Visible&&curtain.Region==null&&!cutTimer.IsRunning,"wipe ends");
            PickTab(0);SetAnimation(false);
            GarageTests.Need(!garageClock.Enabled&&SceneTime<0,"motion disabled");
            SetAnimation(true);
            foreach(var x in new[]{33,927}){
                GarageMouse(new MouseEventArgs(MouseButtons.None,0,x,129,0));
                GarageTests.Need(x<480?mouseX<-.8f:mouseX>.8f,"pointer controls car");
            }
            Console.WriteLine("GARAGE_MOTION_PASS overscan=4/4 brush=region player=1 shortcuts=F5+Ctrl+,");
        }
    }
}
