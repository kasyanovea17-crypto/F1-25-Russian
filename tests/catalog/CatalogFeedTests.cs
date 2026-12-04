using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using System.Security.Cryptography;
using System.Text;
using System.Threading;
internal static class CatalogFeedTests {
 static int count;
 static void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);count++;}
 static byte[] Sign(RSACryptoServiceProvider rsa,string payload){var sig=rsa.SignData(Encoding.ASCII.GetBytes(payload),"SHA256");return Encoding.ASCII.GetBytes("F1RU-CATALOG-SIG-1\n"+Convert.ToBase64String(sig)+"\n"+payload);}
 static string Body(string n,params string[] rows){return "F1RU-CATALOG-1\nsequence="+n+"\n"+String.Join("\n",rows)+"\n";}
 static string H(char c){return new string(c,64);}
 static string Row(string platform,char basis,char exe,char before,char after){return String.Join("|",new[]{platform,H(basis),H(exe),H(before),H(after)});}
 static bool Throws(Action a){try{a();return false;}catch(InvalidDataException){return true;}catch(IOException){return true;}catch(CryptographicException){return true;}}
 static string CacheBytes(string cache){return Convert.ToBase64String(File.ReadAllBytes(Path.Combine(cache,"current.signed")));}
 static int Main(string[] args){
  try{
   if(args.Length!=1)throw new ArgumentException("Expected a new scratch directory.");
   var root=Path.GetFullPath(args[0]);if(Directory.Exists(root))throw new IOException("Scratch must not preexist.");Directory.CreateDirectory(root);
   var seed=Path.Combine(root,"seed.signed");var cache=Path.Combine(root,"local","catalog-v1");
   using(var signer=new RSACryptoServiceProvider(2048,new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey}))
   using(var outsider=new RSACryptoServiceProvider(2048,new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey})){
    signer.PersistKeyInCsp=false;outsider.PersistKeyInCsp=false;var key=Convert.ToBase64String(signer.ExportParameters(false).Modulus);
    string a=Row("ea",'a','1','2','3'),b=Row("steam",'d','4','5','6'),c=Row("ea",'a','1','7','8');
    byte[] initial=Sign(signer,Body("1",a));File.WriteAllBytes(seed,initial);
    Func<char,char,string[]> match=delegate(char exe,char dat){return CatalogFeed.MatchAt(seed,cache,key,H(exe),H(dat));};
    Func<byte[],string> apply=delegate(byte[] data){return CatalogFeed.RefreshAt(seed,cache,key,delegate{return data;});};
    Check(match('1','2')[0]=="ea"&&match('1','3')[0]=="ea","offline_stock_and_already_installed");
    Check(match('1','4').Length==0&&match('4','2').Length==0,"exact_pair_required");
    Check(!Directory.Exists(cache),"lookup_does_not_create_storage");
    Check(CatalogFeed.LocalRefreshAt(seed,cache,key).Contains("без сети")&&!Directory.Exists(cache),"local_only_absent_inbox_preserves_seed_without_writes");
    Check(apply(initial).Contains("актуален")&&!Directory.Exists(cache),"same_seed_has_no_write");
    Check(apply(Sign(outsider,Body("2",a,b))).Contains("отклон")&&!Directory.Exists(cache),"different_key_rejected");
    byte[] tamper=Sign(signer,Body("2",a,b));tamper[tamper.Length-2]=(byte)'9';Check(apply(tamper).Contains("отклон"),"modified_signed_payload_rejected");
    string[] invalid={Body("0",a),Body("01",a),Body("2147483648",a),Body("2",a,a),Body("2",a,Row("ea",'a','1','3','7')),Body("2",Row("ea",'a','1','2','2')),Body("2",a.Replace("ea|","EA|")),Body("2",a+"|extra"),Body("2",a.Replace(H('a'),H('A'))),Body("2",a.Replace(H('a'),"C:/bad")),Body("2",a).Replace("\n","\r\n"),Body("2",a).TrimEnd('\n'),Body("2"),Body("2",new string[129])};
    foreach(string data in invalid)Check(apply(Sign(signer,data)).Contains("отклон"),"invalid_schema_"+count.ToString(CultureInfo.InvariantCulture));
    Check(apply(new byte[65536]).Contains("отклон")&&!Directory.Exists(cache),"oversized_envelope_rejected");
    byte[] second=Sign(signer,Body("2",a,b,c));Check(apply(second).Contains("обновлён")&&CacheBytes(cache)==Convert.ToBase64String(second),"signed_additive_update_persisted");
    Check(match('4','5')[0]=="steam"&&match('1','7')[1]==H('a'),"new_pairs_work_offline_and_multiple_dats_per_exe");
    Check(apply(initial).Contains("отклон")&&CacheBytes(cache)==Convert.ToBase64String(second),"stale_download_does_not_downgrade");
    Check(apply(Sign(signer,Body("2",b,c,a))).Contains("отклон")&&CacheBytes(cache)==Convert.ToBase64String(second),"same_sequence_fork_rejected");
    Check(apply(Sign(signer,Body("3",a,b))).Contains("отклон")&&CacheBytes(cache)==Convert.ToBase64String(second),"removal_cannot_break_rollback");
    var third=Sign(signer,Body("3",a,b,c,Row("steam",'d','9','e','f')));var start=new ManualResetEvent(false);var threads=new List<Thread>();var output=new string[6];
    for(int j=0;j<6;j++){int index=j;var thread=new Thread(delegate(){try{start.WaitOne();output[index]=apply(third);}catch(Exception e){output[index]=e.ToString();}});threads.Add(thread);thread.Start();}
    start.Set();foreach(var thread in threads)thread.Join();start.Dispose();
    foreach(string status in output)Check(status.Contains("актуален")||status.Contains("обновлён"),"concurrent_consistent_result");
    Check(CacheBytes(cache)==Convert.ToBase64String(third)&&Directory.GetFiles(cache,"*.tmp").Length==0,"concurrent_atomic_final_bytes_no_stage");
    Check(match('9','f')[0]=="steam","replacement_reopen_valid");
    string side=Path.Combine(root,"F1RU-catalog.signed"),store=Path.Combine(root,"side-cache");
    Func<string> importSide=delegate{return CatalogFeed.ImportAt(seed,store,key,root);};
    Check(importSide().Contains("без сети")&&!Directory.Exists(store),"absent_sidecar");
    File.WriteAllBytes(side,second);Check(importSide().Contains("обновлён")&&CacheBytes(store)==Convert.ToBase64String(second),"signed_sidecar");
    Check(Convert.ToBase64String(File.ReadAllBytes(Path.Combine(store,"backup-1.signed")))==Convert.ToBase64String(initial),"seed_backup");
    File.WriteAllText(side,"bad");Check(importSide().Contains("отклон")&&CacheBytes(store)==Convert.ToBase64String(second),"bad_sidecar");
    File.WriteAllBytes(side,initial);Check(importSide().Contains("отклон"),"no_sidecar_downgrade");
    File.WriteAllBytes(side,third);string saved=Path.Combine(store,"backup-2.signed");File.WriteAllText(saved,"bad");
    Check(Throws(delegate{importSide();})&&CacheBytes(store)==Convert.ToBase64String(second),"bad_backup_stops_commit");
    File.Delete(saved);Check(importSide().Contains("обновлён")&&Convert.ToBase64String(File.ReadAllBytes(saved))==Convert.ToBase64String(second),"previous_cache_backup");
    string previewRoot=Path.Combine(root,"fresh","catalog-preview-v1");Directory.CreateDirectory(previewRoot);string inbox=Path.Combine(previewRoot,"inbox.signed");
    File.WriteAllBytes(inbox,second);Check(CatalogFeed.LocalRefreshAt(seed,previewRoot,key).Contains("обновлён")&&CacheBytes(previewRoot)==Convert.ToBase64String(second),"real_local_inbox_imports_signed_data");
    Check(CatalogFeed.LocalRefreshAt(seed,previewRoot,key).Contains("актуален")&&File.ReadAllBytes(inbox).Length==second.Length,"identical_inbox_is_idempotent");
    File.WriteAllBytes(inbox,Sign(outsider,Body("3",a,b,c)));Check(CatalogFeed.LocalRefreshAt(seed,previewRoot,key).Contains("отклон")&&CacheBytes(previewRoot)==Convert.ToBase64String(second),"bad_inbox_does_not_replace_known_cache");
    File.Delete(inbox);Check(CatalogFeed.LocalRefreshAt(seed,previewRoot,key).Contains("без сети")&&CatalogFeed.MatchAt(seed,previewRoot,key,H('4'),H('5'))[0]=="steam","missing_inbox_reuses_cached_pairs_offline");
    File.WriteAllBytes(seed,Sign(signer,Body("4",a,b,c,Row("steam",'d','9','e','f'),Row("ea",'a','9','1','2'))));
    Check(match('9','2')[0]=="ea"&&apply(third).Contains("отклон"),"newer_seed_is_floor");
    File.WriteAllBytes(seed,Sign(signer,Body("4",a)));Check(Throws(delegate{match('1','2');}),"divergent_new_seed_rejected");
    File.WriteAllBytes(seed,initial);string target=Path.Combine(cache,"current.signed");File.WriteAllText(target,"corrupt");Check(Throws(delegate{match('1','2');}),"corrupt_local_cache_fails_closed");
    File.WriteAllBytes(target,initial);File.WriteAllText(seed,"corrupt");Check(Throws(delegate{match('1','2');}),"valid_cache_cannot_override_invalid_seed");
    File.Delete(seed);Check(Throws(delegate{match('1','2');}),"missing_seed_not_trust_on_first_use");
    Console.WriteLine("CATALOG_FEED_TESTS_PASS checks="+count+" live_network_calls=0 game_writes=0");return 0;
   }
  }catch(Exception e){Console.Error.WriteLine(e);return 1;}
 }
}
