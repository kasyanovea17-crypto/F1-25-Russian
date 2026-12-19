using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;

// Downloads are unprivileged. Neither a URL nor a local archive path is
// accepted from the command line. The elevated process rechecks the same pin.
internal static class EngineerDownload
{
    internal const string Source = "https://github.com/kasyanovea17-crypto/F1-25-Russian/releases/download/engineer-ru-7218-v1/F1-25-Engineer-RU-7218-v1.zip";
    internal const string Archive = "F1-25-Engineer-RU-7218-v1.zip";
    private const int Chunk = 131072;

    internal static string CachePath
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(root) || !Path.IsPathRooted(root))
                throw new IOException("Папка локальных данных Windows недоступна.");
            return Path.Combine(root, "Karsvein", "F1RU", "voice", Archive);
        }
    }

    internal static bool Allowed(Uri uri)
    {
        if (uri == null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) return false;
        string host = uri.Host;
        return host == "github.com" || host == "release-assets.githubusercontent.com" ||
               host == "objects.githubusercontent.com";
    }

    private static void CheckPath(string path)
    {
        for (string p = Path.GetFullPath(path); !String.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("В пути кэша озвучки обнаружена ссылка.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    // A read lease prevents replacing the verified file while the installer
    // is reading it. Do not create, repair or download anything in this method.
    internal static FileStream OpenVerified(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckPath(path);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Chunk,
                                  FileOptions.SequentialScan);
        try
        {
            if (file.Length != EngineerBanks.PackBytes)
                throw new InvalidDataException("Размер архива озвучки не совпадает с ожидаемым.");
            using (var hash = SHA256.Create())
            {
                var block = new byte[Chunk];
                int n;
                while ((n = file.Read(block, 0, block.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    hash.TransformBlock(block, 0, n, block, 0);
                }
                hash.TransformFinalBlock(block, 0, 0);
                string digest = BitConverter.ToString(hash.Hash).Replace("-", "");
                if (!String.Equals(digest, EngineerBanks.PackSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Архив озвучки не прошёл проверку SHA-256.");
            }
            token.ThrowIfCancellationRequested();
            file.Position = 0;
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static string Objects {get{return Path.Combine(Path.GetDirectoryName(CachePath),"banks-v1");}}
    internal static string ObjectPath(PackFeed.Item item){return Path.Combine(Objects,item.FileName);}
    static System.Collections.Generic.IEnumerable<string> OwnedObjects()
    {
        CheckPath(Objects);
        if(!Directory.Exists(Objects))yield break;
        var listed=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var rev in PackFeed.Load().Voices)
            foreach(var item in rev.Files){
                string dest=ObjectPath(item);
                foreach(string path in new[]{dest,Resumable.Part(dest,item.Hash)})
                    if(listed.Add(path)&&File.Exists(path)){CheckPath(path);yield return path;}
            }
    }
    // The original ZIP may be the only local copy of an unchanged object
    // after a user restores English. Reuse it instead of fetching the same bank.
    internal static bool SeedFromZip(PackFeed.Item item,string path,string archive,Action<string,long> report,CancellationToken token)
    {
        string name=EngineerBanks.ZipBank(item);
        if(name==null||!File.Exists(archive))return false;
        if(Resumable.Valid(path,item.Size,item.Hash,token))return true;
        FileStream source;
        try {source=OpenVerified(archive,token);}
        catch(InvalidDataException){return false;}
        using(source)
        using(var zip=new ZipArchive(source,ZipArchiveMode.Read,true)){
            var entry=zip.GetEntry(name);
            if(zip.Entries.Count!=2||entry==null||entry.Length!=item.Size)
                throw new InvalidDataException("Сохранённый архив не содержит нужного банка.");
            if(report!=null)report("cache",0);
            Resumable.Ensure(path,item.Size,item.Hash,delegate{
                return new Resumable.Reply(200,item.Size,null,entry.Open());
            },null,token,0);
            return true;
        }
    }
    internal static bool IsStored(PackFeed feed,int revision,string archive,Func<PackFeed.Item,string> dest)
    {
        if(revision<1||feed.Latest==null||revision>=feed.Latest.Rev)return false;
        if(revision==1)return Resumable.Valid(archive,EngineerBanks.PackBytes,EngineerBanks.PackSha256,CancellationToken.None);
        if(revision-2>=feed.Voices.Count)return false;
        var voice=feed.Voices[revision-2];
        if(voice.Rev!=revision)return false;
        foreach(var item in voice.Files)
            if(!Resumable.Valid(dest(item),item.Size,item.Hash,CancellationToken.None))return false;
        return true;
    }
    internal static void CheckStored(int revision)
    {
        if(!IsStored(PackFeed.Load(),revision,CachePath,ObjectPath))
            throw new InvalidDataException("Предыдущая озвучка записана не полностью или кэш изменился. Повторите проверку.");
    }
    internal static bool EnsureSelection(EngineerBankStatus state,Action<string,long> notify,CancellationToken token)
    {
        if(state==null||state.Offer==null)return Ensure(notify,token);
        return ObjectTransfer(state,ObjectPath,delegate(PackFeed.Item item,string file,Action<string,long> progress){
            return SeedFromZip(item,file,CachePath,progress,token)||item.Fetch(file,progress,token);
        },notify,token);
    }
    // Each object has a separate SHA-256 and partial. An unchanged live bank
    // is checked again by the installer but is neither downloaded nor replaced.
    internal static bool ObjectTransfer(EngineerBankStatus state,Func<PackFeed.Item,string> destination,
            Func<PackFeed.Item,string,Action<string,long>,bool> fetch,Action<string,long> notify,CancellationToken token)
    {
        bool cached=true;long done=0;
        for(int i=0;i<2;i++)
        {
            if((state.ChangedMask&(1<<i))==0)continue;
            token.ThrowIfCancellationRequested();
            var item=state.Offer.Files[i];
            string path=destination(item);
            if(!fetch(item,path,delegate(string phase,long value){
                if(phase=="verify"&&done+item.Size<state.TransferSize)return;
                notify(phase,done+value);
            }))cached=false;
            done+=item.Size;notify("download",done);
        }
        token.ThrowIfCancellationRequested();
        notify("verify",done);
        return cached;
    }
    internal static void CheckSelection(EngineerBankStatus state)
    {
        if(state.Offer==null){using(OpenVerified(CachePath,CancellationToken.None)){}return;}
        for(int i=0;i<2;i++){
            if((state.ChangedMask&(1<<i))==0)continue;
            var item=state.Offer.Files[i];
            if(!Resumable.Valid(ObjectPath(item),item.Size,item.Hash,CancellationToken.None))
                throw new InvalidDataException("Кэш аудиобанков не соответствует текущей ревизии.");
        }
    }
    internal static Usage CurrentUsage(EngineerBankStatus state,bool verify)
    {
        var offer=state==null?null:state.Offer;
        Usage usage=Measure(CachePath,verify&&offer==null);
        foreach(string file in OwnedObjects())usage.Other+=new FileInfo(file).Length;
        if(offer==null)return usage;
        usage.Verified=verify;
        usage.Other+=usage.Partial;usage.Partial=0;
        // With an installed pair, verify the whole *offline* set, not the
        // empty delta. A bank left untouched during an upgrade may not be cached.
        usage.Need=state.Installed?offer.Size:state.TransferSize;
        bool? zipUsable=null;
        for(int i=0;i<2;i++){
            if(!state.Installed&&(state.ChangedMask&(1<<i))==0)continue;
            var item=offer.Files[i];string path=ObjectPath(item);
            bool stored=verify&&Resumable.Valid(path,item.Size,item.Hash,CancellationToken.None);
            if(verify&&!stored&&usage.Zip==EngineerBanks.PackBytes&&EngineerBanks.ZipBank(item)!=null) {
                if(!zipUsable.HasValue)zipUsable=Resumable.Valid(CachePath,EngineerBanks.PackBytes,EngineerBanks.PackSha256,CancellationToken.None);
                stored=zipUsable.Value;
            }
            if(stored)usage.Need-=item.Size;
            else{
                usage.Verified=false;
                string part=Resumable.Part(path,item.Hash);
                CheckPath(part);
                if(File.Exists(part)){
                    long size=new FileInfo(part).Length;
                    if(size<=item.Size){usage.Other-=size;usage.Partial+=size;}
                }
            }
        }
        if(verify&&!usage.Verified&&!state.Interrupted&&state.CanInstall&&state.Original){
            PackFeed catalog=PackFeed.Load();
            for(int rev=offer.Rev-1;rev>0;rev--){
                if(rev==1&&zipUsable.HasValue?!zipUsable.Value:!IsStored(catalog,rev,CachePath,ObjectPath))continue;
                usage.StoredRevision=rev;
                break;
            }
        }
        if(verify&&!state.Original&&!state.Installed&&state.ActiveRevision>0&&
           IsStored(PackFeed.Load(),state.ActiveRevision,CachePath,ObjectPath))
           usage.StoredRevision=state.ActiveRevision;
        return usage;
    }

    internal sealed class Usage
    {
        internal long Zip,Partial,Other,Need=EngineerBanks.PackBytes;
        internal int StoredRevision;
        internal bool Verified;
        internal long Total {get{return Zip+Partial+Other;}}
        internal long Remaining {get{return Verified?0:Math.Max(0,Need-Partial);}}
    }
    internal static Usage Measure(string path,bool verify)
    {
        var result=new Usage();
        CheckPath(path);
        string dir=Path.GetDirectoryName(path);
        if(!Directory.Exists(dir))return result;
        if(File.Exists(path))
        {
            result.Zip=new FileInfo(path).Length;
            if(verify&&result.Zip==EngineerBanks.PackBytes)
                result.Verified=Resumable.Valid(path,EngineerBanks.PackBytes,EngineerBanks.PackSha256,CancellationToken.None);
        }
        string live=Resumable.Part(path,EngineerBanks.PackSha256);
        foreach(string file in Directory.EnumerateFiles(dir,Archive+".*.part"))
        {
            if(!IsPartial(file))continue;
            CheckPath(file);
            long bytes=new FileInfo(file).Length;
            if(String.Equals(live,file,StringComparison.OrdinalIgnoreCase)&&bytes<=EngineerBanks.PackBytes)
                result.Partial=bytes;
            else result.Other+=bytes;
        }
        return result;
    }

    internal static bool CacheExists
    {
        get
        {
            try
            {
                string path = CachePath;
                foreach(string item in OwnedObjects())return true;
                CheckPath(path);
                if (File.Exists(path)) return true;
                string dir = Path.GetDirectoryName(path);
                if (Directory.Exists(dir))
                    foreach (string f in Directory.EnumerateFiles(dir, Archive+".*.part"))
                        if (IsPartial(f)) return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }
    }

    private static bool IsPartial(string path)
    {
        string n = Path.GetFileName(path);
        Guid id;
        return n.Length == Archive.Length + 38 &&
               n.StartsWith(Archive+".", StringComparison.Ordinal) &&
               n.EndsWith(".part", StringComparison.Ordinal) &&
               Guid.TryParseExact(n.Substring(Archive.Length+1,32),"N",out id);
    }

    // Only our pinned download and per-transfer names, never a recursive purge.
    // Runs as the interactive user, after both English banks have been verified.
    internal static void Forget()
    {
        foreach(string item in OwnedObjects()){
            using(File.Open(item,FileMode.Open,FileAccess.Read,FileShare.None)){}
            CheckPath(item);File.Delete(item);
        }
        if(Directory.Exists(Objects)&&Directory.GetFileSystemEntries(Objects).Length==0)
            Directory.Delete(Objects,false);
        ForgetAt(CachePath);
    }

    internal static void ForgetAt(string path)
    {
        if (Path.GetFileName(path)!=Archive) throw new ArgumentException("Неверное имя кэша.");
        CheckPath(path);
        string dir = Path.GetDirectoryName(path);
        if (!Directory.Exists(dir)) return;
        if (File.Exists(path))
        {
            // A corrupted old download is still owned by this cache. A mounted
            // link is rejected and an in-use partial is left for the next retry.
            using (File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)) { }
            CheckPath(path);
            File.Delete(path);
        }
        foreach (string candidate in Directory.EnumerateFiles(dir, Archive+".*.part"))
        {
            if (!IsPartial(candidate)) continue;
            CheckPath(candidate);
            using (File.Open(candidate,FileMode.Open,FileAccess.Read,FileShare.None)) { }
            CheckPath(candidate);
            File.Delete(candidate);
        }
        if (Directory.GetFileSystemEntries(dir).Length==0) Directory.Delete(dir,false);
    }

    internal static bool Ensure(Action<string, long> progress, CancellationToken token)
    {
        return Resumable.Ensure(CachePath,EngineerBanks.PackBytes,EngineerBanks.PackSha256,
            Resumable.Http(Source,Allowed),progress,token);
    }

    // The injected transfer is only for deterministic, offline cache tests.
    // All paths, including a cache hit, must match the compile-time pin.
    internal static bool EnsureAt(string path, Action<Stream, Action<string, long>, CancellationToken> transfer,
                                  Action<string, long> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckPath(path);
        if (File.Exists(path))
        {
            progress("cache", 0);
            try
            {
                using (OpenVerified(path, token)) { }
                return true;
            }
            catch (InvalidDataException) { progress("corrupt", 0); }
        }

        string directory = Path.GetDirectoryName(path);
        Directory.CreateDirectory(directory);
        CheckPath(path);
        string part = path + "." + Guid.NewGuid().ToString("N") + ".part";
        bool owned = false;
        try
        {
            using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write,
                                               FileShare.None, Chunk, FileOptions.SequentialScan))
            {
                owned = true;
                token.ThrowIfCancellationRequested();
                progress("download", 0);
                transfer(output, progress, token);
                token.ThrowIfCancellationRequested();
                output.Flush(true);
            }
            progress("verify", EngineerBanks.PackBytes);
            using (OpenVerified(part, token)) { }
            token.ThrowIfCancellationRequested();
            CheckPath(path);
            if (File.Exists(path)) File.Replace(part, path, null);
            else File.Move(part, path);
            owned = false;
            return false;
        }
        finally
        {
            if (owned)
            {
                try { File.Delete(part); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    // Stream export for the older verification tool; interactive transfers
    // always use Resumable.Ensure with an explicit length and SHA-256.
    private static void Receive(Stream output,Action<string,long> progress,CancellationToken token)
    {
        using(var input=Resumable.Http(Source,Allowed)(0,token)){
            if(input.Code!=200||(input.Length>=0&&input.Length!=EngineerBanks.PackBytes))
                throw new InvalidDataException("Ответ не является полным пакетом озвучки.");
            CopyBounded(input.Body,output,progress,token);
        }
    }
    internal static void CopyBounded(Stream input, Stream output, Action<string, long> progress, CancellationToken token)
    {
        byte[] block = new byte[Chunk];
        long count = 0;
        var clock = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int n = input.Read(block, 0, block.Length);
            if (n == 0) break;
            if (n > EngineerBanks.PackBytes - count)
                throw new InvalidDataException("Архив озвучки больше ожидаемого.");
            output.Write(block, 0, n);
            count += n;
            if (clock.ElapsedMilliseconds >= 100 || count == EngineerBanks.PackBytes)
            {
                progress("download", count);
                clock.Restart();
            }
        }
        token.ThrowIfCancellationRequested();
        if (count != EngineerBanks.PackBytes)
            throw new InvalidDataException("Загрузка прервалась. Архив получен не полностью.");
    }
}
