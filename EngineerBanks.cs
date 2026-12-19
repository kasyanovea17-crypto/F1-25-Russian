using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed class EngineerBankStatus {
    public bool Installed, CanInstall, CanRestore, GameRunning, Original, NeedsOriginal, Cleanup;
    public string Message;
    internal long LiveBytes, BackupBytes;
    internal bool Interrupted;
    // Evidence only. A code or a label never grants permission to replace a bank.
    internal bool JournalInvalid, PendingChange, BackupVerified;
    internal string PairId="", PairName="";
    internal PackFeed.Voice Offer;
    internal int ChangedMask,ActiveRevision;
    internal long PackSize {get{return Offer==null?EngineerBanks.PackBytes:Offer.Size;}}
    internal long TransferSize {get{
        if(Offer==null)return EngineerBanks.PackBytes;
        long bytes=0;for(int i=0;i<2;i++)if((ChangedMask&(1<<i))!=0)bytes+=Offer.Files[i].Size;
        return bytes;
    }}
}

// Only the two English engineer banks are managed. No external paths or hashes
// are accepted from a journal or a ZIP. The entire source pair must be known.
internal static partial class EngineerBanks {
    internal const string PackSha256 = "f1bf61c2c393aabd53a7fa3346f88579d35e4179fcba9b53746102c3541f0d03";
    internal const long PackBytes = 170813448L;
    private const string LockName = @"Global\F1RU.Ink.Engineer.7218.v1";
    private const string Pending = "install", Applied = "applied", Undo = "restore", Clean = "english";
    private static readonly string[] Names = { "en_engineer1_startup.nfs", "en_engineer1.nfs" };

    private sealed class Pair {
        internal readonly string Key, Label;
        internal readonly string[] Hash;
        internal readonly long[] Length;
        internal Pair(string key, string label, long a, string shaA, long b, string shaB) {
            Key = key; Label = label; Hash = new[] { shaA, shaB }; Length = new[] { a, b };
        }
        internal long Size { get { return Length[0] + Length[1]; } }
        internal bool Matches(string[] hashes) { return Hash[0] == hashes[0] && Hash[1] == hashes[1]; }
    }

    private static readonly Pair Shipped = new Pair("ru21", "Русский инженер · 7 218 реплик",
        42815594, "1c674930cc41f4ba69f125a40b19f19129a3cc8f7f153146bb067d4fd936d2d1",
        127997600, "0724296d881a97205a769f13e067db6ba583d9c0dbdf77383eed30eb63227ff7");
    internal static string ZipBank(PackFeed.Item item) {
        for(int i=0;i<2;i++)if(item.Size==Shipped.Length[i]&&item.Hash==Shipped.Hash[i])return Names[i];
        return null;
    }
    private static readonly Pair[] BuiltIns = {
        new Pair("original", "Английский инженер",
            22254937, "9ba463b8b7935fe0db6ef8ae2da2c033910dfa7671d41fd69d606aa79f2ed1e7",
            69165625, "5a4170b7338430e0c054088e39f39ccb8dcca52439b825d962ab041dab915a65"),
        // English selected in the 1,596-slot launcher (two known input layouts).
        new Pair("en", "Английский инженер после прежнего лаунчера",
            22254937, "97f1529da535d2d00861f0429361f16b172b392504dac5cb7fa41ac1cd4eeb85",
            69165625, "17d3a740f00571e715bda4236a96e24684797fd0f41e7e011afde76a11b80885"),
        new Pair("en-alt", "Прежний набор с английскими ответами",
            22254937, "97f1529da535d2d00861f0429361f16b172b392504dac5cb7fa41ac1cd4eeb85",
            69292574, "6d045e719851e4c5745a0d777b9201389f512f7b7287e90f4d4864ab1d2c7bb6"),
        new Pair("1596", "Русский инженер · 1 596 реплик",
            25215558, "88ef0fccafcf086f0a471ee889cca5c17b90bcf78eadee158dd91bb3fe3b8868",
            70102885, "7141f58910af08b8e7b84b5d82db5ddc160123aad8448f470a1d97aeb43c9290"),
        new Pair("1596-alt", "Русский инженер · 1 596 реплик, ранний вариант",
            25215558, "34c87a7f74b3176b9c48b7d03e7fca75125095c4831e71c07a7ae1b2b92c33a8",
            70229834, "44ab8e69c12625cd4792a99ed4fe9241f60117e8df355d1faa674a2ab9a13c26"),
        new Pair("ru18", "Русский инженер · сборка 18",
            35922162, "6db588f55c22b930a2127d2dd7255b0e591fd1945234b79261ae06c83dc50ed0",
            74891645, "74cc14245400062180567a20f4a21a47a9e79bd22f2bbb7fbae710b4b3a02eaf"),
        new Pair("ru19", "Русский инженер · сборка 19",
            40922559, "7ac455e009ed8339c4f778d2edab4d1b28e28e54a276e7fc7e568d0cba034a03",
            77416952, "e4072635aa27445fdb59ae38ddfe9206945b9b68b128bbd89aab64fbabef10de"),
        new Pair("ru20", "Русский инженер · 5 840 реплик",
            42813894, "8c8dd54f5dd7a026f81c84768961b32318704ba42203f82aef32a984f9c207b8",
            98615904, "8f990d6cf0cf3afeb43d7c887f9c6484c40b916d58085011b1ac04b6514589da")
    };

