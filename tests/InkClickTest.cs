// Rehearse a real button press with a verified cached release ZIP and isolated audio files.
// The requested folder must contain a supported original pair. Never uses the actual game.
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Windows.Forms;

static class InkClickTest {
    const BindingFlags Find=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static object Field(object o,string key) {return o.GetType().GetField(key,Find).GetValue(o);}
    static string Digest(string p) {
        using(var file=File.OpenRead(p))using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
    }
    static void Need(bool ok,string condition){if(!ok)throw new Exception(condition);}
    [STAThread]static int Main(string[] args){
        if(args.Length!=4)return 2;
        string exe=Path.GetFullPath(args[0]),src=Path.GetFullPath(args[1]),zip=Path.GetFullPath(args[2]);
        string game=Path.Combine(Path.GetFullPath(args[3]),"fixture-"+Guid.NewGuid().ToString("N"));
        string dir=Path.Combine(game,"audio","2025","speech");
        string[] names={"en_engineer1.nfs","en_engineer1_startup.nfs"};
        string temp=null;
        string sha="f1bf61c2c393aabd53a7fa3346f88579d35e4179fcba9b53746102c3541f0d03";
        try {
            Application.EnableVisualStyles();
            var assembly=Assembly.LoadFrom(exe);
            string cache=(string)assembly.GetType("EngineerDownload",true).GetProperty("CachePath",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null,null);
            Need(Digest(zip)==sha,"invalid archive");
            Need(!File.Exists(cache),"user cache present; keep it intact");
            Need(!Directory.Exists(Path.GetDirectoryName(cache)) ||
                Directory.GetFileSystemEntries(Path.GetDirectoryName(cache)).Length==0,"nonempty user cache; not running");
            if(!File.Exists(cache)) {
                Directory.CreateDirectory(Path.GetDirectoryName(cache));
                File.Copy(zip,cache,false);
                temp=cache;
            }
            Need(Digest(cache)==sha,"existing cache differs; preserving it");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(game,"F1_25.exe"),"");
            foreach(string n in names)File.Copy(Path.Combine(src,n),Path.Combine(dir,n));
            var type=assembly.GetType("EngineerVoicePanel",true);
            using(var f=new Form{ShowInTaskbar=false})
            using(var panel=(Control)Activator.CreateInstance(type,new object[]{Path.GetDirectoryName(exe),game}))
            using(var timer=new Timer{Interval=50}){
                var clock=Stopwatch.StartNew();
                int step=-1;
                Exception failure=null;
                f.Opacity=0;
                f.Controls.Add(panel);
                timer.Tick+=delegate{
                    if((bool)Field(panel,"busy"))return;
                    try{
                        Need(clock.Elapsed.TotalSeconds<90,"timeout");
                        var state=Field(panel,"state");
                        Need(state!=null,"missing state");
                        bool installed=(bool)Field(state,"Installed");
                        if(step==-1){
                            Need(!installed && (bool)Field(state,"CanInstall"),"status only on open");
                            ((Button)Field(panel,"apply")).PerformClick();
                            Need(((Button)Field(panel,"approve")).Visible, "inline confirmation missing");
                            step=0;
                            ((Button)Field(panel,"approve")).PerformClick();
                            return;
                        }
                        if(step==0){
                            Need(installed&&(bool)Field(state,"CanRestore"),"install");
                            step=1;
                            type.GetMethod("Run",Find).Invoke(panel,new object[]{"restore",null});
                        }else{
                            Need(!installed&&(bool)Field(state,"CanInstall"),"restore");
                            foreach(string n in names)Need(Digest(Path.Combine(src,n))==Digest(Path.Combine(dir,n)),"mismatch");
                            Need((bool)Field(state,"Original"),"not exact English");
                            Need(!File.Exists(cache),"cache not cleared");
                            Need(!Directory.Exists(Path.Combine(dir,".f1ru-ink21")),"backup files left");
                            if(step==1) {
                                // A cancelled install can leave only the downloaded archive.
                                // Re-check the UI and remove that archive without writing to the game.
                                Directory.CreateDirectory(Path.GetDirectoryName(cache));
                                File.Copy(zip,cache,false);
                                step=2;
                                type.GetMethod("Run",Find).Invoke(panel,new object[]{"restore",null});
                                return;
                            }
                            step=3;timer.Stop();f.Close();
                        }
                    }catch(Exception ex){failure=ex;timer.Stop();f.Close();}
                };
                f.Shown+=delegate{timer.Start();};
                Application.Run(f);
                if(failure!=null)throw failure;
                Need(step==3,"incomplete");
            }
            Console.WriteLine("INK_CLICK_PASS install_on_open=0 confirmed_inline=1 cached_zip=removed restore=byte_identical cache_only=cleared leftovers=0 game_writes=0");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{
            if(temp!=null&&File.Exists(temp)&&Digest(temp)==sha)File.Delete(temp);
            foreach(string n in names)if(File.Exists(Path.Combine(dir,n)))File.Delete(Path.Combine(dir,n));
            if(File.Exists(Path.Combine(game,"F1_25.exe")))File.Delete(Path.Combine(game,"F1_25.exe"));
        }
    }
}
