// Build separately: csc /nologo /platform:x64 /warnaserror+ tests/InkVoiceTests.cs
//   InkVoiceTests.exe --offline Launcher.exe EMPTY_DIRECTORY LOCAL_RELEASE_ZIP
//   InkVoiceTests.exe --github  Launcher.exe EMPTY_DIRECTORY
// The download and caching code is loaded from the named compiled launcher.
// Never opens the UI, any game file or the actual LocalAppData cache.
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using Progress = System.Action<string,long>;
using Transfer = System.Action<System.IO.Stream,System.Action<string,long>,System.Threading.CancellationToken>;

internal static class InkVoiceTests
{
    private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private delegate bool Fetch(string path, Transfer transfer, Progress progress, CancellationToken token);
    private delegate FileStream Check(string path, CancellationToken token);
    private delegate void Copy(Stream input, Stream output, Progress progress, CancellationToken token);
    private static int checks;

    private static void Assert(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        checks++;
    }

    private static void Reject<T>(Action test, string label) where T : Exception
    {
        try { test(); }
        catch (T) { checks++; return; }
        throw new InvalidOperationException(label);
    }

    private static int Main(string[] args)
    {
        try
        {
            bool online = args.Length == 3 && args[0] == "--github";
            if (!online && !(args.Length == 4 && args[0] == "--offline")) return 2;
            string dir = Path.GetFullPath(args[2]);
            Directory.CreateDirectory(dir);
            Assert(Directory.GetFileSystemEntries(dir).Length == 0, "empty test directory required");
            Assembly launcher = Assembly.LoadFrom(Path.GetFullPath(args[1]));
            Type type = launcher.GetType("EngineerDownload", true);
            Type banks = launcher.GetType("EngineerBanks", true);
            long expected = (long)banks.GetField("PackBytes", Static).GetRawConstantValue();
            string archive = Path.Combine(dir, "cache.zip");
            var ensure = (Fetch)type.GetMethod("EnsureAt", Static).CreateDelegate(typeof(Fetch));
            var verify = (Check)type.GetMethod("OpenVerified", Static).CreateDelegate(typeof(Check));
            var receive = (Transfer)type.GetMethod("Receive", Static).CreateDelegate(typeof(Transfer));
            var copy = (Copy)type.GetMethod("CopyBounded", Static).CreateDelegate(typeof(Copy));
            var allowed = (Func<Uri,bool>)type.GetMethod("Allowed", Static).CreateDelegate(typeof(Func<Uri,bool>));
            var token = CancellationToken.None;
            foreach (string host in new[] { "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com" })
                Assert(allowed(new Uri("https://" + host + "/test")), "listed host");
            foreach (string uri in new[] { "http://github.com/", "https://github.com.example.com/", "https://github.com:8080/",
                    "https://example.com@github.com/", "https://github.com@other.example/", "https://raw.githubusercontent.com/" })
                Assert(!allowed(new Uri(uri)), "bad redirect");
            int transfers = 0;
            long last = 0;
            Progress progress = delegate(string stage, long bytes)
            {
                if (stage == "download")
                {
                    if (bytes == 0) last = 0;
                    if (bytes < last || bytes > expected) throw new InvalidDataException("invalid progress");
                    last = bytes;
                }
            };
            Transfer valid = delegate(Stream dest, Progress p, CancellationToken t)
            {
                transfers++;
                if (online) receive(dest, p, t);
                else using (var file = File.OpenRead(args[3])) copy(file, dest, p, t);
            };
            Transfer never = delegate { throw new InvalidOperationException("cache missed"); };
            if (!online)
            {
                using (var stop = new CancellationTokenSource())
                {
                    Reject<OperationCanceledException>(delegate {
                        ensure(archive, delegate(Stream dest, Progress p, CancellationToken t) {
                            dest.WriteByte(1); stop.Cancel();
                        }, progress, stop.Token);
                    }, "cancel");
                }
                Assert(Directory.GetFileSystemEntries(dir).Length == 0, "partial removed after cancel");
                Reject<InvalidDataException>(delegate {
                    ensure(archive, delegate(Stream dest, Progress p, CancellationToken t) {
                        using (var shortData = new MemoryStream(new byte[] { 1, 2, 3 })) copy(shortData, dest, p, t);
                    }, progress, token);
                }, "truncated response");
                Assert(Directory.GetFileSystemEntries(dir).Length == 0, "partial removed after truncation");
                Reject<InvalidDataException>(delegate {
                    ensure(archive, delegate(Stream dest, Progress p, CancellationToken t) {
                        dest.SetLength(expected);
                    }, progress, token);
                }, "wrong hash");
                Assert(Directory.GetFileSystemEntries(dir).Length == 0, "corrupt response not published");
            }

            Assert(!ensure(archive, valid, progress, token), "cache miss");
            Assert(last == expected && transfers == 1, "transfer length");
            using (FileStream f = verify(archive, token))
                Assert(f.Length == expected && f.Position == 0, "verified read lease");
            Assert(ensure(archive, never, progress, token), "no network on cache hit");
            if (!online)
            {
                using (var f = new FileStream(archive, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    f.Position = f.Length / 2;
                    int prior = f.ReadByte();
                    f.Position--;
                    f.WriteByte((byte)(prior ^ 1));
                }
                Reject<InvalidDataException>(delegate { using (verify(archive, token)) { } }, "corruption rejected");
                Assert(!ensure(archive, valid, progress, token) && transfers == 2, "damaged cache replaced");
                Assert(ensure(archive, never, progress, token), "cache hit after repair");
                using (var f = new FileStream(archive, FileMode.Open, FileAccess.Write)) f.SetLength(expected + 1);
                Reject<InvalidDataException>(delegate { using (verify(archive, token)) { } }, "length rejected");
                Reject<InvalidDataException>(delegate { using (var f = File.OpenRead(archive)) copy(f, Stream.Null, progress, token); }, "oversize rejected");
                File.Delete(archive);
            }
            Assert(Directory.GetFiles(dir, "*.part").Length == 0, "no residual temporary downloads");
            var forget = (Action<string>)type.GetMethod("ForgetAt", Static).CreateDelegate(typeof(Action<string>));
            string pinned = (string)type.GetField("Archive", Static).GetRawConstantValue();
            string isolated = Path.Combine(dir, "voice");
            Directory.CreateDirectory(isolated);
            string owned = Path.Combine(isolated, pinned);
            string partial = owned + "." + Guid.NewGuid().ToString("N") + ".part";
            string unrelated = owned + ".personal.part";
            File.WriteAllText(unrelated,"foreign data");
            File.WriteAllText(owned,"damaged download");
            File.WriteAllText(partial,"interrupted download");
            Reject<ArgumentException>(delegate { forget(unrelated); }, "unknown file name");
            using (File.OpenRead(owned))
                Reject<IOException>(delegate { forget(owned); }, "locked cache not removed");
            Assert(File.Exists(owned) && File.Exists(partial),"locked cache unchanged");
            forget(owned);
            Assert(!File.Exists(owned) && !File.Exists(partial),"archive and partial cleaned");
            Assert(File.ReadAllText(unrelated)=="foreign data","kept other files");
            File.Delete(unrelated);
            forget(owned);
            forget(owned);
            Assert(!Directory.Exists(isolated),"idempotent removal");
            Console.WriteLine("INK_VOICE_PASS mode={0} checks={1} pack_bytes={2} transfers={3} cache_hit=verified game_writes=0",
                              online ? "github" : "offline", checks, expected, transfers);
            return 0;
        }
        catch (Exception ex)
        {
            string detail = ex.Message.IndexOf("://", StringComparison.Ordinal) >= 0 ? "redacted" : ex.Message;
            Console.Error.WriteLine("INK_VOICE_FAIL " + ex.GetType().Name + " " + detail);
            return 1;
        }
    }
}
