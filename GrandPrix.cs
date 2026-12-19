using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Download cache is separate from both the self-extracting application and game.
// Local evidence is not a permission to install: Updates.Check/Apply always run
// the original target, version, manifest, SHA-256 and LNG key checks.
internal sealed class TextStore
{
    readonly string root;
    readonly Func<string,int,byte[]> fetch;
    readonly Func<string,Resumable.Request> transport;
    readonly Action<string,long,long> tick;
    readonly bool localOnly;
    TextUpdate selected;
    byte[] selectedMetadata;
    string activeIndex;
    internal bool FromDisk {get;private set;}
    internal TextStore(bool offline,Action<string,long,long> report)
        :this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                           "Karsvein","F1RU","text-v1"),offline,Updates.Download,
              delegate(string url){return Resumable.Http(url,delegate(Uri u){
                  return u.AbsoluteUri==url&&url.StartsWith(TextUpdate.Channel,StringComparison.Ordinal);
              });},report){}
    internal TextStore(string directory,bool offline,Func<string,int,byte[]> metadata,
                       Func<string,Resumable.Request> resources,Action<string,long,long> report) {
        if(!Path.IsPathRooted(directory))throw new IOException("Папка кэша перевода не найдена.");
        root=directory;localOnly=offline;fetch=metadata;transport=resources;tick=report;
    }
    static byte[] LocalBytes(string path,int max)
    {
        Resumable.Local(path);
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            if(f.Length>max||f.Length==0)throw new InvalidDataException("Размер файла кэша вне допустимого диапазона.");
            using(var r=new BinaryReader(f))return r.ReadBytes((int)f.Length);
        }
    }
    internal string ObjectPath(TextUpdate item) {
        if(!System.Text.RegularExpressions.Regex.IsMatch(item.Hash??"",@"\A[a-f0-9]{64}\z"))
            throw new InvalidDataException("Ошибка адресации кэша перевода.");
        return Path.Combine(root,item.Hash+".lng");
    }
    string Index {get{return Path.Combine(root,"stable.json");}}
    string Ready {get{return Path.Combine(root,"complete.json");}}
    TextUpdate Lookup(string home,string game,bool offline)
    {
        byte[] json=null;
        activeIndex=offline&&!File.Exists(Index)?Ready:Index;
        var item=Updates.Check(home,delegate(string url,int max){
            if(url!=TextUpdate.Channel+"stable.json")throw new InvalidDataException("Ожидалось описание перевода.");
            if(offline&&!File.Exists(activeIndex))
                throw new IOException("Нет сохранённого описания обновления. Встроенный перевод доступен без сети.");
            json=offline?LocalBytes(activeIndex,max):fetch(url,max);
            if(json==null||json.Length==0||json.Length>max)throw new InvalidDataException("Нет описания перевода.");
            return json;
        },game);
        if(!offline){
            Resumable.Publish(Index,json);
            if(AvailableLocally(item))Resumable.Publish(Ready,json);
        }else if(activeIndex!=Ready&&File.Exists(Ready)&&item.Available&&!AvailableLocally(item)&&
                 Updates.Hash(Path.Combine(home,"payload","language.lng"))!=item.Hash){
            // A newer offer may still be a partial download. Never orphan
            // the last fully received update or roll back an installed one.
            byte[] complete=LocalBytes(Ready,65536);
            var prior=Updates.Check(home,delegate(string url,int max){return complete;},game);
            if(prior.Available&&new Version(prior.Version)<new Version(item.Version)&&AvailableLocally(prior)){
                item=prior;json=complete;activeIndex=Ready;
            }
        }
        selectedMetadata=json;FromDisk=offline;selected=item;
        return item;
    }
    internal TextUpdate Check(string home,string game)
    {
        try {return Lookup(home,game,localOnly);}
        catch(WebException) {
            if(localOnly||(!File.Exists(Index)&&!File.Exists(Ready)))throw;
            return Lookup(home,game,true);
        }
    }
    internal bool AvailableLocally(TextUpdate item) {
        string file=ObjectPath(item);
        return Resumable.Valid(file,item.Bytes,item.Hash,CancellationToken.None);
    }
    internal byte[] Fetch(string url,int max)
    {
        if(selected==null)throw new InvalidOperationException("Сначала проверьте версию перевода.");
        if(url==TextUpdate.Channel+"stable.json")
        {
            if(FromDisk)return LocalBytes(activeIndex,max);
            try {return fetch(url,max);}
            catch(WebException) {
                if(!AvailableLocally(selected))throw;
                FromDisk=true;return LocalBytes(activeIndex,max);
            }
        }
        if(url!=selected.Url||selected.Bytes>max)throw new InvalidDataException("Ссылка пакета изменилась.");
        string file=ObjectPath(selected);
        if(FromDisk&&!AvailableLocally(selected))
            throw new IOException("Перевод ещё не скачан полностью. Подключитесь к сети и нажмите «Проверить».");
        Resumable.Ensure(file,selected.Bytes,selected.Hash,
            delegate(long start,CancellationToken ct) {
                if(FromDisk)throw new IOException("Автономный режим. Загрузка не начата.");
                return transport(url)(start,ct);
            },delegate(string stage,long bytes){if(tick!=null)tick(stage,bytes,selected.Bytes);},
            CancellationToken.None);
        if(!FromDisk)Resumable.Publish(Ready,selectedMetadata);
        return LocalBytes(file,max);
    }
}

