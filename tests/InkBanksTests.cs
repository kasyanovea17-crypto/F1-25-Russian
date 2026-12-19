// Compile alongside EngineerBanks.cs. Inputs are read only; this test always
// creates a fresh, unregistered fake game under the specified scratch directory.
using System;
using System.IO;
using System.Threading;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

internal static class InkBanksTests {
    static readonly string[] Names = { "en_engineer1_startup.nfs", "en_engineer1.nfs" };
    static string game, live, state, zip, initial, prior;
    static string[] original;
    static string FileAt(int i) { return Path.Combine(live, Names[i]); }
    static string Store(string file) { return Path.Combine(live, ".f1ru-ink21", file); }
    static void Require(bool ok, string message) {
        if (!ok) throw new Exception("FAIL: " + message);
    }
    static void Reject(Action a, string name) {
        try { a(); }
        catch (Exception ex) {
            if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)) throw;
            Console.WriteLine("REJECT " + name + " (" + ex.GetType().Name + ")");
            return;
        }
        throw new Exception("FAIL: accepted " + name);
    }
    static string Hash(string file) {
        using (var s=File.OpenRead(file))
        using (var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(s));
    }
    static string[] Digests() { return new[] { Hash(FileAt(0)), Hash(FileAt(1)) }; }
    static void Expect(string[] expected) {
        var actual = Digests();
        Require(expected[0] == actual[0] && expected[1] == actual[1], "byte-exact pair changed");
    }
    static void Put(string dir) {
        for (int i=0; i<2; ++i)
            File.Copy(Path.Combine(dir, Names[i]), FileAt(i), true);
    }
    static void Flip(string file) {
        using (var s=new FileStream(file, FileMode.Open, FileAccess.ReadWrite)) {
            s.Position = 2;
            int b = s.ReadByte();
            s.Position = 2;
            s.WriteByte((byte)(b ^ 1));
        }
    }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateHardLink(string link, string file, IntPtr reserved);

    static void CleanResult() {
        Expect(new[]{ Hash(Path.Combine(initial,Names[0])),Hash(Path.Combine(initial,Names[1])) });
        Require(!Directory.Exists(Path.GetDirectoryName(state)),"backup directory left behind");
        var s=EngineerBanks.Inspect(game);
        Require(s.Original&&s.CanInstall&&!s.Installed&&!s.Cleanup&&!s.CanRestore,"not stock");
    }
    static void RoundTrip(string dir) {
        Put(dir);
        original=Digests();
        EngineerBankStatus before=EngineerBanks.Inspect(game);
        Expect(original);
        if (!before.Original) {
            Require(before.NeedsOriginal && !before.CanInstall && !before.CanRestore, "legacy must require stock");
            Reject(delegate{EngineerBanks.Install(game,zip);},"no English backup");
            Expect(original);
            Reject(delegate{EngineerBanks.RestoreFrom(game,dir);},"Russian/alternate is not factory English");
            Expect(original);
            Require(EngineerBanks.RestoreFrom(game,initial).Original,"failed to import stock");
            CleanResult();
        }
        using (File.Open(zip, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            EngineerBankStatus after=EngineerBanks.Install(game,zip);
            Require(after.Installed && after.CanRestore && !after.CanInstall, after.Message);
        }
        Require(EngineerBanks.Inspect(game).CanRestore, "missing backup");
        Require(EngineerBanks.Install(game, "missing.zip").Installed, "repeated install must preserve backup");
        EngineerBankStatus restored=EngineerBanks.Restore(game);
        Require(!restored.Installed && !restored.CanRestore && restored.CanInstall && restored.Original, restored.Message);
        CleanResult();
        Console.WriteLine("PASS clean English / install / reinstall guard / no-ZIP removal: " + Path.GetFileName(dir));
    }

    static void Main(string[] args) {
        if (args.Length < 3) throw new ArgumentException("scratch zip stock [more pairs...]");
        string scratch = Path.GetFullPath(args[0]);
        zip=Path.GetFullPath(args[1]); initial=Path.GetFullPath(args[2]);
        game=Path.Combine(scratch, "case-"+Guid.NewGuid().ToString("N"));
        Require(!Directory.Exists(game), "fixture must not exist");
        live=Path.Combine(game, @"audio\2025\speech");
        state=Store("state"); prior=Store("original.0.bak");
        Directory.CreateDirectory(live);
        File.WriteAllBytes(Path.Combine(game,"F1_25.exe"),new byte[0]);
        string other=Path.Combine(live,"unrelated.bin");
        File.WriteAllText(other,"do not modify");
        Console.WriteLine("CASE "+game);
        Put(initial);
        original=Digests();
        var first=EngineerBanks.Inspect(game);
        Require(!first.GameRunning && first.CanInstall && !first.Installed && !first.CanRestore,first.Message);
        string bad=Path.Combine(game,"invalid.zip");
        File.WriteAllText(bad,"wrong");
        Reject(delegate { EngineerBanks.Install(game,bad); }, "short ZIP");
        using (var file=File.OpenWrite(bad)) file.SetLength(EngineerBanks.PackBytes);
        Reject(delegate { EngineerBanks.Install(game,bad); }, "wrong SHA-256 ZIP");
        File.Delete(bad);
        Flip(FileAt(1));
        string[] unknown=Digests();
        Require(!EngineerBanks.Inspect(game).CanInstall, "unknown hash authorized");
        Reject(delegate { EngineerBanks.Install(game,zip); }, "modified bank");
        Expect(unknown);
        Flip(FileAt(1));
        Expect(original);
        Require(!Directory.Exists(Path.GetDirectoryName(state)), "read-only operation created a store");
        string link=Path.Combine(game,"hardlink");
        Require(CreateHardLink(link, FileAt(0),IntPtr.Zero), "hard link fixture");
        Reject(delegate { EngineerBanks.Install(game,zip); }, "hard link");
        File.Delete(link);
        Expect(original);
        bool rejected=false;
        using (var gate=new Mutex(false,@"Global\F1RU.Ink.Engineer.7218.v1")) {
            Require(gate.WaitOne(0), "another test or installation is active");
            try {
                Thread t=new Thread(new ThreadStart(delegate {
                    try { EngineerBanks.Install(game,zip); }
                    catch (InvalidDataException) { rejected=true; }
                }));
                t.Start(); t.Join();
                Require(rejected, "concurrent installation");
            } finally { gate.ReleaseMutex(); }
        }
        Console.WriteLine("PASS external serialization");
        using (File.OpenRead(FileAt(1))) {
            Reject(delegate { EngineerBanks.Install(game,zip); }, "second replacement locked");
        }
        Expect(original);
        Require(EngineerBanks.Inspect(game).CanInstall, "failed automatic rollback");
        RoundTrip(initial);
        original=Digests();
        EngineerBanks.Install(game,zip);
        string[] installed=Digests();
        var usage=EngineerBanks.Inspect(game);
        Require(usage.LiveBytes==170813194L&&usage.BackupBytes==91420562L,"disk use");
        Console.WriteLine("PASS occupied: game="+usage.LiveBytes+" backups="+usage.BackupBytes);
        string applied=File.ReadAllText(state);
        Require(applied.EndsWith(" applied",StringComparison.Ordinal), "journal");
        File.Delete(state);
        var managedElsewhere=EngineerBanks.Inspect(game);
        Require(managedElsewhere.Installed && !managedElsewhere.CanInstall && !managedElsewhere.CanRestore,
            "existing installation must not claim an unbound backup");
        Reject(delegate { EngineerBanks.Restore(game); }, "missing binding");
        Expect(installed);
        File.WriteAllText(state,applied);
        Flip(prior);
        Require(!EngineerBanks.Inspect(game).CanRestore, "corrupt backup accepted");
        Reject(delegate { EngineerBanks.Restore(game); }, "corrupt backup");
        Expect(installed);
        Flip(prior);
        Flip(FileAt(1));
        string[] modified=Digests();
        Reject(delegate { EngineerBanks.Restore(game); }, "externally changed file");
        Expect(modified);
        Flip(FileAt(1));
        File.WriteAllText(state,"bad journal");
        Require(!EngineerBanks.Inspect(game).CanRestore, "corrupt state accepted");
        Reject(delegate { EngineerBanks.Restore(game); }, "bad journal");
        Expect(installed);
        // Crash replicas: one successful exchange but process died before the
        // second exchange. A completed journal does not authorize a mixed pair.
        File.Copy(Path.Combine(initial, Names[1]), FileAt(1), true);
        File.WriteAllText(state,applied);
        Require(!EngineerBanks.Inspect(game).CanRestore, "external mixed pair accepted");
        foreach (string pending in new[] { "install","restore" }) {
            File.WriteAllText(state,applied.Replace(" applied"," "+pending));
            var mixed=EngineerBanks.Inspect(game);
            Require(!mixed.Installed && mixed.CanRestore && !mixed.CanInstall,mixed.Message);
            EngineerBanks.Restore(game);
            Expect(original);
            Console.WriteLine("PASS resume after interrupted "+pending);
            if (pending=="install") {
                EngineerBanks.Install(game,zip);
                File.Copy(Path.Combine(initial, Names[1]), FileAt(1), true);
            }
        }
        for (int i=3;i<args.Length;++i) RoundTrip(Path.GetFullPath(args[i]));
        Require(File.ReadAllText(other)=="do not modify", "unrelated file changed");
        CleanResult();
        EngineerBanks.Install(game,zip);
        var russian=Digests();
        using (File.OpenRead(FileAt(1))) {
            Reject(delegate { EngineerBanks.Restore(game); }, "locked second bank during removal");
        }
        Expect(russian);
        Require(EngineerBanks.Inspect(game).CanRestore,"retry disabled");
        EngineerBanks.Restore(game);
        CleanResult();
        Console.WriteLine("PASS locked removal: rolled back both banks, retry OK");
        EngineerBanks.Install(game,zip);
        var marker=File.ReadAllText(state);
        string clean=marker.Replace("original applied","ru21 english");
        Require(clean!=marker,"marker");
        File.WriteAllText(state,clean);
        File.Copy(Path.Combine(initial,Names[0]),FileAt(0),true);
        Require(EngineerBanks.Inspect(game).CanRestore,"interrupted delete");
        EngineerBanks.Restore(game);
        CleanResult();
        Console.WriteLine("PASS interrupted delete");
        EngineerBanks.Install(game,zip);
        string journal=File.ReadAllText(state);
        File.WriteAllText(state,journal.Replace("original applied","original install"));
        File.Copy(Path.Combine(initial,Names[1]),FileAt(1),true);
        Require(EngineerBanks.Inspect(game).Interrupted,"pending mixed pair");
        Require(EngineerBanks.RecoverInterrupted(game),"crash rollback");
        Require(!EngineerBanks.RecoverInterrupted(game),"automatic rollback idempotent");
        Expect(original);
        CleanResult();
        Console.WriteLine("PASS interrupted install: rollback on restart, 2/2 hashes, idempotent");
        EngineerBanks.Install(game,zip);
        File.Copy(Path.Combine(initial,Names[0]),FileAt(0),true);
        File.Copy(Path.Combine(initial,Names[1]),FileAt(1),true);
        Require(EngineerBanks.Inspect(game).Cleanup,"cleanup flag");
        EngineerBanks.Restore(game);
        CleanResult();
        Console.WriteLine("PASS interrupted cleanup");
        Directory.CreateDirectory(Path.GetDirectoryName(state));
        File.Copy(FileAt(0),Store(Guid.NewGuid().ToString("N")+".tmp"));
        Require(EngineerBanks.Inspect(game).Cleanup,"orphaned copy missed");
        EngineerBanks.Restore(game);
        CleanResult();
        Console.WriteLine("PASS orphaned copy cleanup");
        if(args.Length>=4) {
            // A legacy version is active, but the bound English pair survives.
            EngineerBanks.Install(game,zip);
            Put(Path.GetFullPath(args[args.Length-1]));
            var old=EngineerBanks.Inspect(game);
            Require(old.CanInstall && old.CanRestore && !old.Installed,"legacy update");
            Require(EngineerBanks.Install(game,zip).Installed,"upgrade to 7218");
            Require(Directory.GetFiles(Path.GetDirectoryName(state)).Length==3,"obsolete backups after upgrade");
            EngineerBanks.Restore(game);
            CleanResult();
            Console.WriteLine("PASS old voice upgraded, English backup retained");
        }
        EngineerBanks.Install(game,zip);
        File.WriteAllText(Store("user.txt"),"keep");
        EngineerBanks.Restore(game);
        Require(File.ReadAllText(Store("user.txt"))=="keep","foreign file");
        Require(Directory.GetFiles(Path.GetDirectoryName(state)).Length==1, "extra file left behind");
        Console.WriteLine("PASS foreign file untouched");
        Console.WriteLine("INK_BANKS_PASS pairs="+(args.Length-2)+" real_game_writes=0");
    }
}
