using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// A second, domain-separated signature covers data objects only. Profiles
// continue to use CatalogFeed. No update can supply an executable, URL,
// relative path, installer, game identity, archive patch or signature key.
internal sealed class PackFeed
{
    const string Modulus="o743dLCosu1WmWy5DLUQ/geckd2/qhMehCHY9v+MZ00x9W4UqhIkiLkYs/+k4u37OqGjvcnHbeLNn09atZNdd7sBlTQGk9+KeCQkR9VF/R4J1hsVaCpSyfk2KvGwHhXqR+uZQvq7Op3KkXQR/dmvG1aaABp3KB5raU8eMGm9T5taYqv9dhzBhCRROsfs4EVbFg1dnip/wOId8t0ygblMvJci6JIHROKiQzjf5AbN2gs5ZFB9i5uxKlp1ykgDE4GOIh9U3NoWweZvpfe8eetHW845waSHeAk6jA0XVWMx2OrBBNZVCyxChaHmzC8PfhlfbDbZozezXo15Gpshb3COc6FU/KiG676mv7m/+UYHwo8R1N16ZFYGc/ViBZkDCLOYo+yzj5/xAAdEw6XyzxhfasAVdNkIdQYrw9J2/lc32p50INk6h5vXbPcyxI9AhigyZRcMTj4Zz+ravDlsihIo0BneIsi6RQF8NffOoruzJ+Ch2yFXwOtjeli0cdx0XiF9";
    const string Channel="https://raw.githubusercontent.com/kasyanovea17-crypto/F1-25-Russian/f1ru-catalog-v1/F1RU-components.signed";
    const string Assets="https://github.com/kasyanovea17-crypto/F1-25-Russian/releases/download/f1ru-components-v1/";
    const int Limit=49152;
    internal const string Sidecar="F1RU-components.signed";
    internal sealed class Item
    {
        internal readonly int Size;
        internal readonly string Hash;
        internal Item(string length,string digest,int min,int max)
        {
            Size=Number(length,min,max);
            Need(Regex.IsMatch(digest,@"\A[a-f0-9]{64}\z"),"неверный SHA-256.");
            Hash=digest;
        }
        internal string FileName {get{return Hash+".f1ru";}}
        internal string Url {get{return Assets+FileName;}}
        internal bool Fetch(string dest,Action<string,long> report,CancellationToken token)
        {
            return Resumable.Ensure(dest,Size,Hash,Resumable.Http(Url,EngineerDownload.Allowed),report,token);
        }
    }
    internal sealed class Voice
    {
        internal readonly int Rev;
        internal readonly Item[] Files;
        internal Voice(int rev,Item a,Item b){Rev=rev;Files=new[]{a,b};}
        internal long Size {get{return (long)Files[0].Size+Files[1].Size;}}
    }
    internal readonly List<Voice> Voices=new List<Voice>();
    readonly List<Item> modern=new List<Item>(),classic=new List<Item>();
    readonly List<string> records=new List<string>();
    internal int Revision {get{return records.Count;}}
    internal Voice Latest {get{return Voices.Count==0?null:Voices[Voices.Count-1];}}
    internal int FontVersion(bool old){return 1+(old?classic:modern).Count;}
    internal Item Font(bool old){
        var all=old?classic:modern;
        return all.Count==0?null:all[all.Count-1];
    }
    // A metadata refresh does not invalidate a complete earlier font.
    // The UI offers it explicitly rather than falling back without consent.
    internal Item CachedFont(bool old,string directory,out int version)
    {
        var all=old?classic:modern;
        version=0;
        for(int i=all.Count-1;i>=0;i--){
            Item item=all[i];
            if(Resumable.Valid(Path.Combine(directory,item.FileName),item.Size,item.Hash,CancellationToken.None)){
                version=i+2;
                return item;
            }
        }
        return null;
    }
    internal bool KnownFont(bool old,string hash) {
        foreach(Item item in old?classic:modern)if(item.Hash==hash)return true;
        return false;
    }
    internal string Summary {
        get{return "Шрифты: современный r"+FontVersion(false)+", классический r"+FontVersion(true)+
                   ". Инженер: r"+(1+Voices.Count)+".";}
    }
    static void Need(bool condition,string reason)
    { if(!condition)throw new InvalidDataException("Индекс пакетов: "+reason); }
    static int Number(string value,int min,int max)
    {
        int n;
        Need(Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n>=min&&n<=max&&
             value==n.ToString(CultureInfo.InvariantCulture),"неверное число.");
        return n;
    }
    internal static PackFeed Parse(byte[] signed,string key)
    {
        Need(signed!=null&&signed.Length>0&&signed.Length<=Limit,"ограничение 48 КБ.");
        foreach(byte b in signed)Need(b==10||(b>=33&&b<=126),"ожидался канонический ASCII с LF.");
        string text=Encoding.ASCII.GetString(signed);
        string[] lines=text.Split('\n');
        Need(lines.Length>=5&&lines.Length<=132&&lines[0]=="F1RU-PACKS-SIG-1"&&
             lines[2]=="F1RU-PACKS-1"&&lines[lines.Length-1]=="","неверная версия или структура.");
        byte[] signature;
        try{signature=Convert.FromBase64String(lines[1]);}
        catch(FormatException){throw new InvalidDataException("Некорректное представление подписи пакетов.");}
        byte[] modulus=Convert.FromBase64String(key);
        Need(modulus.Length>=256&&modulus.Length<=512&&signature.Length==modulus.Length&&
             Convert.ToBase64String(signature)==lines[1],"неверная длина подписи.");
        int offset=lines[0].Length+lines[1].Length+2;
        using(var rsa=new RSACryptoServiceProvider(new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
            rsa.PersistKeyInCsp=false;
            rsa.ImportParameters(new RSAParameters{Modulus=modulus,Exponent=new byte[]{1,0,1}});
            Need(rsa.VerifyData(Encoding.ASCII.GetBytes(text.Substring(offset)),"SHA256",signature),"подпись отклонена.");
        }
        var result=new PackFeed();
        var known=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int n=3;n<lines.Length-1;n++)
        {
            string[] parts=lines[n].Split('|');
            Need(parts.Length==4||parts.Length==6,"неверное число полей.");
            int rev=Number(parts[1],2,129);
            if(parts[0]=="voice")
            {
                Need(parts.Length==6&&rev==result.Voices.Count+2,"нарушен порядок обновлений инженера.");
                var voice=new Voice(rev,new Item(parts[2],parts[3],1048576,100663296),
                                        new Item(parts[4],parts[5],1048576,167772160));
                Need(voice.Files[0].Hash!=voice.Files[1].Hash,"банки не могут совпадать.");
                foreach(var prior in result.Voices)Need(prior.Files[0].Hash!=voice.Files[0].Hash||
                    prior.Files[1].Hash!=voice.Files[1].Hash,"повтор пары аудиобанков.");
                result.Voices.Add(voice);
            }
            else
            {
                Need(parts.Length==4&&(parts[0]=="modern"||parts[0]=="classic"),"неизвестный тип ресурса.");
                bool old=parts[0]=="classic";
                int length=old?1297489:3848436;
                Need(rev==result.FontVersion(old)+1,"нарушен порядок обновлений шрифта.");
                var font=new Item(parts[2],parts[3],length,length);
                Need(!result.KnownFont(old,font.Hash),"повтор шрифта.");
                (old?result.classic:result.modern).Add(font);
            }
            for(int i=2;i<parts.Length;i+=2){
                string id=parts[0]+":"+i+":"+parts[i],before;
                Need(!known.TryGetValue(parts[i+1],out before)||before==id,"размер или тип файла изменился.");
                known[parts[i+1]]=id;
            }
            result.records.Add(lines[n]);
        }
        return result;
    }
    static byte[] Read(string path)
    {
        Resumable.Local(path);
        using(var f=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
        {
            Need(f.Length>0&&f.Length<=Limit,"лимит 48 КБ.");
            using(var b=new BinaryReader(f))return b.ReadBytes((int)f.Length);
        }
    }
    internal static string Root {
        get {
            string path=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if(!Path.IsPathRooted(path))throw new IOException("Локальная папка Windows недоступна.");
            return Path.Combine(path,"Karsvein","F1RU","components-v1");
        }
    }
    static string Index {get{return Path.Combine(Root,Sidecar);}}
    internal static PackFeed Load()
    {
        string file=Index;Resumable.Local(file);
        return File.Exists(file)?Parse(Read(file),Modulus):new PackFeed();
    }
    internal static string ImportAt(string file,byte[] signed,string key)
    {
        var next=Parse(signed,key);
        using(var gate=new Mutex(false,@"Local\F1RU.Components.1")) {
            bool locked;
            try{locked=gate.WaitOne(3000);}catch(AbandonedMutexException){locked=true;}
            Need(locked,"другая проверка ещё выполняется.");
            try {
                Resumable.Local(file);
                var current=File.Exists(file)?Parse(Read(file),key):new PackFeed();
                Need(next.Revision>=current.Revision,"отклонено устаревшее обновление.");
                for(int i=0;i<current.Revision;i++)
                    Need(next.records[i]==current.records[i],"попытка подменить историю.");
                if(next.Revision==current.Revision)return "Подпись проверена. Обновлений нет. "+current.Summary;
                Resumable.Publish(file,signed);
                var installed=Parse(Read(file),key);
                Need(installed.Revision==next.Revision,"не удалось подтвердить запись.");
                return "Индекс обновлён, подпись проверена. "+installed.Summary;
            }finally{gate.ReleaseMutex();}
        }
    }
    internal static string Check(string directory)
    {
        string side=Path.Combine(directory,Sidecar);
        if(File.Exists(side))return ImportAt(Index,Read(side),Modulus);
        var req=(HttpWebRequest)WebRequest.Create(Channel);
        req.Timeout=12000;req.ReadWriteTimeout=8000;req.AllowAutoRedirect=false;
        req.MaximumResponseHeadersLength=32;req.UseDefaultCredentials=false;req.Credentials=null;
        req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        req.UserAgent="F1RU-Components/1";
        try
        {
            using(var limit=new Timer(delegate{req.Abort();},null,20000,Timeout.Infinite))
            using(var response=(HttpWebResponse)req.GetResponse()){
                Need(response.StatusCode==HttpStatusCode.OK&&response.ResponseUri==req.RequestUri,"изменён источник.");
                using(var stream=response.GetResponseStream())
                    return ImportAt(Index,OnlineProfiles.ReadBounded(stream,response.ContentLength),Modulus);
            }
        }
        catch(WebException e)
        {
            using(var reply=e.Response as HttpWebResponse){
                return (reply!=null&&reply.StatusCode==HttpStatusCode.NotFound?
                    "Канал пакетов ещё не опубликован. ":"Нет связи с каналом пакетов. ")+
                    "Доступны локальные версии. "+Load().Summary;
            }
        }
    }
}
