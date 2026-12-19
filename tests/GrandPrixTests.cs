// This file is not on the runtime allowlist. Uses ephemeral keys, private
// scratch folders, pre-existing read-only audio sources and local HTTP replies.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal static partial class EngineerBanks
{
    internal static void FixtureRestore(string game,PackFeed feed,string store)
    {
        using(var pins=new Directories()){
            var session=new Session(pins,Local(game),feed,store);
            if(!session.ReadStatus().CanRestore||!session.Remove(null).Original)
                throw new IOException("no original");
        }
    }
    internal static void FixtureOffline(string game,PackFeed feed,string store,string archive,int revision)
    {
        using(var pins=new Directories()){
            var session=new Session(pins,Local(game),feed,store);
            if(!FromCache(pins,Local(game),feed,store,archive,session.ReadStatus(),revision,null).Installed)
                 throw new IOException("no cached installation");
        }
    }
    internal static void FixtureMirror(string game,PackFeed feed,string store)
    {
        using(var pins=new Directories()){
            var session=new Session(pins,Local(game),feed,store);
            if(!session.ReadStatus().Installed)throw new IOException("not ready for offline cache");
            session.MirrorForOffline();
        }
    }
    internal static EngineerBankStatus Fixture(string game,PackFeed approved,string cache,bool write=false)
    {
        using(var pins=new Directories()){
            var session=new Session(pins,Local(game),approved,cache);
            var state=session.ReadStatus();
            if(!write)return state;
            if(!state.CanInstall||state.GameRunning||state.Offer==null)throw new IOException("Fixture not ready");
            return session.Install(null,null);
        }
    }
}