// Poll only version-bearing files. Two successive identical observations are
// required; the slow SHA-256 comparison is never performed on the UI thread.
internal sealed class GameWatch
{
    string folder,last,tentative;
    internal bool Observe(string directory,string stamp)
    {
        if(String.IsNullOrEmpty(stamp)){tentative=null;return false;}
        if(!String.Equals(folder,directory,StringComparison.OrdinalIgnoreCase)||last==null) {
            folder=directory;last=stamp;tentative=null;return false;
        }
        if(stamp==last){tentative=null;return false;}
        if(stamp!=tentative){tentative=stamp;return false;}
        last=stamp;tentative=null;return true;
    }
    internal static string Read(string game)
    {
        if(String.IsNullOrWhiteSpace(game)||!Path.IsPathRooted(game))return null;
        string root=Path.GetFullPath(game);
        var file=new FileInfo(Path.Combine(root,"F1_25.exe"));
        if(!file.Exists)return null;
        var stamp=new StringBuilder();
        stamp.Append(file.Length).Append(':').Append(file.LastWriteTimeUtc.Ticks);
        var common=new DirectoryInfo(root).Parent;
        if(common!=null&&common.Parent!=null&&String.Equals(common.Name,"common",StringComparison.OrdinalIgnoreCase))
        {
            var manifest=new FileInfo(Path.Combine(common.Parent.FullName,"appmanifest_3059520.acf"));
            if(manifest.Exists&&manifest.Length<=262144&&(manifest.Attributes&FileAttributes.ReparsePoint)==0)
            {
                string body=File.ReadAllText(manifest.FullName);
                var id=System.Text.RegularExpressions.Regex.Match(body,@"(?i)""buildid""\s*""(\d{1,20})""");
                if(id.Success)stamp.Append(':').Append(id.Groups[1].Value);
            }
        }
        return stamp.ToString();
    }
}

