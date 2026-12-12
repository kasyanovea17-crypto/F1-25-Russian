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
    public bool Installed, CanInstall, CanRestore, GameRunning;
    public string Message;
}

// Only the two English engineer banks are managed. No external paths or hashes
// are accepted from a journal or a ZIP. The entire source pair must be known.
internal static class EngineerBanks {
    internal const string PackSha256 = "f1bf61c2c393aabd53a7fa3346f88579d35e4179fcba9b53746102c3541f0d03";
    internal const long PackBytes = 170813448L;
    private const string LockName = @"Global\F1RU.Ink.Engineer.7218.v1";
    private const string Pending = "install", Applied = "applied", Undo = "restore";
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

    private static readonly Pair Current = new Pair("ru21", "Русский инженер · 7 218 реплик",
        42815594, "1c674930cc41f4ba69f125a40b19f19129a3cc8f7f153146bb067d4fd936d2d1",
        127997600, "0724296d881a97205a769f13e067db6ba583d9c0dbdf77383eed30eb63227ff7");
    private static readonly Pair[] Previous = {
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

    internal static EngineerBankStatus Inspect(string game) { return Run(game, null, null); }
    internal static EngineerBankStatus Install(string game, string zip) { return Run(game, Pending, zip); }
    internal static EngineerBankStatus Restore(string game) { return Run(game, Undo, null); }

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

    private static EngineerBankStatus Run(string game, string action, string zip) {
        using (Mutex gate = new Mutex(false, LockName)) {
            bool locked;
            try { locked = gate.WaitOne(0); }
            catch (AbandonedMutexException) { locked = true; }
            Require(locked, "Проверка или замена озвучки уже выполняется. Повторите позже.");
            try {
                using (var pins = new Directories()) {
                    var op = new Session(pins, Local(game));
                    EngineerBankStatus s = op.ReadStatus();
                    if (action == null) return s;
                    Closed();
                    if (action == Undo) {
                        Require(s.CanRestore, s.Message);
                        return op.Restore();
                    }
                    if (s.Installed) return s;
                    Require(s.CanInstall, s.Message);
                    return op.Install(Local(zip));
                }
            } finally { gate.ReleaseMutex(); }
        }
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
        internal bool PinOptional(string dir) {
            SafeFileHandle h = Open(dir, true, true);
            if (h == null) return false;
            handles.Add(h);
            return true;
        }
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
            if (f.Length <= 0 || f.Length > Current.Size) return "wrong-size";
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
        private string phase;
        private bool hasStore;

        internal Session(Directories pins, string game) {
            this.pins = pins;
            pins.Pin(game);
            using (var exe = Read(Path.Combine(game, "F1_25.exe"), true))
                Require(exe != null, "Выберите папку игры, содержащую F1_25.exe.");
            speech = Path.Combine(game, @"audio\2025\speech");
            pins.Pin(speech);
            store = Path.Combine(speech, ".f1ru-ink21");
            marker = Path.Combine(store, "state");
            using (var bytes = new MemoryStream(Encoding.UTF8.GetBytes(game.ToUpperInvariant())))
                binding = Digest(bytes);
            hasStore = pins.PinOptional(store);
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
            return "F1RU-7218/1 " + binding + " " + p.Key + " " + step;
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

        internal EngineerBankStatus ReadStatus() {
            string[] h = Hashes();
            foreach (Pair p in Previous) if (p.Matches(h)) source = p;
            var s = new EngineerBankStatus { Installed=Current.Matches(h), GameRunning=Running() };
            string note = Load();
            if (note != null) {
                foreach (Pair p in Previous)
                    foreach (string step in new[] { Pending, Applied, Undo })
                        if (note == State(p, step)) { previous = p; phase = step; }
                if (previous == null) {
                    s.Message = "Журнал озвучки повреждён или относится к другой папке. Замена остановлена.";
                    return s;
                }
            }
            if (s.Installed) {
                s.CanRestore = previous != null && BackupsOK();
                s.Message = Current.Label + ". Установка не требуется." +
                    (s.CanRestore ? " Можно вернуть: " + previous.Label + "." : " Проверенной резервной копии нет.");
            } else if (source != null) {
                s.CanInstall = true;
                s.Message = source.Label + ". Можно установить 7 218 реплик.";
            } else if (Recoverable(h) && BackupsOK()) {
                s.CanRestore = true;
                s.Message = "Замена озвучки прервана. Восстановите предыдущий комплект перед запуском игры.";
            } else {
                s.Message = h[0] == null || h[1] == null ?
                    "Не найдены оба английских аудиобанка. Проверьте язык игры и папку установки." :
                    "Неизвестная или смешанная версия банков инженера. Файлы не изменены.";
            }
            if (s.GameRunning) {
                s.CanInstall = s.CanRestore = false;
                s.Message += " Перед изменением озвучки закройте F1 25.";
            }
            return s;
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

        private void Prepare(string zip, string[] stage) {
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
                    long need = Current.Size;
                    for (int i=0; i<2; ++i)
                        if (NeedsBackup(i)) need += source.Length[i];
                    Space(need);
                    if (!hasStore) {
                        Directory.CreateDirectory(store);
                        hasStore = pins.PinOptional(store);
                        Require(hasStore, "Не удалось подготовить папку резервных копий.");
                    }
                    for (int i=0; i<2; ++i)
                        using (var s = z.GetEntry(Names[i]).Open())
                            CopyExact(s, stage[i], Current.Length[i], Current.Hash[i]);
                }
            }
            SaveBackup(0);
            SaveBackup(1);
            Require(source.Matches(Hashes()), "Во время подготовки файлы игры изменились.");
        }

        internal EngineerBankStatus Install(string zip) {
            string[] stage = { Temp(), Temp() };
            bool started = false;
            try {
                Prepare(zip, stage);
                Closed();
                Journal(source, Pending);
                started = true;
                for (int i=0; i<2; ++i) Replace(i, stage[i], source.Hash[i], Current.Hash[i]);
                Require(Current.Matches(Hashes()) && BackupsOK(), "Проверка комплекта после установки не пройдена.");
                Journal(source, Applied);
                return new EngineerBankStatus { Installed=true, CanRestore=true,
                    Message="Установлены и проверены 7 218 реплик. Сохранена предыдущая озвучка: " + source.Label + "." };
            } catch (Exception failure) {
                if (started) {
                    // Release any unconsumed staged bank before attempting
                    // to undo a partial install on a nearly full drive.
                    foreach (string file in stage) CleanTemp(file);
                    try { Restore(); }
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
        internal EngineerBankStatus Restore() {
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
            File.Delete(marker);
            return new EngineerBankStatus { CanInstall=true,
                Message="Восстановлена предыдущая озвучка: " + previous.Label + ". Оба файла проверены." };
        }
    }
}
