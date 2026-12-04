using System;
using System.IO;
using System.Text;

// Selection is independent of the English/Japanese voice preference.
static class TranslationVariants {
 public const string Russian="russian", OriginalNames="original_names";
 public static bool Valid(string id){return id==Russian||id==OriginalNames;}
 public static string Load(string file){
  try{string value=File.ReadAllText(file,Encoding.UTF8).Trim();return Valid(value)?value:Russian;}
  catch(IOException){return Russian;}catch(UnauthorizedAccessException){return Russian;}
 }
 public static void Save(string file,string id){
  if(!Valid(id))throw new ArgumentException("Unknown translation variant");
  Directory.CreateDirectory(Path.GetDirectoryName(file));string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{File.WriteAllText(temp,id,new UTF8Encoding(false));if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);}
  finally{if(File.Exists(temp))File.Delete(temp);}
 }
}
 
// Caller holds TextEngineBridge.RuntimeLease. A snapshot selects only a trusted
// language variant; it never supplies file paths, hashes to trust or commands.
internal static class TranslationRepair {
 const string ClassicDat="070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2";
 const string ClassicExe="46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389";
 const string ClassicFont="49f786c9f63d75d91d51fc1e5fe108b94456e3b3c1b5e3d0e0ca8a81363baf4c";
 static readonly string[] Names={@"localisation\2025_russian\language_eng.lng",@"localisation\2025_russian\language_jap.lng",@"2025_asset_groups\ui_package\fonts_russian.erp",@"2025_asset_groups\ui_package\fonts_russian_r_p.erp"};
 static void Require(bool pass,string error){if(!pass)throw new InvalidDataException(error);}
 static string Key(string text){using(var h=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").ToLowerInvariant();}
 static string Safe(string path){
  Require(!String.IsNullOrWhiteSpace(path)&&Path.IsPathRooted(path),"Выберите абсолютный путь к папке игры.");
  string full=Path.GetFullPath(path);
  Require(full.Length>=3&&full[1]==':'&&full.IndexOf(':',2)<0&&new DriveInfo(Path.GetPathRoot(full)).DriveType==DriveType.Fixed,"Для восстановления нужен локальный диск.");
  string part=Path.GetPathRoot(full);
  foreach(string name in full.Substring(part.Length).Split(Path.DirectorySeparatorChar)){
   if(name.Length==0)continue;part=Path.Combine(part,name);
   try{Require((File.GetAttributes(part)&FileAttributes.ReparsePoint)==0,"Ссылки не поддерживаются: "+name);}
   catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
  }
  return full;
 }
 static void Ensure(string folder){Directory.CreateDirectory(Safe(folder));Safe(folder);}
 static string Digest(string file){
  Safe(file);try{
   var info=new FileInfo(file);Require(info.Length<=67108864,"Слишком большой файл перевода: "+file);
   return Updates.Hash(file);
  }catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
 }
 static void Closed(){
  foreach(string name in new[]{"F1_25","F1_25_dx12"}){
   var processes=System.Diagnostics.Process.GetProcessesByName(name);
   foreach(var p in processes)p.Dispose();
   Require(processes.Length==0,"Закройте игру перед восстановлением.");
  }
 }
 static void WriteVerified(string file,string from,string expected){
  Require(Digest(from)==expected,"Источник не прошёл проверку SHA-256: "+from);
  File.Copy(Safe(from),Safe(file),false);
  Require(Digest(file)==expected,"Копия не прошла проверку SHA-256: "+file);
 }
 static string Asset(string store,string hash){
  Require(hash!=null&&System.Text.RegularExpressions.Regex.IsMatch(hash,@"\A[a-f0-9]{64}\z"),"Нет проверенной суммы ресурса.");
  return Safe(Path.Combine(store,hash+".data"));
 }
 static void SaveAsset(string store,string source,string hash){
  string dst=Asset(store,hash);
  if(Digest(dst)==hash)return;
  string tmp=Path.Combine(store,Guid.NewGuid().ToString("N")+".tmp");
  try{
   WriteVerified(tmp,source,hash);
   if(File.Exists(dst))File.Replace(tmp,dst,null);else File.Move(tmp,dst);
   Require(Digest(dst)==hash,"Не удалось проверить резервную копию.");
  }finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 public static string Run(string home,string game,bool repair){
  string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Karsvein\F1RU\repair-v1");
  return RunAt(home,game,repair,root);
 }
 internal static string RunAt(string home,string game,bool repair,string root){
  string dir=Safe(game).TrimEnd('\\');Require(dir.Length>2&&Directory.Exists(dir),"Папка игры не найдена.");
  if(repair)Closed();
  string exePath=Safe(Path.Combine(dir,"F1_25.exe")),datPath=Safe(Path.Combine(dir,"game.dat"));
  using(File.OpenRead(exePath))using(File.OpenRead(datPath)){
   string exe=Updates.Hash(exePath),dat=Updates.Hash(datPath);
   var m=Updates.Read(Safe(Path.Combine(home,"manifest.json")));
   System.Collections.Generic.Dictionary<string,object> profile=null;
   foreach(object item in (System.Collections.IEnumerable)m["native_profiles"]){
    var p=(System.Collections.Generic.Dictionary<string,object>)item;
    if(Updates.Field(p,"exe_sha256")!=exe)continue;
    Require(profile==null,"Неоднозначный профиль игры.");profile=p;
   }
   bool classic=exe==ClassicExe&&dat==ClassicDat;
   if(profile==null||(!classic&&dat!=Updates.Field(profile,"dat_installed"))){
    const string note="Нет подтверждённого архива установленного перевода для этой сборки. Проверьте совместимость и установите перевод штатной кнопкой.";
    if(repair)throw new InvalidDataException(note);return note;
   }
   string pending=Safe(Path.Combine(dir,Updates.Field(profile,"backup_dir"),"pending.json"));
   Require(!File.Exists(pending),"Завершите штатное восстановление незаконченной установки.");
   var set=m;
   if(profile.ContainsKey("language_set")&&Updates.Field(profile,"language_set").Length!=0){
    var sets=(System.Collections.Generic.Dictionary<string,object>)m["language_sets"];
    set=(System.Collections.Generic.Dictionary<string,object>)sets[Updates.Field(profile,"language_set")];
   }
   var variants=(System.Collections.Generic.Dictionary<string,object>)set["translation_variants"];
   var names=(System.Collections.Generic.Dictionary<string,object>)variants["original_names"];
   string normal=Updates.Field(set,"lng"),alt=Updates.Field(names,"sha256");
   string[] paths=new string[4],expected=new string[4],before=new string[4];
   foreach(object item in (System.Collections.IEnumerable)profile["install_files"]){
    var row=(System.Collections.Generic.Dictionary<string,object>)item;
    int i=Array.IndexOf(Names,Updates.Field(row,"target"));if(i>=2)expected[i]=Updates.Field(row,"sha256");
   }
   if(classic)expected[3]=ClassicFont;
   string store=Path.Combine(Safe(root),Key(dir.ToUpperInvariant()+"|"+exe+"|"+dat).Substring(0,32));
   Ensure(store);
   using(File.Open(Safe(Path.Combine(store,"repair.lock")),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
    for(int i=0;i<4;i++){paths[i]=Safe(Path.Combine(dir,Names[i]));before[i]=Digest(paths[i]);}
    string choice=Safe(Path.Combine(store,"language.sha256"));
    bool healthy=(before[0]==normal||before[0]==alt)&&before[1]==before[0]&&before[2]==expected[2]&&before[3]==expected[3];
    if(healthy){
     for(int i=0;i<4;i++)SaveAsset(store,paths[i],before[i]);
     string tmp=choice+"."+Guid.NewGuid().ToString("N");
     try{
      File.WriteAllText(tmp,before[0],Encoding.ASCII);
      if(File.Exists(choice))File.Replace(tmp,choice,null);else File.Move(tmp,choice);
     }finally{if(File.Exists(tmp))File.Delete(tmp);}
     return "Проверены и сохранены 4 файла перевода. Исправления не нужны. Вариант: "+(before[0]==alt?"оригинальные имена":"русские имена")+".";
    }
    if(!File.Exists(choice)){
     const string note="Нет проверенной резервной копии полного перевода для этой папки и версии игры. Используйте штатную установку.";
     if(repair)throw new InvalidDataException(note);return note;
    }
    Require(new FileInfo(choice).Length==64,"Описание резервной копии повреждено.");
    string selected=File.ReadAllText(choice,Encoding.ASCII);
    Require(selected==normal||selected==alt,"Текст резервной копии не соответствует текущей версии. Переустановите перевод.");
    expected[0]=expected[1]=selected;
    for(int i=0;i<2;i++)Require(before[i]==selected||(before[i]!=normal&&before[i]!=alt),"Найден другой вариант имён. Выберите перевод вручную.");
    var details=new StringBuilder();
    for(int i=0;i<4;i++){
     Require(Digest(Asset(store,expected[i]))==expected[i],"Копия отсутствует или повреждена: "+Names[i]);
     if(before[i]!=expected[i])details.AppendLine((before[i]==null?"Отсутствует: ":"Отличается: ")+Names[i]);
    }
    if(!repair)return "Обнаружена резервная копия. Перед восстановлением нужна проверка совместимости.\r\n"+details;
    return AuthorizedCommit(dir,profile,paths,before,expected,store,details);
   }
  }
 }
 internal static void RequirePublisher(string file){
  var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"));
  start.UseShellExecute=false;start.CreateNoWindow=true;start.WorkingDirectory=Environment.SystemDirectory;
  start.EnvironmentVariables.Remove("PSModulePath");start.EnvironmentVariables["F1RU_VERIFY_LOCAL"]=Safe(file);
  // Constant script. No user text or file paths are interpolated into PowerShell.
  string command=@"$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1')
$s=Microsoft.PowerShell.Security\Get-AuthenticodeSignature -LiteralPath $env:F1RU_VERIFY_LOCAL
if($s.Status -eq 'Valid' -and $s.SignerCertificate -and $s.SignerCertificate.Subject -match '(?:^|,\s*)O=""Electronic Arts, Inc\.""(?:,|$)'){exit 0}
exit 1";
  start.Arguments="-NoProfile -NonInteractive -Command \""+command.Replace("\"","\\\"")+"\"";
  using(var process=System.Diagnostics.Process.Start(start)){
   if(!process.WaitForExit(45000)){try{process.Kill();}catch(InvalidOperationException){}throw new TimeoutException("Истекло время проверки подписи "+Path.GetFileName(file));}
   Require(process.ExitCode==0,"Не подтверждена цифровая подпись Electronic Arts: "+Path.GetFileName(file));
  }
 }
 static string AuthorizedCommit(string dir,System.Collections.Generic.Dictionary<string,object> profile,string[] paths,string[] before,string[] expected,string store,StringBuilder details){
  string backup=Safe(Path.Combine(dir,Updates.Field(profile,"backup_dir")));
  Require(Directory.Exists(backup),"Нет штатной папки резервных копий. Проверьте установку перевода.");
  var holds=new System.Collections.Generic.List<IDisposable>();
  try{
   holds.Add(File.Open(Safe(Path.Combine(backup,"operation.lock")),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None));
   Require(!File.Exists(Safe(Path.Combine(backup,"pending.json"))),"Не завершена предыдущая операция.");
   var exact=(System.Collections.Generic.Dictionary<string,object>)profile["protected"];
   Require(exact.ContainsKey("F1_25.exe")&&exact.ContainsKey("EAAntiCheat.GameServiceLauncher.exe"),"Неполный профиль версии игры.");
   foreach(var entry in exact){
    string file=Safe(Path.Combine(dir,entry.Key));holds.Add(File.OpenRead(file));
    string actual=Updates.Hash(file);bool ok=false;
    foreach(object hash in (System.Collections.IEnumerable)entry.Value)if(actual==Convert.ToString(hash))ok=true;
    Require(ok,"Версия не соответствует профилю: "+entry.Key+". Восстановление отменено.");
    if(entry.Key.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))RequirePublisher(file);
   }
   var stock=(System.Collections.Generic.Dictionary<string,object>)profile["stock_files"];
   foreach(var entry in stock){
    string file=Safe(Path.Combine(dir,entry.Key));holds.Add(File.OpenRead(file));
    Require(Updates.Hash(file)==Convert.ToString(entry.Value),"Изменён оригинальный файл игры: "+entry.Key);
   }
   return Commit(paths,before,expected,store,details);
  }finally{foreach(var held in holds)held.Dispose();}
 }
 static string Commit(string[] paths,string[] before,string[] expected,string store,StringBuilder details){
  string suffix=".f1ru-"+Guid.NewGuid().ToString("N"),archive=Path.Combine(store,"before"+suffix);
  string[] tmp=new string[4],previous=new string[4];bool[] written=new bool[4];
  Ensure(archive);int changed=0;
  try{
   for(int i=0;i<4;i++){
    if(before[i]==expected[i])continue;
    if(before[i]!=null)WriteVerified(Path.Combine(archive,Path.GetFileName(paths[i])),paths[i],before[i]);
    Ensure(Path.GetDirectoryName(paths[i]));
    tmp[i]=Safe(paths[i]+suffix+".tmp");previous[i]=Safe(paths[i]+suffix+".old");
    WriteVerified(tmp[i],Asset(store,expected[i]),expected[i]);
   }
   Closed();
   for(int i=0;i<4;i++){
    Require(Digest(paths[i])==before[i],"Файл изменился во время подготовки: "+Names[i]);
    if(tmp[i]==null)continue;
    if(before[i]==null)File.Move(tmp[i],paths[i]);else File.Replace(tmp[i],paths[i],previous[i]);
    written[i]=true;changed++;
   }
   for(int i=0;i<4;i++)Require(Digest(paths[i])==expected[i],"Ошибка итоговой проверки: "+Names[i]);
  }catch(Exception cause){
   var errors=new StringBuilder();
   for(int i=3;i>=0;i--)if(written[i])try{
    Require(Digest(paths[i])==expected[i],"После записи файл изменился: "+paths[i]);
    if(before[i]==null)File.Delete(paths[i]);
    else{Require(Digest(previous[i])==before[i],"Исходная копия повреждена: "+previous[i]);File.Replace(previous[i],paths[i],null);}
    Require(Digest(paths[i])==before[i],"Не подтверждён откат: "+paths[i]);
   }catch(Exception error){errors.AppendLine(error.Message);}
   if(errors.Length!=0)throw new IOException("Частичный откат. Сохраните копии из "+archive+". "+errors,cause);
   throw;
  }finally{
   foreach(string path in tmp)if(path!=null)TryRemove(path);
  }
  foreach(string path in previous)if(path!=null&&!TryRemove(path))details.AppendLine("Оставлен временный файл: "+path);
  return "Восстановлено файлов: "+changed+". Все 4 файла проверены. Настройки не менялись.\r\n"+details+"Предыдущие файлы: "+archive;
 }
 static bool TryRemove(string path){try{if(File.Exists(path))File.Delete(Safe(path));return true;}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}}
}

