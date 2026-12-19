using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
internal static class SupportDiagnosticsTests {
 static int count;
 static void Check(bool good,string name){if(!good)throw new Exception("FAIL "+name);count++;Console.WriteLine("PASS "+name);}
 static Dictionary<string,object> Parse(string s){return (Dictionary<string,object>)new JavaScriptSerializer{MaxJsonLength=16777216}.DeserializeObject(s);}
 static object[] Array(string s){return (object[])new JavaScriptSerializer{MaxJsonLength=16777216}.DeserializeObject(s);}
 static Dictionary<string,string> Zip(string path){var result=new Dictionary<string,string>();using(var zip=ZipFile.OpenRead(path))foreach(var e in zip.Entries)using(var read=new StreamReader(e.Open()))result[e.FullName]=read.ReadToEnd();return result;}
 static bool Reject(Action action){try{action();return false;}catch(IOException){return true;}catch(ArgumentException){return true;}}
 // A relocated test assembly exercises the same path lookup as a real bundle
 // without changing the user's environment, application cache, or game.
 static void BuildTests(string root){
  const string ver="0.33.2";string hash=new string('a',64),name=ver+"-"+hash;
  var loose=SupportDiagnostics.ResolveBuild(null,null,null,"package");Check((string)loose["status"]=="standalone"&&loose["archiveSha256"]==null,"folder_build_has_no_invented_revision");
  var invalid=SupportDiagnostics.ResolveBuild("1",ver,new string('z',64),name);Check((string)invalid["status"]=="unknown"&&invalid["archiveSha256"]==null,"invalid_hex_not_a_build_id");
  var absent=SupportDiagnostics.ResolveBuild("1",ver,null,name);Check((string)absent["status"]=="unknown"&&absent["archiveSha256"]==null,"old_wrapper_does_not_invent_an_id");
  var forged=SupportDiagnostics.ResolveBuild("1",ver,hash,ver+"-"+new string('b',64));Check((string)forged["status"]=="unknown"&&forged["archiveSha256"]==null,"cache_name_and_environment_must_agree");
  var unmarked=SupportDiagnostics.ResolveBuild(null,ver,hash,name);Check((string)unmarked["status"]=="unknown"&&unmarked["archiveSha256"]==null,"bundle_flag_required");
  var unsafeVersion=SupportDiagnostics.ResolveBuild("1","bad\nversion",hash,"bad\nversion-"+hash);Check((string)unsafeVersion["status"]=="unknown"&&unsafeVersion["version"]==null,"invalid_version_omitted");
  var exact=SupportDiagnostics.ResolveBuild("1",ver,hash,name);Check((string)exact["status"]=="bundle"&&(string)exact["version"]==ver&&(string)exact["archiveSha256"]==hash&&(string)exact["label"]=="ID комплекта: "+hash.Substring(0,12),"valid_bound_build_id");
  string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);string exe=Path.Combine(dir,"IdentityTests.exe");File.Copy(typeof(SupportDiagnosticsTests).Assembly.Location,exe);
  var start=new System.Diagnostics.ProcessStartInfo(exe,"--identity-report \""+root+"\""){UseShellExecute=false,CreateNoWindow=true};
  start.EnvironmentVariables["F1RU_SINGLE_EXE"]="1";start.EnvironmentVariables["F1RU_BUNDLE_VERSION"]=ver;start.EnvironmentVariables["F1RU_BUNDLE_ARCHIVE_SHA256"]=hash;
  using(var child=System.Diagnostics.Process.Start(start)){if(!child.WaitForExit(15000)){child.Kill();throw new TimeoutException("Build report fixture timed out.");}Check(child.ExitCode==0,"bound_report_subprocess");}
  var zip=Zip(Path.Combine(root,"identity.zip"));var report=Parse(zip["REPORT.json"]);var build=(Dictionary<string,object>)report["launcherBuild"];
  Check((string)build["status"]=="bundle"&&(string)build["archiveSha256"]==hash&&(string)report["latestDisplayedLog"]==(string)build["label"]&&zip["SUMMARY.txt"].Contains((string)build["label"])&&zip["SUMMARY.txt"].Contains(hash),"running_build_matches_ui_summary_and_json");
 }
 static int Main(string[] args){try{
  if(args.Length==2&&args[0]=="--identity-report"){
   string parent=Path.GetFullPath(args[1]),childPackage=Path.GetDirectoryName(typeof(SupportDiagnosticsTests).Assembly.Location);
   SupportDiagnostics.InitializeForTests(childPackage,Path.Combine(parent,"build-journal"));
   SupportDiagnostics.Export(Path.Combine(parent,"identity.zip"),childPackage,Path.Combine(parent,"missing-game"),SupportDiagnostics.BuildLabel());return 0;
  }
  if(args.Length!=1)throw new ArgumentException("Specify a new owned test directory.");string root=Path.GetFullPath(args[0]);if(Directory.Exists(root))throw new IOException("Fixture must be new.");Directory.CreateDirectory(root);
  string home=Path.Combine(root,"package"),store=Path.Combine(root,"journal"),steam=Path.Combine(root,"steamapps"),game=Path.Combine(steam,"common","F1 25");Directory.CreateDirectory(home);Directory.CreateDirectory(game);File.WriteAllText(Path.Combine(game,"sentinel.txt"),"GAME_UNCHANGED");
  BuildTests(root);
  File.WriteAllText(Path.Combine(home,"manifest.json"),"{\"version\":\"0.33.2\",\"text_version\":\"0.15.6\",\"account\":\"must-not-export\"}");
  File.WriteAllText(Path.Combine(steam,"appmanifest_3059520.acf"),"\"AppState\" { \"buildid\" \"25251167\" \"MountedConfig\" { \"language\" \"japanese\" } \"UserConfig\" { \"language\" \"english\" } }");
  SupportDiagnostics.End("disabled",5,"invisible",new Win32Exception(5));Check(!Directory.Exists(store),"disabled_logging_does_not_write");
  Check(!SupportDiagnostics.Redact(@"C:\Users\Private Name\Documents\x").Contains("Private Name"),"ordinary_profile_path_redacted");
  Check(!SupportDiagnostics.Redact(@"C:\\Users\\OtherUser\\test.json").Contains("OtherUser"),"json_escaped_profile_path_redacted");
  Check(!SupportDiagnostics.Redact("hello+test@example.org").Contains("example.org"),"email_redacted");
  Check(!SupportDiagnostics.Redact("{\"password\":\"a very secret with spaces\"}").Contains("secret with spaces"),"quoted_secret_with_spaces_redacted");
  Check(!SupportDiagnostics.Redact("{\"message\":\"nested \\\"token\\\":\\\"secret-with-more-words\\\" tail\"}").Contains("secret-with-more-words"),"nested_escaped_credential_redacted");
  Check(!SupportDiagnostics.Redact("password='two word secret' other").Contains("word secret"),"single_quoted_credential_redacted");
  Check(!SupportDiagnostics.Redact("access_token=ABCD12345&x=2").Contains("ABCD12345"),"query_token_redacted");
  Check(!SupportDiagnostics.Redact("Authorization: Bearer XYZ987").Contains("XYZ987"),"authorization_redacted");
  Check(!SupportDiagnostics.Redact("https://person:mypassword@host/path").Contains("mypassword"),"url_credentials_redacted");
  Check(!SupportDiagnostics.Redact("ghp_abcdefghijklmnopqrstuvwxyz").Contains("ghp_"),"github_credential_redacted");
  SupportDiagnostics.InitializeForTests(home,store);string op=SupportDiagnostics.Begin("engineer","russian",game);SupportDiagnostics.Stage(op,"host-launch","UAC request");SupportDiagnostics.End(op,0,"{\"path\":\"C:\\\\Users\\\\OtherUser\\\\x\",\"runtimePlaybackVerified\":false}",new Win32Exception(1223,"cancelled"));
  string journal=Path.Combine(store,"events.json");Check(File.Exists(journal),"history_persisted");var events=Array(File.ReadAllText(journal));Check(events.Length==3,"three_operation_events");var end=(Dictionary<string,object>)events[2];Check((string)end["component"]=="engineer"&&(string)end["action"]=="russian","context_inherited");Check((string)end["lastStage"]=="host-launch","last_stage_preserved");Check((int)end["exitCode"]==0&&(bool)end["failed"],"exception_with_exit_zero_is_failure");Check((int)end["nativeErrorCode"]==1223&&end.ContainsKey("hResult"),"native_exception_metadata");Check(!File.ReadAllText(journal).Contains("OtherUser"),"persisted_raw_json_redacted");
  SupportDiagnostics.InitializeForTests(home,store);string output=SupportDiagnostics.Export(Path.Combine(root,"report.zip"),home,game,"user=test@example.org password=hidden");var zip=Zip(output);Check(zip.Count==3&&zip.ContainsKey("SUMMARY.txt")&&zip.ContainsKey("REPORT.json")&&zip.ContainsKey("EVENTS.json"),"zip_contract");Check(Array(zip["EVENTS.json"]).Length==3,"history_survives_restart");var report=Parse(zip["REPORT.json"]);Check(report["lastFailure"]!=null,"last_failure_survives_restart");Check((string)report["actualPlaybackLanguage"]=="not_measured"&&!(bool)report["runtimePlaybackVerified"],"playback_not_inferred");Check((string)report["antivirusVerdict"]=="not_obtained","av_not_inferred");
  var gameInfo=(Dictionary<string,object>)report["game"];var steamInfo=(Dictionary<string,object>)gameInfo["steam"];Check((string)steamInfo["configuredLanguage"]=="english","steam_userconfig_only");Check((string)steamInfo["buildid"]=="25251167","steam_build_read");var package=(Dictionary<string,object>)report["package"];var versions=(Dictionary<string,object>)package["manifestVersions"];Check((string)versions["version"]=="0.33.2","version_from_manifest");Check(!zip["REPORT.json"].Contains("must-not-export"),"manifest_sensitive_unlisted_fields_omitted");Check(zip["SUMMARY.txt"].Contains("Этап сбоя: host-launch")&&zip["SUMMARY.txt"].Contains("Код Windows: 1223"),"human_summary_labels");Check(!String.Join("\n",zip.Values.ToArray()).Contains("test@example.org")&&!String.Join("\n",zip.Values.ToArray()).Contains("password=hidden"),"export_log_redacted");Check(File.ReadAllText(Path.Combine(game,"sentinel.txt"))=="GAME_UNCHANGED"&&Directory.GetFiles(game).Length==1,"game_directory_unchanged");
  Check(Reject(delegate{SupportDiagnostics.Export(output,home,game,"");}),"existing_export_not_overwritten");Check(Reject(delegate{SupportDiagnostics.Export(Path.Combine(game,"bad.zip"),home,game,"");}),"game_destination_rejected");Check(!File.Exists(Path.Combine(game,"bad.zip")),"game_rejection_no_write");Check(Reject(delegate{SupportDiagnostics.Export(Path.Combine(home,"bad.zip"),home,game,"");}),"package_destination_rejected");Check(Reject(delegate{SupportDiagnostics.Export(Path.Combine(store,"bad.zip"),home,game,"");}),"journal_destination_rejected");Check(Reject(delegate{SupportDiagnostics.Export(@"\\invalid-host\share\bad.zip",home,game,"");}),"remote_destination_rejected_without_probe");
  var missing=Zip(SupportDiagnostics.Export(Path.Combine(root,"missing-game.zip"),home,Path.Combine(root,"missing"),""));Check((string)((Dictionary<string,object>)Parse(missing["REPORT.json"])["game"])["status"]=="error","missing_game_partial_report");
  string firstJob=SupportDiagnostics.Begin("text","prepare",game);
  string nextJob=SupportDiagnostics.Begin("voice","check",game);
  SupportDiagnostics.Stage(firstJob,"check.font","file check");
  SupportDiagnostics.End(firstJob,0,"FONT_CHECK_OK classic",null);
  string hist=SupportDiagnostics.HistoryText();
  Check(hist.Contains("ШРИФТ ПРОВЕРЕН")&&hist.Contains("НЕТ ИТОГА")&&hist.IndexOf(firstJob)<hist.IndexOf(nextJob),"history_interleaved_latest_first");
  var diag=Zip(SupportDiagnostics.ExportWithNote(Path.Combine(root,"timeline.zip"),home,game,"ok","Описание Cookie: hidden_cookie; other=secret_value"));
  var meta=Parse(diag["REPORT.json"]);
  var recent=(Dictionary<string,object>)meta["latestCurrentSessionOperation"];
  Check((string)recent["category"]=="FONT_ONLY"&&(string)recent["status"]=="success"&&recent.ContainsKey("durationMs")&&(string)recent["lastStage"]=="check.font","font_success_duration_and_stage");
  Check(((object[])recent["eventIndexes"]).Length==3&&((object[])meta["operationsNewestFirst"]).Length==3,"timeline_groups_interleaved");
  Check(meta["lastFailure"]!=null&&diag["SUMMARY.txt"].Contains("другой операции"),"historic_failure_not_current");
  Check(diag["SUMMARY.txt"].Contains("Описание")&&!String.Join("",diag.Values.ToArray()).Contains("hidden_cookie"),"separate_note_redacted");
  Check(!SupportDiagnostics.Redact("https://example.org/?k=private_value").Contains("private_value"),"url_query_private");
  SupportDiagnostics.End(nextJob,5,"[ACCESS_DENIED]",null);
  Check(SupportDiagnostics.HistoryText().Contains("права записи"),"actionable_access_hint");
  string previous=File.ReadAllText(journal).Replace((string)meta["session"],"past-session");
  File.WriteAllText(journal,previous);SupportDiagnostics.InitializeForTests(home,store);
  var past=Zip(SupportDiagnostics.Export(Path.Combine(root,"past.zip"),home,game,""));
  Check(Parse(past["REPORT.json"])["latestCurrentSessionOperation"]==null&&past["SUMMARY.txt"].Contains("ПРОШЛОМУ"),"earlier_session_cannot_masquerade_as_current");
  string scanRoot=Path.Combine(root,"scan-only"),track=Path.Combine(root,"comparison");
  Directory.CreateDirectory(scanRoot);
  File.WriteAllText(Path.Combine(scanRoot,"F1_25.exe"),"test");
  string data=Path.Combine(scanRoot,"game.dat");
  File.WriteAllText(data,"first");
  Check(SupportDiagnostics.CompareGame(home,scanRoot,track).Contains("Первое сравнение"),"first baseline");
  File.WriteAllText(data,"other");
  SupportDiagnostics.CareSnapshot view;
  Check(SupportDiagnostics.CompareForBoard(home,scanRoot,track,out view).Contains("Изменён: game.dat"),"same length change");
  Check(view.Changed==1&&!view.Matches,"board reports deltas without false positive");
  var fixture=new Dictionary<string,object>{{"archive","classic_v0.28"},{"russianFont","match"},{"russianFontSmall","match"},{"languageEnglishSlot","russian"},{"languageJapaneseSlot","russian"}};
  view=new SupportDiagnostics.CareSnapshot(fixture,0,0);
  Check(view.Matches&&view.Font.Contains("0.28"),"classic font matches");
  fixture["archive"]="localized";fixture["languageEnglishSlot"]="original_names";
  view=new SupportDiagnostics.CareSnapshot(fixture,0,0);
  Check(!view.Matches&&view.Font=="Современный","mismatched text slots");
  fixture["languageJapaneseSlot"]="original_names";
  Check(new SupportDiagnostics.CareSnapshot(fixture,0,0).Matches,"original names are valid");
  fixture["russianFontSmall"]="missing";
  Check(!new SupportDiagnostics.CareSnapshot(fixture,0,0).Matches,"missing font");
  fixture["archive"]="stock";
  Check(new SupportDiagnostics.CareSnapshot(fixture,0,0).Stock,"stock game distinct from translated game");
  File.Delete(data);
  Check(SupportDiagnostics.CompareGame(home,scanRoot,track).Contains("Удалён: game.dat"),"missing file");
  File.WriteAllText(data,"restored");
  Check(SupportDiagnostics.CompareGame(home,scanRoot,track).Contains("Добавлен: game.dat"),"new file");
  Check(SupportDiagnostics.CompareGame(home,scanRoot,track).Contains("изменено файлов: 0"),"unchanged repeat");
  Check(File.ReadAllText(data)=="restored"&&Directory.GetFiles(scanRoot).Length==2,"scan no game writes");
  for(int i=0;i<170;i++){string id=SupportDiagnostics.Begin("test","bounded",game);SupportDiagnostics.End(id,1,new string('\u044f',12000),new Exception(new string('\u044f',12000)));}Check(new FileInfo(journal).Length<=4194304,"utf8_history_bounded");Check(Array(File.ReadAllText(journal)).Length<=160,"event_count_bounded");
  File.WriteAllText(journal,"broken-json");SupportDiagnostics.InitializeForTests(home,store);string recovered=SupportDiagnostics.Begin("test","recovery",game);SupportDiagnostics.End(recovered,0,"ok",null);Check(Array(File.ReadAllText(journal)).Length==2,"corrupt_history_recovers");var bad=Parse(Zip(SupportDiagnostics.Export(Path.Combine(root,"corruption.zip"),home,game,""))["REPORT.json"]);Check(!String.IsNullOrEmpty((string)((Dictionary<string,object>)bad["journal"])["persistenceError"]),"corrupt_history_error_reported");
  string blocked=Path.Combine(root,"blocked-store");File.WriteAllText(blocked,"not-directory");SupportDiagnostics.InitializeForTests(home,blocked);SupportDiagnostics.End(SupportDiagnostics.Begin("test","blocked",game),5,"error",new UnauthorizedAccessException());Check(File.ReadAllText(blocked)=="not-directory","journal_failure_does_not_change_operations");var failed=Parse(Zip(SupportDiagnostics.Export(Path.Combine(root,"blocked.zip"),home,game,""))["REPORT.json"]);Check(!String.IsNullOrEmpty((string)((Dictionary<string,object>)failed["journal"])["persistenceError"]),"journal_failure_exportable");
  Console.WriteLine("SUPPORT_DIAGNOSTICS_TESTS_PASS checks="+count);return 0;
 }catch(Exception e){Console.WriteLine(e.ToString());return 1;}}
}
