using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Local support evidence only. Never changes game files or protection settings.
internal static class SupportDiagnostics {
 internal static Func<bool,string,bool> SignedFont {get;set;}
 const int MaxEvents=160, MaxDetail=12288, MaxJournalBytes=4194304;
 static readonly object Gate=new object();
 static readonly List<Dictionary<string,object>> Events=new List<Dictionary<string,object>>();
 static readonly string Session=Guid.NewGuid().ToString("N");
 static bool enabled;
 static string storage="", journalError="", homeDirectory="";
 static readonly UTF8Encoding Utf8=new UTF8Encoding(false);
 static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=16777216,RecursionLimit=32};}
 static string Utc(){return DateTime.UtcNow.ToString("o");}
 static string Limit(string value,int max){if(value==null)return "";return value.Length<=max?value:value.Substring(0,max)+" [TRUNCATED]";}
 internal static string Redact(string value){
  if(String.IsNullOrEmpty(value))return "";
  string text=Limit(value,262144);
  try {
   string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
   if(!String.IsNullOrEmpty(profile)){text=Regex.Replace(text,Regex.Escape(profile.Replace("\\","\\\\")),"%USERPROFILE%",RegexOptions.IgnoreCase);text=Regex.Replace(text,Regex.Escape(profile),"%USERPROFILE%",RegexOptions.IgnoreCase);}
   text=Regex.Replace(text,@"(?i)([a-z]:[\\/]+(?:Users|Documents and Settings)[\\/]+)[^\\/\r\n""<>]+","$1<USER>");
   text=Regex.Replace(text,@"(?i)(/Users/|/home/)[^/\s""<>]+","$1<USER>");
   text=Regex.Replace(text,@"(?i)\b[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}\b","<EMAIL>");
   text=Regex.Replace(text,@"(?i)(https?://)[^/\s:@]+:[^/\s@]+@","$1<REDACTED>@");
   // Escaped JSON embedded in a log string has ambiguous quoting. Omit the
   // remaining line rather than risk exposing part of a credential value.
   text=Regex.Replace(text,@"(?i)(\b(?:authorization|password|passwd|token|access_token|refresh_token|api[_-]?key|secret|steamid|accountid|username)\b\\+[""']\s*[:=]\s*)[^\r\n]*","$1<REDACTED escaped credential line>");
   text=Regex.Replace(text,@"(?i)(\b(?:authorization|password|passwd|token|access_token|refresh_token|api[_-]?key|secret|steamid|accountid|username)\b[""']?\s*[:=]\s*)""(?:\\.|[^""\\])*""","$1\"<REDACTED>\"");
   text=Regex.Replace(text,@"(?i)(\b(?:authorization|password|passwd|token|access_token|refresh_token|api[_-]?key|secret|steamid|accountid|username)\b[""']?\s*[:=]\s*)'[^\r\n]*","$1<REDACTED quoted credential line>");
   text=Regex.Replace(text,@"(?i)(\b(?:authorization|password|passwd|token|access_token|refresh_token|api[_-]?key|secret|steamid|accountid)\b[""']?\s*[:=]\s*[""']?)(?:Bearer\s+)?[^\s,""';&}\r\n]+","$1<REDACTED>");
   text=Regex.Replace(text,@"(?i)\bBearer\s+[A-Za-z0-9._~+/=\-]+","Bearer <REDACTED>");
   text=Regex.Replace(text,@"(?i)\b(?:gh[pousr]_[A-Za-z0-9_]{12,}|github_pat_[A-Za-z0-9_]{12,}|sk-[A-Za-z0-9_-]{16,})\b","<REDACTED>");
   // Omit the rest of sensitive header lines, including quoted and multipart values.
   text=Regex.Replace(text,@"(?im)\b(cookie|set-cookie|proxy-authorization|authorization|x-api-key|client_secret|private_key|id_token|sessionid|username|password|passwd|token|access_token|refresh_token|api[_-]?key|secret)\b[""']?\s*[:=][^\r\n]*","$1=<REDACTED>");
   text=Regex.Replace(text,@"(?i)\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*","<REDACTED>");
   text=Regex.Replace(text,@"(?i)(https?://[^\s?#]+)[?#][^\s]*","$1?<REDACTED>");
   var cleaned=new StringBuilder(text.Length);foreach(char c in text)if(!Char.IsControl(c)||c=='\n'||c=='\r'||c=='\t')cleaned.Append(c);return cleaned.ToString();
  }catch{return "[Redaction failed: content omitted]";}
 }
 internal static void Initialize(string home){
  try{InitializeForTests(home,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Karsvein","F1RU","diagnostics"));}catch{lock(Gate){enabled=true;journalError="Journal initialization failed.";}}
 }
 // Explicit owned storage makes self-tests independent of the user's profile.
 internal static void InitializeForTests(string home,string ownedStorage){
  lock(Gate){
   enabled=true;homeDirectory=home??"";Events.Clear();journalError="";storage="";
   try{
    storage=LocalPath(ownedStorage,false);string file=Path.Combine(storage,"events.json");
    FileAttributes existing;if(TryAttributes(file,out existing)){
     LocalPath(file,true);var info=new FileInfo(file);if(info.Length>MaxJournalBytes)throw new InvalidDataException("Journal exceeds size limit.");
     object[] old=Json().DeserializeObject(File.ReadAllText(file,Utf8)) as object[];if(old==null)throw new InvalidDataException("Journal shape invalid.");
     for(int i=Math.Max(0,old.Length-MaxEvents);i<old.Length;i++){
      var item=old[i] as Dictionary<string,object>;if(item==null)continue;
      // Previous files are untrusted: retain only the known bounded scalar schema.
      var safe=new Dictionary<string,object>();
      foreach(string key in new[]{"utc","session","operation","component","action","gameDirectory","kind","stage","lastStage","build","detail","exception","exceptionType","hResult"}){object v;if(item.TryGetValue(key,out v)&&v is string)safe[key]=Limit(Redact((string)v),key=="detail"||key=="exception"?MaxDetail:1024);}
      object code;if(item.TryGetValue("exitCode",out code)&&code is int)safe["exitCode"]=code;
      if(item.TryGetValue("nativeErrorCode",out code)&&code is int)safe["nativeErrorCode"]=code;
      if(item.TryGetValue("failed",out code)&&code is bool)safe["failed"]=code;
      if(safe.ContainsKey("operation")&&safe.ContainsKey("kind"))Events.Add(safe);
     }
    }
   }catch(Exception e){journalError=Limit(Redact(e.GetType().Name+": "+e.Message),1024);}
  }
 }
 internal static string Begin(string component,string action,string game){
  string id=Guid.NewGuid().ToString("N");
  try{Add(id,"begin","start","",null,new Dictionary<string,object>{{"component",Limit(Redact(component),128)},{"action",Limit(Redact(action),128)},{"gameDirectory",Limit(Redact(game),1024)}});}catch{}
  return id;
 }
 internal static void Stage(string id,string stage,string message){try{Add(id,"stage",stage,message,null,null);}catch{}}
 internal static void End(string id,int code,string detail,Exception error){
  try{
   bool failed=code!=0||error!=null;
   var fields=new Dictionary<string,object>{{"exitCode",code},{"failed",failed}};
   if(error!=null){
    fields["exception"]=ExceptionText(error);
    fields["exceptionType"]=error.GetType().FullName;
    fields["hResult"]="0x"+error.HResult.ToString("X8");
    Exception at=error;
    for(int i=0;at!=null&&i<8;i++,at=at.InnerException){
     var native=at as Win32Exception;
     if(native!=null){fields["nativeErrorCode"]=native.NativeErrorCode;break;}
     // Only a Win32 HRESULT can supply a native code. Keep the outer HRESULT too.
     if(at is IOException&&(at.HResult&unchecked((int)0xffff0000))==unchecked((int)0x80070000)&&!fields.ContainsKey("nativeErrorCode"))
      fields["nativeErrorCode"]=at.HResult&0xffff;
    }
   }
   Add(id,"end",failed?"failed":"completed",detail,error,fields);
  }catch{} // Diagnostics never change the outcome of the operation.
 }
 static string ExceptionText(Exception error){
  var s=new StringBuilder();for(int i=0;error!=null&&i<8;i++,error=error.InnerException){s.Append(error.GetType().FullName).Append(" HResult=0x").Append(error.HResult.ToString("X8"));var native=error as Win32Exception;if(native!=null)s.Append(" NativeErrorCode=").Append(native.NativeErrorCode);s.Append(": ").Append(error.Message).AppendLine();s.AppendLine(error.StackTrace??"");}return Limit(Redact(s.ToString()),MaxDetail);
 }
 static void Add(string id,string kind,string stage,string detail,Exception ignored,Dictionary<string,object> fields){
  lock(Gate){if(!enabled)return;var item=new Dictionary<string,object>{{"utc",Utc()},{"build",BuildLabel()},{"session",Session},{"operation",Limit(id,128)},{"kind",kind},{"stage",Limit(Redact(stage),128)},{"detail",Limit(Redact(detail),MaxDetail)}};
   for(int i=Events.Count-1;i>=0;i--){object previousId;if(Events[i].TryGetValue("operation",out previousId)&&String.Equals(Convert.ToString(previousId),id,StringComparison.Ordinal)){foreach(string key in new[]{"component","action","gameDirectory"}){object v;if(Events[i].TryGetValue(key,out v))item[key]=v;}if(kind=="end"){object previousStage;if(Events[i].TryGetValue("stage",out previousStage))item["lastStage"]=previousStage;}break;}}
   if(fields!=null)foreach(var f in fields)item[f.Key]=f.Value;Events.Add(item);while(Events.Count>MaxEvents)Events.RemoveAt(0);Persist();}
 }
 static void Persist(){
  if(String.IsNullOrEmpty(storage))return;
  string temp="";
  try{
   LocalPath(storage,false);Directory.CreateDirectory(storage);LocalPath(storage,true);
   string path=Path.Combine(storage,"events.json");temp=Path.Combine(storage,"events."+Guid.NewGuid().ToString("N")+".tmp");
   byte[] bytes=Utf8.GetBytes(Json().Serialize(Events));while(bytes.Length>MaxJournalBytes&&Events.Count>1){Events.RemoveAt(0);bytes=Utf8.GetBytes(Json().Serialize(Events));}if(bytes.Length>MaxJournalBytes)throw new InvalidDataException("Journal exceeds size limit.");
   using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){file.Write(bytes,0,bytes.Length);file.Flush(true);}
   if(File.Exists(path)){LocalPath(path,true);File.Replace(temp,path,null);}else File.Move(temp,path);temp="";
  }catch(Exception e){journalError=Limit(Redact(e.GetType().Name+": "+e.Message),1024);}finally{if(temp.Length>0)try{File.Delete(temp);}catch{}}
 }
 static string LocalPath(string raw,bool mustExist){
  if(String.IsNullOrWhiteSpace(raw)||raw.Length>1024)throw new ArgumentException("Local path is missing or too long.");
  string path=Path.GetFullPath(raw);if(path.StartsWith(@"\\",StringComparison.Ordinal)||path.StartsWith("//",StringComparison.Ordinal))throw new IOException("Remote path skipped.");
  string root=Path.GetPathRoot(path);if(String.IsNullOrEmpty(root)||new DriveInfo(root).DriveType==DriveType.Network)throw new IOException("Remote drive skipped.");
  string at=path;int depth=0;
  while(!String.IsNullOrEmpty(at)&&depth++<64){FileAttributes attributes;if(TryAttributes(at,out attributes)&&(attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Reparse path skipped.");at=Path.GetDirectoryName(at);}
  FileAttributes found;if(mustExist&&!TryAttributes(path,out found))throw new FileNotFoundException("Path not found.",path);return path;
 }
 static bool TryAttributes(string path,out FileAttributes attributes){try{attributes=File.GetAttributes(path);return true;}catch(FileNotFoundException){attributes=0;return false;}catch(DirectoryNotFoundException){attributes=0;return false;}}
 static object Section(Func<object> collect){try{return collect();}catch(Exception e){return new Dictionary<string,object>{{"status","error"},{"error",ExceptionText(e)}};}}
 static string Hash(string path,long maxBytes){
  if(new FileInfo(path).Length>maxBytes)return "skipped_size_limit";
  var watch=Stopwatch.StartNew();using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var sha=SHA256.Create()){
   byte[] buffer=new byte[65536];int n;long total=0;while((n=file.Read(buffer,0,buffer.Length))>0){total+=n;if(total>maxBytes||watch.ElapsedMilliseconds>(maxBytes>268435456?12000:2000))return "skipped_time_or_size_limit";sha.TransformBlock(buffer,0,n,null,0);}sha.TransformFinalBlock(new byte[0],0,0);return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
  }
 }
 static object FileEvidence(string raw,bool hash,long maxBytes){
  return Section(delegate{
   string path=LocalPath(raw,false);var data=new Dictionary<string,object>{{"path",Redact(path)}};FileAttributes attributes;if(!TryAttributes(path,out attributes)){data["status"]="not_found";return data;}if((attributes&FileAttributes.Directory)!=0)throw new IOException("Expected file is a directory.");
   LocalPath(path,true);var info=new FileInfo(path);data["status"]="read";data["bytes"]=info.Length;data["lastWriteUtc"]=info.LastWriteTimeUtc.ToString("o");
   if(path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)){var v=FileVersionInfo.GetVersionInfo(path);data["fileVersion"]=Redact(v.FileVersion);data["productVersion"]=Redact(v.ProductVersion);}
   data["readOnly"]=(attributes&FileAttributes.ReadOnly)!=0;
   if(hash){
    try{
     string digest=Hash(path,maxBytes);var after=new FileInfo(path);
     bool stable=after.Exists&&after.Length==info.Length&&after.LastWriteTimeUtc==info.LastWriteTimeUtc;
     data["stableSnapshot"]=stable;data["sha256"]=stable?digest:"unstable";
     data["hashStatus"]=!stable?"changed_during_read":digest.Length==64?"complete":digest;
    }catch(Exception e){data["hashStatus"]="error";data["hashError"]=ExceptionText(e);}
   }else data["hashStatus"]="metadata_only";
   return data;
  });
 }
 static object EnvironmentEvidence(){
  return Section(delegate{bool admin=false;using(var identity=WindowsIdentity.GetCurrent())admin=new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);return new Dictionary<string,object>{{"status","read"},{"os",Environment.OSVersion.VersionString},{"os64bit",Environment.Is64BitOperatingSystem},{"process64bit",Environment.Is64BitProcess},{"clr",Environment.Version.ToString()},{"elevatedAdministrator",admin},{"uiCulture",System.Globalization.CultureInfo.CurrentUICulture.Name},{"antivirusVerdict","not_obtained"},{"securitySettingsRead",false}};});
 }
 // All evidence paths are fixed by the launcher. Manifest values are compared, never opened as paths.
 static object DiskEvidence(string directory){
  return Section(delegate{var d=new DriveInfo(Path.GetPathRoot(directory));return new Dictionary<string,object>{{"status","read"},{"availableBytes",d.AvailableFreeSpace},{"totalBytes",d.TotalSize},{"format",d.DriveFormat}};});
 }
 static object InventoryValue(object item,string key){
  var row=item as Dictionary<string,object>;object value;
  return row!=null&&row.TryGetValue(key,out value)?value:null;
 }
 static string InventoryText(object item,string key){
  return InventoryValue(item,key) as string??"";
 }
 static string InventoryDigest(Dictionary<string,object> files,string name){
  object row;if(!files.TryGetValue(name,out row)||InventoryText(row,"hashStatus")!="complete")return "";
  return InventoryText(row,"sha256");
 }
 static string CompareResource(Dictionary<string,object> files,string name,string expected,string alternate,bool language){
  object row;if(!files.TryGetValue(name,out row))return "not_checked";
  if(InventoryText(row,"status")=="not_found")return "missing";
  string hash=InventoryDigest(files,name);if(hash.Length==0)return "not_measured";
  if(hash==expected)return language?"russian":"match";
  if(language&&hash==alternate)return "original_names";
  return expected.Length==64?"other":"no_reference";
 }
 static object TranslationEvidence(string home,Dictionary<string,object> files){
  return Section(delegate{
   var result=new Dictionary<string,object>{{"status","no_exact_exe_profile"},{"basis","packaged_manifest_only"},{"playbackVerified",false},{"installationAuthorizedByReport",false}};
   string exe=InventoryDigest(files,"F1_25.exe"),dat=InventoryDigest(files,"game.dat");
   if(exe.Length!=64){result["status"]="exe_not_measured";return result;}
   string path=LocalPath(Path.Combine(home,"manifest.json"),true);
   byte[] bytes;
   using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
    if(stream.Length>1048576)throw new InvalidDataException("Manifest exceeds size limit.");
    using(var reader=new BinaryReader(stream))bytes=reader.ReadBytes((int)stream.Length);
   }
   var m=Json().DeserializeObject(Utf8.GetString(bytes).TrimStart('\uFEFF'));
   var profiles=InventoryValue(m,"native_profiles") as object[];
   if(profiles==null||profiles.Length>128)throw new InvalidDataException("Invalid profile inventory.");
   object profile=null;
   foreach(object entry in profiles)if(InventoryText(entry,"exe_sha256")==exe){
    if(profile!=null){result["status"]="ambiguous_exe_profile";return result;}profile=entry;
   }
   if(profile==null)return result;
   string version=InventoryText(profile,"game_version"),label=InventoryText(profile,"build_label");
   result["profile"]=Limit(Redact(label.Length>0?label:version),100);
   bool classic=exe=="46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389"&&dat=="070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2";
   result["archive"]=dat.Length==0?"not_measured":classic?"classic_v0.28":dat==InventoryText(profile,"dat_original")?"stock":dat==InventoryText(profile,"dat_installed")?"localized":"other";
   object language=InventoryValue(InventoryValue(m,"language_sets"),version)??m;
   string standard=InventoryText(language,"lng"),original=InventoryText(InventoryValue(InventoryValue(language,"translation_variants"),"original_names"),"sha256");
   var targets=InventoryValue(profile,"install_files") as object[];
   var hashes=new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
   if(targets!=null)foreach(object item in targets)hashes[InventoryText(item,"target")]=InventoryText(item,"sha256");
   const string fonts=@"2025_asset_groups\ui_package\",texts=@"localisation\2025_russian\";
   var stock=InventoryValue(profile,"stock_files");
   result["stockJapaneseFont"]=CompareResource(files,fonts+"fonts_japanese.erp",InventoryText(stock,fonts+"fonts_japanese.erp"),"",false);
   result["stockEfigsFont"]=CompareResource(files,fonts+"fonts_efigs_r_p.erp",InventoryText(stock,fonts+"fonts_efigs_r_p.erp"),"",false);
   result["russianFont"]=CompareResource(files,fonts+"fonts_russian.erp",InventoryText(hashes,fonts+"fonts_russian.erp"),"",false);
   result["russianFontSmall"]=CompareResource(files,fonts+"fonts_russian_r_p.erp",InventoryText(hashes,fonts+"fonts_russian_r_p.erp"),"",false);
   if(classic&&InventoryDigest(files,fonts+"fonts_russian_r_p.erp")=="49f786c9f63d75d91d51fc1e5fe108b94456e3b3c1b5e3d0e0ca8a81363baf4c")result["russianFontSmall"]="match";
   if(SignedFont!=null&&exe=="46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389"&&
      (classic||dat=="9c93b8251d0c6f576c2e346247edb47a789da2837f7e2da4fedb2d434986cdec")&&
      SignedFont(classic,InventoryDigest(files,fonts+"fonts_russian_r_p.erp")))result["russianFontSmall"]="match";
   result["languageEnglishSlot"]=CompareResource(files,texts+"language_eng.lng",standard,original,true);
   result["languageJapaneseSlot"]=CompareResource(files,texts+"language_jap.lng",standard,original,true);
   result["status"]="compared";return result;
  });
 }
 // Baselines are display evidence only. They never authorize installation or supply repair bytes.
 internal static string CareDirectory(){
  return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Karsvein","F1RU","care-v1");
 }
 internal static bool OnlineEnabled(){
  try{string p=LocalPath(Path.Combine(CareDirectory(),"github.opt-in"),false);return File.Exists(p)&&new FileInfo(p).Length==3&&File.ReadAllText(p)=="yes";}catch{return false;}
 }
 internal static void SetOnline(bool value){
  string dir=LocalPath(CareDirectory(),false);Directory.CreateDirectory(dir);
  string p=LocalPath(Path.Combine(dir,"github.opt-in"),false);
  if(!value){if(File.Exists(p))File.Delete(p);return;}
  if(OnlineEnabled())return;
  using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None)){byte[] bytes=Utf8.GetBytes("yes");f.Write(bytes,0,bytes.Length);}
 }
 static string AdviceForTranslation(Dictionary<string,object> tr){
  string archive=Field(tr,"archive"),a=Field(tr,"languageEnglishSlot"),b=Field(tr,"languageJapaneseSlot");
  if(archive=="stock")return "Исходный архив игры. Для русского текста установите перевод после проверки совместимости.";
  if(archive!="localized"&&archive!="classic_v0.28")return "Нужна проверка совместимости. Определить необходимость переустановки пока нельзя.";
  if(a!=b||(a!="original_names"&&a!="russian"))return "Текст отличается или не проверен. Сначала проверьте копию перевода и журнал.";
  if(Field(tr,"russianFont")!="match"||Field(tr,"russianFontSmall")!="match")
   return "Текст на месте. Проверьте шрифты в разделе «Шрифты» или восстановите их из копии.";
  return "Файлы перевода совпадают с комплектом. Переустановка текста не требуется.";
 }
 static readonly object ScanGate=new object();
 // UI receives structured evidence from the same read, never from localized log strings.
 internal sealed class CareSnapshot {
  internal readonly string Profile, Font;
  internal readonly int Changed, Unknown;
  internal readonly bool Stock, Matches;
  internal bool VersionChanged,TranslationReset;
  internal string Build;
  internal CareSnapshot(Dictionary<string,object> tr,int changed,int unknown){
   string archive=Field(tr,"archive"),slot=Field(tr,"languageEnglishSlot");
   Changed=changed;Unknown=unknown;Profile=Field(tr,"profile");
   Stock=archive=="stock";
   bool localized=archive=="localized"||archive=="classic_v0.28";
   bool fonts=Field(tr,"russianFont")=="match"&&Field(tr,"russianFontSmall")=="match";
   Font=Stock?"Оригинал":!localized?"Не определён":!fonts?"Проверьте шрифт":
    archive=="classic_v0.28"?"Классический · v0.28":"Современный";
   Matches=localized&&fonts&&(slot=="original_names"||slot=="russian")&&slot==Field(tr,"languageJapaneseSlot");
  }
 }
 internal static string CompareGame(string home,string game,string root){
  CareSnapshot snapshot;
  return CompareForBoard(home,game,root,out snapshot);
 }
 internal static string CompareForBoard(string home,string game,string root,out CareSnapshot snapshot){
  return CompareProgress(home,game,root,out snapshot,null);
 }
 internal static string CompareProgress(string home,string game,string root,out CareSnapshot snapshot,Action<int,int> progress){
  return CompareStable(home,game,root,out snapshot,progress,null);
 }
 internal static string CompareStable(string home,string game,string root,out CareSnapshot snapshot,Action<int,int> progress,Action beforeCommit){
  snapshot=null;
  lock(ScanGate){
   string dir=LocalPath(game,true).TrimEnd('\\');
   if(!File.Exists(Path.Combine(dir,"F1_25.exe")))throw new IOException("В выбранной папке нет F1_25.exe.");
   string key;using(var sha=SHA256.Create())key=BitConverter.ToString(sha.ComputeHash(Utf8.GetBytes(dir.ToUpperInvariant()))).Replace("-","");
   root=LocalPath(root,false);Directory.CreateDirectory(root);
   string file=LocalPath(Path.Combine(root,key+".json"),false);
   var prev=new Dictionary<string,string>();bool first=!File.Exists(file);
   if(!first){
    if(new FileInfo(file).Length>32768)throw new IOException("Слишком большой снимок сравнения.");
    prev=Json().Deserialize<Dictionary<string,string>>(File.ReadAllText(file,Utf8));
    if(prev==null)throw new IOException("Повреждён снимок сравнения.");
   }
   var info=(Dictionary<string,object>)GameEvidence(dir,home,true,progress);
   if(Field(info,"status")!="read")throw new IOException("Не удалось проверить папку. "+Field(info,"error"));
   var tr=InventoryValue(info,"translationEvidence") as Dictionary<string,object>;
   var state=new Dictionary<string,string>();var details=new StringBuilder();int changed=0,unknown=0;
   bool versionChanged=false;
   foreach(Dictionary<string,object> item in (List<object>)info["files"]){
    string name=Field(item,"relative"),before,now=Field(item,"sha256");
    if(!prev.TryGetValue(name,out before)||!Regex.IsMatch(before??"",@"\A(?:missing|[0-9a-f]{64})\z"))before="";
    if(Field(item,"status")=="not_found")now="missing";
    else if(Field(item,"hashStatus")!="complete"){
     unknown++;details.AppendLine("Не проверен: "+name+" · "+Field(item,"hashStatus")+" "+Field(item,"error")+" "+Field(item,"hashError"));
     if(before!="")state[name]=before;continue;
    }
    state[name]=now;
    if(before==""||before==now)continue;
    if(name=="F1_25.exe"&&before!="missing"&&now!="missing")versionChanged=true;
    changed++;details.AppendLine((now=="missing"?"Удалён: ":before=="missing"?"Добавлен: ":"Изменён: ")+name);
    details.AppendLine("  "+before+" → "+now);
   }
   var steam=InventoryValue(info,"steam") as Dictionary<string,object>;
   string build=Field(steam,"buildid"),oldBuild;
   if(prev.TryGetValue("build",out oldBuild)&&Regex.IsMatch(oldBuild??"",@"\A\d{1,20}\z"))
    state["build"]=oldBuild; // keep a known value while Steam is replacing its manifest
   if(Regex.IsMatch(build,@"\A\d{1,20}\z")){
    state["build"]=build;
    if(prev.TryGetValue("build",out oldBuild)&&Regex.IsMatch(oldBuild??"",@"\A\d{1,20}\z")&&oldBuild!=build){
     versionChanged=true;details.Insert(0,"Steam Build: "+oldBuild+" → "+build+"\r\n");
    }
   }
   snapshot=new CareSnapshot(tr,changed,unknown){VersionChanged=versionChanged,Build=state.ContainsKey("build")?state["build"]:""};
   string saved;
   bool hadTranslation=prev.TryGetValue("textReady",out saved)&&saved=="yes";
   snapshot.TranslationReset=versionChanged&&unknown==0&&hadTranslation&&snapshot.Stock;
   state["textReady"]=(unknown==0?snapshot.Matches:hadTranslation)?"yes":"no";
   string tmp=Path.Combine(root,Guid.NewGuid().ToString("N")+".tmp");bool created=false;
   try{
    byte[] bytes=Utf8.GetBytes(Json().Serialize(state));
    using(var fs=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created=true;fs.Write(bytes,0,bytes.Length);fs.Flush(true);}
    // A cancelled or stale garage check must not replace the previous inventory.
    if(beforeCommit!=null)beforeCommit();
    if(first)File.Move(tmp,file);else File.Replace(tmp,file,null);created=false;
   }finally{if(created)File.Delete(tmp);}
   if(versionChanged)details.Insert(0,"Обнаружено изменение сборки F1 25. "+
     (unknown>0?"Дождитесь обновления игры и повторите проверку.":snapshot.Matches?"Перевод совпадает с комплектом. Повторная установка не требуется.":
     snapshot.TranslationReset?"Игра вернула исходные файлы. Сначала проверьте совместимость, затем установите перевод заново.":
     snapshot.Stock?"Обнаружен оригинал. Проверьте совместимость перед установкой перевода.":"Проверьте совместимость, прежде чем менять файлы.")+"\r\n");
   return AdviceForTranslation(tr)+"\r\n"+(first?"Первое сравнение: сохранён исходный снимок.":"С прошлого сравнения изменено файлов: "+changed+".")+
    (unknown>0?" Не проверено: "+unknown+".":"")+"\r\n"+Field(tr,"profile")+"   "+DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss")+
    "\r\nАрхив: "+Meaning(Field(tr,"archive"))+"   Текст: "+Meaning(Field(tr,"languageEnglishSlot"))+"\r\n"+details;
  }
 }

 static object GameEvidence(string game,string home,bool compareAudio=false,Action<int,int> progress=null){
  return Section(delegate{
   string directory=LocalPath(game,true);if(!Directory.Exists(directory))throw new IOException("Game directory is not a directory.");
   var data=new Dictionary<string,object>{{"status","read"},{"directory",Redact(directory)},{"actualPlaybackLanguage","not_measured"},{"runtimePlaybackVerified",false}};
   data["disk"]=DiskEvidence(directory);
   var files=new List<object>();var index=new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
   string[] targets={"F1_25.exe","F1_25_dx12.exe","EAAntiCheat.GameServiceLauncher.exe","game.dat",
    @"2025_asset_groups\ui_package\fonts_japanese.erp",@"2025_asset_groups\ui_package\fonts_efigs_r_p.erp",
    @"2025_asset_groups\ui_package\fonts_russian.erp",@"2025_asset_groups\ui_package\fonts_russian_r_p.erp",
    @"localisation\2025_russian\language_eng.lng",@"localisation\2025_russian\language_jap.lng",
    @"audio\2025\speech\en_engineer1_startup.nfs",@"audio\2025\speech\en_engineer1.nfs"};
   foreach(string name in targets){
    bool audio=name.EndsWith(".nfs",StringComparison.OrdinalIgnoreCase);
    var row=(Dictionary<string,object>)FileEvidence(Path.Combine(directory,name),!audio||compareAudio,
     audio||name=="game.dat"||name.StartsWith("F1_25",StringComparison.Ordinal)?536870912L:67108864L);
    row["relative"]=name;files.Add(row);index[name]=row;
    if(progress!=null)progress(files.Count,targets.Length);
   }
   data["files"]=files;data["translationEvidence"]=TranslationEvidence(home,index);
   data["steam"]=Section(delegate{
    var parent=Directory.GetParent(directory);if(parent==null||!String.Equals(parent.Name,"common",StringComparison.OrdinalIgnoreCase)||parent.Parent==null)return new Dictionary<string,object>{{"status","not_in_standard_library"}};
    string manifest=LocalPath(Path.Combine(parent.Parent.FullName,"appmanifest_3059520.acf"),true);if(new FileInfo(manifest).Length>262144)throw new InvalidDataException("Steam manifest exceeds size limit.");
    string text=File.ReadAllText(manifest);var result=new Dictionary<string,object>{{"status","read"},{"path",Redact(manifest)},{"configuredLanguage","unknown"},{"buildid","unknown"},{"actualPlaybackLanguage","not_measured"}};
    Match config=Regex.Match(text,"\"UserConfig\"\\s*\\{([^{}]{0,65536})\\}",RegexOptions.IgnoreCase);Match language=Regex.Match(config.Success?config.Groups[1].Value:"","\"language\"\\s*\"([^\"\\r\\n]{1,80})\"",RegexOptions.IgnoreCase);if(language.Success)result["configuredLanguage"]=Redact(language.Groups[1].Value);result["languageSource"]=language.Success?"AppState.UserConfig.language":"not_found";Match build=Regex.Match(text,"\"buildid\"\\s*\"([0-9]{1,30})\"",RegexOptions.IgnoreCase);if(build.Success)result["buildid"]=build.Groups[1].Value;return result;
   });return data;
  });
 }
 static object ProcessesEvidence(){
  return Section(delegate{var rows=new List<object>();foreach(string name in new[]{"F1_25","F1_25_dx12"}){Process[] processes=Process.GetProcessesByName(name);foreach(Process p in processes)using(p){var row=new Dictionary<string,object>{{"name",name},{"pid",p.Id}};try{row["path"]=Redact(p.MainModule.FileName);}catch(Exception e){row["pathStatus"]=e.GetType().Name;}rows.Add(row);}}return rows;});
 }
 // Identifies the embedded archive, not the outer EXE and not its publisher.
 // This metadata is for support only; it must never authorize an installation.
 internal static Dictionary<string,object> ResolveBuild(string single,string version,string digest,string directoryName){
  bool standalone=String.IsNullOrEmpty(single)&&String.IsNullOrEmpty(version)&&String.IsNullOrEmpty(digest);
  bool bundle=single=="1"&&!String.IsNullOrEmpty(version)&&version.Length<=48&&Regex.IsMatch(version,@"\A[0-9]+(?:\.[0-9]+){1,3}(?:-[A-Za-z0-9.-]+)?\z")&&digest!=null&&digest.Length==64&&Regex.IsMatch(digest,@"\A[0-9a-f]{64}\z")&&String.Equals(directoryName,version+"-"+digest,StringComparison.Ordinal);
  return new Dictionary<string,object>{{"status",bundle?"bundle":standalone?"standalone":"unknown"},{"label",bundle?"ID комплекта: "+digest.Substring(0,12):standalone?"Запуск из папки · без ID комплекта":"ID комплекта не определён"},{"version",bundle?version:null},{"archiveSha256",bundle?digest:null}};
 }
 static Dictionary<string,object> RunningBuild(){
  try{
   string directory=Path.GetDirectoryName(typeof(SupportDiagnostics).Assembly.Location);
   return ResolveBuild(Environment.GetEnvironmentVariable("F1RU_SINGLE_EXE"),Environment.GetEnvironmentVariable("F1RU_BUNDLE_VERSION"),Environment.GetEnvironmentVariable("F1RU_BUNDLE_ARCHIVE_SHA256"),Path.GetFileName(directory));
  }catch(Exception){return ResolveBuild("unknown",null,null,null);}
 }
 internal static string BuildLabel(){return (string)RunningBuild()["label"];}
 static object PackageEvidence(string home){
  return Section(delegate{string dir=LocalPath(home,true);var files=new List<object>();foreach(string name in new[]{"Launcher.exe","manifest.json","NativeText.cs","Compatibility.cs","CatalogFeed.cs","updates/catalog-seed.signed","audio/MaxVoiceHost.ps1","audio/MaxVoice.ps1","speech/SpeechHost.ps1",
    "EngineerVoiceUI.cs","EngineerRadio.cs","EngineerBanks.cs","EngineerDownload.cs","InkHome.cs","InkMovie.cs","PitStop.cs","PitBoard.cs",
    "Updater.cs","GrandPrix.cs","PackFeed.cs","RaceMotion.cs","TeamRadio.cs","Resumable.cs",
    "assets/ink/first.jpg","assets/ink/live.mp4","assets/ink/brand.png","assets/ink/race-lettering.png"})files.Add(FileEvidence(Path.Combine(dir,name.Replace('/',Path.DirectorySeparatorChar)),true,167772160));var result=new Dictionary<string,object>{{"status","read"},{"directory",Redact(dir)},{"members",files}};
   result["disk"]=DiskEvidence(dir);
   result["manifestVersions"]=Section(delegate{string path=LocalPath(Path.Combine(dir,"manifest.json"),true);if(new FileInfo(path).Length>1048576)throw new InvalidDataException("Manifest exceeds size limit.");var m=Json().DeserializeObject(File.ReadAllText(path,Utf8)) as Dictionary<string,object>;if(m==null)throw new InvalidDataException("Manifest shape invalid.");var versions=new Dictionary<string,object>();foreach(string key in new[]{"version","text_version"}){object v;if(m.TryGetValue(key,out v)&&v is string)versions[key]=Limit(Redact((string)v),80);}return versions;});return result;});
 }
 static void WriteEntry(ZipArchive zip,string name,string text){var entry=zip.CreateEntry(name,CompressionLevel.Optimal);using(var writer=new StreamWriter(entry.Open(),Utf8))writer.Write(text);}
 static string Field(Dictionary<string,object> e,string name){
  object v;return e!=null&&e.TryGetValue(name,out v)&&v!=null?Convert.ToString(v,System.Globalization.CultureInfo.InvariantCulture):"";
 }
 static bool Failed(Dictionary<string,object> e){
  return Field(e,"failed")=="True"||e.ContainsKey("exception")||(e.ContainsKey("exitCode")&&Field(e,"exitCode")!="0");
 }
 static string LocalStamp(Dictionary<string,object> e){
  DateTimeOffset t;
  if(!DateTimeOffset.TryParse(Field(e,"utc"),System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AssumeUniversal,out t))return "время неизвестно";
  return t.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss.fff zzz",System.Globalization.CultureInfo.InvariantCulture);
 }
 // Exit codes belong to the application. Only native Win32 codes, Win32
 // HRESULTs or explicit host diagnostics carry a protection classification.
 static string SecurityCode(string native,string hr,string detail){
  if(String.IsNullOrEmpty(native)){
   switch((hr??"").ToUpperInvariant()){
    case "0X800700E1":case "0X800700E2":return "WINDOWS_PROTECTION";
    case "0X800704EC":return "WINDOWS_POLICY";
    case "0X80070241":return "WINDOWS_SIGNATURE";
   }
  }else{
   switch(native){
    case "225":case "226":return "WINDOWS_PROTECTION";
    case "1260":return "WINDOWS_POLICY";
    case "577":return "WINDOWS_SIGNATURE";
    default:return "";
   }
  }
  if(!String.IsNullOrEmpty(detail)){
   // Across the elevation boundary an exception becomes text. An isolated
   // tag in a log is not evidence of a native Windows error. Require the
   // complete diagnostic generated by HostError, including the Win32 code.
   foreach(int n in new[]{225,226,1260,577}){
    string tag=n==1260?"WINDOWS_POLICY":n==577?"WINDOWS_SIGNATURE":"WINDOWS_PROTECTION";
    string message="["+tag+"] "+SecurityAdvice(tag)+" Код Windows: "+n+".";
    if(detail.IndexOf(message,StringComparison.Ordinal)>=0)return tag;
   }
   if(detail.IndexOf("[WINDOWS_SIGNATURE] Не подтверждена подпись EA:",StringComparison.Ordinal)>=0)return "WINDOWS_SIGNATURE";
   foreach(string marker in new[]{"SCRIPT_SECURITY","SCRIPT_NO_RESULT","PACKAGE_MISSING","PACKAGE_INTEGRITY"})
    if(detail.IndexOf("["+marker+"]",StringComparison.Ordinal)>=0)return marker;
  }
  return "";
 }
 static string SecurityAdvice(string category){
  switch(category){
   case "WINDOWS_PROTECTION":return "Windows сообщила об угрозе. Не запускайте файл и не восстанавливайте его из карантина. В «Журнале защиты» запишите имя файла и название угрозы без личного пути.";
   case "WINDOWS_POLICY":return "Запуск запрещён политикой Windows. Уточните правило у администратора. Не отключайте защиту.";
   case "WINDOWS_SIGNATURE":return "Windows отклонила цифровую подпись. Не запускайте файл. Проверьте сведения об издателе.";
   case "SCRIPT_SECURITY":return "PowerShell остановил сценарий. Посмотрите уведомления защиты и обратитесь к администратору. Не меняйте политику выполнения.";
   case "SCRIPT_NO_RESULT":return "Модуль не вернул отчёт. Причина неизвестна. Проверьте уведомления Windows и журнал. Результат операции не подтверждён.";
   case "PACKAGE_MISSING":return "Файл отсутствует. Автоматического восстановления нет. Проверьте «Журнал защиты». Не извлекайте файл из карантина.";
   case "PACKAGE_INTEGRITY":return "Содержимое комплекта изменилось. Не запускайте его повторно. Сохраните сведения об ошибке.";
   default:return "";
  }
 }
 internal static string SecurityStep(string reason){
  if(!String.IsNullOrEmpty(reason)){
   foreach(string code in new[]{"WINDOWS_PROTECTION","WINDOWS_POLICY","WINDOWS_SIGNATURE"})
    if(reason.StartsWith("["+code+"]",StringComparison.Ordinal))return SecurityAdvice(code);
  }
  return SecurityAdvice(SecurityCode(null,null,reason));
 }
 internal static string HostError(Exception ex){
  Exception at=ex;
  for(int depth=0;at!=null&&depth<8;depth++,at=at.InnerException){
   var w=at as Win32Exception;
   string code=SecurityCode(w==null?null:w.NativeErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture),"0x"+at.HResult.ToString("X8"),null);
   if(code.Length!=0){
    int number=w!=null?w.NativeErrorCode:(at.HResult&0xffff);
    return "["+code+"] "+SecurityAdvice(code)+" Код Windows: "+number+".";
   }
  }
  return ex==null?"":ex.Message;
 }
 internal static string ScriptSecurity(int exit,string stderr){
  if(exit==0||String.IsNullOrEmpty(stderr))return "";
  if(!Regex.IsMatch(stderr,@"\b(?:PSSecurityException|ScriptContainedMaliciousContent)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return "";
  return "[SCRIPT_SECURITY] "+SecurityAdvice("SCRIPT_SECURITY");
 }
 internal static string MissingResult(int exit){
  return "[SCRIPT_NO_RESULT] "+SecurityAdvice("SCRIPT_NO_RESULT")+" Код: "+exit+".";
 }
 static string Advice(Dictionary<string,object> e,out string category){
  category="INCOMPLETE";
  if(Field(e,"kind")!="end")return "Нет записи о завершении. Это не подтверждает ни успех, ни ошибку.";
  string s=Field(e,"detail")+" "+Field(e,"exception");
  if(!Failed(e)){
   if(s.Contains("FONT_CHECK_OK")){category="FONT_ONLY";return "Шрифт распознан. Состояние перевода и озвучки проверяется отдельно.";}
   category="OK";return "";
  }
  string native=Field(e,"nativeErrorCode"),code=Field(e,"exitCode");
  string protection=SecurityCode(native,Field(e,"hResult"),s);
  if(protection.Length!=0){category=protection;return SecurityAdvice(protection);}
  // Older launchers recorded corrupt OEM output. Do not guess a cause from
  // an exit code alone or override an explicit protection event.
  if(Field(e,"component")=="text"&&Field(e,"action")=="prepare"&&Field(e,"lastStage")=="host.wait"&&
     (code=="-65536"||code=="4294901760")&&s.Contains("System.Management.Automation.MutableTuple")&&s.Contains("DynamicClass.lambda_method")){
   category="POWERSHELL_INIT";return "Старый модуль не смог запустить Windows PowerShell. В версии r10 проверка и установка текста встроены в лаунчер.";
  }
  if(native=="1223"||code=="1223"||String.Equals(Field(e,"hResult"),"0x800704C7",StringComparison.OrdinalIgnoreCase)){category="CANCELLED";return "Запрос Windows отменён. Если операция нужна, повторите её и проверьте издателя в запросе.";}
  if(code=="3"&&Field(e,"component")=="text"){category="RECOVERY";return "Откройте восстановление в лаунчере. Сохраните резервную копию и этот отчёт.";}
  if(native=="32"||native=="33"||Field(e,"hResult")=="0x80070020"){category="FILE_BUSY";return "Файл занят. Закройте игру и дождитесь завершения обновлений.";}
  if(native=="112"||Field(e,"hResult")=="0x80070070"){category="DISK_FULL";return "Проверьте свободное место на дисках игры и временных файлов.";}
  if(native=="5"||Field(e,"hResult")=="0x80070005"||s.Contains("[ACCESS_DENIED]")||s.Contains("Отказано в доступе")){category="ACCESS_DENIED";return "Проверьте путь и права записи. Отказ в доступе сам по себе не доказывает блокировку антивирусом.";}
  if(s.Contains("не соответствует профилю")||s.Contains("профиль совместимости")){category="PROFILE_MISMATCH";return "Сверьте версию и папку игры с выбранным клиентом. Передайте отчёт с именем файла и версией комплекта.";}
  if(s.Contains("подпис")||s.Contains("Подпись")){category="SIGNATURE_CHECK";return "Проверьте источник и целостность комплекта. Уточните сообщение о подписи в журнале.";}
  if(native=="2"||native=="3"||s.Contains("FileNotFoundException")||s.Contains("DirectoryNotFoundException")){category="MISSING_PATH";return "Проверьте выбранную папку и наличие указанного файла.";}
  category="OTHER";return "Укажите, какую кнопку нажали, что ожидали и что увидели. Приложите ZIP после просмотра.";
 }
 // Events are immutable after insertion. Group by session as well as operation:
 // concurrent work can interleave, and a bounded history may start mid-operation.
 static List<Dictionary<string,object>> Operations(List<Dictionary<string,object>> events){
  var groups=new Dictionary<string,List<int>>(StringComparer.Ordinal);
  var order=new List<string>();
  for(int i=0;i<events.Count;i++){
   string key=Field(events[i],"session")+"\n"+Field(events[i],"operation");
   if(!groups.ContainsKey(key))groups[key]=new List<int>();
   groups[key].Add(i);order.Remove(key);order.Insert(0,key);
  }
  var result=new List<Dictionary<string,object>>();
  foreach(string key in order){
   var ix=groups[key];var first=events[ix[0]];var last=events[ix[ix.Count-1]];
   bool began=Field(first,"kind")=="begin",ended=Field(last,"kind")=="end";
   string category,advice=Advice(last,out category);
   var row=new Dictionary<string,object>();
   foreach(string k in new[]{"session","operation","component","action","gameDirectory","exitCode","nativeErrorCode","hResult","exceptionType","lastStage","stage","build"})if(last.ContainsKey(k))row[k]=last[k];
   row["currentSession"]=Field(last,"session")==Session;
   row["status"]=!ended?"incomplete":category=="CANCELLED"?"cancelled":Failed(last)?"failed":"success";
   row["category"]=category;row["nextStep"]=advice;row["eventIndexes"]=ix.ToArray();
   row["partialHistory"]=!began;row["startedUtc"]=began?Field(first,"utc"):null;
   row["lastUtc"]=Field(last,"utc");row["localTime"]=LocalStamp(last);
   DateTimeOffset start,end;
   if(began&&ended&&DateTimeOffset.TryParse(Field(first,"utc"),out start)&&DateTimeOffset.TryParse(Field(last,"utc"),out end)&&end>=start)row["durationMs"]=(long)(end-start).TotalMilliseconds;
   result.Add(row);
  }
  return result;
 }
 static string Meaning(string value){
  switch(value){
   case "stock":return "оригинал";case "localized":return "с переводом";case "classic_v0.28":return "классический шрифт v0.28";
   case "russian":return "русский перевод";case "original_names":return "перевод с оригинальными именами";
   case "match":return "совпадает";case "other":return "отличается от образца";case "missing":return "нет файла";
   case "no_reference":return "нет образца";default:return "не проверено";
  }
 }
 static string Describe(Dictionary<string,object> row){
  string status=Field(row,"status"),title=status=="success"?"УСПЕШНО":status=="failed"?"ОШИБКА":status=="cancelled"?"ОТМЕНЕНО":"НЕТ ИТОГА";
  if(Field(row,"category")=="FONT_ONLY")title="ШРИФТ ПРОВЕРЕН";
  string head=title+"   "+Field(row,"component")+" / "+Field(row,"action")+"   "+Field(row,"localTime");
  if(row.ContainsKey("exitCode"))head+="   Код: "+Field(row,"exitCode");
  if(row.ContainsKey("durationMs"))head+="   "+Field(row,"durationMs")+" мс";
  return head;
 }
 static string Render(List<Dictionary<string,object>> events,List<Dictionary<string,object>> rows,int budget){
  var b=new StringBuilder();
  if(rows.Count==0)return "Записей пока нет. Выполните проверку игры.";
  foreach(var row in rows){
   if(b.Length>budget){b.AppendLine("Показаны последние операции. Остальные сохранённые события доступны в EVENTS.json.");break;}
   b.AppendLine(Describe(row));
   b.AppendLine((Field(row,"currentSession")=="True"?"Текущий запуск":"Прошлый запуск")+"   "+Field(row,"build")+"   ID: "+Field(row,"operation"));
   if(Field(row,"gameDirectory")!="")b.AppendLine("Игра: "+Field(row,"gameDirectory"));
   if(Field(row,"partialHistory")=="True")b.AppendLine("Начало операции не сохранилось.");
   if(Field(row,"nextStep")!="")b.AppendLine(Field(row,"nextStep"));
   foreach(int i in (int[])row["eventIndexes"]){
    if(b.Length>budget){b.AppendLine("Продолжение см. в EVENTS.json.");return b.ToString();}
    var e=events[i];b.AppendLine("  "+LocalStamp(e)+"   "+Field(e,"stage"));
    if(Field(e,"detail")!="")b.AppendLine(Field(e,"detail").TrimEnd());
    foreach(string k in new[]{"nativeErrorCode","hResult","exception"})if(e.ContainsKey(k))b.AppendLine(k+": "+Field(e,k));
   }
   b.AppendLine();
  }
  return b.ToString();
 }
 internal static string HistoryText(){
  try{
   List<Dictionary<string,object>> snapshot;string problem;
   lock(Gate){snapshot=new List<Dictionary<string,object>>(Events);problem=journalError;}
   return (problem.Length==0?"":"История сохранена не полностью: "+problem+"\r\n")+Render(snapshot,Operations(snapshot),200000);
  }catch(Exception e){return "История недоступна: "+Redact(e.Message);}
 }

 internal static string Export(string destination,string home,string game,string latest){return ExportWithNote(destination,home,game,latest,"");}
 internal static string ExportWithNote(string destination,string home,string game,string latest,string note){
  string target=LocalPath(destination,false);if(File.Exists(target)||Directory.Exists(target))throw new IOException("Report destination already exists. Choose a new name.");
  foreach(string forbidden in new[]{home,game,storage})if(!String.IsNullOrWhiteSpace(forbidden)){string root;try{root=Path.GetFullPath(forbidden).TrimEnd('\\','/');}catch{continue;}if(String.Equals(target,root,StringComparison.OrdinalIgnoreCase)||target.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Choose a report destination outside the game, package and journal directories.");}
  string parent=Path.GetDirectoryName(target);LocalPath(parent,true);if(!Directory.Exists(parent))throw new DirectoryNotFoundException("Report destination directory not found.");
  List<Dictionary<string,object>> snapshot;string persistence;lock(Gate){snapshot=new List<Dictionary<string,object>>(Events);persistence=journalError;}
  var report=new Dictionary<string,object>{{"schema",1},{"reportKind","launcher_support"},{"createdUtc",Utc()},{"session",Session},{"privacy",new Dictionary<string,object>{{"localOnly",true},{"automaticUpload",false},{"gameWrites",0},{"registryWrites",0},{"networkCalls",0},{"audioIncluded",false},{"credentialsIncluded",false},{"redaction","known profile paths, user path segments, email addresses, credential-shaped values"}}},{"journal",new Dictionary<string,object>{{"events",snapshot.Count},{"retention","Up to 160 events and 4 MiB; older records may be absent"}, {"limit",MaxEvents},{"persistenceError",persistence}}},{"environment",EnvironmentEvidence()},{"package",PackageEvidence(String.IsNullOrEmpty(home)?homeDirectory:home)},{"game",GameEvidence(game,String.IsNullOrEmpty(home)?homeDirectory:home)},{"runningGameProcesses",ProcessesEvidence()},{"latestDisplayedLog",Limit(Redact(latest),65536)},{"actualPlaybackLanguage","not_measured"},{"runtimePlaybackVerified",false},{"antivirusVerdict","not_obtained"}};
  var build=RunningBuild();report["launcherBuild"]=build;
  report["runningLauncher"]=Section(delegate{using(var process=Process.GetCurrentProcess())return FileEvidence(process.MainModule.FileName,true,167772160);});
  Dictionary<string,object> failed=null;for(int i=snapshot.Count-1;i>=0;i--){object code,hasFailure;if((snapshot[i].TryGetValue("exitCode",out code)&&code is int&&(int)code!=0)||(snapshot[i].TryGetValue("failed",out hasFailure)&&hasFailure is bool&&(bool)hasFailure)||snapshot[i].ContainsKey("exception")){failed=snapshot[i];break;}}
  var operations=Operations(snapshot);
  report["catalogFiles"]=Section(delegate{
   var list=new List<object>();
   string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Karsvein","F1RU","catalog-preview-v1");
   foreach(string name in new[]{"current.signed","inbox.signed"})list.Add(FileEvidence(Path.Combine(dir,name),true,49152));
   return list;
  });
  Dictionary<string,object> current=null;
  foreach(var row in operations)if((bool)row["currentSession"]){current=row;break;}
  report["journalRevision"]=2;report["operationsNewestFirst"]=operations;
  report["latestCurrentSessionOperation"]=current;
  report["localTime"]=DateTimeOffset.Now.ToString("o");
  report["userNote"]=Limit(Redact(note),1500);
  report["snapshotScope"]="File evidence at export time, not necessarily at failure time. eventIndexes are zero-based in EVENTS.json.";
  report["lastFailure"]=failed;
  var summary=new StringBuilder("F1 25 — диагностический отчёт лаунчера\r\n");summary.AppendLine("Создан (UTC): "+report["createdUtc"]);summary.AppendLine("Сеанс: "+Session);summary.AppendLine("Отчёт сохранён локально. Отправьте ZIP разработчику вручную после просмотра.");summary.AppendLine("Игровые файлы и записи голоса не прикладываются. Проверьте личные данные в тексте перед отправкой.");summary.AppendLine("Проверка установки не доказывает язык реально звучащих реплик. Антивирусный вердикт не получен.");
  summary.AppendLine((string)build["label"]);if(build["archiveSha256"]!=null)summary.AppendLine("SHA-256 встроенного архива: "+(string)build["archiveSha256"]);
  summary.AppendLine("Местное время: "+report["localTime"]);
  summary.AppendLine("\r\nТЕКУЩИЙ ЗАПУСК");
  if(current==null)summary.AppendLine("В этом запуске операций ещё нет. Старые ошибки приведены отдельно.");
  else{
   summary.AppendLine(Describe(current));summary.AppendLine("Операция: "+Field(current,"operation"));
   var indexes=(int[])current["eventIndexes"];var last=snapshot[indexes[indexes.Length-1]];
   if(Field(current,"lastStage")!="")summary.AppendLine("Последний этап: "+Field(current,"lastStage"));
   summary.AppendLine(Limit(Field(last,"detail"),2200));summary.AppendLine(Field(current,"nextStep"));
  }
  if(Field(report,"userNote")!="")summary.AppendLine("\r\nКомментарий пользователя (не результат проверки):\r\n"+Field(report,"userNote"));
  summary.AppendLine("\r\nСОСТОЯНИЕ НА МОМЕНТ СОХРАНЕНИЯ");
  summary.AppendLine("После ошибки файлы могли измениться. Хеши относятся к моменту создания отчёта.");
  var gameInfo=report["game"] as Dictionary<string,object>;
  if(gameInfo!=null){
   summary.AppendLine("Папка: "+Field(gameInfo,"directory")+"   Сбор данных: "+Field(gameInfo,"status"));
   var steam=InventoryValue(gameInfo,"steam") as Dictionary<string,object>;
   var tr=InventoryValue(gameInfo,"translationEvidence") as Dictionary<string,object>;
   var disk=InventoryValue(gameInfo,"disk") as Dictionary<string,object>;
   if(steam!=null)summary.AppendLine("Steam: "+Field(steam,"status")+"   Build: "+Field(steam,"buildid")+"   Язык клиента: "+Field(steam,"configuredLanguage"));
   if(disk!=null&&disk.ContainsKey("availableBytes"))summary.AppendLine("Свободно на диске игры: "+Field(disk,"availableBytes")+" байт");
   if(tr!=null){
    summary.AppendLine("Сравнение со встроенным профилем: "+Field(tr,"profile")+"   "+Field(tr,"status"));
    if(tr.ContainsKey("archive")){
     summary.AppendLine("Архив игры: "+Meaning(Field(tr,"archive")));
     summary.AppendLine("Текст ENG: "+Meaning(Field(tr,"languageEnglishSlot"))+"   JAP: "+Meaning(Field(tr,"languageJapaneseSlot")));
     summary.AppendLine("Русские шрифты: "+Meaning(Field(tr,"russianFont"))+" / "+Meaning(Field(tr,"russianFontSmall")));
     summary.AppendLine("Сравнение файлов не подтверждает, какой язык выбран в игре. Другой шрифт может быть вариантом оформления.");
    }
   }
   if(gameInfo.ContainsKey("error"))summary.AppendLine(Field(gameInfo,"error"));
   summary.AppendLine("Файлы (не все варианты обязательны):");
   object files;if(gameInfo.TryGetValue("files",out files)&&files is System.Collections.IEnumerable){
    foreach(object file in (System.Collections.IEnumerable)files){
     var item=file as Dictionary<string,object>;if(item==null)continue;
     summary.AppendLine(Field(item,"path")+" | "+Field(item,"status")+" "+Field(item,"fileVersion")+" "+Field(item,"sha256"));
    }
   }
  }
  if(failed!=null)summary.AppendLine("\r\n"+(Field(failed,"session")!=Session?"Следующая ошибка относится к ПРОШЛОМУ запуску.":current!=null&&Field(current,"operation")!=Field(failed,"operation")?"Следующая ошибка относится к другой операции.":"Ошибка текущей операции."));
  summary.AppendLine("\r\nПоследняя зарегистрированная ошибка:");
  if(failed==null)summary.AppendLine("В сохранённой истории ошибки не зарегистрированы; воспроизведите проблему и сохраните новый отчёт.");
  else{
   string[] keys={"utc","component","action","lastStage","exitCode","exceptionType","hResult","nativeErrorCode","gameDirectory","detail","exception"};
   string[] labels={"Время UTC","Компонент","Действие","Этап сбоя","Код завершения","Тип исключения","HResult","Код Windows","Папка игры","Сообщение","Подробности исключения"};
   for(int i=0;i<keys.Length;i++){object value;if(failed.TryGetValue(keys[i],out value))summary.AppendLine(labels[i]+": "+Convert.ToString(value));}
   string id=Convert.ToString(failed["operation"]);summary.AppendLine("Номер операции: "+id);summary.AppendLine("\r\nЭтапы этой операции:");foreach(var e in snapshot){object op;if(e.TryGetValue("operation",out op)&&String.Equals(Convert.ToString(op),id,StringComparison.Ordinal)){object time,stage,detail;e.TryGetValue("utc",out time);e.TryGetValue("stage",out stage);e.TryGetValue("detail",out detail);summary.AppendLine(Convert.ToString(time)+" | "+Convert.ToString(stage)+" | "+Limit(Convert.ToString(detail),1500));}}
  }
  summary.AppendLine("\r\nПоследний журнал окна:");summary.AppendLine(Limit(Redact(latest),65536));if(!String.IsNullOrEmpty(persistence))summary.AppendLine("\r\nОшибка сохранения истории: "+persistence);
  summary.AppendLine("\r\nИСТОРИЯ ОПЕРАЦИЙ · сначала новые · время местное");summary.AppendLine(Render(snapshot,operations,350000));
  summary.AppendLine("\r\nREPORT.json — версии, пути, контрольные суммы, ошибки сбора. EVENTS.json — ограниченная история этапов.");summary.AppendLine("Ошибки inventory/сбора не означают ошибку установки. Причина блокировки защиты без её собственного вердикта не определяется.");
  string temporary=Path.Combine(parent,".f1-report-"+Guid.NewGuid().ToString("N")+".tmp");
  try{using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,false)){WriteEntry(zip,"SUMMARY.txt",summary.ToString());WriteEntry(zip,"REPORT.json",Json().Serialize(report));WriteEntry(zip,"EVENTS.json",Json().Serialize(snapshot));}LocalPath(parent,true);File.Move(temporary,target);temporary="";return target;}finally{if(temporary.Length>0)try{File.Delete(temporary);}catch{}}
 }
}