    // Only a journal bound to this directory and two known bank versions
    // qualify. Never run an installer, fetch files or prompt for elevation.
    internal static bool RecoverInterrupted(string game) {
        string state=Path.Combine(game,@"audio\2025\speech\.f1ru-ink21\state");
        if(!File.Exists(state)||Running())return false;
        return Run(game,"recover",null).Interrupted;
    }

    // Explicit user choice on uninstall. No download, elevation or game writes.
    internal static void KeepForOffline(string game,int revision) {
        Run(game,"keep",null,null,revision);
    }
    internal static EngineerBankStatus Inspect(string game) { return Run(game, null, null); }
    internal static EngineerBankStatus Install(string game, string zip) { return Run(game, Pending, zip); }
    // Notification only: after both backups are verified and before any live bank is replaced.
    internal static EngineerBankStatus InstallWithProgress(string game,string zip,Action prepared) {
        return Run(game,Pending,zip,prepared);
    }
    internal static EngineerBankStatus InstallObjects(string game,int revision,Action prepared) {
        return Run(game,Pending,null,prepared,revision);
    }
    internal static EngineerBankStatus InstallCached(string game,int revision,Action prepared) {
        return Run(game,"offline",EngineerDownload.CachePath,prepared,revision);
    }
    internal static EngineerBankStatus Restore(string game) { return Run(game, Undo, null); }

    internal static EngineerBankStatus RestoreFrom(string game, string originals) {
        return Run(game, Undo, Local(originals));
    }

