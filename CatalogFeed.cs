using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// The catalog describes exact DATA identities only. It is never a source of code,
// paths, patch instructions, accepted publishers, or authority over game files.
public static class CatalogFeed {
 const string Modulus="o743dLCosu1WmWy5DLUQ/geckd2/qhMehCHY9v+MZ00x9W4UqhIkiLkYs/+k4u37OqGjvcnHbeLNn09atZNdd7sBlTQGk9+KeCQkR9VF/R4J1hsVaCpSyfk2KvGwHhXqR+uZQvq7Op3KkXQR/dmvG1aaABp3KB5raU8eMGm9T5taYqv9dhzBhCRROsfs4EVbFg1dnip/wOId8t0ygblMvJci6JIHROKiQzjf5AbN2gs5ZFB9i5uxKlp1ykgDE4GOIh9U3NoWweZvpfe8eetHW845waSHeAk6jA0XVWMx2OrBBNZVCyxChaHmzC8PfhlfbDbZozezXo15Gpshb3COc6FU/KiG676mv7m/+UYHwo8R1N16ZFYGc/ViBZkDCLOYo+yzj5/xAAdEw6XyzxhfasAVdNkIdQYrw9J2/lc32p50INk6h5vXbPcyxI9AhigyZRcMTj4Zz+ravDlsihIo0BneIsi6RQF8NffOoruzJ+Ch2yFXwOtjeli0cdx0XiF9";
 const string Seed="catalog-seed.signed", Current="current.signed", Head="F1RU-CATALOG-SIG-1", Kind="F1RU-CATALOG-1";
 const int Limit=49152;
 sealed class ListData {
  internal int Seq; internal string Text; internal Dictionary<string,string[]> Pairs=new Dictionary<string,string[]>(StringComparer.Ordinal); internal HashSet<string> Rows=new HashSet<string>(StringComparer.Ordinal);
 }
 static void Need(bool pass,string why){if(!pass)throw new InvalidDataException("Каталог профилей: "+why);}
 static bool IsHash(string value){if(value==null||value.Length!=64)return false;foreach(char c in value)if(!(c>='0'&&c<='9'||c>='a'&&c<='f'))return false;return true;}
 static ListData ReadList(byte[] bytes,string modulus){
  Need(bytes!=null&&bytes.Length>0&&bytes.Length<=Limit,"недопустимый размер.");
  foreach(byte c in bytes)Need(c==10||(c>=32&&c<=126),"ожидается ASCII с переводами строк LF.");
  string raw=Encoding.ASCII.GetString(bytes);int a=raw.IndexOf('\n'),b=a<0?-1:raw.IndexOf('\n',a+1);
  Need(a==Head.Length&&b>a+1&&raw.StartsWith(Head+"\n",StringComparison.Ordinal)&&raw.EndsWith("\n",StringComparison.Ordinal),"неверный заголовок.");
  string line=raw.Substring(a+1,b-a-1);byte[] signed;
  try{signed=Convert.FromBase64String(line);}catch(FormatException){throw new InvalidDataException("Каталог профилей: неверный формат подписи.");}
  string body=raw.Substring(b+1);byte[] key=Convert.FromBase64String(modulus);
  Need(key.Length>=256&&key.Length<=512&&signed.Length==key.Length&&Convert.ToBase64String(signed)==line,"неверная длина или формат подписи.");
  using(var rsa=new RSACryptoServiceProvider(new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
   rsa.PersistKeyInCsp=false;rsa.ImportParameters(new RSAParameters{Modulus=key,Exponent=new byte[]{1,0,1}});
   Need(rsa.VerifyData(Encoding.ASCII.GetBytes(body),"SHA256",signed),"цифровая подпись не подтверждена.");
  }
  string[] lines=body.Split('\n');Need(lines.Length>=4&&lines.Length<=131&&lines[0]==Kind&&lines[lines.Length-1]==""&&lines[1].StartsWith("sequence=",StringComparison.Ordinal),"неверная схема.");
  string seq=lines[1].Substring(9);int n;
  Need(Int32.TryParse(seq,NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n>0&&seq==n.ToString(CultureInfo.InvariantCulture),"некорректный номер ревизии.");
  var result=new ListData{Seq=n,Text=body};
  for(int i=2;i<lines.Length-1;i++){
   string[] row=lines[i].Split('|');Need(row.Length==5&&(row[0]=="ea"||row[0]=="steam")&&IsHash(row[1])&&IsHash(row[2])&&IsHash(row[3])&&IsHash(row[4])&&row[3]!=row[4],"недопустимая запись.");
   string stock=row[2]+row[3],installed=row[2]+row[4];
   Need(!result.Pairs.ContainsKey(stock)&&!result.Pairs.ContainsKey(installed),"неоднозначная запись.");
   result.Rows.Add(lines[i]);result.Pairs.Add(stock,row);result.Pairs.Add(installed,row);
  }
  return result;
 }
 static void Advance(ListData previous,ListData next){
  Need(next.Seq>=previous.Seq,"получена устаревшая ревизия.");
  Need(previous.Seq!=next.Seq||previous.Text==next.Text,"две разные версии с одним номером.");
  Need(previous.Rows.IsSubsetOf(next.Rows),"исчезли ранее проверенные записи.");
 }
 static string CacheRoot(){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Karsvein","F1RU","catalog-preview-v1");}
 static string SeedAt(string home){return Path.Combine(home,"updates",Seed);}
 // Open each directory itself, not its reparse target; parents are held without
 // FILE_SHARE_DELETE before children are opened or created.
 [StructLayout(LayoutKind.Sequential)]struct HandleInfo{public uint Attr;public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;public uint Volume,High,Low,Links,IndexHi,IndexLo;}
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetFileInformationByHandle(SafeFileHandle file,out HandleInfo info);
 const uint BackupFlag=0x02000000,OpenReparse=0x00200000,Dir=16,Reparse=0x400;
 static IOException SystemIO(int e){return new IOException("Ошибка локального хранилища профилей: "+new Win32Exception(e).Message,new Win32Exception(e));}
 sealed class Parents:IDisposable {
  readonly List<SafeFileHandle> held=new List<SafeFileHandle>();internal bool Missing;
  internal Parents(string directory,bool create){
   try{
    string full=Path.GetFullPath(directory),root=Path.GetPathRoot(full);
    Need(root.Length==3&&root[1]==':',"требуется локальный диск.");string at=root;
    foreach(string part in full.Substring(root.Length).Split(new[]{'\\','/'},StringSplitOptions.RemoveEmptyEntries)){
     at=Path.Combine(at,part);
     var h=CreateFile(at,128,3,IntPtr.Zero,3,BackupFlag|OpenReparse,IntPtr.Zero);
     if(h.IsInvalid){int e=Marshal.GetLastWin32Error();h.Dispose();
      if(e!=2&&e!=3)throw SystemIO(e);
      if(!create){Missing=true;return;}
      Directory.CreateDirectory(at);
      h=CreateFile(at,128,3,IntPtr.Zero,3,BackupFlag|OpenReparse,IntPtr.Zero);if(h.IsInvalid){e=Marshal.GetLastWin32Error();h.Dispose();throw SystemIO(e);}
     }
     held.Add(h);HandleInfo info;if(!GetFileInformationByHandle(h,out info))throw SystemIO(Marshal.GetLastWin32Error());
     Need((info.Attr&(Dir|Reparse))==Dir,"ссылки и точки повторной обработки в пути не поддерживаются.");
    }
   }catch{Dispose();throw;}
  }
  public void Dispose(){for(int i=held.Count-1;i>=0;i--)held[i].Dispose();held.Clear();}
 }
 static byte[] ReadFile(string path,bool optional){
  using(var parents=new Parents(Path.GetDirectoryName(path),false)){
   if(parents.Missing){if(optional)return null;throw new FileNotFoundException("В комплекте отсутствует начальный каталог.");}
   // Share delete for an atomic reader/writer handoff; an open handle still reads the old object.
   using(var h=CreateFile(path,0x80000000,5,IntPtr.Zero,3,OpenReparse,IntPtr.Zero)){
    if(h.IsInvalid){int e=Marshal.GetLastWin32Error();if(optional&&(e==2||e==3))return null;throw SystemIO(e);}
    HandleInfo info;if(!GetFileInformationByHandle(h,out info))throw SystemIO(Marshal.GetLastWin32Error());
    Need((info.Attr&(Dir|Reparse))==0,"повторная обработка файла запрещена.");
    using(var f=new FileStream(h,FileAccess.Read)){Need(f.Length>0&&f.Length<=Limit,"недопустимый размер файла.");return ReadBounded(f);}
   }
  }
 }
 static byte[] ReadBounded(Stream s){using(var ms=new MemoryStream()){var buf=new byte[4096];int n;while((n=s.Read(buf,0,buf.Length))>0){Need(ms.Length+n<=Limit,"ответ слишком велик.");ms.Write(buf,0,n);}return ms.ToArray();}}
 static ListData Local(string seed,string root,string key){
  ListData first=ReadList(ReadFile(seed,false),key);byte[] buf=ReadFile(Path.Combine(root,Current),true);if(buf==null)return first;
  ListData cached=ReadList(buf,key);
  if(cached.Seq<first.Seq){Advance(cached,first);return first;}Advance(first,cached);return cached;
 }
 static FileStream WriterLock(string path){
  var timer=Stopwatch.StartNew();for(;;){
   // OPEN_ALWAYS + FILE_FLAG_OPEN_REPARSE_POINT: even a preplanted link is never followed.
   var h=CreateFile(path,0xC0000000,0,IntPtr.Zero,4,OpenReparse,IntPtr.Zero);
   if(!h.IsInvalid){try{HandleInfo info;if(!GetFileInformationByHandle(h,out info))throw SystemIO(Marshal.GetLastWin32Error());Need((info.Attr&(Dir|Reparse))==0,"неверный файл блокировки.");return new FileStream(h,FileAccess.ReadWrite);}catch{h.Dispose();throw;}}
   int e=Marshal.GetLastWin32Error();h.Dispose();if((e!=32&&e!=33)||timer.ElapsedMilliseconds>2000)throw SystemIO(e);Thread.Sleep(35);
  }
 }
 internal static string[] MatchAt(string seed,string root,string key,string exe,string dat){
  Need(IsHash(exe)&&IsHash(dat),"некорректная пара SHA-256.");var list=Local(seed,root,key);string[] row;
  return list.Pairs.TryGetValue(exe+dat,out row)?(string[])row.Clone():new string[0];
 }
 // Keep the last trusted input for each accepted transition. Never auto-downgrade.
 static void Archive(string seed,string root,string key,ListData local){
  byte[] raw=ReadFile(Path.Combine(root,Current),true)??ReadFile(seed,false);
  if(ReadList(raw,key).Seq<local.Seq)raw=ReadFile(seed,false);
  ListData verified=ReadList(raw,key);
  Need(verified.Seq==local.Seq&&verified.Text==local.Text,"каталог изменился при копировании.");
  string dst=Path.Combine(root,"backup-"+local.Seq.ToString(CultureInfo.InvariantCulture)+".signed");
  if(ReadFile(dst,true)==null){
   string tmp=Path.Combine(root,"backup-"+Guid.NewGuid().ToString("N")+".tmp");bool created=false;
   try{
    using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;s.Write(raw,0,raw.Length);s.Flush(true);}
    File.Move(tmp,dst);created=false;
   }finally{if(created)File.Delete(tmp);}
  }
  var saved=ReadList(ReadFile(dst,false),key);
  Need(saved.Seq==local.Seq&&saved.Text==local.Text,"резервная копия не совпадает. Обновление остановлено.");
 }
 internal static string RefreshAt(string seed,string root,string key,Func<byte[]> fetch){
  var local=Local(seed,root,key);byte[] bytes;
  try{bytes=fetch();}catch(InvalidDataException){return "Входящий каталог отклонён. Используется проверенная ревизия "+local.Seq+".";}catch(IOException){return "Входящий каталог не прочитан. Используется проверенная ревизия "+local.Seq+".";}
  if(bytes==null)return "Локальный каталог: ревизия "+local.Seq+". Проверено без сети.";
  ListData next;
  try{next=ReadList(bytes,key);Advance(local,next);}
  catch(InvalidDataException){return "Обновление каталога отклонено. Сохранена проверенная ревизия "+local.Seq+".";}
  catch(CryptographicException){return "Подпись каталога отклонена. Сохранена проверенная ревизия "+local.Seq+".";}
  if(local.Seq==next.Seq)return "Каталог профилей актуален: ревизия "+local.Seq+".";
  using(var parents=new Parents(root,true))using(WriterLock(Path.Combine(root,"catalog.lock"))){
   local=Local(seed,root,key);Advance(local,next);if(local.Seq==next.Seq)return "Каталог профилей актуален: ревизия "+local.Seq+".";
   Archive(seed,root,key,local);
   string target=Path.Combine(root,Current),tmp=Path.Combine(root,"stage-"+Guid.NewGuid().ToString("N")+".tmp");bool created=false;
   try{
    using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;s.Write(bytes,0,bytes.Length);s.Flush(true);}
    if(ReadFile(target,true)!=null)File.Replace(tmp,target,null);else File.Move(tmp,target);
    created=false;
   }finally{if(created)try{File.Delete(tmp);}catch(IOException){}}
  }
  return "Каталог профилей обновлён: ревизия "+next.Seq+".";
 }
 // Local preview and its verification helper deliberately have no HTTP transport.
 // The same source is compiled by both WinForms and PowerShell Add-Type.
 internal static string LocalRefreshAt(string seed,string root,string key){return RefreshAt(seed,root,key,delegate{return ReadFile(Path.Combine(root,"inbox.signed"),true);});}
 internal static string ImportAt(string seed,string root,string key,string directory){
  return RefreshAt(seed,root,key,delegate{return ReadFile(Path.Combine(directory,"F1RU-catalog.signed"),true);});
 }
 public static string Import(string home,string directory){return ImportAt(SeedAt(home),CacheRoot(),Modulus,directory);}
 public static string Refresh(string home){return LocalRefreshAt(SeedAt(home),CacheRoot(),Modulus);}
 public static string[] Match(string home,string exe,string dat){return MatchAt(SeedAt(home),CacheRoot(),Modulus,exe,dat);}
}
