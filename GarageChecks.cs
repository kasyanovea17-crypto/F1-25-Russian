// Garage · diagnostic evidence. No downloaded metadata, no game writes, no repair.
// Choice in the launcher, Steam configuration, actual files and a driver's
// listening test are four different observations; never infer one from another.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static partial class GameLocation {
    // Reuse the bounded VDF reader used for installation discovery. In particular,
    // never pick up the first "language" string from a comment or another section.
    static string Language(List<Entry> app,string key) {
        bool present=app.Exists(delegate(Entry e){return e.Key.Equals(key,StringComparison.OrdinalIgnoreCase);});
        if(!present)return "";
        Entry item=Single(Single(app,key,true).Children,"language",false);
        if(item==null)return "";
        string s=item.Value.ToLowerInvariant();
        if(!Regex.IsMatch(s,@"\A[a-z][a-z0-9_-]{0,31}\z"))throw new InvalidDataException("Некорректный код языка Steam.");
        return s;
    }
    internal static void SteamFacts(string acf,string game,GarageFacts facts) {
        string data=ReadMetadata(acf);
        var fields=Single(new Vdf(data).Parse(),"AppState",true).Children;
        Entry app=Single(fields,"appid",false);
        if(app==null||app.Value!=AppId)throw new InvalidDataException("Манифест не подтверждает ID игры F1 25.");
        string expected=Path.Combine(Path.GetDirectoryName(acf),"common",ParseInstallDirectory(data));
        if(!GarageChecks.Same(expected,game)){
            facts.DifferentFolder=true;
            if(GameLocation.IsGameDirectory(expected))facts.SteamFolder=Path.GetFullPath(expected);
            return;
        }
        string requested=Language(fields,"UserConfig"),mounted=Language(fields,"MountedConfig");
        Entry build=Single(fields,"buildid",false);
        if(build!=null&&Regex.IsMatch(build.Value,@"\A[0-9]{1,20}\z"))facts.Build=build.Value;
        facts.SteamMatched=true;facts.Configured=requested;facts.Mounted=mounted;
    }
}

internal sealed class GarageFacts {
    internal bool Valid,SteamMatched,DifferentFolder,ManifestError,ScanChanged,ProcessUnknown,
        OtherRunning,SameRunning,NewerAudio,Pending,FoundOther;
    internal string Client="Клиент не определён",Configured="",Mounted="",Desired="english",Build="";
    internal string AudioProblem="",ScanProblem="",Details="",Inventory="";
    // These are local, uncommitted suggestions. Never serialize private paths in a report.
    internal string SteamFolder="",RunningFolder="";
    internal bool MultipleRunningFolders;
    internal void ObserveOther(string folder) {
        OtherRunning=true;
        if(MultipleRunningFolders)return;
        if(RunningFolder!=""&&!GarageChecks.Same(RunningFolder,folder)){
            MultipleRunningFolders=true;RunningFolder="";return;
        }
        RunningFolder=folder;
    }
    internal string LiveCandidate {
        get {return OtherRunning&&!SameRunning&&!ProcessUnknown&&!MultipleRunningFolders?RunningFolder:"";}
    }
    internal string SteamCandidate {
        get {return DifferentFolder&&!OtherRunning&&!SameRunning&&!ProcessUnknown?SteamFolder:"";}
    }
    internal int AvailableBanks;
    internal EngineerBankStatus Banks;
    internal SupportDiagnostics.CareSnapshot Text;
}

internal sealed class GarageRow {
    internal readonly string Name,Code,Caption,Advice,Action,Button;
    // 0 confirmed, 1 not observed / optional, 2 action recommended, 3 blocking.
    internal readonly int Level;
    internal GarageRow(string name,int level,string code,string caption,string advice,string action,string button) {
        Name=name;Level=level;Code=code;Caption=caption;Advice=advice;Action=action;Button=button;
    }
}