internal static class GrandPrixTests
{
    static string folder,src;
    static int count;
    static readonly CancellationToken None=CancellationToken.None;
    static void Need(bool fine,string label){
        if(!fine)throw new InvalidOperationException(label);count++;
    }
    static void Reject(Action action,string label){
        try{action();}catch(Exception ex){
            if(ex is IOException||ex is InvalidDataException||ex is OperationCanceledException){count++;return;}
            throw;
        }
        throw new Exception("not rejected: "+label);
    }
    static string Temp(string name){return Path.Combine(folder,name);}
    static string Digest(byte[] input){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
    }
    static byte[] Bytes(int size,int seed=12){
        byte[] data=new byte[size];new Random(seed).NextBytes(data);return data;
    }
    static Resumable.Reply Range(byte[] data,long off){
        int size=data.Length-(int)off;
        return new Resumable.Reply(206,size,"bytes "+off+"-"+(data.Length-1)+"/"+data.Length,
            new MemoryStream(data,(int)off,size,false));
    }
    static void Transport()
    {
        byte[] data=Bytes(734923),bad=Bytes(734923,24);
        string sha=Digest(data),file=Temp("data.bin"),part=Resumable.Part(file,sha);
        int cut=163855,calls=0;
        Resumable.Request lost=delegate(long offset,CancellationToken token){
            calls++;
            Need(offset==0,"start 0");
            return new Resumable.Reply(200,-1,null,new MemoryStream(data,0,cut,false));
        };
        Reject(delegate{Resumable.Ensure(file,data.Length,sha,lost,null,None,0);},"lost");
        Need(!File.Exists(file)&&new FileInfo(part).Length==cut,"partial after disconnect");
        long transferred=0;
        Resumable.Request resume=delegate(long offset,CancellationToken token){
            calls++;Need(offset==cut,"exact resume");transferred=data.Length-offset;return Range(data,offset);
        };
        Need(!Resumable.Ensure(file,data.Length,sha,resume,null,None,0),"resume miss");
        Need(calls==2&&transferred==data.Length-cut&&Updates.Hash(file)==sha&&!File.Exists(part),"tail bytes + SHA256");
        Need(Resumable.Ensure(file,data.Length,sha,null,null,None,0)&&calls==2,"offline hit");
        File.Move(file,part);
        Need(!Resumable.Ensure(file,data.Length,sha,null,null,None,0)&&Updates.Hash(file)==sha,"complete part offline commit");
        File.WriteAllBytes(file,new byte[]{1});
        File.WriteAllBytes(part,new byte[]{2,3,4});
        Reject(delegate{Resumable.Ensure(file,data.Length,sha,delegate{return Range(data,2);},null,None,0);},"wrong content range");
        Need(new FileInfo(part).Length==3&&new FileInfo(file).Length==1,"bad response untouched");
        int starts=0;
        Resumable.Ensure(file,data.Length,sha,delegate(long offset,CancellationToken ct){
            starts++;
            if(starts==1){Need(offset==3,"416 offset");return new Resumable.Reply(416,0,null,null);}
            Need(offset==0,"416 rewind");return Range(data,0);
        },null,None,0);
        Need(starts==2&&Updates.Hash(file)==sha,"416 recovery");
        File.Delete(file);File.WriteAllBytes(part,Bytes(3478));
        Resumable.Ensure(file,data.Length,sha,delegate{return new Resumable.Reply(200,data.Length,null,new MemoryStream(data));},null,None,0);
        Need(Updates.Hash(file)==sha,"200 server without range resets");
        File.Delete(file);
        File.WriteAllBytes(part,new byte[]{11});
        starts=0;
        Resumable.Ensure(file,data.Length,sha,delegate(long start,CancellationToken ct){starts++;return Range(data,start);},null,None,0);
        Need(starts==2&&Updates.Hash(file)==sha,"corrupt prefix re-download once");
        File.Delete(file);
        Reject(delegate{Resumable.Ensure(file,data.Length,sha,delegate{return Range(bad,0);},null,None,0);},"corrupt payload");
        Need(!File.Exists(file)&&new FileInfo(part).Length==0,"no damaged final");
        Reject(delegate{Resumable.Ensure(file,data.Length,sha,delegate{return new Resumable.Reply(200,-1,null,new MemoryStream(Bytes(data.Length+1)));},null,None,0);},"oversize");
        Reject(delegate{Resumable.Ensure(file,data.Length,sha,delegate{return new Resumable.Reply(200,17,null,new MemoryStream(data));},null,None,0);},"length mismatch");
        Reject(delegate{Resumable.Http("http://invalid.invalid/",EngineerDownload.Allowed)(0,None);},"disallowed before network");
        using(var cancel=new CancellationTokenSource()){
            Reject(delegate{
                Resumable.Ensure(file,data.Length,sha,delegate{return Range(data,0);},
                    delegate(string phase,long pos){if(phase=="download")cancel.Cancel();},cancel.Token,0);
            },"cancel");
        }
        Need(!File.Exists(file),"cancel no publish");
        bool retry=false;
        Resumable.Ensure(file,data.Length,sha,delegate(long start,CancellationToken ct){
            return start==0?lost(start,ct):resume(start,ct);
        },delegate(string phase,long pos){if(phase=="retry")retry=true;},None,1);
        Need(retry&&Updates.Hash(file)==sha,"automatic retry resumes");
        Console.WriteLine("PASS RESUME total="+data.Length+" partial="+cut+" tail="+transferred+" 206=ok 200=restart 416=restart bad_range=blocked offline=0_calls");
    }