    private static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidDataException(reason);
    }

    private static bool Running() {
        foreach (string name in new[] { "F1_25", "F1_25_dx12" }) {
            Process[] found = Process.GetProcessesByName(name);
            foreach (Process p in found) p.Dispose();
            if (found.Length != 0) return true;
        }
        return false;
    }

    private static void Closed() {
        Require(!Running(), "Закройте F1 25, затем повторите операцию с озвучкой.");
    }

    private static EngineerBankStatus Run(string game, string action, string zip, Action prepared=null,int revision=1) {
        using (Mutex gate = new Mutex(false, LockName)) {
            bool locked;
            try { locked = gate.WaitOne(0); }
            catch (AbandonedMutexException) { locked = true; }
            Require(locked, "Проверка или замена озвучки уже выполняется. Повторите позже.");
            try {
                using (var pins = new Directories()) {
                    var feed=PackFeed.Load();
                    var op = new Session(pins,Local(game),feed,EngineerDownload.Objects);
                    EngineerBankStatus s = op.ReadStatus();
                    if (action == null) return s;
                    if (action=="recover") {
                        if(s.Interrupted)op.RecoverInstall();
                        return s;
                    }
                    Closed();
                    if (action=="offline") {
                        return FromCache(pins,Local(game),feed,EngineerDownload.Objects,zip,s,revision,prepared);
                    }
                    if (action=="keep") {
                        Require(s.Installed&&!s.Interrupted&&s.Offer!=null&&s.Offer.Rev==revision,
                            "Озвучка изменилась. Повторите проверку перед удалением.");
                        op.MirrorForOffline();
                        return s;
                    }
                    if (action == Undo) {
                        Require(s.CanRestore || (s.NeedsOriginal && zip!=null) || (s.Original && s.Cleanup), s.Message);
                        return op.Remove(zip);
                    }
                    if (s.Installed) return s;
                    Require(s.CanInstall, s.Message);
                    Require((s.Offer==null?1:s.Offer.Rev)==revision,"Изменился набор озвучки. Повторите проверку.");
                    return op.Install(s.Offer==null?Local(zip):null,prepared);
                }
            } finally { gate.ReleaseMutex(); }
        }
    }

    // An explicit offline choice may use an already verified local revision
    // on an English pair only. This never changes or downgrades the signed index,
    // never accepts a path from the CLI, and never replaces a newer voice.
    static EngineerBankStatus FromCache(Directories pins,string game,PackFeed feed,string store,
            string archive,EngineerBankStatus live,int revision,Action prepared) {
        Require(live.Original&&live.CanInstall&&!live.GameRunning&&!live.Interrupted&&
            feed.Latest!=null&&revision>=1&&revision<feed.Latest.Rev,
            "Установить прежний пакет можно только поверх оригинальной английской пары.");
        var chosen=new PackFeed();
        foreach(var entry in feed.Voices)if(entry.Rev<=revision)chosen.Voices.Add(entry);
        Require((chosen.Latest==null?1:chosen.Latest.Rev)==revision,"Неизвестная ревизия офлайн-пакета.");
        var local=new Session(pins,game,chosen,store);
        var status=local.ReadStatus();
        Require(status.Original&&status.CanInstall&&!status.GameRunning&&!status.Interrupted,
            "Исходные аудиобанки изменились. Повторите проверку.");
        return local.Install(revision==1?Local(archive):null,prepared);
    }
    private static string Local(string path) {
        Require(!String.IsNullOrWhiteSpace(path) && path.Length > 3 && path[1] == ':' &&
            (path[2] == '\\' || path[2] == '/') && path.IndexOf(':', 2) == -1,
            "Выберите полный путь на локальном диске.");
        string p = Path.GetFullPath(path).TrimEnd('\\');
        Require(p.Length > 3 && new DriveInfo(Path.GetPathRoot(p)).DriveType == DriveType.Fixed,
            "Для озвучки требуется локальный диск.");
        return p;
    }

    // Open directory entries themselves (no following junctions) and pin all
    // parents without FILE_SHARE_DELETE until the transaction is over.
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, High, Low, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share,
        IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError=true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);

    private static Exception NativeError(string path, int code) {
        var inner = new Win32Exception(code);
        string message = "Озвучка: " + Path.GetFileName(path) + ". Windows " + code + ": " + inner.Message;
        if (code == 5) return new UnauthorizedAccessException(message, inner);
        return new IOException(message, inner);
    }

    private static SafeFileHandle Open(string path, bool dir, bool optional) {
        const uint OpenReparse = 0x00200000, BackupSemantics = 0x02000000;
        SafeFileHandle h = CreateFile(path, dir ? 128u : 0x80000000u, dir ? 3u : 1u,
            IntPtr.Zero, 3, OpenReparse | (dir ? BackupSemantics : 0u), IntPtr.Zero);
        try {
            if (h.IsInvalid) {
                int code = Marshal.GetLastWin32Error();
                if (optional && (code == 2 || code == 3)) { h.Dispose(); return null; }
                throw NativeError(path, code);
            }
            FileInfoNative info;
            if (!GetFileInformationByHandle(h, out info)) throw NativeError(path, Marshal.GetLastWin32Error());
            Require((info.Attributes & 0x410u) == (dir ? 16u : 0u) && (dir || info.Links == 1),
                "Ссылки, точки повторной обработки и подмены файлов не поддерживаются: " + Path.GetFileName(path));
            return h;
        } catch { h.Dispose(); throw; }
    }

    private sealed class Directories : IDisposable {
        private readonly List<SafeFileHandle> handles = new List<SafeFileHandle>();
        internal void Pin(string path) {
            string at = Path.GetPathRoot(path);
            foreach (string part in path.Substring(at.Length).Split('\\')) {
                if (part.Length == 0) continue;
                at = Path.Combine(at, part);
                handles.Add(Open(at, true, false));
            }
        }
        internal void Add(SafeFileHandle handle) { handles.Add(handle); }
        public void Dispose() {
            for (int i=handles.Count-1; i>=0; --i) handles[i].Dispose();
        }
    }

    private static FileStream Read(string path, bool optional = false) {
        SafeFileHandle h = Open(path, false, optional);
        if (h == null) return null;
        try { return new FileStream(h, FileAccess.Read, 131072); }
        catch { h.Dispose(); throw; }
    }

    private static string Digest(Stream stream) {
        using (SHA256 hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    private static string Identity(string path, bool optional = false) {
        using (var f = Read(path, optional)) {
            if (f == null) return null;
            if (f.Length <= 0 || f.Length > Shipped.Size) return "wrong-size";
            return Digest(f);
        }
    }

    private static void CopyExact(Stream source, string path, long length, string hash) {
        using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
            byte[] buffer = new byte[131072];
            int count;
            while ((count = source.Read(buffer, 0, buffer.Length)) > 0) {
                Require(f.Position + count <= length, "Превышен размер аудиобанка.");
                f.Write(buffer, 0, count);
            }
            Require(f.Position == length, "Аудиобанк неполный.");
            f.Flush(true);
        }
        Require(Identity(path) == hash, "Копия аудиобанка не прошла проверку SHA-256.");
    }

    private sealed class Session {
        private readonly Directories pins;
        private readonly string speech, store, marker, binding;
        private Pair source, previous;
        private readonly Pair[] Previous;
        private Pair Current;
        private readonly PackFeed.Voice offer;
        private readonly string objectRoot;
        private string phase;
        private bool hasStore;

        internal Session(Directories pins,string game,PackFeed catalog,string objectRoot) {
            this.objectRoot=objectRoot;
            this.pins = pins;
            var list=new List<Pair>(BuiltIns);
            offer=catalog.Latest;
            Current=Shipped;
            foreach(PackFeed.Voice release in catalog.Voices){
                var a=release.Files[0];var b=release.Files[1];
                foreach(Pair item in list)
                    Require(item.Hash[0]!=a.Hash||item.Hash[1]!=b.Hash,"Новая пара совпадает с прежней.");
                Require(Shipped.Hash[0]!=a.Hash||Shipped.Hash[1]!=b.Hash,"Повтор исходной пары.");
                list.Add(Current);
                Current=new Pair("voice"+release.Rev,"Русский инженер · r"+release.Rev,a.Size,a.Hash,b.Size,b.Hash);
            }
            Previous=list.ToArray();
            pins.Pin(game);
            using (var exe = Read(Path.Combine(game, "F1_25.exe"), true))
                Require(exe != null, "Выберите папку игры, содержащую F1_25.exe.");
            speech = Path.Combine(game, @"audio\2025\speech");
            pins.Pin(speech);
            store = Path.Combine(speech, ".f1ru-ink21");
            marker = Path.Combine(store, "state");
            using (var bytes = new MemoryStream(Encoding.UTF8.GetBytes(game.ToUpperInvariant())))
                binding = Digest(bytes);
            PinStore();
        }
        private string Live(int i) { return Path.Combine(speech, Names[i]); }
        private string Backup(Pair p, int i) { return Path.Combine(store, p.Key + "." + i + ".bak"); }
        private string Temp() { return Path.Combine(store, Guid.NewGuid().ToString("N") + ".tmp"); }

        private void Space(long bytes) {
            long need = bytes + 16L * 1024 * 1024;
            Require(new DriveInfo(Path.GetPathRoot(speech)).AvailableFreeSpace >= need,
                "Недостаточно места на диске с игрой. Требуется " + ((need + 1048575) / 1048576) + " МБ.");
        }

        private string State(Pair p, string step) {
            return "F1RU-7218/1 " + binding + " " + p.Key + " " + step+
                (Current==Shipped||step==Applied?"":" to:"+Current.Key);
        }

        private string Load() {
            if (!hasStore) return null;
            using (var f = Read(marker, true)) {
                if (f == null) return null;
                Require(f.Length > 0 && f.Length <= 128, "Неизвестный формат журнала озвучки.");
                using (var reader = new StreamReader(f, Encoding.ASCII, false)) return reader.ReadToEnd();
            }
        }

        // No journal field is ever used as a path or trusted digest.
        private void Journal(Pair p, string step) {
            string file = Temp();
            try {
                using (var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    byte[] data = Encoding.ASCII.GetBytes(State(p, step));
                    f.Write(data, 0, data.Length);
                    f.Flush(true);
                }
                string expected = phase == null ? null : State(previous, phase);
                Require(Load() == expected, "Журнал озвучки изменился во время операции.");
                if (expected == null) File.Move(file, marker); else File.Replace(file, marker, null);
                previous = p;
                phase = step;
                Require(Load() == State(p, step), "Не удалось проверить журнал озвучки.");
            } finally { CleanTemp(file); }
        }

        private static void CleanTemp(string file) {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private string[] Hashes() {
            return new[] { Identity(Live(0), true), Identity(Live(1), true) };
        }
        private bool BackupsOK() {
            return Identity(Backup(previous, 0), true) == previous.Hash[0] &&
                   Identity(Backup(previous, 1), true) == previous.Hash[1];
        }
        private bool Recoverable(string[] h) {
            if (previous == null) return false;
            for (int i=0; i<2; ++i)
                if (h[i] != previous.Hash[i] && h[i] != Current.Hash[i]) return false;
            return Current.Matches(h) || phase == Pending || phase == Undo;
        }

        // The original game bytes are the only uninstall target. The previous
        // selection in r6 may itself be Russian and is NOT an English backup.
        private static Pair Stock { get { return BuiltIns[0]; } }
        private string[] english;
        private string englishSource;
        private SafeFileHandle storeHandle;
        private void PinStore() {
            storeHandle = Open(store, true, true);
            hasStore = storeHandle != null;
            if (hasStore) pins.Add(storeHandle);
        }
        private void CreateStore() {
            if (hasStore) return;
            Directory.CreateDirectory(store);
            PinStore();
            Require(hasStore, "Не удалось подготовить папку резервных копий.");
        }
        private bool AcceptEnglish(string[] files, string kind) {
            for (int i=0; i<2; ++i) {
                using (var f = Read(files[i], true)) {
                    if (f == null || f.Length != Stock.Length[i] || Digest(f) != Stock.Hash[i]) return false;
                }
            }
            english = files;
            englishSource = kind;
            return true;
        }
        private bool TryDirectory(string folder, string prefix, string kind) {
            if (!Directory.Exists(folder)) return false;
            using (var dir = new Directories()) {
                dir.Pin(folder);
                string[] files = { Path.Combine(folder,prefix+Names[0]), Path.Combine(folder,prefix+Names[1]) };
                if (!AcceptEnglish(files,kind)) return false;
                // Re-pin for the transaction. Both files are opened again and
                // verified during the copy; a candidate is never a trusted path.
                pins.Pin(folder);
                return true;
            }
        }
        private bool FindLegacyEnglish() {
            // An older version saved originals in ProgramData, before the
            // per-game .f1ru-ink21 directory existed. Ignore state.json paths.
            try {
                string baseDir=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (String.IsNullOrEmpty(baseDir)) return false;
                string parent=Local(Path.Combine(baseDir,@"Karsvein\F1EngineerVoice\installations",binding,"transactions"));
                if (!Directory.Exists(parent)) return false;
                using (var dirs = new Directories()) {
                    dirs.Pin(parent);
                    int attempts=0;
                    foreach (string d in Directory.EnumerateDirectories(parent)) {
                        Guid tx;
                        if (!Guid.TryParseExact(Path.GetFileName(d),"N",out tx)) continue;
                        if (++attempts>128) break;
                        try {
                            if (TryDirectory(d,"before-","архив предыдущего лаунчера")) return true;
                        } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (InvalidDataException) { }
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (InvalidDataException) { }
            return false;
        }
        private void SelectOriginals(string folder) {
            folder=Local(folder);
            Require(TryDirectory(folder,"","выбранная папка") ||
                    TryDirectory(folder,"before-","выбранная резервная копия") ||
                    TryDirectory(Path.Combine(folder,@"audio\2025\speech"),"","копия игры"),
                "В этой папке нет двух проверенных английских файлов en_engineer1.nfs и en_engineer1_startup.nfs. Игра не изменена.");
        }
        private bool StockBackup() {
            return hasStore && AcceptEnglish(new[]{Backup(Stock,0),Backup(Stock,1)}, "резервная копия лаунчера");
        }
        private bool IsCleanupPair(string[] h) {
            if (phase!=Clean || previous==null) return false;
            for (int i=0;i<2;++i)
                if (h[i]!=Stock.Hash[i] && h[i]!=previous.Hash[i] && h[i]!=Current.Hash[i]) return false;
            return true;
        }
        private IEnumerable<string> OwnedTemps() {
            foreach(string file in Directory.EnumerateFiles(store,"*.tmp")) {
                Guid id;
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out id)) continue;
                string digest;
                try { digest=Identity(file,true); }
                catch (InvalidDataException) {continue;}
                bool owned=Array.IndexOf(Current.Hash,digest)>=0;
                foreach(Pair p in Previous) owned |= Array.IndexOf(p.Hash,digest)>=0;
                if (owned) yield return file;
            }
        }
        private bool HasLeftovers() {
            if (!hasStore) return false;
            if (phase!=null) return true;
            foreach (Pair p in Previous) for (int i=0;i<2;++i)
                if (Identity(Backup(p,i),true)==p.Hash[i]) return true;
            foreach (string file in OwnedTemps()) return true;
            return Directory.GetFileSystemEntries(store).Length==0;
        }
        internal void RecoverInstall() {
            Require(phase==Pending||phase==Undo,"Нет незавершённой установки.");
            UndoInstall();
        }
        private long Bytes(string name) {
            using(var stream=Read(name,true))return stream==null?0:stream.Length;
        }
        internal EngineerBankStatus ReadStatus() {
            string[] h=Hashes();
            string note=Load();
            // A later signed update must not change the target of a pending undo.
            if(note!=null&&!note.EndsWith(" "+Applied,StringComparison.Ordinal)){
                if(!note.Contains(" to:"))Current=Shipped;
                else foreach(Pair prior in Previous)
                    if(note.EndsWith(" to:"+prior.Key,StringComparison.Ordinal)&&prior.Key.StartsWith("voice",StringComparison.Ordinal))Current=prior;
            }
            foreach (Pair p in Previous) if (p!=Current&&p.Matches(h)) source=p;
            var s=new EngineerBankStatus{Installed=Current.Matches(h),Original=Stock.Matches(h),GameRunning=Running()};
            for(int i=0;i<2;i++) {
                s.LiveBytes+=Bytes(Live(i));
                if(hasStore)foreach(Pair p in Previous)s.BackupBytes+=Bytes(Backup(p,i));
            }
            s.Offer=offer;
            Pair observed=s.Installed?Current:source;
            if(observed!=null){s.PairId=observed.Key;s.PairName=observed.Label;}
            if(Shipped.Matches(h))s.ActiveRevision=1;
            else if(s.Installed&&offer!=null&&Current.Key=="voice"+offer.Rev)s.ActiveRevision=offer.Rev;
            else if(source!=null&&source.Key.StartsWith("voice",StringComparison.Ordinal)){
                int rev;
                if(Int32.TryParse(source.Key.Substring(5),out rev))s.ActiveRevision=rev;
            }
            for(int i=0;i<2;i++)if(h[i]!=Current.Hash[i])s.ChangedMask|=1<<i;
            if (note!=null) {
                foreach (Pair p in Previous)
                    foreach (string step in new[]{ Pending, Applied, Undo, Clean })
                        if (note==State(p,step)) {previous=p;phase=step;}
                if (note==State(Current,Clean)) {previous=Current;phase=Clean;}
                if (previous==null) {
                    s.JournalInvalid=true;
                    s.Message="Журнал озвучки повреждён или относится к другой папке. Замена остановлена.";
                    return s;
                }
            }
            s.PendingChange=phase==Pending||phase==Undo;
            s.Interrupted=(phase==Pending||phase==Undo)&&!s.GameRunning&&Recoverable(h)&&BackupsOK();
            if (s.Original) {
                s.Cleanup=HasLeftovers();
                s.CanInstall=true;
                s.Message="Установлена оригинальная английская озвучка. Оба файла проверены.";
            } else if (s.Installed || source!=null || Recoverable(h) || IsCleanupPair(h)) {
                bool found=(previous!=null && StockBackup()) || FindLegacyEnglish();
                s.BackupVerified=found;
                s.CanRestore=found;
                s.CanInstall=source!=null && found && phase!=Clean;
                s.NeedsOriginal=!found;
                string kind=s.Installed?Current.Label:source!=null?source.Label:"Замена была прервана";
                s.Message=kind+". "+(found?"Оригинал найден: "+englishSource+". Можно вернуть английскую озвучку.":
                    "Выберите папку с двумя оригинальными английскими аудиобанками. Без них удаление и замена не выполняются.");
            } else {
                s.Message=h[0]==null || h[1]==null ?
                    "Нужны оба английских аудиобанка. Проверьте язык игры и папку установки." :
                    "Неизвестная или смешанная версия банков инженера. Файлы не изменены.";
            }
            if(s.Interrupted) {
                s.CanInstall=false;
                s.Message="Обнаружена прерванная установка. Выполните восстановление перед обновлением.";
            }
            if (s.GameRunning) {
                s.CanInstall=s.CanRestore=false;
                s.Message+=" Перед изменением озвучки закройте F1 25.";
            }
            return s;
        }
        private void SaveEnglish() {
            Require(english!=null,"Не найдена проверенная английская пара.");
            for(int i=0;i<2;i++) {
                string dst=Backup(Stock,i);
                string existing=Identity(dst,true);
                if (existing==Stock.Hash[i]) continue;
                Require(existing==null,"Резервная копия изменена. Файл сохранён: "+Path.GetFileName(dst));
                string tmp=Temp();
                try {
                    using(var f=Read(english[i])) CopyExact(f,tmp,Stock.Length[i],Stock.Hash[i]);
                    File.Move(tmp,dst);
                } finally {CleanTemp(tmp);}
            }
            Require(StockBackup(),"Оригинальная озвучка не сохранилась.");
        }
        private void DropBackup(Pair p) {
            for(int i=0;i<2;i++) {
                string path=Backup(p,i);
                if (Identity(path,true)==p.Hash[i]) File.Delete(path);
            }
        }
        private void CleanupOriginal() {
            Closed();
            Require(Stock.Matches(Hashes()),"Изменились файлы игры. Очистка остановлена.");
            if (!hasStore) return;
            if (phase!=null) Require(Load()==State(previous,phase),"Изменился журнал озвучки.");
            else Require(Load()==null,"Появился журнал другой установки.");
            // No recursive delete: keep unknown files, links and mismatched backups.
            foreach(Pair p in Previous) DropBackup(p);
            foreach(string file in OwnedTemps()) File.Delete(file);
            if (phase!=null) {
                Require(Load()==State(previous,phase),"Изменился журнал озвучки.");
                File.Delete(marker);
            }
            if(Directory.GetFileSystemEntries(store).Length==0) {
                storeHandle.Dispose();
                Directory.Delete(store,false);
                hasStore=false;
            }
        }
        internal EngineerBankStatus Remove(string selected) {
            var start=Hashes();
            if(!Stock.Matches(start)) {
                if(selected!=null) SelectOriginals(selected);
                Require(english!=null,"Сначала выберите проверенные оригиналы.");
                Closed();
                Space(Stock.Size+(hasStore && previous!=null && StockBackup()?0:Stock.Size));
                CreateStore();
                SaveEnglish();
                Pair origin=source??(Current.Matches(start)?Current:previous);
                Require(origin!=null,"Нет проверенной пары для удаления.");
                var stage=new[]{Temp(),Temp()};
                var rollback=new[]{Temp(),Temp()};
                try {
                    for(int i=0;i<2;i++) {
                        if(start[i]==Stock.Hash[i]) continue;
                        using(var f=Read(Backup(Stock,i)))CopyExact(f,stage[i],Stock.Length[i],Stock.Hash[i]);
                    }
                    var current=Hashes();
                    Require(start[0]==current[0] && start[1]==current[1],"Игра изменилась до удаления.");
                    Closed();
                    Journal(origin,Clean);
                    for(int i=0;i<2;i++) {
                        if(start[i]==Stock.Hash[i]) continue;
                        Require(Identity(stage[i])==Stock.Hash[i] && Identity(Live(i))==start[i],
                            "Аудиобанк изменился перед возвратом: "+Names[i]);
                        Closed();
                        File.Replace(stage[i],Live(i),rollback[i]);
                        Require(Identity(Live(i))==Stock.Hash[i],"Не удалось проверить "+Names[i]);
                    }
                    Require(Stock.Matches(Hashes()),"Английская озвучка не подтверждена.");
                } catch (Exception failure) {
                    try {
                        for(int i=1;i>=0;i--)
                            if(File.Exists(rollback[i]) && Identity(rollback[i])==start[i] && Identity(Live(i))==Stock.Hash[i])
                                Replace(i,rollback[i],Stock.Hash[i],start[i]);
                    } catch (Exception retry) {
                        throw new IOException("Удаление прервано. Закройте игру и повторите возврат английской озвучки.",new AggregateException(failure,retry));
                    }
                    throw;
                } finally {
                    foreach(string file in stage)CleanTemp(file);
                    foreach(string file in rollback)CleanTemp(file);
                }
            }
            CleanupOriginal();
            Require(Stock.Matches(Hashes()),"Английский комплект изменён во время проверки.");
            return new EngineerBankStatus{Original=true,CanInstall=true,
                Message="Оригинальная английская озвучка восстановлена. Оба файла совпали с оригиналами по SHA-256."};
        }

        private bool NeedsBackup(int i) {
            if (!hasStore) return true;
            string existing = Identity(Backup(source, i), true);
            Require(existing == null || existing == source.Hash[i],
                "Существующая резервная копия изменена: " + Names[i]);
            return existing == null;
        }

        private void SaveBackup(int i) {
            string path = Backup(source, i);
            if (NeedsBackup(i)) {
                string tmp = Temp();
                try {
                    using (var f = Read(Live(i))) CopyExact(f, tmp, source.Length[i], source.Hash[i]);
                    File.Move(tmp, path);
                } finally { CleanTemp(tmp); }
            }
            Require(Identity(path) == source.Hash[i], "Не удалось проверить резервную копию: " + Names[i]);
        }

        private void Replace(int i, string temp, string from, string to) {
            Require(Identity(temp) == to && Identity(Live(i)) == from,
                "Аудиобанк изменился перед заменой: " + Names[i]);
            Closed();
            File.Replace(temp, Live(i), null);
            Require(Identity(Live(i)) == to, "Установленный файл не прошёл проверку: " + Names[i]);
        }

        // A delta update can leave one bank only in the game. Materialise a
        // verified offline pair before replacing that last copy with English.
        internal void MirrorForOffline() {
            Require(offer!=null&&Current.Key=="voice"+offer.Rev&&Current.Matches(Hashes()),
                "Сохранение кэша: установленные банки изменились.");
            for(int i=0;i<2;i++){
                var item=offer.Files[i];
                string from=Live(i),dest=Path.Combine(objectRoot,item.FileName);
                Resumable.Ensure(dest,item.Size,item.Hash,delegate(long offset,CancellationToken ct){
                    var input=Read(from);
                    try {
                        Require(input.Length==item.Size,"Не совпадает размер установленного банка.");
                        // A local sequential copy is cheaper and more reliable
                        // than reusing any untrusted partial from a previous run.
                        return new Resumable.Reply(200,item.Size,null,input);
                    }catch {input.Dispose();throw;}
                },null,CancellationToken.None,0);
                Require(Identity(dest)==item.Hash,"Не удалось сохранить автономный комплект озвучки.");
            }
        }

        private void Prepare(string zip, string[] stage) {
            if(offer!=null){
                Require(zip==null&&Current.Key=="voice"+offer.Rev,"Сначала завершите восстановление озвучки.");
                Closed();
                long required=source==Stock?0:Stock.Size;
                for(int i=0;i<2;i++){
                    if(NeedsBackup(i))required+=source.Length[i];
                    if(source.Hash[i]!=Current.Hash[i])required+=Current.Length[i];
                }
                Space(required);CreateStore();
                pins.Pin(objectRoot);
                for(int i=0;i<2;i++){
                    if(source.Hash[i]==Current.Hash[i])continue;
                    using(var input=Read(Path.Combine(objectRoot,offer.Files[i].FileName)))
                        CopyExact(input,stage[i],Current.Length[i],Current.Hash[i]);
                }
            }else{
            pins.Pin(Path.GetDirectoryName(zip));
            using (var f = Read(zip)) {
                Require(f.Length == PackBytes && Digest(f) == PackSha256,
                    "Архив озвучки не прошёл проверку размера или SHA-256. Скачайте его заново.");
                f.Position = 0;
                using (var z = new ZipArchive(f, ZipArchiveMode.Read, true)) {
                    Require(z.Entries.Count == 2, "Ожидались только два аудиобанка инженера.");
                    for (int i=0; i<2; ++i) {
                        var entry = z.GetEntry(Names[i]);
                        Require(entry != null && entry.FullName == Names[i] && entry.Length == Current.Length[i],
                            "В архиве отсутствует нужный банк: " + Names[i]);
                    }
                    Closed();
                    long need = Current.Size+(source==Stock?0:Stock.Size);
                    for (int i=0; i<2; ++i)
                        if (NeedsBackup(i)) need += source.Length[i];
                    Space(need);
                    CreateStore();
                    for (int i=0; i<2; ++i)
                        using (var s = z.GetEntry(Names[i]).Open())
                            CopyExact(s, stage[i], Current.Length[i], Current.Hash[i]);
                }
            }
            }
            if (source!=Stock) SaveEnglish();
            SaveBackup(0);
            SaveBackup(1);
            Require(source.Matches(Hashes()), "Во время подготовки файлы игры изменились.");
        }

        internal EngineerBankStatus Install(string zip, Action prepared) {
            string[] stage = { Temp(), Temp() };
            bool started = false;
            try {
                Prepare(zip, stage);
                if (prepared!=null) prepared();
                Closed();
                Journal(source, Pending);
                started = true;
                for (int i=0; i<2; ++i)
                    if(source.Hash[i]!=Current.Hash[i])Replace(i, stage[i], source.Hash[i], Current.Hash[i]);
                Require(Current.Matches(Hashes()) && BackupsOK(), "Проверка комплекта после установки не пройдена.");
                Require(StockBackup(),"Нет проверенной копии оригинальной английской озвучки.");
                Journal(Stock, Applied);
                // Commit is complete. An orphaned old backup is housekeeping,
                // not a reason to roll a verified upgrade back to English.
                if (source!=Stock) {
                    try {DropBackup(source);}
                    catch(IOException) { }
                    catch(UnauthorizedAccessException) { }
                }
                return new EngineerBankStatus { Installed=true, CanRestore=true, BackupVerified=true,
                    PairId=Current.Key, PairName=Current.Label,
                    Message="Установлены и проверены 7 218 реплик. Сохранена оригинальная английская озвучка." };
            } catch (Exception failure) {
                if (started) {
                    // Release any unconsumed staged bank before attempting
                    // to undo a partial install on a nearly full drive.
                    foreach (string file in stage) CleanTemp(file);
                    try { UndoInstall(); }
                    catch (Exception retry) {
                        throw new IOException("Установка остановлена: " + failure.Message +
                            " Закройте игру и повторите восстановление: " + retry.Message,
                            new AggregateException(failure, retry));
                    }
                }
                throw;
            } finally {
                if (hasStore) foreach (string file in stage) CleanTemp(file);
            }
        }

        // Either bank may already have been restored if an earlier process
        // stopped. A third hash is never overwritten, even during recovery.
        private void UndoInstall() {
            string[] h = Hashes();
            Require(Recoverable(h) && BackupsOK(), "Банки или резервные копии изменились. Откат остановлен.");
            Closed();
            if (!previous.Matches(h)) {
                long need = 0;
                for (int i=0; i<2; ++i)
                    if (h[i] != previous.Hash[i]) need += previous.Length[i];
                Space(need);
                Journal(previous, Undo);
                for (int i=1; i>=0; --i) {
                    if (h[i] == previous.Hash[i]) continue;
                    string tmp = Temp();
                    try {
                        using (var f = Read(Backup(previous, i))) CopyExact(f, tmp, previous.Length[i], previous.Hash[i]);
                        Replace(i, tmp, Current.Hash[i], previous.Hash[i]);
                    } finally { CleanTemp(tmp); }
                }
            }
            Require(previous.Matches(Hashes()), "Восстановление не завершено. Повторите его перед запуском игры.");
            Require(Load() == State(previous, phase), "Журнал озвучки был изменён.");
            // When reverting a failed upgrade the old Russian voice is still
            // active. Keep the binding to its verified *English* backup alive.
            if (Stock.Matches(Hashes())) {
                File.Delete(marker);
                phase=null;
                CleanupOriginal();
            }else{
                Require(StockBackup(),"Не найдена исходная английская копия.");
                Pair restored=previous;
                Journal(Stock,Applied);
                if(restored!=Stock)DropBackup(restored);
            }
        }
    }
}