internal sealed class GarageReport {
    internal readonly List<GarageRow> Rows=new List<GarageRow>();
    internal int Focus,Problems;
    internal string Caption {
        get {
            if(Problems>0){
                switch(Focus){
                    case 0:return "Проверьте установку";
                    case 1:return "Проверьте запуск";
                    case 2:return "Проверьте язык";
                    case 3:return "Проверьте озвучку";
                    case 4:return "Проверьте перевод";
                    case 5:return "Проверьте радио";
                }
            }
            return Rows[5].Code=="AIR-OK"?"Связь подтверждена":"Проверка завершена";
        }
    }
    internal void Add(string name,int level,string code,string caption,string advice,string action,string button) {
        if(level>1)Problems++;
        if(Rows.Count>0&&level>Rows[Focus].Level)Focus=Rows.Count;
        Rows.Add(new GarageRow(name,level,code,caption,advice,action,button));
    }
    internal string Log(GarageFacts f) {
        var s=new StringBuilder("ГАРАЖ   /   Локальная диагностика F1 25\r\n");
        s.AppendLine("Клиент: "+f.Client+" · сборка: "+Known(f.Build));
        s.AppendLine("Язык: лаунчер="+Known(f.Desired)+", UserConfig="+Known(f.Configured)+", MountedConfig="+Known(f.Mounted));
        s.AppendLine("Папка Steam совпадает: "+(f.SteamMatched?"да":f.DifferentFolder?"нет":"не установлено")+
            "; запущенная копия: "+(f.OtherRunning?"другая":f.SameRunning?"совпадает":f.ProcessUnknown?"путь не доступен":"не обнаружена"));
        s.AppendLine("Аудиобанки: "+((f.AvailableBanks&1)+(f.AvailableBanks>>1))+"/2 · профиль: "+(f.Banks==null?"—":Known(f.Banks.PairId))+
            " · оригинал для возврата: "+(f.Banks!=null&&f.Banks.BackupVerified?"проверен":"не подтверждён"));
        s.AppendLine("Звук в заезде автоматически не измеряется. AIR — ответ игрока или приглашение к проверке.");
        foreach(var row in Rows)s.AppendLine("["+row.Code+"] "+row.Name+": "+row.Caption+"\r\n  "+row.Advice);
        if(!String.IsNullOrEmpty(f.Details))s.AppendLine(f.Details);
        if(!String.IsNullOrEmpty(f.Inventory))s.AppendLine(f.Inventory);
        return SupportDiagnostics.Redact(s.ToString().Trim());
    }
    static string Known(string value){return String.IsNullOrEmpty(value)?"—":value;}
}

