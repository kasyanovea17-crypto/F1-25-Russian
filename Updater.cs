using System;
using System.IO;
using System.Net;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

// Text-only channel: remote data never supplies scripts, executable paths, game
// paths, patch offsets, protected hashes or font files.
sealed class TextUpdate {
 public const string Repository="https://github.com/kasyanovea17-crypto/F1-25-Russian";
 public const string Channel="https://raw.githubusercontent.com/kasyanovea17-crypto/F1-25-Russian/main/updates/";
 public const string LauncherVersion="0.33.2";
 public string Version,Hash,Notes,Url; public int Bytes; public bool Available;
}
static class Updates {
 static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=262144};
 public static Dictionary<string,object> Read(string file){return Parse(File.ReadAllText(file,Encoding.UTF8));}
 static Dictionary<string,object> Parse(string s){return Json.Deserialize<Dictionary<string,object>>(s);}
 public static string Field(Dictionary<string,object> d,string k){return Convert.ToString(d[k]);}
 public static string Hash(string p){using(var a=SHA256.Create())using(var s=File.OpenRead(p))return BitConverter.ToString(a.ComputeHash(s)).Replace("-","").ToLowerInvariant();}
 static void Write(string p,Dictionary<string,object> d){File.WriteAllText(p,Json.Serialize(d),new UTF8Encoding(true));}
 // Preserve the complete local install contract, including native font/profile
 // metadata and patch lists. Stable language hashes in CURRENT profiles are
 // allowed to follow the root payload; legacy language sets/profiles are pinned.
 static IEnumerable<Dictionary<string,object>> StableLanguageEntries(Dictionary<string,object> manifest){
  object raw;if(!manifest.TryGetValue("native_profiles",out raw))yield break;
  foreach(object item in (IEnumerable)raw){
   var profile=(Dictionary<string,object>)item;object value;
   if(profile.TryGetValue("language_set",out value)&&!String.IsNullOrEmpty(Convert.ToString(value)))continue;
   if(profile.TryGetValue("game_version",out value)&&Convert.ToString(value)!="1.26"&&Convert.ToString(value)!="1.27")continue;
   if(!profile.TryGetValue("install_files",out raw))continue;
   foreach(object file in (IEnumerable)raw){var entry=(Dictionary<string,object>)file;
    if(entry.TryGetValue("payload",out value)&&Convert.ToString(value)=="language.lng")yield return entry;
   }
  }
 }
 static void StableLanguageHash(Dictionary<string,object> manifest,string hash){foreach(var entry in StableLanguageEntries(manifest))entry["sha256"]=hash;}
 internal static string InstallContract(Dictionary<string,object> manifest){
  var copy=Parse(Json.Serialize(manifest));
  copy.Remove("previous_lng");copy.Remove("lng");copy.Remove("text_version");
  object raw;Require(copy.TryGetValue("payload",out raw)&&raw is Dictionary<string,object>,"Повреждено описание файлов пакета.");
  ((Dictionary<string,object>)raw).Remove("language.lng");foreach(var entry in StableLanguageEntries(copy))entry.Remove("sha256");return CanonicalContract(copy);
 }
 // Deterministic comparison binds profiles, destinations, patches, signer policy
 // and fixed assets while permitting only the existing text-only update fields.
 static string CanonicalContract(object value){
  var dictionary=value as Dictionary<string,object>;
  if(dictionary!=null){var keys=new List<string>(dictionary.Keys);keys.Sort(StringComparer.Ordinal);var parts=new List<string>();foreach(string key in keys)parts.Add(Json.Serialize(key)+":"+CanonicalContract(dictionary[key]));return "{"+String.Join(",",parts.ToArray())+"}";}
  if(value is IEnumerable&&!(value is string)){var parts=new List<string>();foreach(object item in (IEnumerable)value)parts.Add(CanonicalContract(item));return "["+String.Join(",",parts.ToArray())+"]";}
  return Json.Serialize(value);
 }
 internal static string InstallContractHash(Dictionary<string,object> manifest){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(InstallContract(manifest)))).Replace("-","").ToLowerInvariant();}
 internal static void ValidateMutableText(Dictionary<string,object> manifest,string originalVersion,string originalHash,string[] requiredHistory){
  object value;if(!manifest.TryGetValue("lng",out value)||!(value is string)||!System.Text.RegularExpressions.Regex.IsMatch((string)value,"^[a-f0-9]{64}$"))throw new InvalidDataException("Неверная сумма перевода.");string hash=(string)value;
  object raw;Require(manifest.TryGetValue("payload",out raw)&&raw is Dictionary<string,object>,"Неверное описание перевода.");var payload=(Dictionary<string,object>)raw;Require(payload.TryGetValue("language.lng",out value)&&value is string&&(string)value==hash,"Суммы перевода расходятся.");
  Require(manifest.TryGetValue("text_version",out value)&&value is string&&V((string)value)>=V(originalVersion),"Неверная или устаревшая версия текста.");
  foreach(var entry in StableLanguageEntries(manifest))Require(entry.TryGetValue("sha256",out value)&&value is string&&(string)value==hash,"Профиль не соответствует тексту.");
  Require(manifest.TryGetValue("previous_lng",out raw)&&raw is IEnumerable&&!(raw is string),"Неверная история перевода.");var history=new HashSet<string>(StringComparer.Ordinal);int count=0;
  foreach(object item in (IEnumerable)raw)Require(item is string&&System.Text.RegularExpressions.Regex.IsMatch((string)item,"^[a-f0-9]{64}$")&&++count<=1024&&history.Add((string)item),"История перевода повреждена.");
  foreach(string required in requiredHistory)Require(history.Contains(required),"История исходного перевода потеряна.");if(hash!=originalHash)Require(history.Contains(originalHash),"Исходная сумма отсутствует в истории обновления.");
 }
 static void WriteTextManifest(string file,Dictionary<string,object> manifest,string contract){
  Require(InstallContract(manifest)==contract,"Обновление изменяет параметры установки. Операция остановлена.");
  Write(file,manifest);
  Require(InstallContract(Read(file))==contract,"Параметры установки не прошли проверку после записи.");
 }

 static Version V(string s){Version v;if(!Version.TryParse(s,out v)||v.Major<0)throw new InvalidDataException("Неверный номер версии.");return v;}
 static void Require(bool ok,string error){if(!ok)throw new InvalidDataException(error);}
 public static string LocalVersion(string home){try{var m=Read(Path.Combine(home,"manifest.json"));return m.ContainsKey("text_version")?Field(m,"text_version"):"0.15";}catch{return "—";}}
 public static byte[] Download(string url,int maximum){
  var u=new Uri(url);Require(u.Scheme=="https"&&u.Host=="raw.githubusercontent.com"&&u.AbsoluteUri.StartsWith(TextUpdate.Channel,StringComparison.Ordinal),"Источник обновления не совпадает с репозиторием.");
  ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
  var r=(HttpWebRequest)WebRequest.Create(u);r.UserAgent="F1RU-Launcher/"+TextUpdate.LauncherVersion;r.Timeout=30000;r.ReadWriteTimeout=30000;r.AllowAutoRedirect=false;
  using(var response=(HttpWebResponse)r.GetResponse()){
   Require(response.StatusCode==HttpStatusCode.OK,"GitHub не вернул файл обновления.");Require(response.ContentLength<=maximum,"Размер загрузки превышает предел.");
   using(var s=response.GetResponseStream())using(var output=new MemoryStream()){
    var clock=System.Diagnostics.Stopwatch.StartNew();var buffer=new byte[65536];int n;while((n=s.Read(buffer,0,buffer.Length))>0){Require(clock.Elapsed.TotalSeconds<120,"Время загрузки истекло.");Require(output.Length+n<=maximum,"Размер загрузки превышает предел.");output.Write(buffer,0,n);}return output.ToArray();
   }
  }
 }
 public static TextUpdate Check(string home,Func<string,int,byte[]> fetch){
  Require(!File.Exists(Path.Combine(home,"update-pending.json")),"Предыдущее обновление было прервано. Нажмите «Восстановить обновление».");
  var m=Read(Path.Combine(home,"manifest.json"));var d=Parse(new UTF8Encoding(false,true).GetString(fetch(TextUpdate.Channel+"stable.json",65536)));
  Require(Convert.ToInt32(d["schema"])==1,"Формат обновления требует другой версии лаунчера.");
  string version=Field(d,"version");V(version);
  Require(V(Field(d,"min_launcher"))<=V(TextUpdate.LauncherVersion),"Для этого пакета требуется новая версия лаунчера.");
  Require(Field(d,"dat_original")==Field(m,"dat_original")&&Field(d,"font_modified")==Field(m,"font_modified"),"Пакет предназначен для другой версии игры или шрифта.");
  string hash=Field(d,"sha256");Require(System.Text.RegularExpressions.Regex.IsMatch(hash,"^[a-f0-9]{64}$"),"Неверная контрольная сумма в описании.");
  int length=Convert.ToInt32(d["bytes"]);Require(length>=1024&&length<=33554432,"Неверный размер пакета.");
  Require(Convert.ToInt32(d["records"])==56134,"Неверное количество строк в пакете.");
  string relative=Field(d,"file");Require(relative==version+"/language.lng"&&System.Text.RegularExpressions.Regex.IsMatch(version,"^[0-9]+\\.[0-9]+(?:\\.[0-9]+){0,2}$"),"Неверный путь пакета.");
  var current=V(LocalVersion(home));Require(V(version)>=current,"Канал предлагает устаревший пакет.");
  if(V(version)==current)Require(hash==Field(m,"lng"),"Содержимое версии изменилось. Автору нужно выпустить новый номер пакета.");
  return new TextUpdate{Version=version,Hash=hash,Bytes=length,Url=TextUpdate.Channel+relative,Notes=d.ContainsKey("notes")?Field(d,"notes"):"Исправления русского текста.",Available=V(version)>current};
 }
 public static TextUpdate Check(string home,Func<string,int,byte[]> fetch,string game){GameTextProfiles.RequireStableTarget(home,game);return Check(home,fetch);}
 static uint BE(byte[] b,int p){Require(p>=0&&p+4<=b.Length,"Повреждён заголовок LNG.");return ((uint)b[p]<<24)|((uint)b[p+1]<<16)|((uint)b[p+2]<<8)|b[p+3];}
 static Dictionary<string,int[]> Sections(byte[] b){
  Require(b.Length>=8&&Encoding.ASCII.GetString(b,0,4)=="LNGT"&&BE(b,4)==b.Length,"Повреждён файл перевода.");
  var result=new Dictionary<string,int[]>();int p=8;
  foreach(string tag in new[]{"HSHS","HSHT","SIDA","SIDB","LNGB"}){
   Require(p+8<=b.Length&&Encoding.ASCII.GetString(b,p,4)==tag,"Повреждена структура LNG.");int size=checked((int)BE(b,p+4)),extra=tag=="SIDA"?4:0;
   Require((long)p+8+extra+size<=b.Length,"Секция LNG выходит за пределы файла.");result[tag]=new[]{p+8+extra,size};
   if(tag=="SIDA")Require(BE(b,p+8)==56134&&size==56134*8,"Неверное количество записей LNG.");p+=8+extra+size;
  }
  Require(p==b.Length,"Лишние данные в LNG.");return result;
 }
 public static void ValidateLanguage(string original,string candidate){
  var old=File.ReadAllBytes(original);var next=File.ReadAllBytes(candidate);var a=Sections(old);var b=Sections(next);
  foreach(string tag in new[]{"HSHS","HSHT","SIDB"}){Require(a[tag][1]==b[tag][1],"Изменена таблица ключей.");for(int i=0;i<a[tag][1];i++)Require(old[a[tag][0]+i]==next[b[tag][0]+i],"Изменены ключи перевода.");}
  new UTF8Encoding(false,true).GetString(next,b["LNGB"][0],b["LNGB"][1]);
  for(int i=0;i<56134;i++){
   Require(BE(old,a["SIDA"][0]+i*8)==BE(next,b["SIDA"][0]+i*8),"Изменён порядок ключей.");
   int offset=checked((int)BE(next,b["SIDA"][0]+i*8+4));Require(offset<b["LNGB"][1],"Строка выходит за пределы LNG.");
   Require(Array.IndexOf(next,(byte)0,b["LNGB"][0]+offset,b["LNGB"][1]-offset)>=0,"Строка LNG не завершена.");
  }
 }
 static void Put(string from,string to){
  // Even an interruption during File.Copy leaves only a recognised data
  // file in .updates, never an unexpected executable-directory sibling.
  string area=Path.GetDirectoryName(Path.GetDirectoryName(from));
  string scratch=Path.Combine(area,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(scratch);
  string tmp=Path.Combine(scratch,"new"+Path.GetExtension(from));
  try{
   File.Copy(from,tmp);
   using(var f=File.Open(tmp,FileMode.Open,FileAccess.Write,FileShare.None))f.Flush(true);
   if(File.Exists(to))File.Replace(tmp,to,null);else File.Move(tmp,to);
  }finally{
   try{if(File.Exists(tmp))File.Delete(tmp);Directory.Delete(scratch,false);}
   catch(IOException){}catch(UnauthorizedAccessException){}
  }
 }
 static string Payload(string h){return Path.Combine(h,"payload","language.lng");}
 static ArrayList Previous(Dictionary<string,object> m,string hash){var list=new ArrayList();foreach(var x in (IEnumerable)m["previous_lng"])list.Add(x);if(!list.Contains(hash))list.Add(hash);return list;}
 static void RealDirectories(string home){
  foreach(string target in new[]{home,Path.Combine(home,"payload"),Path.Combine(home,".updates")}){
   var d=new DirectoryInfo(target);while(d!=null){if(d.Exists)Require((d.Attributes&FileAttributes.ReparsePoint)==0,"Папка обновления содержит ссылку.");d=d.Parent;}
  }
  foreach(string target in new[]{Path.Combine(home,"manifest.json"),Payload(home)})Require((File.GetAttributes(target)&FileAttributes.ReparsePoint)==0,"Файл пакета является ссылкой.");
 }
 public static string Apply(string home,TextUpdate update,Func<string,int,byte[]> fetch,string game,bool install,Func<string,string,string> engine){
  // A stale/direct API call must be rejected before network, lock creation or writes.
  if(!String.IsNullOrWhiteSpace(game))GameTextProfiles.RequireStableTarget(home,game);
  else Require(!install,"Укажите и проверьте папку игры перед установкой обновления.");
  RealDirectories(home);using(var gate=new FileStream(Path.Combine(home,"update.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
   Require(!File.Exists(Path.Combine(home,"update-pending.json")),"Сначала восстановите прерванное обновление.");
   // Recheck against current disk state; never trust a stale UI selection.
   var fresh=Check(home,fetch);Require(fresh.Version==update.Version&&fresh.Hash==update.Hash&&fresh.Available,"Сведения об обновлении изменились. Проверьте ещё раз.");
   var m=Read(Path.Combine(home,"manifest.json"));Require(Hash(Payload(home))==Field(m,"lng"),"Локальный перевод изменён вручную. Файл сохранён без изменений.");
   string contract=InstallContract(m),oldHash=Field(m,"lng"),oldDescriptor=Hash(Path.Combine(home,"manifest.json"));
   string dir=Path.Combine(home,".updates",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
   if(oldHash==fresh.Hash)File.Copy(Payload(home),Path.Combine(dir,"new.lng"));
   else File.WriteAllBytes(Path.Combine(dir,"new.lng"),fetch(fresh.Url,33554432));
   Require(new FileInfo(Path.Combine(dir,"new.lng")).Length==fresh.Bytes&&Hash(Path.Combine(dir,"new.lng"))==fresh.Hash,"Контрольная сумма или размер загрузки не совпадает.");
   ValidateLanguage(Payload(home),Path.Combine(dir,"new.lng"));
   File.Copy(Payload(home),Path.Combine(dir,"old.lng"));File.Copy(Path.Combine(home,"manifest.json"),Path.Combine(dir,"old.json"));
   m["previous_lng"]=Previous(m,Field(m,"lng"));m["lng"]=fresh.Hash;m["text_version"]=fresh.Version;((Dictionary<string,object>)m["payload"])["language.lng"]=fresh.Hash;
   StableLanguageHash(m,fresh.Hash);
   WriteTextManifest(Path.Combine(dir,"new.json"),m,contract);
   string pending=Path.Combine(home,"update-pending.json"),journal=Path.Combine(dir,"recovery.json");
   string descriptor=Path.Combine(home,"manifest.json"),nextDescriptor=Hash(Path.Combine(dir,"new.json"));
   Require(Hash(Path.Combine(dir,"old.lng"))==oldHash&&Hash(Path.Combine(dir,"old.json"))==oldDescriptor&&
           Hash(Payload(home))==oldHash&&Hash(descriptor)==oldDescriptor,"Перевод изменён во время подготовки.");
   Write(journal,new Dictionary<string,object>{{"transaction",Path.GetFileName(dir)},{"game",game},{"install",install},{"new_hash",fresh.Hash}});
   using(var f=File.Open(journal,FileMode.Open,FileAccess.Write,FileShare.None))f.Flush(true);
   File.Move(journal,pending);
   bool committed=false;
   try{
    if(oldHash!=fresh.Hash)Put(Path.Combine(dir,"new.lng"),Payload(home));
    Put(Path.Combine(dir,"new.json"),descriptor);
    Require(Hash(Payload(home))==fresh.Hash&&Hash(descriptor)==nextDescriptor,"Проверка установленного пакета не пройдена.");
    string output=install?engine(home,game):"Пакет обновлён в лаунчере. Для игры нажмите «Установить перевод».";
    committed=true;
    File.Delete(pending);return "UPDATE PASS; пакет "+fresh.Version+". "+output;
   }catch(Exception failure){
    // The engine already unwinds game writes. Roll back only the package and
    // never erase a user's edit or repeat an already-committed game operation.
    if(committed)throw new IOException("Обновление установлено, но журнал занят. Проверьте состояние перед повтором.",failure);
    try{
     string live=Hash(Payload(home)),meta=Hash(descriptor);
     Require((live==oldHash||live==fresh.Hash)&&(meta==oldDescriptor||meta==nextDescriptor)&&
             Hash(Path.Combine(dir,"old.lng"))==oldHash&&Hash(Path.Combine(dir,"old.json"))==oldDescriptor,
             "Пакет или резервная копия изменились.");
     if(live!=oldHash)Put(Path.Combine(dir,"old.lng"),Payload(home));
     if(meta!=oldDescriptor)Put(Path.Combine(dir,"old.json"),descriptor);
     Require(Hash(Payload(home))==oldHash&&Hash(descriptor)==oldDescriptor,"Контрольная проверка отката не пройдена.");
     File.Delete(pending);
    }catch(Exception rollback){
     throw new IOException("Нужно восстановление пакета. "+rollback.Message+" Причина: "+failure.Message,
         new AggregateException(failure,rollback));
    }
    throw new IOException("Предыдущий пакет перевода восстановлен автоматически. "+failure.Message,failure);
   }
  }
 }
 public static string RecoverLocal(string home){
  string marker=Path.Combine(home,"update-pending.json");
  if(!File.Exists(marker))return "";
  var journal=Read(marker);
  if(!(journal["install"] is bool)||(bool)journal["install"])return "";
  return RecoverCore(home,null,true);
 }
 public static string Recover(string home,Func<string,string,string> engine){return RecoverCore(home,engine,false);}
 static string RecoverCore(string home,Func<string,string,string> engine,bool localOnly){
  var preflight=Read(Path.Combine(home,"update-pending.json"));
  Require(!localOnly||(preflight["install"] is bool&&!(bool)preflight["install"]),"Автовосстановление доступно только для локального пакета.");
  if(Convert.ToBoolean(preflight["install"]))GameTextProfiles.RequireStableTarget(home,Field(preflight,"game"));
  RealDirectories(home);using(var gate=new FileStream(Path.Combine(home,"update.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
   string p=Path.Combine(home,"update-pending.json");var journal=Read(p);string id=Field(journal,"transaction");Require(System.Text.RegularExpressions.Regex.IsMatch(id,"^[a-f0-9]{32}$"),"Повреждён журнал обновления.");
   Require(Json.Serialize(journal)==Json.Serialize(preflight),"Журнал обновления изменился во время проверки.");
   string dir=Path.Combine(home,".updates",id);Require((File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0,"Транзакция является ссылкой.");
   var old=Read(Path.Combine(dir,"old.json"));Require(Hash(Path.Combine(dir,"old.lng"))==Field(old,"lng"),"Копия предыдущего текста повреждена.");
   var next=Read(Path.Combine(dir,"new.json"));
   string contract=InstallContract(old),liveHash=Hash(Payload(home)),meta=Hash(Path.Combine(home,"manifest.json"));
   foreach(string file in new[]{"old.lng","old.json","new.lng","new.json"})
    Require((File.GetAttributes(Path.Combine(dir,file))&FileAttributes.ReparsePoint)==0,"Обнаружена ссылка вместо резервной копии.");
   Require(InstallContract(next)==contract&&Field(next,"lng")==Field(journal,"new_hash")&&Hash(Path.Combine(dir,"new.lng"))==Field(next,"lng")&&
     (liveHash==Field(old,"lng")||liveHash==Field(next,"lng"))&&
     (meta==Hash(Path.Combine(dir,"old.json"))||meta==Hash(Path.Combine(dir,"new.json"))),
     "Файлы не относятся к прерванной операции. Автоматическая замена остановлена.");
   ValidateLanguage(Path.Combine(dir,"old.lng"),Path.Combine(dir,"new.lng"));
   if(localOnly||!Convert.ToBoolean(journal["install"])){
    Put(Path.Combine(dir,"old.lng"),Payload(home));Put(Path.Combine(dir,"old.json"),Path.Combine(home,"manifest.json"));
    Require(Hash(Payload(home))==Field(old,"lng")&&Hash(Path.Combine(home,"manifest.json"))==Hash(Path.Combine(dir,"old.json")),
        "Не удалось проверить локальное восстановление.");
    File.Delete(p);return "RECOVERY PASS; предыдущий пакет автоматически восстановлен. Игра не менялась.";
   }
   // Recovery needs to recognise the newly installed hash, but the bootstrap
   // only admits the exact old or new descriptor of the pending transaction.
   // Publish an equivalent second transaction BEFORE changing that descriptor.
   // Its new side is shared with the first, so either journal is restartable.
   string descriptor=Path.Combine(home,"manifest.json");
   string newHash=Field(journal,"new_hash");
   var history=Previous(old,newHash);
   bool known=false;
   foreach(object item in (IEnumerable)old["previous_lng"])if(Convert.ToString(item)==newHash)known=true;
   if(!known){
    Require(history.Count<=1024,"История восстановления переполнена.");
    string resume=Path.Combine(home,".updates",Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(resume);
    Require((File.GetAttributes(resume)&FileAttributes.ReparsePoint)==0,"Папка восстановления является ссылкой.");
    foreach(string name in new[]{"old.lng","new.lng","new.json"}){
     string source=Path.Combine(dir,name),target=Path.Combine(resume,name);
     File.Copy(source,target);
     using(var f=File.Open(target,FileMode.Open,FileAccess.Write,FileShare.None))f.Flush(true);
     Require(Hash(target)==Hash(source),"Повторная копия перевода повреждена.");
    }
    old["previous_lng"]=history;
    string recovery=Path.Combine(resume,"old.json");
    WriteTextManifest(recovery,old,contract);
    using(var f=File.Open(recovery,FileMode.Open,FileAccess.Write,FileShare.None))f.Flush(true);
    string marker=Path.Combine(resume,"recovery.json");
    journal["transaction"]=Path.GetFileName(resume);
    Write(marker,journal);
    Require(Json.Serialize(Read(p))==Json.Serialize(preflight)&&Hash(descriptor)==meta&&Hash(Payload(home))==liveHash,
       "Пакет изменился во время восстановления.");
    string shared=Path.Combine(resume,"new.json");
    if(meta!=Hash(shared))Put(shared,descriptor);
    Require(Hash(descriptor)==Hash(shared),"Не удалось проверить переход между журналами.");
    Put(marker,p);
    Require(Hash(p)==Hash(marker),"Не удалось проверить журнал восстановления.");
    dir=resume;
   }
   Put(Path.Combine(dir,"old.lng"),Payload(home));Put(Path.Combine(dir,"old.json"),descriptor);
   Require(Hash(Payload(home))==Field(old,"lng")&&Hash(descriptor)==Hash(Path.Combine(dir,"old.json")),
        "Не удалось подтвердить возврат прежнего перевода.");
   // If an installed game had been updated before a crash, explicitly reinstall
   // the previous text. The native text installer preserves the original backup.
   string game=Field(journal,"game");if(Convert.ToBoolean(journal["install"]))engine(home,game);
   File.Delete(p);return "RECOVERY PASS; предыдущий пакет восстановлен.";
  }
 }
}

// Optional transport only. CatalogFeed.Import owns all signature, lineage,
// rollback and atomic persistence decisions. The URL never comes from a server.
internal static class OnlineProfiles {
 internal const string Channel="https://raw.githubusercontent.com/kasyanovea17-crypto/F1-25-Russian/f1ru-catalog-v1/F1RU-catalog.signed";
 const int Limit=49152;
 internal static byte[] ReadBounded(Stream input,long length){
  if(length==0||length>Limit||length< -1)throw new IOException("Недопустимый размер каталога профилей.");
  using(var buffer=new MemoryStream()){
   byte[] block=new byte[4096];int read;
   while((read=input.Read(block,0,block.Length))>0){
    if(buffer.Length+read>Limit)throw new IOException("Каталог профилей больше 48 КБ.");
    buffer.Write(block,0,read);
   }
   if(buffer.Length==0||(length>=0&&buffer.Length!=length))throw new IOException("Каталог профилей пуст или загружен не полностью.");
   return buffer.ToArray();
  }
 }
 internal static HttpWebRequest Request(){
  if((int)ServicePointManager.SecurityProtocol!=0&&(ServicePointManager.SecurityProtocol&SecurityProtocolType.Tls12)==0)ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
  var r=(HttpWebRequest)WebRequest.Create(new Uri(Channel,UriKind.Absolute));
  r.Method="GET";r.UserAgent="F1RU-Catalog/1";r.AllowAutoRedirect=false;
  r.UseDefaultCredentials=false;r.Credentials=null;r.PreAuthenticate=false;r.CookieContainer=null;
  r.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
  r.Timeout=12000;r.ReadWriteTimeout=8000;r.MaximumResponseHeadersLength=32;
  return r;
 }
 internal static IOException Unavailable(int status,string reason){
  if(status==404)return new IOException("GitHub: подписанный каталог пока недоступен (HTTP 404). Проверьте позже. Локальные профили сохранены.");
  return new IOException("GitHub: каталог не получен ("+(status>0?"HTTP "+status:reason)+"). Локальные профили сохранены.");
 }
 static byte[] Download(){
  var r=Request();
  using(var deadline=new System.Threading.Timer(delegate(object ignored){r.Abort();},null,20000,System.Threading.Timeout.Infinite)){
   try{
    using(var response=(HttpWebResponse)r.GetResponse()){
     if(response.StatusCode!=HttpStatusCode.OK||response.ResponseUri!=r.RequestUri)throw Unavailable((int)response.StatusCode,"");
     using(var s=response.GetResponseStream())return ReadBounded(s,response.ContentLength);
    }
   }catch(WebException ex){
    using(var response=ex.Response as HttpWebResponse)throw Unavailable(response==null?0:(int)response.StatusCode,ex.Status.ToString());
   }
  }
 }
 internal static string ImportBytes(string home,Func<string,string,string> import,byte[] bytes,string temp){
  if(import==null)throw new ArgumentNullException("import");
  if(bytes==null||bytes.Length==0||bytes.Length>Limit)throw new IOException("Неверный размер входящего каталога.");
  string dir=Path.Combine(Path.GetFullPath(temp),"F1RU-Profiles-"+Guid.NewGuid().ToString("N"));
  string file=Path.Combine(dir,"F1RU-catalog.signed");
  Directory.CreateDirectory(dir);bool created=false;
  try{
   using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
    created=true;stream.Write(bytes,0,bytes.Length);stream.Flush(true);
   }
   string result=import(home,dir);
   if(String.IsNullOrEmpty(result)||(!result.StartsWith("Каталог профилей актуален:",StringComparison.Ordinal)&&!result.StartsWith("Каталог профилей обновлён:",StringComparison.Ordinal)))
    throw new IOException("GitHub: проверка входящего каталога не завершена успешно. "+result);
   return "GitHub: подпись проверена. "+result;
  }finally{
   try{if(created)File.Delete(file);Directory.Delete(dir,false);}catch(IOException){}catch(UnauthorizedAccessException){}
  }
 }
 public static string Check(string home,Func<string,string,string> import){
  return ImportBytes(home,import,Download(),Path.GetTempPath());
 }
}
