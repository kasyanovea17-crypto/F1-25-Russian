using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// "Готово" commits path, language and names together. Files retain their legacy
// encoding so other views and earlier launchers can read the same preferences.
// UI sound and motion are immediate controls, deliberately outside this group.
internal static class GaragePreferences {
    sealed class Item {
        internal readonly string FileName,Stage,Backup,Value;
        readonly Encoding encoding;
        internal bool Staged,Changed,Existed;
        internal Item(string path,string value,Encoding format,string id){
            FileName=path;Value=value;encoding=format;
            Stage=path+"."+id+".new";Backup=path+"."+id+".previous";
        }
        bool Matches(){
            var f=new FileInfo(FileName);
            return f.Exists&&f.Length<32768&&(f.Attributes&FileAttributes.ReparsePoint)==0&&
                File.ReadAllText(FileName,encoding)==Value;
        }
        internal void Prepare(){
            if(Value==null)return;
            Existed=File.Exists(FileName);
            if(Existed){
                var f=new FileInfo(FileName);
                if(f.Length>=32768||(f.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Ожидался обычный файл настроек.");
                if(Matches())return;
            }
            using(var fs=new FileStream(Stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                Staged=true;
                using(var w=new StreamWriter(fs,encoding)){w.Write(Value);w.Flush();fs.Flush(true);}
            }
        }
        internal void Publish(){
            if(!Staged)return;
            if(Existed)File.Replace(Stage,FileName,Backup);
            else File.Move(Stage,FileName);
            Staged=false;Changed=true;
        }
        internal void Undo(){
            if(!Changed)return;
            if(!Matches())throw new IOException("Настройки изменены извне. Предыдущая копия сохранена.");
            if(Existed)File.Replace(Backup,FileName,null);
            else {File.Move(FileName,Stage);Staged=true;}
        }
        internal void Cleanup(bool success){
            try{
                if(Staged)File.Delete(Stage);
                if(success&&Existed&&Changed)File.Delete(Backup);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    internal static void Save(string directory,string folder,string language,string names){
        if(String.IsNullOrWhiteSpace(folder)||folder.Length>4096||
           (language!=null&&language!="english"&&language!="japanese")||
           (names!=null&&!TranslationVariants.Valid(names)))throw new ArgumentException("Неверные настройки профиля.");
        Directory.CreateDirectory(directory);
        string id=Guid.NewGuid().ToString("N");
        var items=new[]{
            new Item(Path.Combine(directory,"voice-language.txt"),language,Encoding.UTF8,id),
            new Item(Path.Combine(directory,"text-variant.txt"),names,new UTF8Encoding(false),id),
            new Item(Path.Combine(directory,"game-folder.txt"),folder,Encoding.UTF8,id)
        };
        bool success=false;
        try{
            foreach(var item in items)item.Prepare();
            foreach(var item in items)item.Publish();
            success=true;
        }catch(Exception write){
            var errors=new List<Exception>{write};
            for(int i=items.Length-1;i>=0;i--)try{items[i].Undo();}catch(Exception undo){errors.Add(undo);}
            if(errors.Count>1)throw new AggregateException("Восстановлены не все настройки. Проверьте журнал.",errors);
            throw;
        }finally{foreach(var item in items)item.Cleanup(success);}
    }
}

sealed partial class Launcher {
    bool RouteGarage(string page) {
        if(ink==null||ink.IsDisposed)return false;
        if(page=="install"&&ink.GarageOpen&&!overlayOpen){
            ink.GarageBack();return true;
        }
        if(page!="settings"&&page!="voice")return false;
        if(busy||!ink.CanShowBoard())return true;
        foreach(var item in pages)if(item.Key!="install")item.Value.Visible=false;
        overlayOpen=false;shade.Visible=false;returnFocus=null;
        ink.OpenGarage(page);
        RefreshControls();return true;
    }

    string LanguageClient(bool forEngineer) {
        if(testing)return "";
        try {
            bool running=false;
            foreach(string exe in new[]{"F1_25","F1_25_dx12"})
                foreach(Process item in Process.GetProcessesByName(exe))using(item)running=true;
            if(running)return "Сначала закройте игру. Затем откройте свойства в клиенте.";
            if(ClientName!="Steam"){ShowPage("help");return "";}
            using(Process.Start(new ProcessStartInfo("steam://gameproperties/3059520"){UseShellExecute=true})){}
            return "В Steam: «Общие» → «Язык» → "+GarageChecks.Language(forEngineer?"english":SelectedVoice)+".";
        }catch(Exception ex){RecordUiFailure("garage.client",ex);ShowPage("help");return "";}
    }

    sealed partial class InkHome {
        string garagePage="",garageBase="",garageHint="",heard="";
        readonly List<string> trail=new List<string>();
        Bitmap garageHero;
        bool checking;
        CancellationTokenSource scanCancel;
        int scanEpoch,scanPercent,diagnosticRow;
        GarageFacts facts;
        GarageReport results;
        TextBox draftPath;
        Font pathFont;
        int draftNames,draftVoice;
        bool pathInvalid;
        internal bool GarageOpen {get{return garagePage.Length>0;}}
        void ResetTargets() {
            hidden=keyboard=false;hot=key=press="";
            hits.Clear();tip.SetToolTip(this,null);Cursor=Cursors.Default;
        }

        internal void OpenGarage(string page) {
            if(app.busy||PitOpen||Locked||app.overlayOpen)return;
            if(page==garagePage){
                if(page=="clinic"&&!checking)CheckAll();
                return;
            }
            StartCut();
            if(!GarageOpen){
                garageBase=boardPage!=""?boardPage:tab==1?"radio":"home";
                trail.Clear();
            }else{
                int i=trail.IndexOf(page);
                if(i>=0)trail.RemoveRange(i,trail.Count-i);
                else trail.Add(garagePage);
            }
            if(radio!=null)radio.Visible=false;
            if(BoardVisible)DismissBoard(false);
            CancelScan();DropEditor();ResetTargets();
            garagePage=page;app.currentPage=page;
            garageHint="";pathInvalid=false;
            tab=page=="voice"?1:page=="clinic"?2:0;
            AccessibleDescription=page=="settings"?"Параметры игры":page=="voice"?"Язык и команды":"Диагностика";
            Focus();
            if(page=="settings")CreateEditor();
            else if(page=="voice")RefreshLanguage();
            else if(page=="clinic")CheckAll();
            if(curtain!=null&&curtain.Visible)curtain.BringToFront();
            PlayIfVisible();Invalidate();
        }
        void CloseGarage() {
            if(!GarageOpen)return;
            CancelScan();DropEditor();
            trail.Clear();garagePage=garageHint="";app.currentPage="install";
            facts=null;results=null;heard="";
            ResetTargets();tab=0;Focus();PlayIfVisible();Invalidate();
        }
        internal void GarageBack() {
            if(!GarageOpen)return;
            if(trail.Count>0){OpenGarage(trail[trail.Count-1]);return;}
            string destination=garageBase;
            if(destination=="menu"||destination=="about"||destination=="care")ShowBoard(destination);
            else PickTab(destination=="radio"?1:0);
        }
        void RefreshLanguage() {
            facts=new GarageFacts{Desired=app.SelectedVoice};
            if(app.testing)return;
            try{GarageChecks.Client(app.path.Text.Trim(),facts);}
            catch(Exception ex){app.RecordUiFailure("garage.language",ex);facts.ManifestError=true;}
        }
        void CreateEditor() {
            draftNames=app.translation.SelectedIndex;draftVoice=app.voice.SelectedIndex;
            draftPath=new TextBox{AccessibleName="Папка F1 25",BorderStyle=BorderStyle.None,
                MaxLength=1024,Text=app.path.Text,WordWrap=false,TabStop=false,
                ShortcutsEnabled=true,ForeColor=Fg,BackColor=Active};
            draftPath.TextChanged+=delegate{pathInvalid=false;garageHint="";Invalidate();};
            draftPath.GotFocus+=delegate{keyboard=false;key="garage.path";Invalidate();};
            draftPath.LostFocus+=delegate{Invalidate();};
            Controls.Add(draftPath);ArrangeEditor();
            if(app.folderAmbiguous)garageHint="Найдено несколько установок. Сверьте путь с клиентом.";
            else if(String.IsNullOrWhiteSpace(draftPath.Text))garageHint="Укажите папку с F1_25.exe и game.dat.";
        }
        void ArrangeEditor() {
            if(draftPath==null||Factor<.1f)return;
            float size=14.5f*Factor;
            if(pathFont==null||Math.Abs(pathFont.Size-size)>.01){
                var old=pathFont;
                pathFont=new Font("Segoe UI",size,FontStyle.Regular,GraphicsUnit.Pixel);
                draftPath.Font=pathFont;
                if(old!=null)old.Dispose();
            }
            var bounds=Viewport(65,250,750,42);
            int h=draftPath.PreferredHeight;
            draftPath.SetBounds(bounds.X,bounds.Y+(bounds.Height-h)/2,bounds.Width,h);
        }
        void DropEditor() {
            if(draftPath==null)return;
            var old=draftPath;draftPath=null;
            Controls.Remove(old);old.Dispose();
            if(pathFont!=null){pathFont.Dispose();pathFont=null;}
        }
        void PickFolder() {
            if(app.testing||draftPath==null)return;
            using(var d=new FolderBrowserDialog{ShowNewFolderButton=false,Description="Папка F1 25 с F1_25.exe и game.dat"}){
                if(Directory.Exists(draftPath.Text))d.SelectedPath=draftPath.Text;
                if(d.ShowDialog(app)==DialogResult.OK)draftPath.Text=d.SelectedPath;
            }
        }
        void OfferFolder(bool fromGame) {
            if(garagePage!="clinic"||checking||facts==null)return;
            string folder=fromGame?facts.LiveCandidate:facts.SteamCandidate;
            OpenGarage("settings");
            if(garagePage!="settings"||draftPath==null)return;
            if(String.IsNullOrWhiteSpace(folder)||!GameLocation.IsGameDirectory(folder)){
                garageHint="Предложенная папка уже недоступна. Выберите папку F1 25 вручную.";
                pathInvalid=true;
            }else{
                draftPath.Text=folder;
                garageHint=(fromGame?"Папка запущенной игры. ":"Папка из Steam. ")+"Сверьте путь и нажмите «Готово» или «Отмена».";
            }
            Invalidate();
        }
        bool StoreSettings() {
            if(draftPath==null)return false;
            string directory="";
            try{
                directory=GameTextProfiles.CanonicalPath(draftPath.Text);
                if(!GameLocation.IsGameDirectory(directory))throw new IOException("Нет установочных файлов.");
            }catch(Exception ex){
                garageHint="Выберите папку с F1_25.exe и game.dat. Проверьте доступ к обоим файлам.";
                pathInvalid=true;draftPath.Focus();draftPath.SelectAll();app.RecordUiFailure("garage.path",ex);
                Invalidate();return false;
            }
            try {
                if(!app.testing){
                    string language=draftVoice==1?"japanese":"english";
                    string variant=draftNames==1?TranslationVariants.OriginalNames:TranslationVariants.Russian;
                    GaragePreferences.Save(Path.GetDirectoryName(app.folderPreferencePath),directory,
                        draftVoice!=app.voice.SelectedIndex?language:null,
                        app.translation.Enabled&&draftNames!=app.translation.SelectedIndex?variant:null);
                }
            }catch(Exception ex){
                app.RecordUiFailure("garage.save",ex);
                garageHint=ex is AggregateException?"Настройки восстановлены не полностью. Откройте журнал.":
                    "Не удалось сохранить настройки. Проверьте доступ к папке профиля.";
                pathInvalid=true;Invalidate();return false;
            }
            app.savingGarage=true;
            try{
                app.folderAmbiguous=false;
                if(!String.Equals(directory,app.path.Text,StringComparison.OrdinalIgnoreCase))app.path.Text=directory;
                if(app.translation.Enabled)app.translation.SelectedIndex=draftNames;
                app.voice.SelectedIndex=draftVoice;
                app.settingsPathError.Visible=false;
            } finally {app.savingGarage=false;}
            return true;
        }
        void SetLanguage(int n) {
            if(app.voice.SelectedIndex!=n){
                try{
                    if(!app.testing)SaveVoice(app.voicePreferencePath,n==1?"japanese":"english");
                    app.savingGarage=true;app.voice.SelectedIndex=n;
                }catch(Exception ex){
                    app.RecordUiFailure("garage.voice",ex);garageHint="Выбор не сохранён. Проверьте журнал.";return;
                }finally{app.savingGarage=false;}
            }
            garageHint="";RefreshLanguage();
        }
        void CancelScan() {
            scanEpoch++;
            var cancel=scanCancel;scanCancel=null;
            if(cancel!=null)cancel.Cancel();
            checking=false;
        }
        // Only the matching generation can publish a result, even if the player
        // changes folders or starts another scan before a file hash completes.
        async void CheckAll() {
            string game=app.path.Text.Trim(),home=app.home;
            await RunScan(app.testing?null:(Func<string>)SupportDiagnostics.CareDirectory,
                delegate{return GameLocation.Find(game,LaunchContext.Directory(home)).Ambiguous;});
        }
        async Task RunScan(Func<string> inventory,Func<bool> discover) {
            CancelScan();
            var cancel=new CancellationTokenSource();scanCancel=cancel;
            CancellationToken token=cancel.Token;
            string game=app.path.Text.Trim(),desired=app.SelectedVoice,home=app.home;
            bool pending=app.PendingUpdate;
            int generation=scanEpoch;
            checking=true;scanPercent=0;heard="";results=null;facts=null;garageHint="";
            ResetTargets();Invalidate();
            try {
                if(inventory==null&&app.testing){
                    ShowFindings(new GarageFacts{Desired=desired});return;
                }
                IProgress<int> progress=new Progress<int>(delegate(int n){
                    if(generation==scanEpoch&&!IsDisposed&&checking){
                        scanPercent=Math.Min(n,100);Invalidate();
                    }
                });
                var record=await Task.Run(delegate{
                    return GarageChecks.Collect(home,game,desired,pending,inventory(),discover,token,progress.Report);
                },token);
                if(generation!=scanEpoch||IsDisposed||Disposing||app.IsDisposed||app.Disposing||garagePage!="clinic")return;
                if(desired!=app.SelectedVoice||!String.Equals(game,app.path.Text.Trim(),StringComparison.OrdinalIgnoreCase)){
                    CheckAll();return;
                }
                if(record.Valid&&!record.ScanChanged&&record.ScanProblem==""){
                    app.careGame=game;app.careSnapshot=record.Text;
                    app.careSummary.Text=SupportDiagnostics.Redact(record.Inventory);
                    app.careFailed=record.Text==null;
                }
                if(record.ScanChanged||record.Text==null||record.Text.Changed>0||record.Text.VersionChanged)app.InvalidatePreparation();
                ShowFindings(record);
                if(!app.overlayOpen&&Visible&&app.WindowState!=FormWindowState.Minimized)Sound(results.Problems>0?0:2);
            }catch(OperationCanceledException){}
             catch(Exception ex){
                if(generation!=scanEpoch||IsDisposed||Disposing||app.IsDisposed||app.Disposing)return;
                app.RecordUiFailure("garage.check",ex);
                ShowFindings(new GarageFacts{ScanProblem="read",Details=ex.GetType().Name+" 0x"+ex.HResult.ToString("X8")});
            }finally{
                if(generation==scanEpoch){checking=false;scanCancel=null;}
                cancel.Dispose();
            }
        }
        void ShowFindings(GarageFacts data) {
            facts=data;checking=false;scanPercent=100;
            results=GarageChecks.Evaluate(data,heard);diagnosticRow=results.Focus;
            app.lastLog=app.logBox.Text=results.Log(data);
            AccessibleDescription=results.Caption+". "+results.Rows[diagnosticRow].Caption;
            ResetTargets();Invalidate();
        }
        void SelectFinding(int index) {
            if(results==null||index<0||index>=results.Rows.Count)return;
            diagnosticRow=index;garageHint="";
            var row=results.Rows[index];
            AccessibleDescription=row.Name+": "+row.Caption+". "+row.Advice;
            ResetTargets();Invalidate();
        }
        void ListeningTest(string value) {
            if(facts==null||results==null||diagnosticRow!=5||results.Rows[5].Code=="—")return;
            heard=value;
            results=GarageChecks.Evaluate(facts,heard);app.lastLog=app.logBox.Text=results.Log(facts);
            if(!app.testing){
                string id=SupportDiagnostics.Begin("garage","listening",app.path.Text.Trim());
                SupportDiagnostics.End(id,0,"Результат со слов игрока: "+results.Rows[5].Code,null);
            }
            SelectFinding(5);
        }
        void GarageCommand(string action) {
            if(!GarageOpen||app.busy||app.overlayOpen)return;
            switch(action){
                case "back":GarageBack();break;
                case "home":PickTab(0);break;
                case "path":if(draftPath!=null)draftPath.Focus();break;
                case "folder":PickFolder();break;
                case "save":if(StoreSettings())GarageBack();break;
                case "offer-live":case "offer-steam":OfferFolder(action=="offer-live");break;
                case "settings":case "voice":case "clinic":OpenGarage(action);break;
                case "ru":case "orig":if(app.translation.Enabled)draftNames=action=="ru"?0:1;break;
                case "english":case "japanese":
                    int choice=action=="english"?0:1;
                    if(draftPath!=null)draftVoice=choice;else SetLanguage(choice);
                    break;
                case "radio":PickTab(1);break;
                case "care":PickTab(2);break;
                case "client":garageHint=app.LanguageClient(garagePage=="clinic");break;
                case "refresh":RefreshLanguage();garageHint="";break;
                case "commands":if(!app.testing)app.ShowVoiceChild(false);break;
                case "max":app.InkMaxVoice();break;
                case "sound":SetVolume(!soundOn);break;
                case "motion":SetAnimation(paused);break;
                case "log":case "updates":app.ShowPage(action);break;
                case "first":SelectFinding(0);break;
                case "again":if(!checking)CheckAll();break;
                case "answer-ru":case "answer-en":case "answer-silent":ListeningTest(action.Substring(7));break;
                case "fix":
                    if(results!=null){
                        string step=results.Rows[diagnosticRow].Action;
                        if(step!=""&&step!="fix")GarageCommand(step);
                    }
                    break;
                default:
                    if(action.StartsWith("row",StringComparison.Ordinal)){
                        int i;if(Int32.TryParse(action.Substring(3),out i))SelectFinding(i);
                    }
                    break;
            }
            Invalidate();
        }
        bool GarageKey(Keys k) {
            if(k==Keys.Escape){GarageBack();return true;}
            if(draftPath!=null&&draftPath.Focused&&k!=Keys.Tab&&k!=(Keys.Tab|Keys.Shift)){
                if(k==Keys.Enter){GarageCommand("save");return true;}
                return false;
            }
            if(k==Keys.Enter||k==Keys.Space){
                if(keyboard&&hits.Exists(delegate(Target t){return t.Id==key;}))Activate(key);
                return true;
            }
            if(garagePage=="clinic"&&results!=null&&(k==Keys.Up||k==Keys.Down)){
                SelectFinding((diagnosticRow+(k==Keys.Down?1:results.Rows.Count-1))%results.Rows.Count);return true;
            }
            if(k==Keys.Tab||k==(Keys.Tab|Keys.Shift)){
                if(hits.Count==0)return true;
                int pos=hits.FindIndex(delegate(Target t){return t.Id==key;});
                int d=k==Keys.Tab?1:-1;
                if(pos<0&&d<0)pos=0;
                var target=hits[(pos+d+hits.Count)%hits.Count];
                if(target.Id=="garage.path"&&draftPath!=null){draftPath.Focus();return true;}
                Focus();key=target.Id;keyboard=true;AccessibleDescription=target.Name;Invalidate();return true;
            }
            return false;
        }
    }
    bool savingGarage;
}
