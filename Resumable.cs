// Grand Prix: one resumable download per immutable object. No credentials,
// mutable destinations, file names or verification rules from an HTTP reply.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal static class Resumable
{
    const int Block=131072;
    internal sealed class Reply : IDisposable
    {
        internal readonly int Code;
        internal readonly long Length;
        internal readonly string Range;
        internal readonly Stream Body;
        readonly IDisposable response;
        readonly CancellationTokenRegistration abort;
        internal Reply(int code,long length,string range,Stream body,IDisposable owner=null,
                       CancellationTokenRegistration cancellation=default(CancellationTokenRegistration))
        { Code=code;Length=length;Range=range;Body=body;response=owner;abort=cancellation; }
        public void Dispose()
        {
            try { if(Body!=null)Body.Dispose(); }
            finally { try { if(response!=null)response.Dispose(); } finally { abort.Dispose(); } }
        }
    }
    internal delegate Reply Request(long start,CancellationToken token);
    internal sealed class Disconnected : IOException
    {
        internal Disconnected(string detail):base("Загрузка прервана ("+detail+"). Полученная часть сохранена. Нажмите «Продолжить»."){}
    }
    internal static Request Http(string url,Func<Uri,bool> allowed)
    {
        return delegate(long start,CancellationToken token)
        {
            if(ServicePointManager.SecurityProtocol!=SecurityProtocolType.SystemDefault &&
                (ServicePointManager.SecurityProtocol&SecurityProtocolType.Tls12)==0)
                ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            Uri uri=new Uri(url,UriKind.Absolute);
            for(int turn=0;turn<=4;turn++)
            {
                token.ThrowIfCancellationRequested();
                if(!allowed(uri))throw new InvalidDataException("Адрес ресурса отклонён.");
                var req=(HttpWebRequest)WebRequest.Create(uri);
                req.Method="GET";req.Timeout=15000;req.ReadWriteTimeout=25000;
                req.AllowAutoRedirect=false;req.AutomaticDecompression=DecompressionMethods.None;
                req.UseDefaultCredentials=false;req.Credentials=null;req.PreAuthenticate=false;
                req.CookieContainer=null;req.MaximumResponseHeadersLength=32;
                req.UserAgent="F1RU-GrandPrix/1";req.Accept="application/octet-stream";
                req.Headers[HttpRequestHeader.AcceptEncoding]="identity";
                req.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                if(start>0)req.AddRange(start);
                var abort=token.Register(req.Abort);
                HttpWebResponse response=null;
                bool delivered=false;
                try
                {
                    response=(HttpWebResponse)req.GetResponse();
                    int code=(int)response.StatusCode;
                    if(code==301||code==302||code==303||code==307||code==308)
                    {
                        Uri next;
                        string location=response.Headers[HttpResponseHeader.Location];
                        if(String.IsNullOrEmpty(location)||!Uri.TryCreate(uri,location,out next)||!allowed(next))
                            throw new InvalidDataException("Недоверенное перенаправление при скачивании.");
                        uri=next;continue;
                    }
                    if(!String.IsNullOrEmpty(response.ContentEncoding)&&
                       !String.Equals(response.ContentEncoding,"identity",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Сервер изменил кодировку файла.");
                    var reply=new Reply(code,response.ContentLength,response.Headers[HttpResponseHeader.ContentRange],
                                        response.GetResponseStream(),response,abort);
                    delivered=true;return reply;
                }
                catch(WebException ex)
                {
                    int code;
                    using(var r=ex.Response as HttpWebResponse)code=r==null?0:(int)r.StatusCode;
                    token.ThrowIfCancellationRequested();
                    if(code==416)return new Reply(416,0,null,null);
                    if(code==0||code==408||code==429||code>=500)
                        throw new Disconnected(code==0?ex.Status.ToString():"HTTP "+code);
                    throw new IOException("GitHub: файл недоступен (HTTP "+code+"). Кэш сохранён.");
                }
                finally
                {
                    if(!delivered){abort.Dispose();if(response!=null)response.Close();}
                }
            }
            throw new InvalidDataException("Превышено число перенаправлений.");
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileData {
        public uint attributes,creation0,creation1,access0,access1,write0,write1,volume,
                    sizeHigh,sizeLow,links,indexHigh,indexLow;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileData info);
    internal static void Local(string path)
    {
        for(string p=Path.GetFullPath(path);!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
        {
            try
            {
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Путь кэша содержит ссылку. Выберите локальную папку.");
            }
            catch(FileNotFoundException) {}
            catch(DirectoryNotFoundException) {}
        }
    }
    static void CheckHandle(FileStream f)
    {
        FileData info;
        if(!GetFileInformationByHandle(f.SafeFileHandle,out info))
            throw new IOException("Проверка файла кэша: Win32 "+Marshal.GetLastWin32Error()+".");
        if(info.links!=1||(info.attributes&(uint)FileAttributes.ReparsePoint)!=0)
            throw new IOException("Файл кэша должен быть обычным файлом без ссылок.");
    }
    internal static void Publish(string path,byte[] bytes)
    {
        Resumable.Local(path);
        string parent=Path.GetDirectoryName(path);
        Directory.CreateDirectory(parent);Resumable.Local(path);
        string tmp=Path.Combine(parent,Guid.NewGuid().ToString("N")+".tmp");
        bool own=false;
        try {
            using(var target=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {own=true;target.Write(bytes,0,bytes.Length);target.Flush(true);}
            Resumable.Local(path);
            if(File.Exists(path))File.Replace(tmp,path,null);
            else File.Move(tmp,path);
            own=false;
        } finally { if(own)File.Delete(tmp); }
    }
    internal static string Part(string path,string hash)
    {
        if(hash==null||!System.Text.RegularExpressions.Regex.IsMatch(hash,@"\A[0-9A-Fa-f]{64}\z"))
            throw new InvalidDataException("Нет корректного SHA-256 для ресурса.");
        return path+"."+hash.Substring(0,32).ToLowerInvariant()+".part";
    }
    static bool Verify(Stream file,long bytes,string hash,CancellationToken token)
    {
        if(file.Length!=bytes)return false;
        file.Position=0;
        using(var sha=SHA256.Create())
        {
            byte[] data=new byte[Block];int n;
            while((n=file.Read(data,0,data.Length))>0)
            {
                token.ThrowIfCancellationRequested();
                sha.TransformBlock(data,0,n,data,0);
            }
            sha.TransformFinalBlock(data,0,0);
            token.ThrowIfCancellationRequested();
            return String.Equals(BitConverter.ToString(sha.Hash).Replace("-",""),hash,StringComparison.OrdinalIgnoreCase);
        }
    }
    internal static bool Valid(string path,long bytes,string hash,CancellationToken token)
    {
        Local(path);
        if(!File.Exists(path))return false;
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,Block,FileOptions.SequentialScan))
        {
            CheckHandle(f);
            return Verify(f,bytes,hash,token);
        }
    }
    static void Pump(FileStream file,Request request,long size,Action<string,long> notify,CancellationToken token)
    {
        long start=file.Length;
        using(Reply reply=request(start,token))
        {
            token.ThrowIfCancellationRequested();
            if(reply.Code==416 && start>0)
            {
                // A stale prefix must never be glued to an unrelated reply.
                file.SetLength(0);file.Flush(true);notify("restart",0);
                return;
            }
            bool partial=reply.Code==206;
            if(partial)
            {
                string want=String.Format(System.Globalization.CultureInfo.InvariantCulture,
                                          "bytes {0}-{1}/{2}",start,size-1,size);
                if(!String.Equals(reply.Range,want,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Сервер вернул другой диапазон байтов. Кэш не заменён.");
            }
            else if(reply.Code==200&&String.IsNullOrEmpty(reply.Range)) start=0;
            else throw new InvalidDataException("Неожиданный ответ HTTP "+reply.Code+".");
            if(reply.Body==null||reply.Length < -1||(reply.Length>=0&&reply.Length!=size-start))
                throw new InvalidDataException("Размер ответа не совпадает с описанием пакета.");
            if(file.Length!=start){file.SetLength(start);notify("restart",start);}
            file.Position=start;
            notify(start==0?"download":"resume",start);
            byte[] block=new byte[Block];var watch=Stopwatch.StartNew();
            while(true)
            {
                token.ThrowIfCancellationRequested();
                int read;
                try { read=reply.Body.Read(block,0,block.Length); }
                catch(Exception ex)
                {
                    token.ThrowIfCancellationRequested();
                    if(!(ex is IOException||ex is WebException||ex is ObjectDisposedException))throw;
                    throw new Disconnected("потеря соединения");
                }
                if(read==0)break;
                if(read>size-file.Position)
                {
                    file.SetLength(start);
                    throw new InvalidDataException("Получены лишние байты. Загрузка остановлена.");
                }
                file.Write(block,0,read);
                if(watch.ElapsedMilliseconds>=90||file.Position==size)
                { notify("download",file.Position);watch.Restart(); }
            }
            token.ThrowIfCancellationRequested();
            if(file.Length!=size)throw new Disconnected("неполный ответ");
        }
    }
    // A verified cache hit performs zero network calls. A power loss can leave
    // only a recognisable .part file. Re-hash the whole file before publication.
    internal static bool Ensure(string path,long size,string hash,Request request,Action<string,long> progress,
                                CancellationToken token,int retries=2)
    {
        if(size<=0||retries<0||retries>4)throw new ArgumentOutOfRangeException();
        token.ThrowIfCancellationRequested();
        Part(path,hash);
        // Cover verification, the final close *and* publication. A second
        // launcher must not reopen the .part during the final rename.
        string gateName;
        using(var digest=SHA256.Create())
            gateName=@"Local\F1RU.Object."+BitConverter.ToString(digest.ComputeHash(
                System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()))).Replace("-","");
        using(var gate=new Mutex(false,gateName)){
            bool own;
            try {own=gate.WaitOne(0);}catch(AbandonedMutexException){own=true;}
            if(!own)throw new IOException("Этот ресурс уже загружается. Дождитесь окончания и повторите проверку.");
            try {return EnsureExclusive(path,size,hash,request,progress,token,retries);}
            finally {gate.ReleaseMutex();}
        }
    }
    static bool EnsureExclusive(string path,long size,string hash,Request request,Action<string,long> progress,
                                CancellationToken token,int retries)
    {
        token.ThrowIfCancellationRequested();
        Action<string,long> notify=progress??delegate{};
        string part=Part(path,hash);
        Local(path);Local(part);
        if(File.Exists(path))
        {
            notify("cache",0);
            if(Valid(path,size,hash,token))return true;
            notify("corrupt",0);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Local(part);
        using(var f=new FileStream(part,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,Block,FileOptions.SequentialScan))
        {
            CheckHandle(f);
            if(f.Length>size)f.SetLength(0);
            bool prefix=f.Length>0;
            int errors=0;
            while(true)
            {
                token.ThrowIfCancellationRequested();
                if(f.Length<size)
                {
                    try{Pump(f,request,size,notify,token);f.Flush(true);}
                    catch(Disconnected)
                    {
                        f.Flush(true);token.ThrowIfCancellationRequested();
                        if(errors++>=retries)throw;
                        notify("retry",f.Length);
                        if(token.WaitHandle.WaitOne(350*errors))token.ThrowIfCancellationRequested();
                        continue;
                    }
                }
                if(f.Length!=size)continue;
                notify("verify",size);
                if(Verify(f,size,hash,token))break;
                f.SetLength(0);f.Flush(true);
                if(!prefix)throw new InvalidDataException("Проверка SHA-256 не пройдена. Файлы игры не изменены.");
                prefix=false;notify("restart",0);
            }
        }
        token.ThrowIfCancellationRequested();
        Local(path);Local(part);
        if(File.Exists(path))File.Replace(part,path,null);else File.Move(part,path);
        return false;
    }
}
