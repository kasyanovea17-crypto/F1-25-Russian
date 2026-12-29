using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Authenticode for a read-locked, known game component. Get the signer from
// the actual verified provider state, not from a second unverified PE parse.
internal static class TextPublisher {
    [StructLayout(LayoutKind.Sequential)]
    struct TrustFile {
        public uint Size;
        public IntPtr Path, Handle, Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        public uint Size;
        public IntPtr Policy, Client;
        public uint UI, Revocation, Choice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr State, Url;
        public uint Flags, Context;
        public IntPtr SignatureSettings;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProviderCertPrefix {
        public uint Size;
        public IntPtr Certificate;
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling=true)]
    static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling=true)]
    static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data, uint index, int counterSigner, uint counterIndex);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling=true)]
    static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint index);

    internal static void RequireEA(FileStream held) {
        Guid policy = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var file = new TrustFile { Size=(uint)Marshal.SizeOf(typeof(TrustFile)) };
        // WTD_UI_NONE; WTD_REVOKE_WHOLECHAIN; WTD_CHOICE_FILE;
        // WTD_STATEACTION_VERIFY; WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT.
        var data = new TrustData { Size=(uint)Marshal.SizeOf(typeof(TrustData)),
            UI=2, Revocation=1, Choice=1, StateAction=1, Flags=0x80 };
        string error = "[WINDOWS_SIGNATURE] Не подтверждена подпись EA: "+Path.GetFileName(held.Name);
        try {
            file.Path = Marshal.StringToCoTaskMemUni(held.Name);
            file.Handle = held.SafeFileHandle.DangerousGetHandle();
            data.File = Marshal.AllocHGlobal((int)file.Size);
            Marshal.StructureToPtr(file, data.File, false);
            int status = WinVerifyTrust(new IntPtr(-1), ref policy, ref data);
            if (status!=0) throw new InvalidDataException(error+" (0x"+status.ToString("X8")+").");
            var provider = data.State==IntPtr.Zero ? IntPtr.Zero : WTHelperProvDataFromStateData(data.State);
            var signer = provider==IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvSignerFromChain(provider,0,0,0);
            var cert = signer==IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvCertFromChain(signer,0);
            if (cert==IntPtr.Zero) throw new InvalidDataException(error);
            var prefix = (ProviderCertPrefix)Marshal.PtrToStructure(cert,typeof(ProviderCertPrefix));
            if (prefix.Size<Marshal.SizeOf(typeof(ProviderCertPrefix)) || prefix.Certificate==IntPtr.Zero)
                throw new InvalidDataException(error);
            using (var x = new X509Certificate2(prefix.Certificate)) {
                string[] lines = x.SubjectName.Decode(X500DistinguishedNameFlags.UseNewLines |
                    X500DistinguishedNameFlags.DoNotUseQuotes).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                var orgs=lines.Where(s=>s.StartsWith("O=",StringComparison.Ordinal)).ToArray();
                if (orgs.Length!=1 || orgs[0]!="O=Electronic Arts, Inc.") throw new InvalidDataException(error);
            }
        } finally {
            try {
                if (data.State!=IntPtr.Zero) {
                    data.StateAction=2; // WTD_STATEACTION_CLOSE
                    WinVerifyTrust(new IntPtr(-1),ref policy,ref data);
                }
            } finally {
                if (data.File!=IntPtr.Zero) Marshal.FreeHGlobal(data.File);
                if (file.Path!=IntPtr.Zero) Marshal.FreeCoTaskMem(file.Path);
                GC.KeepAlive(held);
            }
        }
    }
}

// RuntimeLease authenticates the immutable installation contract, validates
// update history and holds the package open for the whole operation. There is
// no plugin, shell or network-based fallback for the text transaction.
internal sealed class NativeText : IDisposable {
    const string Exe="F1_25.exe", Service="EAAntiCheat.GameServiceLauncher.exe", Config="EAAntiCheat.cfg";
    const string Dat="game.dat", Publisher="Electronic Arts, Inc.";
    const string Fonts=@"2025_asset_groups\ui_package\", Languages=@"localisation\2025_russian\";
    static readonly string[] Stock={ Fonts+"fonts_japanese.erp", Fonts+"fonts_efigs_r_p.erp" };
    static readonly string[] Destinations={ Fonts+"fonts_russian.erp", Fonts+"fonts_russian_r_p.erp",
        Languages+"language_jap.lng", Languages+"language_eng.lng" };
    static readonly string[] Sources={"fonts_russian.erp","fonts_russian_r_p.erp","language.lng","language.lng"};
    static readonly string[] Empty=new string[0];
    static readonly Regex SumPattern=new Regex(@"\A[0-9a-f]{64}\z",RegexOptions.CultureInvariant);
    static bool IsHash(string s) { return s!=null && SumPattern.IsMatch(s); }
    static void Need(bool ok,string problem) { if(!ok) throw new InvalidDataException(problem); }