    static void Monitor()
    {
        var watch=new GameWatch();
        string library=Temp("steamapps"),game=Path.Combine(library,"common","F1 25");
        Directory.CreateDirectory(game);
        string exe=Path.Combine(game,"F1_25.exe"),manifest=Path.Combine(library,"appmanifest_3059520.acf");
        File.WriteAllText(exe,"test-fixture-only");
        File.WriteAllText(manifest,"\"AppState\"\n{\n\"buildid\" \"100\"\n}\n");
        string old=GameWatch.Read(game);Need(!watch.Observe(game,old),"initial reading");
        File.WriteAllText(manifest,"\"AppState\"\n{\n\"buildid\" \"101\"\n}\n");
        string changed=GameWatch.Read(game);
        Need(changed!=old&&!watch.Observe(game,changed),"debounce steam");
        Need(!watch.Observe(game,old),"short glitch");
        Need(!watch.Observe(game,changed)&&watch.Observe(game,changed),"steam build only");
        Need(!watch.Observe(game,changed),"idempotent version");
        File.AppendAllText(exe," version 2");
        string ea=GameWatch.Read(game);
        Need(!watch.Observe(game,ea)&&watch.Observe(game,ea),"changed exe");
        Need(!watch.Observe("other",ea),"separate directories");
        string home=Temp("watch-home");Directory.CreateDirectory(home);
        File.Copy(Path.Combine(src,"manifest.base.json"),Path.Combine(home,"manifest.json"));
        SupportDiagnostics.CareSnapshot s;
        int last=0;string f=Temp("snapshots");
        SupportDiagnostics.CompareProgress(home,game,f,out s,delegate(int i,int n){Need(i>last&&i<=n,"monotonic progress");last=i;});
        Need(!s.VersionChanged&&last==12&&s.Build=="101","first scan");
        string replacing=manifest+".replacing";
        File.Move(manifest,replacing);
        SupportDiagnostics.CompareForBoard(home,game,f,out s);
        Need(!s.VersionChanged&&s.Build=="101","retain evidence while manifest is temporarily unavailable");
        File.Move(replacing,manifest);
        File.WriteAllText(manifest,"\"AppState\"\n{\n\"buildid\" \"102\"\n}\n");
        string result=SupportDiagnostics.CompareForBoard(home,game,f,out s);
        Need(s.VersionChanged&&s.Changed==0&&result.Contains("101 → 102"),"Steam build comparison independent of files");
        File.AppendAllText(exe," v3");
        result=SupportDiagnostics.CompareForBoard(home,game,f,out s);
        Need(s.VersionChanged&&s.Changed==1&&result.Contains("F1_25.exe"),"executable comparison");
        SupportDiagnostics.CompareForBoard(home,game,f,out s);
        Need(!s.VersionChanged&&s.Changed==0,"stable after rescan");
        Console.WriteLine("PASS WATCH steam_build=101->102 without_file_changes=ok exe_change=1 diff=12 files repeated=0");
    }

