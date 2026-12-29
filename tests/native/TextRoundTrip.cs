using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Only run against disposable copies prepared by tests/native/run_tests.py.
// The tests never start a copy of a game or invoke an elevated subprocess.
static class TextRoundTrip {
    const string Russian="russian", Original="original_names";
    const string Client="EAAntiCheat.GameServiceLauncher.exe";
    const string Eng=@"localisation\2025_russian\language_eng.lng";
    const string Jap=@"localisation\2025_russian\language_jap.lng";
    static string home, game, root, platform;
    static int checks;
    static string At(string name) { return Path.Combine(game,name); }
    static string Hash(string name) {return Updates.Hash(At(name));}
    static string TextHash(string name) { return Updates.Hash(Path.Combine(home,"payload",name)); }
    static void Require(bool condition,string label) {
        if(!condition)throw new Exception("FAIL "+label);
        checks++;
    }
    static Dictionary<string,string> Snapshot() {
        var result=new Dictionary<string,string>();
        foreach(string name in Directory.EnumerateFileSystemEntries(game,"*",SearchOption.AllDirectories)) {
            string rel=name.Substring(game.Length+1);
            result.Add(rel,Directory.Exists(name)?"dir":Updates.Hash(name));
        }
        return result;
    }
    static void Same(Dictionary<string,string> snapshot,bool strict) {
        var after=Snapshot();
        Require(!strict || after.Count==snapshot.Count,"snapshot length");
        foreach(var pair in snapshot)
            Require(after.ContainsKey(pair.Key) && after[pair.Key]==pair.Value,"preserve "+pair.Key);
    }
    static TextEngineBridge.Outcome Run(string operation,string variant,int expected,Action<string,string> hook=null) {
        var result=operation=="prepare" && hook==null ? TextEngineBridge.Execute(home,operation,game,variant)
            : NativeText.Run(home,operation,game,variant,hook);
        if(result.Code!=expected)Console.WriteLine(result.Output);
        Require(result.Code==expected,operation+" exit="+result.Code+" expected="+expected);
        if(expected==0) {
            Require(result.Output.Contains(operation.ToUpperInvariant()+" PASS;"),operation+" status");
            var profile=GameTextProfiles.Parse(result.Output,game,variant);
            Require(profile.GameVersion=="1.27" && profile.Records==56134 && profile.Matches(game,variant),"profile and folder");
            Require(result.Output.Contains("EA_SIGNATURE PASS;"),"publisher proof");
            Require(!result.Output.Contains("\uFFFD"),"UTF-8 output");
        }
        Console.WriteLine("  "+operation+" "+variant+" exit="+result.Code);
        return result;
    }
    static void VerifyNames(string file) {
        string expected=TextHash(file);
        Require(Hash(Eng)==expected && Hash(Jap)==expected,"both language slots");
        foreach(string font in new[]{"fonts_russian.erp","fonts_russian_r_p.erp"})
            Require(Hash(@"2025_asset_groups\ui_package\"+font)==TextHash(font),"installed "+font);
    }
    static void NoPending() {
        Require(Directory.GetDirectories(game,".f1ru-transaction-*").Length==0,"no transaction left");
        Require(Directory.GetFiles(game,"pending.json",SearchOption.AllDirectories).Length==0,"no pending marker");
    }
    static void Cycle() {
        var before=Snapshot();
        string dat=Hash("game.dat");
        Run("prepare",Russian,0);
        Run("prepare",Original,0);
        Same(before,true);
        Run("install",Russian,0);
        string translated=Hash("game.dat");
        Require(dat!=translated,"translated archive");
        VerifyNames("language.lng");
        string folder=Directory.GetDirectories(game,".f1ru-v25-*").Single();
        Require(Updates.Hash(Path.Combine(folder,"game.dat"))==dat,"stock backup");
        Run("install",Original,0);
        VerifyNames("language-original-names.lng");
        Require(Hash("game.dat")==translated,"variant does not change archive");
        Require(Updates.Field(Updates.Read(Path.Combine(folder,"state.json")),"translation_variant")==Original,"variant persisted");
        Run("prepare",Original,0);
        Run("restore",Original,0);
        Require(!File.Exists(At(Eng)) && !File.Exists(At(Jap)),"two text files removed");
        Require(!File.Exists(At(@"2025_asset_groups\ui_package\fonts_russian.erp")) &&
            !File.Exists(At(@"2025_asset_groups\ui_package\fonts_russian_r_p.erp")),"two fonts removed");
        NoPending();Same(before,false);
        Run("restore",Russian,0);
        Same(before,false);NoPending();
    }
    static void Faults() {
        var original=Snapshot();
        string active=Directory.GetDirectories(game,".f1ru-v25-*").Single();
        string held=Path.Combine(active,"operation.lock");
        using(var file=new FileStream(held,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
            Run("prepare",Russian,1);
            Run("install",Russian,1);
        }
        Same(original,true);
        Run("install",Russian,0);
        var installed=Snapshot();
        bool interrupted=false;
        var failure=Run("install",Original,1,delegate(string tag,string label) {
            if(tag=="native.confirm"){interrupted=true;throw new IOException("Имитация ошибки после записи");}
        });
        Require(interrupted && failure.Output.Contains("RECOVERY PASS;"),"automatic rollback after changes");
        NoPending();Same(installed,true);
        failure=Run("restore",Russian,1,delegate(string tag,string label) {
            if(tag=="native.confirm") throw new IOException("Отмена возврата");
        });
        Require(failure.Output.Contains("RECOVERY PASS;"),"restore rollback");
        NoPending();Same(installed,true);
        byte[] old=File.ReadAllBytes(At(Eng));
        try {
            File.WriteAllText(At(Eng),"Unrelated file",Encoding.UTF8);
            var unknown=Snapshot();
            Run("install",Russian,1);
            Run("restore",Russian,1);
            Same(unknown,true);
        }finally{File.WriteAllBytes(At(Eng),old);}
        Run("restore",Russian,0);
        NoPending();
        string protectedFile=At(Client);
        byte[] service=File.ReadAllBytes(protectedFile);
        try {
            File.WriteAllBytes(protectedFile,new byte[]{0,1,2,3});
            var changed=Snapshot();
            Require(Run("prepare",Russian,1).Output.Contains(Client),"component mismatch");
            Run("install",Russian,1);
            Same(changed,true);
        }finally{File.WriteAllBytes(protectedFile,service);}
        string pending=Path.Combine(active,"pending.json");
        try {
            File.WriteAllText(pending,"{\"schema\":1,\"transaction\":\"..\"}");
            var interruptedInput=Snapshot();
            Require(Run("prepare",Russian,3).Output.Contains("[RECOVERY_REQUIRED]"),"recognize journal");
            Run("restore",Russian,1);
            Same(interruptedInput,true);
        }finally{File.Delete(pending);}
        Same(original,true);
    }

    // Exit only this test process after the last write, before validation.
    // A separate invocation must recover the snapshots from disk alone.
    static void Interrupt() {
        NoPending();
        Require(!File.Exists(At(Eng)),"clean input required before interruption");
        NativeText.Run(home,"install",game,Original,delegate(string tag,string label) {
            if(tag=="native.confirm") {
                VerifyNames("language-original-names.lng");
                Console.WriteLine("INTERRUPT_AT native.confirm");
                Console.Out.Flush();
                Environment.Exit(86);
            }
        });
        throw new InvalidDataException("Did not reach the interrupt stage.");
    }
    static void Resume() {
        string folder=Directory.GetDirectories(game,".f1ru-v25-*").Single();
        Require(File.Exists(Path.Combine(folder,"pending.json")),"durable journal");
        Require(Directory.GetDirectories(game,".f1ru-transaction-*").Length==1,"snapshot directory");
        VerifyNames("language-original-names.lng");
        var pending=Snapshot();
        Require(Run("prepare",Russian,3).Output.Contains("[RECOVERY_REQUIRED]"),"pending after termination");
        Same(pending,true);
        Require(Run("restore",Russian,0).Output.Contains("RECOVERY PASS;"),"recover across processes");
        Require(!File.Exists(At(Eng)) && !File.Exists(At(Jap)),"translation removed");
        Require(Hash("game.dat")==Updates.Hash(Path.Combine(folder,"game.dat")),"stock restored");
        NoPending();
    }
    static int Main(string[] args) {
        Console.OutputEncoding=new UTF8Encoding(false);
        try {
            if(args.Length!=4 || !new[]{"steam","ea"}.Contains(args[2]) ||
               !new[]{"inspect","cycle","faults","interrupt","resume"}.Contains(args[3]))return 2;
            root=Path.GetFullPath(args[0]);home=Path.GetFullPath(args[1]);platform=args[2];
            NativeText.NoLinks(root);
            Require(Regex.IsMatch(Path.GetFileName(root),@"\AQA-[a-z0-9-]+\z") &&
                File.ReadAllText(Path.Combine(root,"test-copy.flag"))=="Disposable test copies only.","private fixture");
            game=NativeText.GameDirectory(Path.Combine(root,"test-game-"+platform));
            Require(File.Exists(At("F1_25.exe")) && File.Exists(At(Client)),"original files");
            SupportDiagnostics.InitializeForTests(home,Path.Combine(root,"logs-"+platform));
            Console.WriteLine("START "+platform+" "+args[3]);
            if(args[3]=="inspect") {
                var original=Snapshot();
                var result=Run("prepare",Russian,0);
                Console.WriteLine(result.Output.Trim());
                Same(original,true);
            } else if(args[3]=="cycle") Cycle();
            else if(args[3]=="interrupt") Interrupt();
            else if(args[3]=="resume") Resume();
            else Faults();
            Console.WriteLine("NATIVE_PASS "+platform+" "+args[3]+" checks="+checks+" live_game_writes=0");
            return 0;
        }catch(Exception ex){ Console.Error.WriteLine(ex); return 1; }
    }
}