    sealed class Variant {
        public string sha256 {get;set;}
        public string[] previous_sha256 {get;set;}
        public string payload {get;set;}
        public string version {get;set;}
        public int records {get;set;}
    }
    class TextSet {
        public string lng {get;set;}
        public string[] previous_lng {get;set;}
        public Dictionary<string,Variant> translation_variants {get;set;}
    }
    sealed class Pinned : TextSet {
        public string payload {get;set;}
        public int records {get;set;}
        public string version {get;set;}
    }
    sealed class Manifest : TextSet {
        public string version {get;set;}
        public string text_version {get;set;}
        public string font_modified {get;set;}
        public int language_records {get;set;}
        public Profile[] native_profiles {get;set;}
        public Dictionary<string,string> payload {get;set;}
        public Dictionary<string,Pinned> language_sets {get;set;}
    }
    sealed class Range {
        public int offset {get;set;}
        public int length {get;set;}
        public string sha256 {get;set;}
        public string before {get;set;}
        public string after {get;set;}
    }
    sealed class Micro {
        public int schema {get;set;}
        public int exe_header_bytes {get;set;}
        public string exe_header_sha256 {get;set;}
        public long dat_bytes {get;set;}
        public Range[] critical_ranges {get;set;}
        public string publisher_organization {get;set;}
    }
    sealed class Asset {
        public string target {get;set;}
        public string payload {get;set;}
        public string sha256 {get;set;}
        public string[] previous_sha256 {get;set;}
    }
    sealed class Profile {
        public string platform {get;set;}
        public string game_version {get;set;}
        public string language_set {get;set;}
        public string steam_build {get;set;}
        public string exe_sha256 {get;set;}
        public string dat_original {get;set;}
        public string dat_installed {get;set;}
        public string[] accepted_dat {get;set;}
        public string backup_dir {get;set;}
        public Range[] patches {get;set;}
        public Dictionary<string,string[]> @protected {get;set;}
        public Dictionary<string,string> protected_signatures {get;set;}
        public Dictionary<string,string> stock_files {get;set;}
        public Asset[] install_files {get;set;}
        public Micro micro_compatibility {get;set;}
        public bool Known(string sum) { return sum!=null && (sum==dat_original || sum==dat_installed || (accepted_dat??Empty).Contains(sum)); }
    }
    sealed class Entry {
        public string target {get;set;}
        public string snapshot {get;set;}
        public bool? existed {get;set;}
        public string before {get;set;}
        public string after {get;set;}
    }
    sealed class Journal {
        public int schema {get;set;}
        public string root {get;set;}
        public string backup_dir {get;set;}
        public string action {get;set;}
        public string transaction {get;set;}
        public Entry[] entries {get;set;}
    }