    static byte[] Sign(RSACryptoServiceProvider rsa,string rows)
    {
        string body="F1RU-PACKS-1\n"+rows;
        var signature=rsa.SignData(Encoding.ASCII.GetBytes(body),"SHA256");
        return Encoding.ASCII.GetBytes("F1RU-PACKS-SIG-1\n"+Convert.ToBase64String(signature)+"\n"+body);
    }
    static void Feed()
    {
        using(var rsa=new RSACryptoServiceProvider(2048,new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey}))
        {
            rsa.PersistKeyInCsp=false;
            string key=Convert.ToBase64String(rsa.ExportParameters(false).Modulus);
            string idx=Temp("test-index.signed");
            byte[] font=Bytes(3848436,32);Buffer.BlockCopy(new byte[]{69,82,80,75,3,0,0,0},0,font,0,8);
            string row="modern|2|3848436|"+Digest(font)+"\n";
            byte[] one=Sign(rsa,row);
            PackFeed.ImportAt(idx,one,key);
            Need(PackFeed.Parse(one,key).Revision==1,"trusted update");
            var parsed=PackFeed.Parse(one,key);
            Need(parsed.FontVersion(false)==2&&parsed.FontVersion(true)==1&&parsed.Latest==null,"independent typography");
            File.WriteAllBytes(Temp("modern.erp"),font);
            Need(FontChoice.ReadUpdate(Temp("modern.erp"),parsed.Font(false)).Length==3848436,"ERPK validation");
            font[8]^=1;File.WriteAllBytes(Temp("modern.erp"),font);
            Reject(delegate{FontChoice.ReadUpdate(Temp("modern.erp"),parsed.Font(false));},"mutated ERP");
            var font3=PackFeed.Parse(Sign(rsa,row+"modern|3|3848436|"+Digest(font)+"\n"),key);
            string fontDir=Temp("font-store");Directory.CreateDirectory(fontDir);
            int revision;
            Need(font3.CachedFont(false,fontDir,out revision)==null&&revision==0,"font not cached");
            font[8]^=1;File.WriteAllBytes(Path.Combine(fontDir,parsed.Font(false).FileName),font);
            Need(font3.CachedFont(false,fontDir,out revision).Hash==parsed.Font(false).Hash&&revision==2,"offer earlier offline font");
            Need(font3.CachedFont(true,fontDir,out revision)==null,"cache does not mix styles");
            string currentFile=Path.Combine(fontDir,font3.Font(false).FileName);
            File.WriteAllBytes(currentFile,font);
            Need(font3.CachedFont(false,fontDir,out revision).Hash==parsed.Font(false).Hash&&revision==2,"corrupt latest not offered");
            font[8]^=1;File.WriteAllBytes(currentFile,font);
            Need(font3.CachedFont(false,fontDir,out revision).Hash==font3.Font(false).Hash&&revision==3,"cache prefers latest");
            Reject(delegate{PackFeed.Parse(Sign(rsa,"classic|2|3848436|"+Digest(font)+"\n"),key);},"wrong font size");
            Reject(delegate{PackFeed.Parse(Sign(rsa,"binary|2|3848436|"+Digest(font)+"\n"),key);},"non-resource");
            Reject(delegate{PackFeed.Parse(Sign(rsa,"modern|2|3848436|../other\n"),key);},"bad id");
            Reject(delegate{PackFeed.Parse(Sign(rsa,row.Replace("|2|","|3|")),key);},"skipped revision");
            byte[] tampered=(byte[])one.Clone();tampered[tampered.Length-5]^=1;
            Reject(delegate{PackFeed.ImportAt(idx,tampered,key);},"unsigned change");
            Need(Updates.Hash(idx)==Digest(one),"tamper preserves existing");
            string bank="en_engineer1.nfs",store=Temp("objects"),game=Temp("audio-game");
            string live=Path.Combine(game,@"audio\2025\speech");
            Directory.CreateDirectory(store);Directory.CreateDirectory(live);
            File.WriteAllText(Path.Combine(game,"F1_25.exe"),"offline-fixture");
            string source=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(src)),@"ink_checks_banks\stock");
            foreach(string file in new[]{"en_engineer1_startup.nfs",bank})File.Copy(Path.Combine(source,file),Path.Combine(live,file));
            string archive=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Karsvein\F1RU\voice\F1-25-Engineer-RU-7218-v1.zip");
            var installed=EngineerBanks.Install(game,archive);Need(installed.Installed,"base radio");
            string a=Path.Combine(live,"en_engineer1_startup.nfs"),b=Path.Combine(live,bank);
            var stamp=File.GetLastWriteTimeUtc(a);string before=Updates.Hash(b);
            var delta=Bytes(1254771,88);Buffer.BlockCopy(Encoding.ASCII.GetBytes("NeFS"),0,delta,0,4);
            string twoRow=row+"voice|2|"+new FileInfo(a).Length+"|"+Updates.Hash(a)+"|"+delta.Length+"|"+Digest(delta)+"\n";
            var two=Sign(rsa,twoRow);
            PackFeed.ImportAt(idx,two,key);
            Reject(delegate{PackFeed.ImportAt(idx,one,key);},"rollback");
            Reject(delegate{PackFeed.ImportAt(idx,Sign(rsa,twoRow.Replace(Digest(delta),new string('0',64))),key);},"fork");
            Need(Updates.Hash(idx)==Digest(two),"signed lineage");
            var catalog=PackFeed.Parse(two,key);
            var state=EngineerBanks.Fixture(game,catalog,store);
            Need(state.CanInstall&&state.CanRestore&&state.ChangedMask==2&&state.TransferSize==delta.Length,"only bank 1 changed");
            int changes=0;long bytes=0;
            Func<PackFeed.Item,string> dest=delegate(PackFeed.Item item){return Path.Combine(store,item.FileName);};
            Func<PackFeed.Item,string,Action<string,long>,bool> fetch=delegate(PackFeed.Item item,string target,Action<string,long> report){
                return Resumable.Ensure(target,item.Size,item.Hash,delegate(long start,CancellationToken t){
                    Need(item.Hash==Digest(delta),"do not fetch unchanged bank");changes++;bytes+=delta.Length-start;return Range(delta,start);
                },report,None,0);
            };
            Need(!EngineerDownload.ObjectTransfer(state,dest,fetch,delegate{},None),"initial download");
            Need(EngineerDownload.ObjectTransfer(state,dest,fetch,delegate{},None),"verified offline delta");
            Need(changes==1&&bytes==delta.Length,"transfer exact");
            string targetFile=dest(catalog.Latest.Files[1]);
            File.WriteAllBytes(targetFile,Bytes(delta.Length,29));
            Reject(delegate{EngineerBanks.Fixture(game,catalog,store,true);},"invalid object");
            Need(Updates.Hash(b)==before,"bad file preserved both");
            File.WriteAllBytes(targetFile,delta);
            // Deny replace, but allow the ordinary file reads required to
            // recognise the previous voice. Its English binding must survive.
            using(var held=new FileStream(b,FileMode.Open,FileAccess.Read,FileShare.Read))
                Reject(delegate{EngineerBanks.Fixture(game,catalog,store,true);},"locked update");
            var prior=EngineerBanks.Fixture(game,catalog,store);
            Need(prior.CanRestore&&prior.CanInstall&&prior.ChangedMask==2&&Updates.Hash(b)==before,"rollback preserved prior pair and original");
            Need(EngineerBanks.Fixture(game,catalog,store,true).Installed,"install signed");
            Need(File.GetLastWriteTimeUtc(a)==stamp&&Updates.Hash(b)==Digest(delta),"unchanged bank not replaced");
            Need(EngineerBanks.Fixture(game,catalog,store).CanRestore,"english recovery");
            string unchanged=dest(catalog.Latest.Files[0]);
            Need(!File.Exists(unchanged),"delta omits unchanged bank in cache");
            EngineerBanks.FixtureMirror(game,catalog,store);
            Need(Updates.Hash(unchanged)==Updates.Hash(a)&&Updates.Hash(targetFile)==Updates.Hash(b),"complete offline cache");
            EngineerBanks.FixtureRestore(game,catalog,store);
            var clean=EngineerBanks.Fixture(game,catalog,store);
            Need(clean.Original&&clean.ChangedMask==3&&clean.CanInstall,"ready for offline reinstall");
            Need(EngineerDownload.ObjectTransfer(clean,dest,fetch,delegate{},None)&&changes==1,"no network after keeping cache");
            Need(EngineerBanks.Fixture(game,catalog,store,true).Installed,"installed from two cached files");
            Reject(delegate{EngineerBanks.FixtureOffline(game,catalog,store,archive,1);},"must not replace newer with older");
            EngineerBanks.FixtureRestore(game,catalog,store);
            File.Delete(unchanged);
            Need(!EngineerDownload.SeedFromZip(catalog.Latest.Files[1],targetFile,archive,null,None),"never derive changed bank from earlier zip");
            Need(EngineerDownload.SeedFromZip(catalog.Latest.Files[0],unchanged,archive,null,None)&&
                Updates.Hash(unchanged)==catalog.Latest.Files[0].Hash,"verified 7218 archive seeds unchanged bank");
            Need(EngineerDownload.IsStored(catalog,1,archive,dest),"earlier pack is usable offline");
            Reject(delegate{EngineerBanks.FixtureOffline(game,catalog,store,archive,0);},"revision 0");
            Reject(delegate{EngineerBanks.FixtureOffline(game,catalog,store,archive,9);},"non-existent revision");
            EngineerBanks.FixtureOffline(game,catalog,store,archive,1);
            var restoredOne=EngineerBanks.Fixture(game,catalog,store);
            Need(restoredOne.ActiveRevision==1&&restoredOne.CanRestore&&restoredOne.Offer.Rev==2&&
               !restoredOne.Installed&&restoredOne.ChangedMask==2&&Updates.Hash(b)==before,"offline prior choice, latest index remains");
            EngineerBanks.FixtureRestore(game,catalog,store);
            foreach(string file in new[]{"en_engineer1_startup.nfs",bank})
                Need(Updates.Hash(Path.Combine(live,file))==Updates.Hash(Path.Combine(source,file)),"original exact");
            Console.WriteLine("PASS PACKS ephemeral_RSA=2048 append_only=ok signature_fork_rollback=blocked fonts=independent audio_delta=1/2 bytes="+bytes+" restore=2/2 upgrade_rollback=ok offline_reinstall=2/2 cached_r1=ok zip_reuse=ok");
        }
    }

    static void TextCache()
    {
        string baseHome=Temp("package"),game=Temp("text-game"),cache=Temp("text-cache");
        Directory.CreateDirectory(Path.Combine(baseHome,"payload"));Directory.CreateDirectory(game);
        string exe=Path.Combine(game,"F1_25.exe");
        File.WriteAllText(exe,"static game identity fixture");
        var m=Updates.Read(Path.Combine(src,"manifest.base.json"));
        foreach(object row in (System.Collections.IEnumerable)m["native_profiles"]){
            var d=(Dictionary<string,object>)row;
            if(!d.ContainsKey("language_set")||String.IsNullOrEmpty(Convert.ToString(d["language_set"]))){
                d["exe_sha256"]=Updates.Hash(exe);break;
            }
        }
        var json=new JavaScriptSerializer{MaxJsonLength=262144};
        File.WriteAllText(Path.Combine(baseHome,"manifest.json"),json.Serialize(m));
        string local=Path.Combine(baseHome,"payload","language.lng");
        File.Copy(Path.Combine(src,"payload","language.lng"),local);
        byte[] replacement=File.ReadAllBytes(Path.Combine(src,"payload","language-original-names.lng"));
        var index=Updates.Read(Path.Combine(src,"updates","stable.json"));
        index["version"]="0.15.7";index["file"]="0.15.7/language.lng";index["sha256"]=Digest(replacement);
        index["bytes"]=replacement.Length;
        int requests=0,objects=0;
        var store=new TextStore(cache,false,delegate{requests++;return Encoding.UTF8.GetBytes(json.Serialize(index));},
             delegate(string u){return delegate(long p,CancellationToken token){objects++;return Range(replacement,p);};},null);
        var next=store.Check(baseHome,game);
        Need(next.Available&&!store.FromDisk&&objects==0,"metadata only");
        Need(Digest(store.Fetch(next.Url,33554432))==next.Hash,"downloaded verified asset");
        Need(requests==1&&objects==1,"text only");
        // A later metadata-only check must not orphan a complete cached package.
        index["version"]="0.15.8";index["file"]="0.15.8/language.lng";
        index["sha256"]=new string('f',64);
        var later=new TextStore(cache,false,delegate{return Encoding.UTF8.GetBytes(json.Serialize(index));},null,null);
        var pending=later.Check(baseHome,game);
        Need(pending.Version=="0.15.8"&&!later.AvailableLocally(pending),"new descriptor without object");
        var outage=new TextStore(cache,false,delegate{throw new WebException("offline");},null,null);
        Need(outage.Check(baseHome,game).Hash==next.Hash&&outage.FromDisk,"network fallback");
        var offline=new TextStore(cache,true,null,null,null);
        var cached=offline.Check(baseHome,game);
        Need(offline.FromDisk&&offline.AvailableLocally(cached),"offline cache");
        Updates.Apply(baseHome,cached,offline.Fetch,game,false,null);
        Need(Updates.Hash(local)==next.Hash&&requests==1&&objects==1,"offline apply without internet");
        File.WriteAllBytes(store.ObjectPath(next),new byte[]{0,1});
        Reject(delegate{offline.Fetch(next.Url,33554432);},"bad cache offline");
        Console.WriteLine("PASS TEXT objects=1 offline_apply=ok offline_calls=0 interrupted_metadata=fallback incomplete_newer=kept_complete corrupt_cache=blocked");
    }
    static void Art()
    {
        float[] env=TeamRadio.Envelope(159);
        Need(env.Length==159&&Math.Abs(TeamRadio.Seconds-2.43)<.002,"real sample");
        float max=0,min=99;
        foreach(float v in env){max=Math.Max(max,v);min=Math.Min(min,v);}
        Need(max>27&&min<10,"dynamic range");
        float angle;PointF last=RaceMotion.CarAt(0,out angle),first=last;
        for(int i=1;i<=500;i++){
            var p=RaceMotion.CarAt(i/500d,out angle);
            Need(Math.Abs(p.X-last.X)<2&&Math.Abs(p.Y-last.Y)<2&&!float.IsNaN(angle),"continuous path");last=p;
        }
        Need(Math.Abs(last.X-first.X)<.1&&Math.Abs(last.Y-first.Y)<.1,"closed track");
        Console.WriteLine("PASS ART PCM="+TeamRadio.Seconds.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture)+"s bars=159 track_points=501 closed=ok");
    }
    static int Main(string[] args){
        Console.OutputEncoding=new UTF8Encoding(false);
        try{
            folder=Path.Combine(args[0],"case-"+Guid.NewGuid().ToString("N"));
            src=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);
            Transport();Monitor();TextCache();Feed();Art();
            Console.WriteLine("GRAND_PRIX_PASS checks="+count+" network=0 real_game_writes=0");return 0;
        }catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
    }
}