sealed partial class Launcher
{
    readonly GameWatch updatesWatch=new GameWatch();
    readonly System.Windows.Forms.Timer observation=new System.Windows.Forms.Timer{Interval=5500};
    bool readingVersion,waitingForCheck;
    TextStore textStore;
    SignalStrip failedStrip,doneStrip,jobProgress;
    void MotionState(string id)
    {
        bool freeze=ink!=null&&ink.MotionPaused;
        if(doneStrip!=null)doneStrip.Pause=freeze;
        if(failedStrip!=null)failedStrip.Pause=freeze;
        if(jobProgress!=null){
            jobProgress.Pause=freeze;
            if(id!="progress"){jobProgress.Kind="check";jobProgress.Fraction=0;}
        }
    }
    Button cachedText,packageFonts,packageEngineer,profileButton,indexButton,matchGame;
    bool reviewAfterPrepare;
    void PrepareUpdates()
    {
        if(testing||busy||PendingUpdate)return;
        ShowPage("install");
        if(path.Text.Trim().Length==0){ShowPage("settings");return;}
        // Reuse the ordinary compatibility gate, not the presence of an EXE
        // or the inventory snapshot. Checking a package is not installing it.
        reviewAfterPrepare=true;
        try { Run("prepare"); }
        finally { if(!busy)reviewAfterPrepare=false; }
    }
    Label resourceStatus;
    void CheckResources()
    {
        if(busy||testing)return;
        string summary="";
        StartJob("Проверяем подпись пакетов…",delegate{
            string note=PackFeed.Check(LaunchContext.Directory(home));
            summary=PackFeed.Load().Summary;
            return note;
        },delegate{
            resourceStatus.Text=summary;
            contactTips.SetToolTip(resourceStatus,lastLog);
            careGame="";
        });
    }
    string waitGame="";
    void InitWatch()
    {
        if(testing)return;
        observation.Tick+=delegate{ObserveVersion();};
        Disposed+=delegate{observation.Stop();observation.Dispose();};
        Shown+=delegate{observation.Start();ObserveVersion();};
        Activated+=delegate{if(Visible&&observation.Enabled)ObserveVersion();};
    }
    async void ObserveVersion()
    {
        if(testing||IsDisposed||Disposing||readingVersion||!IsHandleCreated||folderAmbiguous)return;
        string game=path.Text.Trim();
        if(game.Length==0)return;
        if(waitGame!=game){waitingForCheck=false;waitGame=game;}
        readingVersion=true;
        try{
            string version=await Task.Run(()=>GameWatch.Read(game));
            if(IsDisposed||Disposing||!IsHandleCreated||path.Text.Trim()!=game)return;
            if(updatesWatch.Observe(game,version))waitingForCheck=true;
            if(!waitingForCheck||busy||PendingUpdate)return;
            // Do not let a stale preparation survive a change of game build.
            if(currentPage=="confirm"){
                InvalidatePreparation();
                ShowPage("install");
            }
            if(overlayOpen||(ink!=null&&!ink.CanRefreshVersion))return;
            waitingForCheck=false;
            InvalidatePreparation();
            SetStatus("Версия игры изменилась","Сравниваем файлы этой установки.",accent);
            ScanCare(true,false);
            if(autoProfiles.Checked&&!onlineBusy)CheckProfiles();
        }
        catch(Exception ex){if(!IsDisposed&&!Disposing)RecordUiFailure("game.version.watch",ex);}
        finally {readingVersion=false;}
    }
    sealed partial class InkHome {
        internal bool MotionPaused {get{return paused;}}
        SupportDiagnostics.CareSnapshot dismissedVersion;
        void DismissVersion(){dismissedVersion=app.careSnapshot;Invalidate();}
        void DrawVersionNotice(Graphics g)
        {
            var data=app.careSnapshot;
            if(!CurrentScan||data==null||data==dismissedVersion||!data.VersionChanged||app.busy||InkProgress<1)return;
            bool ready=data.Matches&&data.Unknown==0&&!app.careFailed;
            string label="Изменилась сборка F1 25";
            string detail=app.careFailed||data.Unknown!=0?"Проверены не все файлы. Открыть статус":
                ready?"Перевод на месте. Повторная установка не нужна":
                data.TranslationReset?"Нужно заново установить перевод. Открыть статус":
                "Сравните файлы перед установкой перевода";
            var highlight=ready?Color.FromArgb(54,210,166):Color.FromArgb(255,195,51);
            Round(g,Color.FromArgb(54,0,0,0),475,84,456,79,10);
            Round(g,hot=="notice"?Active:Bar,473,80,456,79,10);
            Fill(g,highlight,473,94,4,51);
            Label(g,label,Fg,494,89,327,29,17,true);
            Label(g,detail,Faint,494,118,375,29,13.25f,false);
            Line(g,highlight,1.8f,866,98,873,105,866,112);
            Hit("notice",label+". "+detail,473,80,411,79);
            if(hot=="notice.close")Round(g,Active,890,88,32,32,6);
            Line(g,Faint,1.5f,900,99,911,110);
            Line(g,Faint,1.5f,900,110,911,99);
            Hit("notice.close","Убрать уведомление о смене версии",885,80,44,46);
        }
        readonly System.Windows.Forms.Timer inkSweep=new System.Windows.Forms.Timer{Interval=21};
        readonly System.Diagnostics.Stopwatch brushTime=new System.Diagnostics.Stopwatch();
        internal double InkFrame=-1;
        internal void FirstLook()
        {
            if(app.testing)return;
            if(paused){FirstCheck();return;}
            brushTime.Restart();
            inkSweep.Tick+=RevealTick;inkSweep.Start();Invalidate();
        }
        double InkProgress {get{
            if(app.testing&&InkFrame>=0)return InkFrame;
            return !paused&&brushTime.IsRunning?Math.Min(1,brushTime.Elapsed.TotalSeconds/1.06):1;
        }}
        void RevealTick(object sender,EventArgs e)
        {
            if(InkProgress<1&&Visible&&tab==0&&!BoardVisible&&!PitOpen&&!app.overlayOpen&&!hidden)
            {Invalidate();return;}
            inkSweep.Stop();brushTime.Reset();Invalidate();
            FirstCheck();
        }
        void FirstCheck()
        {
            if(IsDisposed||app.IsDisposed||app.Disposing||app.testing||app.busy||app.overlayOpen||
               !CanRefreshVersion||app.prepared||app.folderAmbiguous||app.path.Text.Trim().Length==0)return;
            if(!app.PendingUpdate)app.ScanCare(true,false);
        }
        internal bool CanRefreshVersion {get{return tab==0&&!GarageOpen&&!BoardVisible&&!PitOpen&&!Locked&&!hidden;}}
    }
    void SelectComponent(string name)
    {
        if(busy||testing)return;
        ShowPage("install");
        if(name=="profiles"){ShowPage("care");if(!onlineBusy)CheckProfiles();return;}
        if(path.Text.Trim().Length==0){ShowPage("settings");return;}
        if(name=="fonts")ChooseCareFonts();
        else if(ink!=null)ink.PickTab(1);
        else ShowPage("voice");
    }
    void UpdateComponents(bool pending)
    {
        if(cachedText==null)return;
        cachedText.Enabled=!busy&&!pending&&CanUpdateText;
        packageFonts.Enabled=!busy&&!pending;
        profileButton.Enabled=!busy&&!onlineBusy;
        packageEngineer.Enabled=!busy;
        indexButton.Enabled=!busy&&!pending;
    }
    void TextPhase(string stage,long count,long total)
    {
        if(IsDisposed||!IsHandleCreated||total<=0)return;
        try{BeginInvoke((Action)delegate{
            if(!busy||IsDisposed||Disposing)return;
            string title=stage=="cache"?"Проверяем кэш перевода":stage=="verify"?"Проверяем перевод":
                stage=="retry"?"Повторное подключение…":stage=="resume"?"Докачиваем перевод":"Загружаем перевод";
            operationTitle.Text=title;
            jobProgress.Kind=stage=="verify"||stage=="cache"?"check":"download";
            jobProgress.Fraction=count/(double)total;
            jobProgress.Invalidate();
        });}catch(InvalidOperationException){}
    }
    void ReviewText(bool offline)
    {
        if(!CanUpdateText||testing||busy)return;
        string game=path.Text.Trim();candidate=null;RefreshControls();
        textStore=new TextStore(offline,TextPhase);
        StartJob(offline?"Проверяем кэш…":"Проверяем GitHub…",delegate{
            TextUpdate next=textStore.Check(home,game);
            bool cached=textStore.AvailableLocally(next)||Updates.Hash(Path.Combine(home,"payload","language.lng"))==next.Hash;
            if(textStore.FromDisk&&next.Available&&!cached)
                throw new IOException("Архив текста не докачан. Подключитесь к сети для продолжения.");
            candidate=next;
            string prefix=textStore.FromDisk?"Локальный кэш. ":"";
            if(!next.Available)return prefix+"У вас актуальный перевод "+next.Version+".";
            return prefix+"Перевод "+next.Version+" · "+RadioInk.MB(next.Bytes)+(cached?" · уже на диске.":" · загрузим только текст.")+"\n"+next.Notes;
        },delegate{
            if(!CanUpdateText){candidate=null;RefreshTranslation();return;}
            updateMessage.Text=lastLog;
            installUpdate.Checked=File.Exists(Path.Combine(path.Text.Trim(),"localisation","2025_russian","language_jap.lng"));
        });
    }
}