    readonly string home,root,action,variant;
    readonly Manifest manifest;
    readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=524288, RecursionLimit=48 };
    readonly List<IDisposable> leases=new List<IDisposable>();
    readonly Dictionary<string,string> initial=new Dictionary<string,string>();
    readonly Dictionary<string,string> stockFrom=new Dictionary<string,string>();
    readonly HashSet<string> history=new HashSet<string>(StringComparer.Ordinal);
    readonly StringBuilder log=new StringBuilder();
    readonly Action<string,string> stage;
    Profile profile;
    bool catalog;
    string exeHash,languageHash,languageSource,textVersion,channel,gameVersion;
    int records;
    string Backup {get{return profile.backup_dir+"\\";}}
    string Pending {get{return Backup+"pending.json";}}
    string State {get{return Backup+"state.json";}}
    string[] Targets {get{return new[]{Dat}.Concat(Stock).Concat(Destinations).Concat(new[]{State}).ToArray();}}

    NativeText(string package,string operation,string game,string translation,Action<string,string> notify) {
        TextEngineBridge.Mutation(operation);
        Need(TranslationVariants.Valid(translation),"Неизвестный вариант перевода.");
        root=GameDirectory(game);
        home=GameTextProfiles.CanonicalPath(package);
        variant=translation;
        action=operation;
        stage=notify;
        manifest=Read<Manifest>(Path.Combine(home,"manifest.json"));
    }

    internal static string GameDirectory(string game) {
        Need(!String.IsNullOrWhiteSpace(game) && Regex.IsMatch(game,@"\A[A-Za-z]:[\\/]") &&
            game.IndexOfAny(new[]{'"','\r','\n','\0'})<0 && game.IndexOf(':',2)<0,"Нужен полный путь к папке игры.");
        string full=GameTextProfiles.CanonicalPath(game);
        Need(full.Length>3 && new DriveInfo(Path.GetPathRoot(full)).DriveType==DriveType.Fixed,
            "Выберите папку игры на локальном диске.");
        NoLinks(full);
        Need(Directory.Exists(full),"Папка игры не найдена.");
        return full;
    }
    internal static void NoLinks(string full) {
        for(string p=Path.GetFullPath(full);!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p)) {
            try { Need((File.GetAttributes(p)&FileAttributes.ReparsePoint)==0,"Ссылки и точки перенаправления не поддерживаются."); }
            catch (FileNotFoundException) {} catch (DirectoryNotFoundException) {}
        }
    }
    string At(string rel) {
        Need(!String.IsNullOrEmpty(rel) && !Path.IsPathRooted(rel) && rel.IndexOf(':')<0 &&
            !rel.Contains("..") && !rel.Contains("/"),"Неверный путь ресурса.");
        string path=Path.GetFullPath(Path.Combine(root,rel));
        Need(path.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase),"Путь выходит за папку игры.");
        NoLinks(path);
        return path;
    }
    string Payload(string name) {
        Need(Regex.IsMatch(name,@"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,100}\z") && manifest.payload.ContainsKey(name),"Неверный путь комплекта.");
        var path=Path.Combine(home,"payload",name);
        NoLinks(path);
        return path;
    }
    void Emit(string line) {
        Need(log.Length+line.Length<262144,"Журнал превысил допустимый размер.");
        log.AppendLine(line);
    }
    void Stage(string key,string label) { if(stage!=null) stage(key,label); }
    public void Dispose() {
        for(int n=leases.Count-1;n>=0;n--) leases[n].Dispose();
        leases.Clear();
    }
    T Read<T>(string path) {
        NoLinks(path);
        using(var file=File.OpenRead(path)){
            Need(file.Length>0 && file.Length<=524288,"Неверный размер данных: "+Path.GetFileName(path));
            using(var reader=new StreamReader(file,new UTF8Encoding(false,true),true))
                return json.Deserialize<T>(reader.ReadToEnd());
        }
    }
    static string Hash(string path) {
        NoLinks(path);
        Need(!Directory.Exists(path),"Вместо файла обнаружена папка: "+Path.GetFileName(path));
        return Updates.Hash(path);
    }
    string Current(string rel) {
        try { return Hash(At(rel)); }
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }
    static void Closed() {
        foreach(string name in new[]{"F1_25","F1_25_dx12"}) {
            var running=Process.GetProcessesByName(name);
            foreach(var p in running) p.Dispose();
            Need(running.Length==0,"Сначала закройте F1 25.");
        }
    }

    static bool Header(Profile p,string exe) {
        var micro=p.micro_compatibility;
        return micro!=null && micro.schema==1 && micro.publisher_organization==Publisher &&
            ResourceCompatibility.HeaderMatches(exe,micro.exe_header_bytes,micro.exe_header_sha256);
    }
    Profile Bind(string[] row,string dat) {
        Need(row.Length==5 && (row[0]=="steam" || row[0]=="ea") && row.Skip(1).All(IsHash)
            && exeHash==row[2] && (dat==row[3] || dat==row[4]) && row[3]!=row[4],"Неверная пара файлов в каталоге.");
        var source=manifest.native_profiles.Where(p=>p.exe_sha256==row[1]).ToArray();
        Need(source.Length==1 && !manifest.native_profiles.Any(p=>p.exe_sha256==exeHash && p.exe_sha256!=row[1]),
            "Каталог не может переопределить встроенный профиль.");
        var selected=source[0];
        Need(selected.game_version=="1.27" && selected.platform==row[0] && selected.micro_compatibility==null &&
            String.IsNullOrEmpty(selected.language_set) && selected.@protected.Count==3 &&
            selected.@protected.ContainsKey(Service) && selected.@protected.ContainsKey(Config) &&
            selected.@protected[Exe].SequenceEqual(new[]{selected.exe_sha256}),"Неверный шаблон каталога.");
        // Only this instance's freshly decoded profile is changed. All paths,
        // signature policy and resource ranges come solely from the pinned contract.
        selected.exe_sha256=exeHash;
        selected.@protected[Exe]=new[]{exeHash};
        selected.dat_original=row[3];
        selected.dat_installed=row[4];
        selected.accepted_dat=Empty;
        selected.backup_dir=".f1ru-v25-"+row[3];
        selected.steam_build="";
        catalog=true;
        return selected;
    }
    void ResolveMicro(string dat) {
        if(profile.Known(dat)) return;
        var a=profile.micro_compatibility;
        Need(a!=null && a.schema==1,"Неизвестное состояние game.dat. Нужен новый профиль совместимости.");
        var ranges=a.critical_ranges;
        var patches=profile.patches;
        var result=ResourceCompatibility.Analyze(At(Dat),a.dat_bytes,
            patches.Select(p=>p.offset).ToArray(),patches.Select(p=>p.before).ToArray(),patches.Select(p=>p.after).ToArray(),
            ranges.Select(r=>r.offset).ToArray(),ranges.Select(r=>r.length).ToArray(),ranges.Select(r=>r.sha256).ToArray());
        Need(result[2]==dat && (dat==result[0] || dat==result[1]),"Ресурсы изменены или находятся в смешанном состоянии.");
        profile.dat_original=result[0];
        profile.dat_installed=result[1];
        profile.accepted_dat=new[]{dat};
        profile.backup_dir=".f1ru-v25-"+result[0];
        Emit("COMPATIBILITY PASS; ресурсы перевода совпадают. Резервная копия привязана к текущему архиву.");
    }
    FileStream Keep(string rel) {
        var held=File.OpenRead(At(rel));
        leases.Add(held);
        return held;
    }
    void CheckProtected(FileStream executable) {
        bool exact127=profile.game_version=="1.27";
        var signatures=profile.protected_signatures;
        Need(profile.@protected.ContainsKey(Exe) && profile.@protected[Exe].Contains(profile.exe_sha256),
            "Неполный профиль проверки игры.");
        if(exact127 || signatures!=null) {
            Need(exact127 && profile.micro_compatibility==null && (profile.platform=="steam" || profile.platform=="ea") &&
                signatures!=null && signatures.Count==1 && signatures.ContainsKey(Service) &&
                signatures[Service]==Publisher && profile.@protected.Count==3 && profile.@protected.ContainsKey(Service) &&
                profile.@protected.ContainsKey(Config),"Неверное описание обязательной проверки подписи EA.");
        }
        foreach(string name in new[]{Exe,Service,Config}) {
            bool mandatory=profile.@protected.ContainsKey(name);
            if(!mandatory && Current(name)==null) {initial[name]=null;continue;}
            var stream=name==Exe ? executable : Keep(name);
            string sum=name==Exe ? exeHash : Hash(stream.Name);
            initial[name]=sum;
            if(!mandatory) continue;
            if(!profile.@protected[name].Contains(sum)) {
                var micro=profile.micro_compatibility;
                Need(micro!=null && micro.publisher_organization==Publisher && name!=Config,
                    "Файл не соответствует профилю совместимости; исходный файл сохранён: "+name);
                TextPublisher.RequireEA(stream);
                if(name==Exe) Need(Header(profile,stream.Name),"Индекс игровых ресурсов изменён.");
                Emit("COMPATIBILITY PASS; обновлённый подписанный файл сохранён: "+name);
            }
            if((name==Service && exact127) || (name==Exe && catalog)) {
                TextPublisher.RequireEA(stream);
                Need(Hash(stream.Name)==sum,"Файл EA изменился во время проверки.");
                if(name==Service) Emit("EA_SIGNATURE PASS; файл соответствует профилю, подпись EA подтверждена.");
            }
        }
        Need(profile.@protected.Keys.All(k=>k==Exe || k==Service || k==Config),"Профиль содержит неизвестный компонент.");
    }
    bool SelectProfile() {
        Stage("native.profile","Сопоставляем игру с локальными профилями и проверяем издателя.");
        var executable=Keep(Exe);
        exeHash=Hash(executable.Name);
        string dat=Hash(At(Dat));
        var profiles=manifest.native_profiles;
        var matches=profiles.Where(p=>p.exe_sha256==exeHash).ToArray();
        Need(matches.Length<=1,"Обнаружены неоднозначные профили игры.");
        profile=matches.FirstOrDefault();
        if(profile==null || (profile.game_version=="1.27" && profile.micro_compatibility==null && !profile.Known(dat))) {
            if(exeHash=="46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389" &&
               dat=="070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2") {
                Emit("LOCAL_STATE classic_font exe_sha256="+exeHash+" dat_sha256="+dat);
                Need(action=="prepare","[CLASSIC_FONT] Найден классический шрифт v0.28. Файлы сохранены.");
                Emit("FONT_CHECK_OK Классический шрифт v0.28 обнаружен. Файлы не изменены. Перевод и озвучка не проверялись.");
                return false;
            }
            string[] row;
            try {row=CatalogFeed.Match(home,exeHash,dat);}
            catch {Emit("CATALOG_LOOKUP_ERROR exe_sha256="+exeHash+" dat_sha256="+dat);throw;}
            if(row!=null && row.Length!=0) profile=Bind(row,dat);
            else Emit("CATALOG_MISS exe_sha256="+exeHash+" dat_sha256="+dat);
        }
        if(profile==null) {
            var internalMatches=profiles.Where(p=>String.IsNullOrEmpty(p.language_set) && Header(p,executable.Name)).ToArray();
            Need(internalMatches.Length==1,"Структура игровых ресурсов изменилась. Нужен новый профиль совместимости, файлы сохранены.");
            TextPublisher.RequireEA(executable);
            profile=internalMatches[0];
        }
        Closed();
        CheckProtected(executable);
        ResolveMicro(dat);
        Need(IsHash(profile.dat_original) && IsHash(profile.dat_installed) && profile.dat_original!=profile.dat_installed &&
            profile.Known(dat),"Состояние game.dat не распознано. Файл сохранён без изменений.");
        Need(Regex.IsMatch(profile.backup_dir,@"\A(?:\.f1ru-v24-build[0-9]+|\.f1ru-v25-[0-9a-f]{64})\z"),
            "Неверный профиль резервной копии.");
        if(catalog) Transform(At(Dat),null,dat,dat==profile.dat_original);
        Need(profile.stock_files.Count==2 && Stock.All(k=>profile.stock_files.ContainsKey(k) && IsHash(profile.stock_files[k]))
             && profile.install_files.Length==4,"Неверное описание ресурсов перевода.");
        for(int i=0;i<4;i++) {
            var file=profile.install_files[i];
            Need(file.target==Destinations[i] && file.payload==Sources[i] && IsHash(file.sha256) &&
                (file.previous_sha256??Empty).All(IsHash),"Неверный путь или контрольная сумма ресурса.");
        }
        return true;
    }
    void SelectText() {
        gameVersion=profile.game_version??"1.26";
        records=manifest.language_records;
        textVersion=manifest.text_version;
        channel="stable";
        string standard="language.lng", original="language-original-names.lng";
        TextSet set=manifest;
        Need(records==56134,"Неверный размер текущего набора текста.");
        if(!String.IsNullOrEmpty(profile.language_set)) {
            string id=profile.language_set;
            Need((id=="1.18" || id=="1.20" || id=="1.24") && gameVersion==id &&
                profile.micro_compatibility==null,"Неверный версионный профиль перевода.");
            var pinned=manifest.language_sets[id];
            standard="language-"+id+".lng";
            original="language-"+id+"-original-names.lng";
            Need(pinned.records==(id=="1.18"?56439:55991) && pinned.payload==standard,"Текст не соответствует версии игры.");
            set=pinned;
            records=pinned.records;
            textVersion=pinned.version;
            channel="pinned";
        } else Need(gameVersion=="1.26" || gameVersion=="1.27","Профиль игры не связан с набором текста.");
        languageHash=set.lng;
        languageSource=standard;
        history.Add(set.lng);
        history.UnionWith(set.previous_lng??Empty);
        foreach(var kv in set.translation_variants) {
            Need(TranslationVariants.Valid(kv.Key),"Неизвестный вариант перевода.");
            history.Add(kv.Value.sha256);
            history.UnionWith(kv.Value.previous_sha256??Empty);
        }
        Need(history.All(IsHash),"Неверная история контрольных сумм перевода.");
        if(variant==TranslationVariants.OriginalNames) {
            Variant names;
            Need(set.translation_variants.TryGetValue(variant,out names) && names.payload==original &&
                names.records==records,"Неверный набор перевода с оригинальными именами.");
            languageHash=names.sha256;
            languageSource=names.payload;
            textVersion=names.version;
        }
        Need(manifest.payload[languageSource]==languageHash && profile.install_files.Skip(2).All(f=>f.sha256==set.lng) &&
            Regex.IsMatch(textVersion,@"\A[0-9]+(?:\.[0-9]+){1,3}\z"),"Описание перевода не совпадает с комплектом.");
        if(catalog) Emit("CATALOG_PROFILE platform="+profile.platform+" template=1.27 source=signed");
    }
    void ProfileLine() {
        Emit("PROFILE game="+gameVersion+" records="+records+" text="+textVersion+" channel="+channel);
    }
    static byte[] Bytes(string s) {
        Need(!String.IsNullOrEmpty(s) && s.Length<=8192 && (s.Length&1)==0 && Regex.IsMatch(s,@"\A[0-9a-f]+\z"),
            "Неверные данные языкового ресурса.");
        var result=new byte[s.Length/2];
        for(int n=0;n<result.Length;n++)result[n]=Convert.ToByte(s.Substring(n*2,2),16);
        return result;
    }
    // Stream only the resource ranges from the embedded, pinned text layout.
    // A catalog pair is verified both ways in memory before creating any file.
    void Transform(string from,string destination,string input,bool install) {
        Need(profile.patches.Length>0 && profile.patches.Length<=512,"Неверный шаблон текста.");
        string expected=install?profile.dat_installed:profile.dat_original;
        bool legacy=!install && input!=profile.dat_original && input!=profile.dat_installed && profile.Known(input);
        using(var src=File.OpenRead(from))
        using(var dest=destination==null?Stream.Null:(Stream)new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var origin=SHA256.Create())
        using(var output=SHA256.Create()) {
            Need(src.Length>0 && src.Length<=1073741824,"Не поддерживается размер архива.");
            byte[] buffer=new byte[1024*1024];
            foreach(var range in profile.patches.Concat(new Range[]{null})) {
                long offset=range==null?src.Length:range.offset;
                Need(offset>=src.Position && offset<=src.Length,"Неверный диапазон языкового ресурса.");
                while(src.Position<offset) {
                    int n=src.Read(buffer,0,(int)Math.Min(buffer.Length,offset-src.Position));
                    if(n<=0) throw new EndOfStreamException();
                    origin.TransformBlock(buffer,0,n,null,0);
                    output.TransformBlock(buffer,0,n,null,0);
                    dest.Write(buffer,0,n);
                }
                if(range==null)break;
                byte[] old=Bytes(range.before), next=Bytes(range.after);
                Need(old.Length==next.Length && src.Position+old.Length<=src.Length,"Шаблон не соответствует размеру ресурса.");
                byte[] want=(install || input==profile.dat_original)?old:next, put=install?next:old;
                for(int j=0;j<old.Length;j++) {
                    int value=src.ReadByte();
                    Need(value>=0 && (legacy || value==want[j]),"Не совпадают исходные данные перевода.");
                    buffer[j]=(byte)value;
                }
                origin.TransformBlock(buffer,0,old.Length,null,0);
                output.TransformBlock(put,0,put.Length,null,0);
                dest.Write(put,0,put.Length);
            }
            origin.TransformFinalBlock(buffer,0,0);
            output.TransformFinalBlock(buffer,0,0);
            if(dest is FileStream)((FileStream)dest).Flush(true);
            Need(BitConverter.ToString(origin.Hash).Replace("-","").ToLowerInvariant()==input &&
                BitConverter.ToString(output.Hash).Replace("-","").ToLowerInvariant()==expected,
                "Архив не прошёл проверку контрольных сумм. Исходный файл сохранён.");
        }
    }

    void EnsureDirectory(string path) {
        NoLinks(path);
        Directory.CreateDirectory(path);
        NoLinks(path);
    }
    void WriteNew(string path,object value) {
        NoLinks(path);
        byte[] bytes=new UTF8Encoding(false,true).GetBytes(json.Serialize(value));
        Need(bytes.Length<=524288,"Слишком велик журнал операции.");
        using(var s=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
            s.Write(bytes,0,bytes.Length);
            s.Flush(true);
        }
    }
    // The source is never moved. A same-directory, verified temporary file
    // is switched into place atomically and only if the observed state still matches.
    void Put(string source,string rel,string before,string after) {
        Need(IsHash(after),"Нет проверенной суммы для копирования.");
        string target=At(rel);
        EnsureDirectory(Path.GetDirectoryName(target));
        string temp=target+".f1ru-"+Guid.NewGuid().ToString("N");
        NoLinks(source);
        bool created=false;
        try {
            using(var src=File.OpenRead(source))
            using(var dst=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                created=true;
                src.CopyTo(dst,1048576);
                dst.Flush(true);
            }
            Need(Hash(temp)==after,"Ошибка проверки копии: "+rel);
            Need(Current(rel)==before,"Файл изменился перед записью: "+rel);
            NoLinks(temp);
            if(before==null)File.Move(temp,At(rel));
            else File.Replace(temp,At(rel),null);
            created=false;
        } finally {
            if(created) { NoLinks(temp); File.Delete(temp); }
        }
    }
    void Set(string source,string rel,string before,string after) {
        if(before==after)return;
        if(after!=null)Put(source,rel,before,after);
        else {
            Need(before!=null && Current(rel)==before,"Файл изменился перед удалением: "+rel);
            File.Delete(At(rel));
        }
    }
    string AssetHash(Asset f) {return f.payload=="language.lng"?languageHash:f.sha256;}
    bool Known(Asset f,string hash) {
        return f.payload=="language.lng"?history.Contains(hash):(hash==f.sha256 || (f.previous_sha256??Empty).Contains(hash));
    }
    string Expected(string rel,string nextState) {
        if(rel==Dat)return action=="install"?profile.dat_installed:profile.dat_original;
        if(rel==State)return nextState;
        if(Stock.Contains(rel))return profile.stock_files[rel];
        return action=="install"?AssetHash(profile.install_files.Single(f=>f.target==rel)):null;
    }
    void CheckState(string file) {
        var data=Read<Dictionary<string,object>>(file);
        object schema,folder;
        Need(data!=null && data.TryGetValue("schema",out schema) && schema is int && (int)schema==24 &&
            data.TryGetValue("root",out folder) && String.Equals(folder as string,root,StringComparison.OrdinalIgnoreCase),
            "Резервная копия относится к другой установке.");
    }
    void Inventory() {
        Stage("native.verify","Проверяем архив, переводы, шрифты и резервные копии.");
        foreach(string rel in Targets)initial[rel]=Current(rel);
        Need(profile.Known(initial[Dat]),"Игра обновилась во время проверки. Повторите операцию.");
        string saved=Current(Backup+Dat);
        Need(saved==null || saved==profile.dat_original,"Исходная копия game.dat повреждена.");
        if(initial[State]!=null) CheckState(At(State));
        foreach(string rel in Stock) {
            string original=profile.stock_files[rel];
            string copy=Current(Backup+Path.GetFileName(rel));
            Need(copy==null || copy==original,"Исходный шрифт в резервной копии повреждён.");
            stockFrom[rel]=rel;
            if(initial[rel]==original)continue;
            Need(rel==Stock[0] && initial[rel]!=null && initial[rel]==manifest.font_modified,"Исходный ресурс изменён: "+rel);
            string found=null;
            foreach(string directory in new[]{".f1ru-v10",".f1ru-v10-build"+profile.steam_build,profile.backup_dir}) {
                string candidate=directory+"\\fonts_japanese.erp";
                if(Current(candidate)==original){found=candidate;break;}
            }
            Need(found!=null,"Для переноса установки нужен исходный японский шрифт. Восстановите файлы через клиент игры.");
            stockFrom[rel]=found;
        }
        foreach(var f in profile.install_files)
            Need(initial[f.target]==null || Known(f,initial[f.target]),"Файл изменён другим инструментом: "+f.target);
    }
    void VerifyImmutable() {
        foreach(string name in new[]{Exe,Service,Config})
            Need(Current(name)==initial[name],"Состояние компонентов игры изменилось во время операции: "+name);
    }
    void ClearWork(string txn) {
        Need(Regex.IsMatch(txn,TransactionPattern),"Неверная временная папка.");
        foreach(string name in new[]{"stock.dat","patched.dat","state-next.json","pending-next.json"}
            .Concat(Enumerable.Range(0,Targets.Length).Select(n=>"snapshot-"+n))) {
            string file=At(txn+"\\"+name);
            if(File.Exists(file))File.Delete(file);
        }
        string dir=At(txn);
        if(Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length==0)Directory.Delete(dir,false);
    }
    void Cleanup(string txn) {
        try {ClearWork(txn);}
        catch(Exception ex){Emit("Сохранены временные файлы операции: "+ex.Message);}
    }
    void Validate(Journal j) {
        Need(j!=null && j.schema==1 && String.Equals(root,j.root,StringComparison.OrdinalIgnoreCase) &&
            profile.backup_dir==j.backup_dir && (j.action=="install" || j.action=="restore") &&
            Regex.IsMatch(j.transaction??"",TransactionPattern) && Directory.Exists(At(j.transaction)),
            "Журнал незавершённой операции не прошёл проверку.");
        string[] names=Targets;
        Need(j.entries!=null && j.entries.Length==names.Length,"Неверный список файлов в журнале.");
        for(int i=0;i<names.Length;i++) {
            Entry e=j.entries[i];
            string name=names[i];
            Need(e!=null && e.target==name && e.snapshot=="snapshot-"+i && e.existed.HasValue &&
                (e.existed.Value?IsHash(e.before):e.before==null) && (e.after==null || IsHash(e.after)),
                "Пути или данные журнала не соответствуют комплекту.");
            At(name);
            string copy=j.transaction+"\\"+e.snapshot;
            if(e.existed.Value) Need(Current(copy)==e.before,"Повреждён снимок файла: "+name);
            if(name==Dat) {
                Need(profile.Known(e.before) && (j.action=="install"?
                    (e.after==profile.dat_installed || (profile.accepted_dat??Empty).Contains(e.after)):e.after==profile.dat_original),
                    "Неизвестный архив в журнале.");
            } else if(Stock.Contains(name)) {
                string stock=profile.stock_files[name];
                Need(e.before!=null && (e.before==stock || (name==Stock[0] && e.before==manifest.font_modified)) &&
                    e.after==stock,"Неизвестный исходный шрифт в журнале.");
            } else if(name==State) {
                Need(IsHash(e.after),"Отсутствует контрольная сумма состояния.");
                if(e.existed.Value)CheckState(At(copy));
                // Older versions left this next-state snapshot alongside the journal.
                string staged=j.transaction+"\\state-next.json";
                Need(Current(staged)==e.after,"Неверный снимок состояния операции.");
                CheckState(At(staged));
            } else {
                Asset f=profile.install_files.Single(x=>x.target==name);
                Need(e.before==null || Known(f,e.before),"Неизвестный исходный ресурс в журнале.");
                Need(j.action=="restore"?e.after==null:(f.payload=="language.lng"?history.Contains(e.after):e.after==f.sha256),
                    "Неизвестный новый ресурс в журнале.");
            }
        }
    }
    const string TransactionPattern=@"\A\.f1ru-transaction-[a-f0-9]{32}\z";
    void Recover() {
        string journalHash=Current(Pending);
        if(journalHash==null)return;
        Stage("native.recovery","Проверяем снимки прерванной установки.");
        Closed();
        Journal j=Read<Journal>(At(Pending));
        Validate(j);
        foreach(var e in j.entries) {
            string current=Current(e.target);
            Need(current==null || current==e.before || current==e.after,
                "Незавершённая операция: файл изменён извне, сохранён без изменений: "+e.target);
        }
        Closed();
        foreach(var e in j.entries) {
            string current=Current(e.target);
            Need(current==null || current==e.before || current==e.after,"Файл изменился при восстановлении: "+e.target);
            Set(At(j.transaction+"\\"+e.snapshot),e.target,current,e.before);
        }
        foreach(var e in j.entries)Need(Current(e.target)==e.before,"Ошибка восстановления: "+e.target);
        Set(null,Pending,journalHash,null);
        Cleanup(j.transaction);
        Emit("RECOVERY PASS; незавершённая операция отменена, исходное состояние восстановлено.");
    }
    Dictionary<string,object> NewState() {
        var value=new Dictionary<string,object>{
            {"schema",24},{"root",root},{"status",action},{"version",manifest.version},{"steam_build",profile.steam_build},
            {"online_verified",false},{"audio_files_changed",false},{"translation_variant",variant},
            {"language_sha256",languageHash},{"game_version",catalog?null:gameVersion},{"language_records",records},
            {"text_version",textVersion},{"update_channel",channel}
        };
        if(catalog) {value.Add("template_game_version",gameVersion);value.Add("catalog_exe_sha256",exeHash);}
        return value;
    }
    void Change() {
        string txn=".f1ru-transaction-"+Guid.NewGuid().ToString("N");
        string tmp=txn+"\\";
        Need(!Directory.Exists(At(txn)) && !File.Exists(At(txn)),"Временная папка занята.");
        EnsureDirectory(At(txn));
        bool retain=false;
        try {
            Stage("native.backup","Сохраняем и сверяем оригинал.");
            string original=Backup+Dat, patched=tmp+"patched.dat";
            if(Current(original)==null) {
                string clean=tmp+"stock.dat";
                Transform(At(Dat),At(clean),initial[Dat],false);
                Put(At(clean),original,null,profile.dat_original);
            }
            Need(Current(original)==profile.dat_original,"Исходный архив не прошёл проверку.");
            foreach(string rel in Stock) {
                string copy=Backup+Path.GetFileName(rel);
                if(Current(copy)==null)Put(At(stockFrom[rel]),copy,null,profile.stock_files[rel]);
                Need(Current(copy)==profile.stock_files[rel],"Исходный шрифт не прошёл проверку.");
            }
            if(action=="install")Transform(At(original),At(patched),profile.dat_original,true);
            string next=tmp+"state-next.json";
            WriteNew(At(next),NewState());
            string stateHash=Hash(At(next));
            var entries=new List<Entry>();
            foreach(string name in Targets) {
                string before=initial[name], saved="snapshot-"+entries.Count;
                Need(Current(name)==before,"Игра или ресурсы обновились до начала записи: "+name);
                if(before!=null)Put(At(name),tmp+saved,null,before);
                entries.Add(new Entry{target=name,snapshot=saved,existed=before!=null,before=before,after=Expected(name,stateHash)});
            }
            var j=new Journal{schema=1,root=root,backup_dir=profile.backup_dir,action=action,transaction=txn,entries=entries.ToArray()};
            string nextJournal=tmp+"pending-next.json";
            WriteNew(At(nextJournal),j);
            string journalHash=Hash(At(nextJournal));
            var recorded=Read<Journal>(At(nextJournal));
            Validate(recorded);
            Need(json.Serialize(recorded)==json.Serialize(j),"Содержимое журнала изменилось.");
            VerifyImmutable();
            foreach(var e in j.entries) Need(Current(e.target)==e.before,"Файлы изменились до начала установки.");
            Closed();
            Put(At(nextJournal),Pending,null,journalHash);
            retain=true;
            try {
                Stage("native.commit",action=="install"?"Устанавливаем текст и шрифты.":"Возвращаем исходные файлы.");
                foreach(var e in j.entries) {
                    string source=null;
                    if(e.target==Dat) source=At(action=="install"?patched:original);
                    else if(e.target==State)source=At(next);
                    else if(Stock.Contains(e.target))source=At(Backup+Path.GetFileName(e.target));
                    else if(action=="install") {
                        var f=profile.install_files.Single(x=>x.target==e.target);
                        source=Payload(f.payload=="language.lng"?languageSource:f.payload);
                    }
                    Set(source,e.target,e.before,e.after);
                }
                Stage("native.confirm","Сверяем результат и неизменность компонентов игры.");
                VerifyImmutable();
                foreach(var e in j.entries)Need(Current(e.target)==e.after,"Итоговая проверка не пройдена: "+e.target);
                Set(null,Pending,journalHash,null);
                retain=false;
            } catch(Exception failed) {
                try {
                    Need(Current(Pending)==journalHash,"Изменён журнал восстановления.");
                    Recover();
                } catch(Exception recovery) {
                    throw new InvalidDataException("[RECOVERY_REQUIRED] Ошибка записи: "+failed.Message+
                        " Снимки сохранены. Не удалось завершить откат: "+recovery.Message,recovery);
                }
                throw;
            }
        } finally {
            if(!retain) Cleanup(txn);
        }
    }

    void Execute() {
        if(!SelectProfile())return;
        SelectText();
        string mutex=Backup+"operation.lock";
        if(action=="prepare") {
            // Do not create a directory, lock, state file or recover on inspection.
            if(File.Exists(At(mutex)))Keep(mutex);
            Need(Current(Pending)==null,"[RECOVERY_REQUIRED] Предыдущая установка прервана. Выберите «Вернуть оригинал».");
        } else {
            Closed();
            EnsureDirectory(At(profile.backup_dir));
            leases.Add(new FileStream(At(mutex),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None));
            Recover();
        }
        Inventory();
        Closed();
        ProfileLine();
        if(action=="prepare") {
            Emit("TRANSLATION "+variant+"; SHA256 "+languageHash);
            Emit("PREPARE PASS; комплект и сборка совместимы. Файлы игры не изменены.");
            return;
        }
        Change();
        if(action=="install") {
            Emit("TRANSLATION "+variant+"; SHA256 "+languageHash);
            Emit("INSTALL PASS; русский текст и отдельные шрифты установлены. Озвучка, EXE и античит не изменены.");
        } else Emit("RESTORE PASS; оригинал восстановлен, добавленные шрифты и текст удалены. Озвучка не изменена.");
    }
    internal static TextEngineBridge.Outcome Run(string home,string action,string game,string variant,Action<string,string> notify) {
        NativeText job=null;
        try {
            using(var lease=new TextEngineBridge.RuntimeLease(home,action))
            using(job=new NativeText(home,action,game,variant,notify)) {
                job.Execute();
                return new TextEngineBridge.Outcome{Code=0,Output=job.log.ToString()};
            }
        } catch(Exception ex) {
            string reason=SupportDiagnostics.HostError(ex);
            int exit=reason.StartsWith("[RECOVERY_REQUIRED]",StringComparison.Ordinal)?3:1;
            if(exit==1 && ex is UnauthorizedAccessException) {
                exit=5;
                reason="[ACCESS_DENIED] Проверьте права на выбранную папку. "+reason;
            }
            return new TextEngineBridge.Outcome {Code=exit,DiagnosticError=ex,
                Output=(job==null?"":job.log.ToString())+"ОШИБКА: "+reason};
        }
    }
}