internal static class GarageChecks {
    internal static bool Same(string a,string b) {
        return String.Equals(Path.GetFullPath(a).TrimEnd('\\','/'),Path.GetFullPath(b).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase);
    }
    internal static string Language(string name) {
        return name=="japanese"?"Japanese":name=="english"?"English":String.IsNullOrEmpty(name)?"не определён":name;
    }
    static string Note(string stage,Exception ex) {
        var native=ex as Win32Exception;
        return stage+": "+ex.GetType().Name+" 0x"+ex.HResult.ToString("X8")+
            (native==null?"":" Win32="+native.NativeErrorCode)+" · "+ex.Message+"\r\n";
    }
    internal static void Client(string game,GarageFacts f) {
        if(!GameLocation.IsGameDirectory(game))return;
        f.Valid=true;
        var common=Directory.GetParent(Path.GetFullPath(game).TrimEnd('\\'));
        if(common!=null&&common.Parent!=null&&common.Name.Equals("common",StringComparison.OrdinalIgnoreCase)){
            string acf=Path.Combine(common.Parent.FullName,"appmanifest_3059520.acf");
            if(File.Exists(acf)||common.Parent.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase)){
                f.Client="Steam";
                try{GameLocation.SteamFacts(acf,game,f);}
                catch(Exception ex){f.ManifestError=true;f.Details+=Note("manifest",ex);}
                return;
            }
        }
        if(Directory.Exists(Path.Combine(game,"_Installer")))f.Client="EA app";
    }
    static void Running(string game,GarageFacts f,DateTime lastBank) {
        foreach(string name in new[]{"F1_25","F1_25_dx12"}){
            Process[] items;
            try {items=Process.GetProcessesByName(name);}
            catch(Exception e){f.ProcessUnknown=true;f.Details+=Note("process.list",e);continue;}
            foreach(Process p in items)using(p){
                try{
                    string folder=Path.GetDirectoryName(p.MainModule.FileName);
                    if(Same(folder,game)){
                        f.SameRunning=true;
                        if(lastBank>p.StartTime.ToUniversalTime())f.NewerAudio=true;
                    }else{
                        f.ObserveOther(folder);
                        if(!GameLocation.IsGameDirectory(folder))f.ProcessUnknown=true;
                    }
                }catch(Exception e){f.ProcessUnknown=true;f.Details+=Note("process.folder",e);}
            }
        }
    }
    static string Stamp(string file) {
        var info=new FileInfo(file);
        return !info.Exists?"-":info.Length+":"+info.LastWriteTimeUtc.Ticks;
    }
    static string Stamp(string game,string[] banks) {
        var common=Directory.GetParent(game);
        string acf=common!=null&&common.Parent!=null&&common.Name.Equals("common",StringComparison.OrdinalIgnoreCase)
            ?Stamp(Path.Combine(common.Parent.FullName,"appmanifest_3059520.acf")):"";
        return Stamp(Path.Combine(game,"F1_25.exe"))+"|"+Stamp(Path.Combine(game,"game.dat"))+"|"+acf+"|"+
            Stamp(banks[0])+"|"+Stamp(banks[1])+"|"+Stamp(Path.Combine(Path.GetDirectoryName(banks[0]),@".f1ru-ink21\state"));
    }
    // "inventory" is a local launcher directory, not an installation directory.
    // Passing a directory and discovery delegate keeps fixtures away from user settings.
    internal static GarageFacts Collect(string home,string game,string desired,bool pending,string inventory,
                                        Func<bool> moreInstallations,CancellationToken token,Action<int> tick) {
        var f=new GarageFacts{Desired=desired,Pending=pending};
        string op=SupportDiagnostics.Begin("garage","check-all",game);
        try {
            token.ThrowIfCancellationRequested();tick(2);
            if(!GameLocation.IsGameDirectory(game)){
                tick(100);SupportDiagnostics.End(op,0,"[DIR-01] Нет проверенной папки игры.",null);return f;
            }
            game=Path.GetFullPath(game).TrimEnd('\\');
            string speech=Path.Combine(game,@"audio\2025\speech");
            string[] banks={Path.Combine(speech,"en_engineer1_startup.nfs"),Path.Combine(speech,"en_engineer1.nfs")};
            string first=Stamp(game,banks);
            Client(game,f);tick(10);
            if(moreInstallations!=null)try{f.FoundOther=moreInstallations();}
                catch(Exception ex){f.Details+=Note("discover",ex);}
            token.ThrowIfCancellationRequested();
            DateTime last=DateTime.MinValue;
            for(int i=0;i<2;i++){
                var info=new FileInfo(banks[i]);
                if(info.Exists&&info.Length>0){f.AvailableBanks|=1<<i;if(info.LastWriteTimeUtc>last)last=info.LastWriteTimeUtc;}
            }
            Running(game,f,last);tick(22);
            SupportDiagnostics.Stage(op,"location",f.Client+" · "+(f.OtherRunning?"other":f.SameRunning?"same":"unknown"));
            token.ThrowIfCancellationRequested();
            try {
                if(Directory.Exists(speech))f.Banks=EngineerBanks.Inspect(game);
            }catch(Exception e){
                f.AudioProblem=e is UnauthorizedAccessException?"access":e is IOException?"read":"verify";
                f.Details+=Note("banks",e);
            }
            token.ThrowIfCancellationRequested();tick(46);
            SupportDiagnostics.Stage(op,"banks",f.Banks==null?"Нет результата":f.Banks.Message);
            try {
                f.Inventory=SupportDiagnostics.CompareStable(home,game,inventory,out f.Text,
                    delegate(int n,int total){token.ThrowIfCancellationRequested();tick(46+n*50/Math.Max(1,total));},
                    delegate{
                        token.ThrowIfCancellationRequested();
                        if(first!=Stamp(game,banks)){
                            f.ScanChanged=true;
                            throw new IOException("Снимок отменён: во время проверки изменились файлы.");
                        }
                    });
            }catch(OperationCanceledException){throw;}
             catch(Exception e){f.Text=null;f.Details+=Note("inventory",e);f.Inventory="Сравнение не завершено.";}
            token.ThrowIfCancellationRequested();
            f.ScanChanged=f.ScanChanged||first!=Stamp(game,banks);
            tick(100);
            SupportDiagnostics.End(op,0,Evaluate(f,"").Log(f),null);
        } catch(OperationCanceledException) {
            SupportDiagnostics.End(op,0,"Проверка отменена.",null);throw;
        } catch(Exception ex) {
            f.ScanProblem="read";f.Details+=Note("scan",ex);
            SupportDiagnostics.End(op,1,"[SCAN-01] "+f.Details,ex);
        }
        return f;
    }

    internal static GarageReport Evaluate(GarageFacts f,string heard) {
        var r=new GarageReport();
        if(f.ScanProblem!="")
            r.Add("Установка",3,"SCAN-01","Проверка прервана","Закройте игру и дождитесь обновления. Проверьте доступ к папке. Код Windows сохранён в журнале.","log","Открыть журнал");
        else if(!f.Valid)
            r.Add("Установка",3,"DIR-01","Папка не подтверждена","Выберите папку установленной игры. В ней должны быть непустые F1_25.exe и game.dat. Проверьте доступ к обоим файлам.","settings","Выбрать папку");
        else if(f.ScanChanged)
            r.Add("Установка",3,"DIR-05","Файлы изменились во время проверки","Дождитесь окончания обновления F1 25. Повторите проверку, прежде чем переустанавливать перевод или звук.","again","Повторить проверку");
        else if(f.DifferentFolder)
            r.Add("Установка",3,"DIR-02","Steam указывает другую папку",f.SteamCandidate!=""?
                "В папке из Steam найдены файлы F1 25. Сверьте предложенный путь и нажмите «Готово». Проверка запустится снова.":
                "Откройте локальные файлы F1 25 в Steam. Выберите эту же папку в лаунчере и повторите проверку.",
                f.SteamCandidate!=""?"offer-steam":"settings",f.SteamCandidate!=""?"Показать папку Steam":"Сменить папку");
        else if(f.ManifestError)
            r.Add("Установка",2,"DIR-03","Манифест Steam не подтверждён","Проверьте папку через свойства F1 25 в Steam. Дождитесь окончания загрузки. Сведения об ошибке есть в журнале.","settings","Проверить папку");
        else if(f.FoundOther&&!f.SameRunning)
            r.Add("Установка",1,"DIR-04","Найдено несколько установок","Проверьте путь в параметрах. Чтобы сравнить с запущенной копией, повторите проверку при открытой игре.","settings","Проверить папку");
        else r.Add("Установка",0,"DIR-OK",f.SteamMatched?"Steam  ·  путь совпадает":f.Client=="EA app"?"EA app  ·  файлы найдены":"Файлы игры найдены",
                "Папка содержит F1_25.exe и game.dat. Это проверка расположения, а не разрешение на установку.","settings","Открыть параметры");
        if(!f.Valid||f.ScanChanged||f.ScanProblem!=""){
            foreach(string name in new[]{"Запущенная игра","Язык игры","Голос инженера","Текст и шрифт","Проверка в заезде"})
                r.Add(name,1,"—","Нет данных","Сначала устраните причину в строке «Установка» и запустите проверку снова.","first","К первой проблеме");
            return r;
        }
        if(f.OtherRunning)
            r.Add("Запущенная игра",3,"RUN-02",f.SameRunning||f.MultipleRunningFolders?"Открыты разные копии":"Открыта другая копия F1 25",
                f.LiveCandidate!=""?"Лаунчер проверяет другую папку. Сверьте путь запущенной игры и нажмите «Готово». Перед установкой закройте игру.":
                "Сверьте выбранную папку с той, из которой запускаете F1 25. Для установки закройте все копии игры.",
                f.LiveCandidate!=""?"offer-live":"settings",f.LiveCandidate!=""?"Показать путь игры":"Сменить папку");
        else if(f.ProcessUnknown)
            r.Add("Запущенная игра",1,"RUN-03","Путь процесса недоступен","Путь запущенной игры прочитать не удалось. Сравните его с папкой в свойствах игры. Откройте папку игры через клиент.","settings","Проверить папку");
        else if(f.NewerAudio)
            r.Add("Запущенная игра",2,"RUN-04","Банки обновлены после запуска","Игра могла загрузить прежнюю озвучку. Закройте её полностью и запустите снова через клиент. Проверьте команду из меню E.","again","Проверить повторно");
        else if(f.SameRunning)
            r.Add("Запущенная игра",0,"RUN-OK","Путь совпадает","Можно проверить радио в заезде. Перед заменой файлов выйдите из игры.","radio","К озвучке");
        else r.Add("Запущенная игра",1,"RUN-00","Игра закрыта","Для сверки пути запустите игру из клиента и нажмите «Проверить всё» повторно. Для установки игра должна быть закрыта.","again","Проверить повторно");
        Voice(f,r);Audio(f,r);Text(f,r);Live(f,r,heard);
        if(f.LiveCandidate!="")r.Focus=1;
        else if(r.Problems==0)r.Focus=r.Rows[2].Code=="LAN-04"&&heard==""?2:5;
        return r;
    }

    static void Voice(GarageFacts f,GarageReport r) {
        string client=f.Client=="Steam"?"Открыть Steam":"Как сменить язык";
        if(f.DifferentFolder||f.ManifestError)
            r.Add("Язык игры",1,"LAN-00","Язык этой копии неизвестен","Пока манифест не совпадает с выбранной установкой, его язык нельзя считать языком этой копии.","settings","Сверить путь");
        else if(f.SteamMatched&&f.Configured!=""&&f.Configured!="english")
            r.Add("Язык игры",3,"LAN-01","В Steam выбран "+Language(f.Configured),f.Desired=="english"?
                "Русский инженер заменяет английскую дорожку. В Steam выберите English, дождитесь загрузки и перезапустите игру.":
                "Для русского инженера выберите «Английский» в лаунчере и English в свойствах F1 25 в Steam. Дождитесь загрузки и перезапустите игру.",
                f.Desired=="english"?"client":"voice",f.Desired=="english"?client:"Язык и команды");
        else if(f.SteamMatched&&f.Mounted!=""&&f.Mounted!="english")
            r.Add("Язык игры",3,"LAN-02","Пакет Steam: "+Language(f.Mounted),
                (f.Configured=="english"?"В настройках выбран English, но Steam указывает другой набор файлов. ":"Выберите English в Steam. ")+
                (f.Desired=="english"?"":"В лаунчере выберите «Английский». ")+"Дождитесь завершения загрузки. Затем повторите проверку.",
                f.Desired=="english"?"client":"voice",f.Desired=="english"?client:"Язык и команды");
        else if(f.Desired!="english")
            r.Add("Язык игры",2,"LAN-03","В лаунчере выбран "+Language(f.Desired),"Для русского инженера выберите English здесь и в клиенте. Выбор в лаунчере сам по себе не меняет язык игры.","voice","Язык и команды");
        else if(!f.SteamMatched||f.Configured=="")
            r.Add("Язык игры",1,"LAN-04","Нужна проверка в клиенте",f.Client=="EA app"?
                "Откройте свойства F1 25 в EA app и проверьте English. Лаунчер не видит, какой язык звучит в игре.":
                "В клиенте откройте свойства F1 25 и проверьте English. Выбор языка в лаунчере не подтверждает выбор в игре.","client",client);
        else r.Add("Язык игры",0,"LAN-OK",f.Mounted=="english"?"Steam  ·  English совпадает":"Steam  ·  выбран English",
                f.Mounted=="english"?"Язык в лаунчере, настройках Steam и MountedConfig совпадает. Это не замер реального звука.":
                "В Steam и лаунчере выбран English. Сведений о загруженном языке нет. Проверьте радио в заезде.","voice","Язык и команды");
    }
    static void Audio(GarageFacts f,GarageReport r) {
        var b=f.Banks;
        string client=f.Client=="Steam"?"Открыть Steam":"Выбор языка";
        if(f.AudioProblem!="")
            r.Add("Голос инженера",3,"AUD-06",f.AudioProblem=="access"?"Нет доступа к аудиобанкам":"Не удалось прочитать банки","Дождитесь, пока клиент закончит работу с файлами. Повторите проверку. Если ошибка осталась, откройте журнал.","log","Открыть журнал");
        else if(b!=null&&b.JournalInvalid)
            r.Add("Голос инженера",3,"AUD-07","Журнал другой установки","Не удаляйте резервные копии. Проверьте выбранную папку и сохраните отчёт для разбора.","log","Журнал и отчёт");
        else if(b!=null&&(b.Interrupted||b.PendingChange))
            r.Add("Голос инженера",3,"AUD-05","Установка была прервана",b.Interrupted?
                "Закройте игру и перезапустите лаунчер для восстановления из проверенной копии. Затем проверьте банки повторно.":
                "Закройте игру. Проверьте оригиналы и журнал голосового пакета. Не заменяйте банки вручную.","radio","К озвучке");
        else if(f.AvailableBanks!=3)
            r.Add("Голос инженера",3,"AUD-01",f.AvailableBanks==0?"Нет английских банков":"Отсутствует один аудиобанк",
                (f.AvailableBanks==0?"Английские банки не найдены. ":"Не найден "+(f.AvailableBanks==1?"en_engineer1.nfs":"en_engineer1_startup.nfs")+". ")+
                "Выберите English в клиенте. Дождитесь загрузки, проверьте файлы и повторите проверку.","client",client);
        else if(b==null||(!b.Installed&&!b.Original&&b.PairId==""))
            r.Add("Голос инженера",3,"AUD-02","Неизвестная пара файлов","Версии не распознаны. Это может быть обновление игры или смешанный комплект. Сохраните отчёт до замены файлов.","log","Журнал и отчёт");
        else if(b.Original||b.PairId=="en"||b.PairId=="en-alt")
            r.Add("Голос инженера",2,"AUD-03","Установлен английский голос",
                (b.GameRunning?"Выйдите из игры. ":"")+"Оба файла относятся к английскому комплекту. Выберите русского инженера и установите его в проверенную папку.","radio","Выбрать инженера");
        else if(!b.Installed)
            r.Add("Голос инженера",2,"AUD-04","Прежний пакет инженера",b.PairName+". "+(b.NeedsOriginal?
                "Для замены понадобятся два проверенных английских оригинала.":"В прежнем пакете часть ответов может быть на английском. Закройте игру и обновите озвучку."),"radio","Открыть озвучку");
        else if(b.NeedsOriginal||!b.BackupVerified)
            r.Add("Голос инженера",2,"AUD-08","Русский  ·  нет оригинала","Русская пара совпадает. Для возврата нужна папка с английскими оригиналами. Их отсутствие не объясняет английский звук в заезде.","radio","Проверить копию");
        else r.Add("Голос инженера",0,"AUD-OK","Русский  ·  оба банка совпадают",
            "Контрольные суммы пары и резервного оригинала проверены. Это подтверждает файлы, но не язык в заезде.","radio","К озвучке");
    }
    static void Text(GarageFacts f,GarageReport r) {
        var t=f.Text;
        if(f.Pending)
            r.Add("Текст и шрифт",2,"TXT-01","Незавершённое обновление","Откройте обновления и восстановите пакет. Озвучка проверяется отдельно.","updates","Обновления");
        else if(t==null)
            r.Add("Текст и шрифт",2,"TXT-02","Сравнение не завершено","Откройте журнал и проверьте, какой файл не удалось прочитать. После обновления повторите проверку.","log","Открыть журнал");
        else if(t.Unknown!=0)
            r.Add("Текст и шрифт",2,"TXT-03","Не проверено файлов: "+t.Unknown,"Дождитесь завершения обновления игры. Список файлов есть в журнале. Повторите проверку до установки.","log","Открыть журнал");
        else if(t.Stock)
            r.Add("Текст и шрифт",t.TranslationReset?2:1,"TXT-04",t.TranslationReset?"Игра вернула оригинал":"Оригинальный текст","Текст и голос устанавливаются независимо. Если нужен перевод, откройте вкладку «Перевод» и проверьте совместимость.","home","Открыть перевод");
        else if(t.Matches)
            r.Add("Текст и шрифт",0,"TXT-OK","Русский  ·  "+t.Font.ToLowerInvariant(),"Текст и шрифты совпадают с известным комплектом. Переустановка не требуется.","care","Состояние игры");
        else r.Add("Текст и шрифт",2,"TXT-05","Требуется сверка перевода","Сверьте текст и шрифты в разделе «Статус». Если есть проверенная копия, используйте «Исправить». Голос от текста не зависит.","care","Состояние игры");
    }
    static void Live(GarageFacts f,GarageReport r,string heard) {
        const string name="Радио в заезде";
        if(heard=="ru")r.Add(name,0,"AIR-OK","Вы слышите русский","Вы подтвердили русский ответ инженера. Это результат прослушивания, а не автоматической проверки всех реплик.","","");
        else if(heard=="en"){
            GarageRow issue=f.LiveCandidate!=""?r.Rows[1]:null;
            for(int i=0;issue==null&&i<4;i++)if(r.Rows[i].Level>=2&&r.Rows[i].Code!="AUD-08"){issue=r.Rows[i];break;}
            if(issue!=null)r.Add(name,2,"AIR-01","Вы слышите английский","Сначала проверьте "+issue.Code+": "+issue.Caption+". "+issue.Advice,"","");
            else r.Add(name,2,"AIR-01","Вы слышите английский",!f.SameRunning?
                "Оставьте игру открытой и проверьте всё ещё раз для сверки пути. Проверьте English для радио. Если проблема в одной команде, запишите её в отчёт.":
                "Проверьте язык радио в игре и перезапустите её. Если английской осталась одна команда, укажите её, режим и трассу в отчёте.","","");
        }else if(heard=="silent")
            r.Add(name,2,"AIR-02","Вы не слышите радио","Проверьте громкость радио, устройство вывода и частоту сообщений инженера в игре. В гонке выберите команду из меню E.","","");
        else r.Add(name,1,"AIR-00","Требуется прослушивание","В гонке откройте меню E и выберите «Гонщик впереди» или «Гонщик позади». Как ответил инженер?","","");
    }
}
