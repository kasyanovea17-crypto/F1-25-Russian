using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed class EngineerVoicePanel : UserControl
{
    private readonly string game;
    private readonly bool preview;
    private readonly RadioAction apply, refresh, restore, diagnostics, info, maxVoice, commands, decline, approve;
    private readonly RadioProgress content;
    private readonly RadioAction listen;
    private TeamRadio audition;
    private EngineerDownload.Usage usage=new EngineerDownload.Usage();
    private const string SampleTitle="Пилот Астон Мартин сейчас в боксах.";
    private void StopClip()
    {
        if(audition==null)return;
        audition.Dispose();audition=null;
        listen.Text="Слушать";listen.Glyph="listen";
        content.ListenAt(-1);
    }
    private void SoundError(Exception ex)
    {
        StopClip();
        if(!Visible||IsDisposed)return;
        string issue=SafeDetail(ex.Message);
        tips.Show(issue,listen,0,listen.Height+2,4800);
        AddEvent(issue);
    }
    private void Audition()
    {
        if(audition!=null)StopClip();
        else if(!busy&&!Asking&&!diagnosticsOpen&&!infoOpen)
        {
            try
            {
                audition=new TeamRadio();audition.Play();
                listen.Text="Стоп";listen.Glyph="stop";
                content.ListenAt(0);
            }
            catch(Exception ex){SoundError(ex);}
        }
        SyncMotion();
    }
    private async Task ReadCache(bool verify)
    {
        try {usage=await Task.Run(()=>EngineerDownload.CurrentUsage(state,verify));}
        catch(Exception ex) {
            usage=new EngineerDownload.Usage();
            AddEvent("Сведения о кэше недоступны: "+ex.GetType().Name);
        }
    }
    private string Footprint(EngineerBankStatus s)
    {
        if(s==null)return "Нет данных о размере файлов";
        return "В игре "+Megabytes(s.LiveBytes)+"   ·   Копии "+Megabytes(s.BackupBytes)+"   ·   Кэш "+Megabytes(usage.Total);
    }
    private long TransferTotal {get{return state!=null&&state.Offer!=null&&state.TransferSize>0?state.TransferSize:PackSize;}}
    private long PackSize {get{return state==null?EngineerBanks.PackBytes:state.PackSize;}}
    private RadioRate rate=new RadioRate(EngineerBanks.PackBytes);
    private readonly CheckBox offlineCopy=new CheckBox{Text="Оставить пакет в кэше для установки без интернета",Visible=false,
        BackColor=RadioInk.Surface,ForeColor=RadioInk.White,UseVisualStyleBackColor=false,TabIndex=10};
    private bool retainDownload;
    private readonly TextBox report;
    private readonly ToolTip tips=new ToolTip { InitialDelay=400,ReshowDelay=75 };
    private readonly Bitmap hero;
    private readonly System.Windows.Forms.Timer motion=new System.Windows.Forms.Timer {Interval=33};
    private readonly Stopwatch elapsed=Stopwatch.StartNew();
    private readonly StringBuilder events=new StringBuilder();
    private Font journalFont;
    private float zoom=1;
    private EngineerBankStatus state;
    private bool busy, diagnosticsOpen, infoOpen, loaded, observing;
    private bool demo, demoPlaying;
    private int sequence;
    private long received;
    private double demoStart, lastSample, lightsAt=-1;
    double heroTime=-1;
    internal Action<int> Feedback;
    internal void AnimateHero(double t) {
        heroTime=t;
        if(Visible&&!IsDisposed)Invalidate(RadioInk.Bounds(zoom,378,0,582,208));
    }
    internal void FreezeAnimations(bool pause) {
        content.PauseMotion=pause||!SystemInformation.IsMenuAnimationEnabled;
        if(content.PauseMotion){lightsAt=-1;content.Celebrate(-1);}
        SyncMotion();content.Invalidate();
    }
    private string lastReport="", lastStage="";
    private CancellationTokenSource transfer;
    private TaskCompletionSource<bool> decision;
    private Action confirmation;
    private string question, explanation;
    internal Action OpenMax {get;set;}
    internal Action OpenCommands {get;set;}
    internal Action OpenChecks {get;set;}
    internal void ConnectChecks(Action open) {
        OpenChecks=open;refresh.Text="Проверить всё";refresh.AccessibleName=refresh.Text;
        refresh.Glyph="";tips.SetToolTip(refresh,"Проверить игру, язык и аудиобанки");
    }
    internal Action<string> ReportReady {get;set;}
    internal bool OperationActive { get { return busy && !preview && !observing; } }
    internal bool Asking { get { return confirmation!=null; } }
    internal string DirectoryName { get { return game; } }

    public string LastReport { get { return lastReport; } }

    // The tab only inspects. Neither navigation nor pressing Enter on the
    // launcher's header authorizes a download or a write to the game.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if(loaded || IsDisposed)return;
        loaded=true;
        if(preview){ if(demo)StartDemo(.42); SyncMotion(); }
        else BeginInvoke((Action)delegate {
            if(!IsDisposed&&!Disposing&&!busy&&lastReport.Length==0)Run("status");
        });
    }

    internal void Recheck()
    {
        if(loaded&&!busy&&!preview&&!Asking)Run("status");
    }

    internal void FocusFirst()
    {
        if(Asking)decline.Focus();
        else if(diagnostics.CanSelect)diagnostics.Focus();
        else Focus();
    }

    public EngineerVoicePanel(string packageHome,string gamePath) : this(packageHome,gamePath,false) { }

    private EngineerVoicePanel(string packageHome,string gamePath,bool previewOnly)
    {
        if (!Path.IsPathRooted(packageHome) || !Path.IsPathRooted(gamePath))
            throw new ArgumentException("Укажите полные пути к лаунчеру и игре.");
        game=Path.GetFullPath(gamePath);
        preview=previewOnly;
        hero=RadioInk.Hero();
        AccessibleName="Голос инженера";
        AccessibleRole=AccessibleRole.Pane;
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        SetStyle(ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);
        BackColor=RadioInk.Surface;
        ForeColor=RadioInk.White;
        SetStyle(ControlStyles.ResizeRedraw,true);
        SuspendLayout();
        content=new RadioProgress();
        Controls.Add(content);
        Controls.Add(offlineCopy);
        report=new TextBox {
            BackColor=RadioInk.Surface,ForeColor=RadioInk.White,
            Multiline=true, ReadOnly=true, ScrollBars=ScrollBars.Vertical,
            WordWrap=true, BorderStyle=BorderStyle.None, Visible=false,
            AccessibleName="Журнал проверки аудиобанков", TabIndex=8
        };
        Controls.Add(report);
        apply=ButtonAt("Скачать и установить","download","primary",0);
        restore=ButtonAt("Вернуть английскую","","outline",1);
        refresh=ButtonAt("Проверить","","outline",2);
        diagnostics=ButtonAt("Журнал","journal","link",3);
        info=ButtonAt("Об озвучке","info","link",4);
        maxVoice=ButtonAt("Голос Макса","","outline",5);
        commands=ButtonAt("Язык и команды","","outline",6);
        listen=ButtonAt("Слушать","listen","outline",9);
        listen.AccessibleName="Прослушать фразу инженера";
        tips.SetToolTip(listen,"Пример из пакета · 2,43 с. "+SampleTitle);
        listen.Click+=delegate{Audition();};
        maxVoice.BackColor=commands.BackColor=listen.BackColor=RadioInk.Banner;
        decline=ButtonAt("Назад","","outline",7);
        approve=ButtonAt("Подтвердить","","primary",8);
        maxVoice.Click+=delegate {if(!busy&&!Asking&&OpenMax!=null)OpenMax();};
        commands.Click+=delegate {if(!busy&&!Asking&&OpenCommands!=null)OpenCommands();};
        diagnostics.Click+=delegate { ToggleDiagnostics(); };
        info.Click+=delegate { ToggleInfo(); };
        decline.Click+=delegate { Answer(false); };
        approve.Click+=delegate { Answer(true); };
        apply.Click+=delegate
        {
            if(transfer!=null){AskCancel();return;}
            if(demo){StartDemo(0);return;}
            if(preview || busy || Asking || !MayApply(state)) return;
            ShowInstallChoice();
        };
        restore.Click+=delegate { AskRemove(); };
        refresh.Click+=delegate { if(demo)StartDemo(0); else if(!busy&&!Asking&&OpenChecks!=null)OpenChecks();else Run("status"); };
        motion.Tick+=delegate
        {
            Form host=FindForm();
            if(IsDisposed || !Visible || host==null || host.WindowState==FormWindowState.Minimized)return;
            double now=elapsed.Elapsed.TotalSeconds;
            if(audition!=null)
            {
                try{
                    double pos=audition.Fraction();
                    if(pos>=1){StopClip();SyncMotion();}
                    else content.ListenAt(pos);
                }catch(Exception ex){SoundError(ex);SyncMotion();}
            }
            if(demoPlaying)DemoAt(now-demoStart);
            if(!content.Visible)return;
            if(!content.PauseMotion&&(content.Working||content.Failed))content.Animate(now);
            if(lightsAt>=0) {
                if(now-lightsAt>=1.62){lightsAt=-1;content.Celebrate(-1);SyncMotion();}
                else content.Celebrate(now-lightsAt);
            }
            if(!preview && transfer!=null && content.Phase==RadioPhase.Download &&
               now-lastSample>3 && rate.Stalled(now) && content.Note!="Ждём данные…")
                content.Transfer(received,TransferTotal,"","","Ждём данные…");
        };
        VisibleChanged+=delegate {SyncMotion();};
        EnabledChanged+=delegate {SyncMotion();};
        content.ShowPhase(RadioPhase.Inspect,"Проверяем аудиобанки","Сверяем состояние файлов на диске.","","Файлы игры не меняются.");
        Size=new Size(960,584);
        LayoutRadio();
        ResumeLayout(false);
    }

    private RadioAction ButtonAt(string title,string glyph,string kind,int order)
    {
        var button=new RadioAction(title,glyph,kind) {TabIndex=order};
        button.Click+=delegate {if(Feedback!=null&&glyph!="listen")Feedback(0);};
        Controls.Add(button);
        return button;
    }
    private void Place(RadioAction b,int x,int y,int w,int h)
    {
        b.Zoom=zoom;
        b.Bounds=RadioInk.Bounds(zoom,x,y,w,h);
    }
    private void LayoutRadio()
    {
        if (approve==null || ClientSize.Width<2 || ClientSize.Height<2)return;
        zoom=ClientSize.Width/960f;
        content.Bounds=RadioInk.Bounds(zoom,0,208,960,290);
        report.Bounds=RadioInk.Bounds(zoom,48,270,864,203);
        // WinForms keeps the original Font when assigned an equal value.
        // Disposing it here would break late creation of the journal's edit handle.
        var next=new Font(infoOpen?"Segoe UI":"Consolas",(infoOpen?15f:13.5f)*zoom,FontStyle.Regular,GraphicsUnit.Pixel);
        if(next.Equals(journalFont)) next.Dispose();
        else
        {
            Font old=journalFont;
            report.Font=next;
            journalFont=next;
            if(old!=null)old.Dispose();
        }
        Place(maxVoice,48,147,132,40);
        Place(commands,192,147,166,40);
        Place(listen,370,147,133,40);
        offlineCopy.Bounds=RadioInk.Bounds(zoom,48,423,844,46);
        Place(diagnostics,38,517,112,48);
        Place(info,164,517,143,48);
        Place(decline,532,517,139,48);
        Place(approve,684,517,228,48);
        RefreshButtons();
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if(!IsDisposed&&!Disposing)LayoutRadio();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if(hero==null)return;
        Graphics g=e.Graphics;
        g.Clear(RadioInk.Surface);
        RadioInk.Setup(g,zoom);
        if(e.ClipRectangle.Top<209*zoom)
            RadioInk.Header(g,hero,content!=null&&content.Undo,preview,heroTime,content==null?-1:content.Playhead);
        if(Asking)
        {
            RadioInk.Word(g,question,48,254,864,42,24,true,RadioInk.White);
            RadioInk.Word(g,explanation,48,302,831,110,16,false,RadioInk.Muted,StringAlignment.Near,true);
        }
        else if(diagnosticsOpen||infoOpen)
            RadioInk.Word(g,infoOpen?"Об озвучке":"Журнал операции",48,219,864,40,22,true,RadioInk.White);
        using(var bg=new SolidBrush(RadioInk.Footer))g.FillRectangle(bg,0,498,960,86);
        using(var edge=new Pen(RadioInk.Line,1))
        {
            g.DrawLine(edge,0,498.5f,960,498.5f);
            if(!Asking&&!infoOpen&&!diagnosticsOpen)g.DrawLine(edge,157,530,157,552);
        }
    }
    private static string Megabytes(long bytes){return RadioInk.MB(bytes);}

    private void Ask(string title,string text,string positive,Action action)
    {
        if(Asking||IsDisposed)return;
        offlineCopy.Visible=false;offlineCopy.Checked=false;
        question=title;explanation=text;approve.Text=positive;confirmation=action;
        RefreshButtons();decline.Focus();Invalidate();
    }
    private void Answer(bool yes)
    {
        Action action=confirmation;
        if(action==null)return;
        var pending=decision;
        retainDownload=offlineCopy.Visible&&offlineCopy.Checked;
        offlineCopy.Visible=false;
        confirmation=null;decision=null;
        try
        {
            if(yes)action();
        }
        finally
        {
            if(pending!=null)pending.TrySetResult(yes);
            if(!IsDisposed&&!Disposing){RefreshButtons();FocusFirst();Invalidate();}
        }
    }
    private void AddEvent(string line)
    {
        string safe=SafeDetail(line);
        events.Append(DateTime.Now.ToString("HH:mm:ss")).Append("  ").AppendLine(safe);
        if(diagnosticsOpen)UpdateReport();
    }
    private void UpdateReport()
    {
        if(infoOpen)
        {
            report.AccessibleName="Об озвучке";
            report.Text="Русский инженер   ·   7 218 реплик   ·   2 аудиобанка   ·   "+Megabytes(PackSize)+
              "\r\n"+Footprint(state)+"\r\nРадиопроба: «"+SampleTitle+"»"+
              "\r\n\r\nВ Steam или EA app выберите язык игры English. Русский текст, голос Макса и другие звуки не изменятся."+
              "\r\n\r\nПеред установкой лаунчер проверит пакет и сохранит английский оригинал. Чтобы вернуть его, выберите «Удалить и вернуть английскую». Если копия не найдена, укажите папку с двумя оригинальными файлами."+
              (preview?"\r\n\r\nПредпросмотр: файлы игры не меняются, загрузка не выполняется.":"");
        }
        else
        {
            report.AccessibleName="Журнал операции";
            string metrics=content.Amount+(content.Percent>=0?"    ·    "+content.Percent+" %":"");
            if(!String.IsNullOrEmpty(content.Speed))metrics+="    ·    "+content.Speed+"    ·    "+content.Remaining;
            report.Text=busy ? events.ToString()+"\r\n"+metrics+"\r\n"+content.Detail : lastReport;
        }
        report.Select(0,0);report.ScrollToCaret();
    }
    private void Layer(bool journal,bool help)
    {
        diagnosticsOpen=journal;infoOpen=help;
        content.Visible=!journal&&!help;
        report.Visible=journal||help;
        diagnostics.Text=journal||help?"Назад":"Журнал";
        diagnostics.Glyph=journal||help?"back":"journal";
        LayoutRadio();
        if(journal||help){UpdateReport();report.BringToFront();}
        Invalidate();
        SyncMotion();
    }
    private void ToggleDiagnostics(){Layer(!diagnosticsOpen&&!infoOpen,false);}
    private void ToggleInfo(){Layer(false,!infoOpen);}
    private void SyncMotion()
    {
        if(content==null||motion==null||IsDisposed||Disposing)return;
        if(!Visible||!Enabled||busy||Asking||diagnosticsOpen||infoOpen)StopClip();
        motion.Enabled=Visible&&Enabled&&(audition!=null||demoPlaying||(!diagnosticsOpen&&!infoOpen&&!Asking&&((!content.PauseMotion&&(content.Failed||lightsAt>=0||content.Working))||transfer!=null)));
    }

    internal static bool MayApply(EngineerBankStatus s)
    {
        return s != null && !s.GameRunning && !s.Installed && s.CanInstall;
    }

    internal static bool MayRestore(EngineerBankStatus s)
    {
        return s!=null && !s.GameRunning && (s.CanRestore || s.NeedsOriginal || (s.Original && s.Cleanup));
    }

    private void ShowInstallChoice()
    {
        int local=state.Original&&!usage.Verified?usage.StoredRevision:0;
        Ask("Установить русского инженера?",
            "Закройте F1 25. "+(usage.Verified?"Пакет уже на диске.":("Для новой версии загрузим с GitHub до "+Megabytes(usage.Remaining)+"."))+
            " Проверим файлы, сохраним оригинал и установим русскую озвучку. Другие звуки не изменятся.",
            "Установить",delegate{Run("install",null,local>0&&offlineCopy.Checked?local:0);});
        if(local>0){
            offlineCopy.Text="Без интернета: поставить сохранённую версию r"+local+" вместо новой";
            offlineCopy.Visible=true;offlineCopy.BringToFront();
        }
    }
    private void AskRemove()
    {
        if (preview || busy || !MayRestore(state)) return;
        string folder=null;
        if (state.NeedsOriginal)
        {
            using (var picker=new FolderBrowserDialog {
                Description="Выберите папку с оригинальными en_engineer1.nfs и en_engineer1_startup.nfs. Можно указать папку чистой копии F1 25.",
                ShowNewFolderButton=false })
            {
                if (picker.ShowDialog(FindForm())!=DialogResult.OK) return;
                folder=picker.SelectedPath;
            }
        }
        ShowRemoveChoice(folder);
    }
    private void ShowRemoveChoice(string folder)
    {
        bool canKeep=!state.Original&&(state.Installed&&(usage.Verified||state.Offer!=null)||
            state.ActiveRevision>0&&state.ActiveRevision==usage.StoredRevision);
        string message=state.Original
            ? "Английская озвучка уже в игре. Удалить оставшиеся файлы установки и загруженный архив инженера?"
            : "Оба английских аудиобанка проверим и вернём в игру. Текст, голос Макса и настройки сохранятся.\n\n"+
              (canKeep?"Освободим "+Megabytes(usage.Total)+" в кэше, если вы не выберете его сохранение.":
               "Удалим рабочие файлы русской озвучки и остатки загрузки.");
        Ask(state.Original?"Очистить файлы озвучки?":"Вернуть английский голос?",message,
            state.Original?"Очистить":"Вернуть оригинал",delegate{Run("restore",folder);});
        offlineCopy.Text="Оставить пакет для установки без интернета · "+
            (state.Installed?Megabytes(PackSize):"r"+state.ActiveRevision);
        offlineCopy.Visible=canKeep;
        if(canKeep)offlineCopy.BringToFront();
    }

    private void RefreshButtons()
    {
        if(approve==null)return;
        bool cancel=transfer!=null;
        bool running=state!=null && state.GameRunning;
        bool canRemove=!busy && MayRestore(state);
        bool canApply=!busy && MayApply(state);
        bool dual=canRemove&&canApply;
        bool inLayer=infoOpen||diagnosticsOpen;
        bool showMain=!Asking&&!inLayer;
        SuspendLayout();
        try
        {
            content.Visible=showMain;
            report.Visible=!Asking&&inLayer;
            apply.Visible=!Asking&&(cancel||(!inLayer&&canApply));
            restore.Visible=showMain&&canRemove;
            refresh.Visible=showMain&&!busy;
            approve.Visible=decline.Visible=Asking;
            diagnostics.Visible=!Asking;
            info.Visible=showMain;
            commands.Enabled=maxVoice.Enabled=!busy&&!Asking;
            listen.Enabled=!busy&&showMain;
            apply.Enabled=!Asking&&(cancel?!transfer.IsCancellationRequested:canApply);
            apply.Text=cancel?(apply.Enabled?"Отменить загрузку":"Отмена…"):
                running?"Закройте игру":state!=null&&state.Installed?"Уже установлено":
                usage.Verified?"Установить из кэша":usage.Partial>0?"Продолжить":
                content.Phase==RadioPhase.Error?"Повторить загрузку":"Скачать и установить";
            apply.Glyph=cancel?"stop":"download";
            apply.Kind=cancel?"cancel":"primary";
            restore.Enabled=canRemove&&!Asking;
            restore.Text=state!=null&&state.NeedsOriginal?"Выбрать английскую копию…" :
                         state!=null&&state.Original?"Очистить файлы" :
                         dual?"Вернуть оригинал":"Удалить и вернуть английскую";
            restore.Kind=dual?"outline":state!=null&&state.NeedsOriginal?"primary":"outline";
            refresh.Kind=canRemove||canApply?"outline":"primary";
            refresh.Glyph=OpenChecks==null?"refresh":"";
            refresh.Enabled=!busy&&!Asking;
            diagnostics.Enabled=info.Enabled=!Asking;
            tips.SetToolTip(info,"Об озвучке");
            tips.SetToolTip(refresh,OpenChecks==null?"Проверить состояние аудиобанков":"Проверить игру, язык и аудиобанки");
            tips.SetToolTip(restore,restore.Text);
            if(cancel)Place(apply,694,517,218,48);
            else if(dual){
                Place(refresh,328,517,140,48);
                Place(restore,480,517,179,48);
                Place(apply,671,517,241,48);
            }else if(canRemove){
                Place(refresh,452,517,150,48);
                Place(restore,614,517,298,48);
            }else if(canApply){
                Place(refresh,508,517,150,48);
                Place(apply,670,517,242,48);
            }else Place(refresh,755,517,157,48);
            apply.Invalidate();restore.Invalidate();refresh.Invalidate();diagnostics.Invalidate();
        }
        finally{ResumeLayout(false);}
        SyncMotion();
    }

    private void Display(RadioPhase p,string title,string detail,string amount="",string note="",bool undo=false)
    {
        bool prior=content.Undo;
        content.ShowPhase(p,title,detail,amount,note,undo);
        if(prior!=content.Undo)Invalidate(RadioInk.Bounds(zoom,0,94,410,46));
        if(busy)AddEvent(title);
        SyncMotion();
    }

    private void Present(EngineerBankStatus s)
    {
        state=s;
        string size="Пакет "+Megabytes(PackSize);
        if(s.Offer!=null)size+="  ·  r"+s.Offer.Rev;
        if(usage.Verified&&!s.Installed)size+="  ·  на диске";
        else if(usage.Partial>0)size="Осталось "+Megabytes(usage.Remaining)+" из "+Megabytes(TransferTotal);
        if(s.GameRunning)
            Display(RadioPhase.Locked,"Игра запущена","Закройте F1 25 и нажмите «Проверить».",
                    s.Installed?"Русский инженер":s.Original?"Английский оригинал":"Проверка завершена","Изменение озвучки отложено");
        else if(s.NeedsOriginal)
            Display(RadioPhase.Missing,"Нужна копия английской озвучки","Укажите папку с двумя оригинальными аудиобанками F1 25.",
                    "","Нужны en_engineer1.nfs и en_engineer1_startup.nfs. Файлы игры пока не меняются.");
        else if(s.Installed && s.CanRestore)
            Display(RadioPhase.Done,"Озвучка установлена","Оригинал сохранён. Оставьте English в Steam или EA app.",size,Footprint(s));
        else if(s.Original && s.CanInstall)
            Display(RadioPhase.Ready,"Готово к установке","Язык игры в Steam или EA app — English.",size,
                Footprint(s));
        else if(s.CanInstall)
            Display(RadioPhase.Ready,s.ActiveRevision>0?"Установлен инженер r"+s.ActiveRevision+" · есть обновление":"Доступна новая озвучка",
                "Обновится только голос инженера. Английский оригинал найден.",size,Footprint(s));
        else if(s.CanRestore)
            Display(RadioPhase.Ready,"Можно вернуть оригинал",SafeDetail(s.Message),"","Перед возвратом проверим оба аудиобанка.",true);
        else
            Display(RadioPhase.Error,"Установка недоступна",SafeDetail(s.Message),"","Подробности — в журнале.");
    }

    private void AskCancel()
    {
        if(transfer==null||transfer.IsCancellationRequested||decision!=null)return;
        if(preview){CancelTransfer();return;}
        decision=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Ask("Отменить загрузку?",
            "Сохраним полученную часть для докачки. Озвучка в игре останется без изменений.",
            "Отменить загрузку",CancelTransfer);
    }
    private void CancelTransfer()
    {
        if(transfer==null||transfer.IsCancellationRequested)return;
        transfer.Cancel();
        if(preview)
        {
            demoPlaying=false;
            transfer.Dispose();transfer=null;
            busy=false;
            Display(RadioPhase.Stopped,"Загрузка отменена","Файлы игры не изменены.","",demo?"Нажмите «Скачать и установить» для повторного показа.":"Предпросмотр");
            lastReport="Предпросмотр · Загрузка отменена. Файлы не менялись.";
            if(diagnosticsOpen)UpdateReport();
        }
        else Display(RadioPhase.Cancel,"Отменяем загрузку…","Сохраняем полученную часть для докачки.");
        RefreshButtons();
    }
    internal bool HandleEscape()
    {
        if(Asking){Answer(false);return true;}
        if(diagnosticsOpen||infoOpen){Layer(false,false);FocusFirst();return true;}
        if(OperationActive){AskCancel();return true;}
        return false;
    }
    internal bool CanLeave()
    {
        if(Asking){Answer(false);return false;}
        if(!OperationActive)return true;
        AskCancel();
        return false;
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if(keys==Keys.Escape && HandleEscape())return true;
        return base.ProcessCmdKey(ref msg,keys);
    }
    private static bool IsAdministrator()
    {
        using (var user = WindowsIdentity.GetCurrent())
            return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static string LocalGamePath(string root)
    {
        if (String.IsNullOrWhiteSpace(root) || root.Length < 4 || root[1] != ':' ||
            !Char.IsLetter(root[0]) || (root[2] != '\\' && root[2] != '/') ||
            root.IndexOf(':', 2) >= 0 || root.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            throw new ArgumentException("Нужен полный локальный путь к F1 25.");
        string path = Path.GetFullPath(root).TrimEnd('\\', '/');
        if (path.Length < 4 || !File.Exists(Path.Combine(path, "F1_25.exe")))
            throw new DirectoryNotFoundException("В указанной папке не найден F1_25.exe.");
        return path;
    }

    // Only an integer revision from the append-only signed catalogue can be
    // selected. The CLI must not carry an archive name, digest, URL or folder
    // for the cache. There is no downloader in the privileged operation.
    static int CachedRevision(string action)
    {
        int value;
        if(action==null||!action.StartsWith("cached-",StringComparison.Ordinal)||action.Length>10||
           !Int32.TryParse(action.Substring(7),System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out value)||value<1||value>128||
           action!="cached-"+value.ToString(System.Globalization.CultureInfo.InvariantCulture))return 0;
        return value;
    }
    private static EngineerBankStatus Commit(string action, string root, Action prepared=null)
    {
        var status = EngineerBanks.Inspect(root);
        if (action == "restore")
        {
            if (status.Original && !status.Cleanup) return status;
            if (!status.CanRestore && !status.Cleanup) throw new InvalidOperationException("Возврат недоступен. Проверьте состояние игры и резервной копии.");
            return EngineerBanks.Restore(root);
        }
        int stored=CachedRevision(action);
        if(stored>0){
            if(!MayApply(status)||!status.Original)throw new InvalidOperationException("Автономная установка доступна для исходной английской пары.");
            EngineerDownload.CheckStored(stored);
            return EngineerBanks.InstallCached(root,stored,prepared);
        }
        if (action != "install") throw new ArgumentException("Неизвестное действие.");
        if (status.Installed) return status;
        if (!MayApply(status)) throw new InvalidOperationException("Состояние игры изменилось. Закройте игру и повторите проверку.");
        if(status.Offer!=null) {
            EngineerDownload.CheckSelection(status);
            return EngineerBanks.InstallObjects(root,status.Offer.Rev,prepared);
        }
        string archive = EngineerDownload.CachePath;
        // This lease also guards the time between validation and reading ZIP members.
        using (EngineerDownload.OpenVerified(archive, CancellationToken.None))
            return prepared==null ? EngineerBanks.Install(root,archive) : EngineerBanks.InstallWithProgress(root,archive,prepared);
    }

    // The CLI can only perform a local, pinned bank operation. It never downloads.
    internal static int RunElevated(string[] args)
    {
        if (args == null || args.Length != 3 || args[0] != "--engineer-commit" ||
            (args[1] != "install" && args[1] != "restore" && CachedRevision(args[1])==0)) return 2;
        try
        {
            if (!IsAdministrator()) return 5;
            var result = Commit(args[1], LocalGamePath(args[2]));
            return (args[1]=="restore"?result.Original:result.Installed)?0:3;
        }
        catch (UnauthorizedAccessException) { return 5; }
        catch (FileNotFoundException) { return 6; }
        catch (DirectoryNotFoundException) { return 6; }
        catch (InvalidDataException) { return 7; }
        catch (InvalidOperationException) { return 8; }
        catch (IOException) { return 9; }
        catch (Exception) { return 1; }
    }

    private static EngineerBankStatus CommitWithConsent(string action, string root, string operation, Action prepared, Action delegated)
    {
        string path = LocalGamePath(root);
        try { return Commit(action, path, prepared); }
        catch (UnauthorizedAccessException)
        {
            if (IsAdministrator()) throw;
            // No elevation for status, networking or cache problems. If a prior
            // attempt completed, or the game opened, do not repeat the write.
            var current = EngineerBanks.Inspect(path);
            if (action == "install")
            {
                if (current.Installed) return current;
                if (!MayApply(current)) throw;
                EngineerDownload.CheckSelection(current);
            }
            else if(CachedRevision(action)>0) {
                if(!current.Original||!MayApply(current))throw;
                EngineerDownload.CheckStored(CachedRevision(action));
            }
            else if (!MayRestore(current)) throw;
        }

        delegated();
        SupportDiagnostics.Stage(operation, "windows.consent", "Нет доступа на запись. Ожидается подтверждение Windows.");
        var start = new ProcessStartInfo(Application.ExecutablePath,
            "--engineer-commit " + action + " \"" + path + "\"") { UseShellExecute = true, Verb = "runas" };
        using (var process = Process.Start(start))
        {
            if (process == null) throw new IOException("Windows не запустила установку.");
            process.WaitForExit();
            int code = process.ExitCode;
            SupportDiagnostics.Stage(operation, "windows.result", "Код завершения: " + code);
            switch (code)
            {
                case 0: break;
                case 5: throw new UnauthorizedAccessException("Windows не разрешила изменить аудиобанки.");
                case 6: throw new IOException("Файлы игры или кэш недоступны. Подтвердите запрос Windows из той же учётной записи.");
                case 7: throw new InvalidDataException("Проверка архива или аудиобанков не пройдена.");
                case 8: throw new InvalidOperationException("Состояние изменилось. Закройте игру и повторите проверку.");
                case 9: throw new IOException("Не удалось записать аудиобанки. Проверьте место на диске и доступ к папке игры.");
                default: throw new IOException("Windows не завершила операцию. Код: " + code + ".");
            }
        }
        return EngineerBanks.Inspect(path);
    }

    private void UpdateProgress(CancellationTokenSource owner,string stage,long bytes,double now)
    {
        if(transfer!=owner||owner==null||owner.IsCancellationRequested||IsDisposed)return;
        if(stage=="resume"||stage=="restart"||stage=="retry") {
            received=bytes;lastSample=now;rate.Reset();rate.Observe(received,now);
            Display(RadioPhase.Download,stage=="retry"?"Связь прервалась":stage=="resume"?"Продолжаем загрузку":"Загружаем заново",
                stage=="retry"?"Пробуем подключиться снова. Полученные данные сохранены.":
                stage=="resume"?"Сохранённая часть принята. Скачиваем остаток.":"Проверить сохранённую часть не удалось.");
            content.Transfer(received,TransferTotal,"","",stage=="retry"?"Повторное подключение…":"Источник: GitHub Releases");
        }
        else if(stage=="download")
        {
            if(lastStage!="download")
            {
                rate.Reset();
                Display(RadioPhase.Download,"Загружаем озвучку","Источник: GitHub Releases");
            }
            received=Math.Min(TransferTotal,Math.Max(0,bytes));
            lastSample=now;
            rate.Observe(received,now);
            string speed=rate.Speed(now);
            string message=received==TransferTotal?"Загрузка завершена":
                          received==0?"Подключение…":String.IsNullOrEmpty(speed)?"Оцениваем скорость…":"";
            content.Transfer(received,TransferTotal,speed,rate.Left(now),message);
            if(diagnosticsOpen)UpdateReport();
        }
        else if(stage!=lastStage)
        {
            if(stage=="verify")
                Display(RadioPhase.Verify,"Проверяем пакет","Сверяем размер и контрольную сумму SHA-256.",Megabytes(TransferTotal),"Загрузка завершена");
            else if(stage=="corrupt")
                Display(RadioPhase.Cache,"Кэш повреждён","Загрузим проверенную копию пакета заново.");
            else Display(RadioPhase.Cache,"Проверяем кэш","Ищем ранее загруженный пакет и проверяем его целостность.");
        }
        lastStage=stage;
    }
    private void PostStage(int run,Action callback)
    {
        if(IsDisposed||Disposing||!IsHandleCreated)return;
        try { BeginInvoke((Action)delegate {
            if(!IsDisposed && !Disposing && busy && run==sequence)callback();
        }); }
        catch(InvalidOperationException) { /* Form was closed during shutdown. */ }
    }
    private async Task Acquire(string operation)
    {
        int run=sequence;
        using(var active=new CancellationTokenSource())
        {
            rate=new RadioRate(TransferTotal);
            transfer=active;
            lastStage="";
            RefreshButtons();
            UpdateProgress(active,"cache",0,elapsed.Elapsed.TotalSeconds);
            try
            {
                bool hit=await Task.Run(delegate
                {
                    return EngineerDownload.EnsureSelection(state,delegate(string stage,long bytes)
                    {
                        double timestamp=elapsed.Elapsed.TotalSeconds;
                        if(stage!="download"||bytes==0)
                            SupportDiagnostics.Stage(operation,"archive."+stage,"Пакет "+EngineerDownload.Archive);
                        PostStage(run,delegate {UpdateProgress(active,stage,bytes,timestamp);});
                    },active.Token);
                });
                // The download may finish during the cancel dialog. Never begin
                // a bank operation before that decision returns to the UI thread.
                if(decision!=null)await decision.Task;
                active.Token.ThrowIfCancellationRequested();
                SupportDiagnostics.Stage(operation,"archive.valid",hit?"Кэш проверен.":"Загруженный пакет проверен.");
                AddEvent(hit?"Пакет из кэша прошёл проверку.":"Загруженный пакет прошёл проверку.");
            }
            finally
            {
                if(decision!=null)Answer(false);
                transfer=null;
                RefreshButtons();
            }
        }
    }

    private static string SafeDetail(string text)
    {
        if (String.IsNullOrEmpty(text)) return "";
        if (text.IndexOf("://", StringComparison.Ordinal) >= 0) return "Подробности сетевого ответа скрыты.";
        return SupportDiagnostics.Redact(text);
    }

    private static string Yes(bool b){return b?"да":"нет";}
    private static string Describe(EngineerBankStatus s)
    {
        if (s == null) return "Состояние не определено.";
        return SafeDetail(s.Message) +
               "\r\nРусская озвучка: "+Yes(s.Installed)+"  ·  Английский оригинал: "+Yes(s.Original)+
               "\r\nНужна копия: "+Yes(s.NeedsOriginal)+"  ·  Требуется очистка: "+Yes(s.Cleanup)+
               "\r\nМожно установить: "+Yes(MayApply(s))+"  ·  Можно вернуть оригинал: "+Yes(s.CanRestore&&!s.GameRunning)+
               "\r\nИгра запущена: "+Yes(s.GameRunning);
    }

    private async void Run(string action, string originals=null,int cachedRevision=0)
    {
        if(busy||preview)return;
        int run=++sequence;
        lightsAt=-1;content.Celebrate(-1);
        observing=action=="status";
        busy=true;
        events.Clear();
        Layer(false,false);
        Display(RadioPhase.Inspect,"Проверяем аудиобанки","Сверяем файлы на диске.","","Игра и настройки не меняются.");
        string operation=SupportDiagnostics.Begin("engineer_voice",action,game);
        string step="Проверка";
        int code=0;
        string issue="";
        Exception inspectionFailure=null;
        try
        {
            SupportDiagnostics.Stage(operation,"banks.inspect","Проверка аудиобанков без записи.");
            state=null;
            state=await Task.Run(()=>EngineerBanks.Inspect(game));
            await ReadCache(action=="status");
            if(IsDisposed||Disposing)return;
            if(state.Original && state.CanInstall && EngineerDownload.CacheExists)state.Cleanup=true;
            bool install=action=="install";
            string mode=action;
            if(install&&cachedRevision>0){
                if(!MayApply(state)||!state.Original||state.Offer==null||cachedRevision>=state.Offer.Rev)
                    throw new InvalidOperationException("Состояние игры или кэш изменились. Повторите проверку.");
                mode="cached-"+cachedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture);
                step="Проверка кэша";
                Display(RadioPhase.Verify,"Автономная установка · r"+cachedRevision,"Сверяем сохранённые аудиобанки. Сеть не используется.");
                await Task.Run(()=>EngineerDownload.CheckStored(cachedRevision));
                SupportDiagnostics.Stage(operation,"cache.local","Только сохранённая озвучка r"+cachedRevision+".");
            }else if(install&&MayApply(state))
            {
                step="Загрузка";
                await Acquire(operation);
            }
            if((install && MayApply(state)) || (action=="restore" && MayRestore(state)))
            {
                step=install?"Установка":"Восстановление";
                if(install)
                    Display(RadioPhase.Backup,"Сохраняем оригинал","Готовим пакет и проверяем резервную копию английской озвучки.",
                        "2 аудиобанка","Не запускайте F1 25");
                else
                    Display(RadioPhase.Restore,"Возвращаем оригинал","Проверяем английские аудиобанки и восстанавливаем файлы.",
                        "2 аудиобанка","Не запускайте F1 25",true);
                SupportDiagnostics.Stage(operation,"banks."+action,step+" и контроль файлов.");
                Action prepared=delegate {
                    PostStage(run,delegate {
                        if(content.Phase==RadioPhase.Backup)
                            Display(RadioPhase.Install,"Устанавливаем озвучку","Заменяем аудиобанки и сверяем их контрольные суммы.",
                                "2 аудиобанка","Копия сохранена");
                    });
                };
                Action delegated=delegate {
                    PostStage(run,delegate {
                        Display(RadioPhase.Consent,install?"Копия и установка":"Возврат оригинала",
                            "Если Windows запросит подтверждение, разрешите операцию.","","Ожидаем результат операции.",!install);
                    });
                };
                if(!install&&retainDownload) {
                    step="Сохранение кэша";
                    Display(RadioPhase.Restore,"Сохраняем пакет для повторной установки",
                        "Проверяем оба банка до возврата английской озвучки.","Без интернета","Игра пока не меняется",true);
                    if(!state.Installed&&state.ActiveRevision>0) {
                        int installedRevision=state.ActiveRevision;
                        await Task.Run(()=>EngineerDownload.CheckStored(installedRevision));
                    }else if(state.Offer!=null){
                        int revision=state.Offer.Rev;
                        await Task.Run(()=>EngineerBanks.KeepForOffline(game,revision));
                    } else await Task.Run(()=>EngineerDownload.CheckSelection(state));
                    step="Восстановление";
                    Display(RadioPhase.Restore,"Возвращаем оригинал","Кэш подтверждён. Восстанавливаем английский голос.",
                            "2 аудиобанка","Не запускайте F1 25",true);
                }
                // A manually chosen source is read by this process only.
                if(!install && state.NeedsOriginal && originals!=null)
                    state=await Task.Run(()=>EngineerBanks.RestoreFrom(game,originals));
                else
                    state=await Task.Run(()=>CommitWithConsent(mode,game,operation,prepared,delegated));
                if(cachedRevision>0)state=await Task.Run(()=>EngineerBanks.Inspect(game));
                if(install?(cachedRevision>0?state.ActiveRevision!=cachedRevision||!state.CanRestore:!state.Installed):!state.Original)
                    throw new InvalidDataException("Проверка после изменения аудиобанков не подтвердила результат.");
                if(!install)
                {
                    step="Очистка";
                    Display(RadioPhase.Clean,"Удаляем файлы озвучки",retainDownload?"Английские банки проверены. Кэш сохраняем.":"Английские аудиобанки проверены. Очищаем кэш.","2 из 2 файлов","Оригинал восстановлен",true);
                    SupportDiagnostics.Stage(operation,retainDownload?"cache.retain":"cache.remove",
                        retainDownload?"Оригинал проверен. Кэш сохранён.":"Английские файлы проверены. Удаляем ZIP и временные загрузки.");
                    if(!retainDownload)await Task.Run(()=>EngineerDownload.Forget());
                    state.Cleanup=retainDownload;
                }
            }
            else if (action!="status" && !(install&&state.Installed))
            {
                code=3;
                issue="Действие недоступно. Повторите проверку.";
            }
            if(action!="status"&&code==0)
            {
                state=await Task.Run(()=>EngineerBanks.Inspect(game));
                await ReadCache(install||retainDownload);
                if(state.Original&&usage.Total>0)state.Cleanup=true;
                if(IsDisposed||Disposing)return;
            }
            if(action=="restore"&&state.Original&&code==0)
                Display(RadioPhase.Restored,"Оригинал возвращён",retainDownload?"Русский голос удалён из игры. Кэш оставлен по вашему выбору.":"Русская озвучка инженера и её кэш удалены.","2 из 2 аудиобанков",Footprint(state),true);
            else Present(state);
            if(install&&(state.Installed||cachedRevision>0&&state.ActiveRevision==cachedRevision)&&code==0&&!content.PauseMotion){
                lightsAt=elapsed.Elapsed.TotalSeconds;content.Celebrate(0);
            }
        }
        catch(Exception e)
        {
            // Preserve local inspection failures in the redacted support report.
            // Network exceptions may include signed redirect URLs and are never forwarded.
            if(step=="Проверка")inspectionFailure=e;
            if(step=="Загрузка")
                try {usage=EngineerDownload.CurrentUsage(state,false);}
                catch(IOException) {usage=new EngineerDownload.Usage();}
                catch(UnauthorizedAccessException) {usage=new EngineerDownload.Usage();}
            var native=e as Win32Exception;
            bool consentCancelled=native!=null && native.NativeErrorCode==1223;
            bool cancelled=e is OperationCanceledException || consentCancelled;
            code=cancelled?1223:native==null?1:native.NativeErrorCode;
            issue=consentCancelled?"Запрос Windows отменён.":
                    cancelled?"Загрузка отменена. Озвучка в игре не менялась.":SafeDetail(e.Message);
            bool pendingCleanup=step=="Очистка"&&state!=null&&state.Original;
            if(pendingCleanup){state.Cleanup=true;issue="Английские файлы уже восстановлены. Закройте другие окна лаунчера и повторите очистку. "+issue;}
            if(!cancelled&&step!="Загрузка"&&!pendingCleanup)state=null;
            if(state!=null&&state.Original&&EngineerDownload.CacheExists)state.Cleanup=true;
            string cause=issue;
            if(cause.Length>146)cause=cause.Substring(0,142).TrimEnd()+"…";
            if(!IsDisposed&&!Disposing)Display(cancelled?RadioPhase.Stopped:RadioPhase.Error,cancelled?"Операция отменена":step+": ошибка",
                cause,"",pendingCleanup?"Осталась очистка кэша.":cancelled?"Проверьте состояние перед повторной установкой.":"Подробности — в журнале.");
        }
        finally
        {
            string summary="Голос инженера · 7 218 реплик\r\n"+DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss")+
                "    /    "+step+"    /    Код: "+code+"\r\n\r\n"+events.ToString()+"\r\n"+
                (issue.Length>0?issue+"\r\n":"")+Describe(state)+
                "\r\n"+Footprint(state)+"\r\nZIP, байт: "+usage.Zip+" · Для докачки сохранено: "+usage.Partial+
                (state!=null&&state.Offer!=null?
                 "\r\nБанки · r"+state.Offer.Rev+" · размер "+PackSize+" · маска изменений "+state.ChangedMask+
                 "\r\nSHA-256: "+state.Offer.Files[0].Hash+"\r\nSHA-256: "+state.Offer.Files[1].Hash:
                 "\r\n\r\nАрхив: "+EngineerDownload.Archive+"\r\nБайт: "+PackSize+"\r\nSHA-256: "+EngineerBanks.PackSha256);
            lastReport=summary;
            SupportDiagnostics.End(operation,code,summary,inspectionFailure);
            busy=observing=false;
            if(!IsDisposed&&!Disposing){
                RefreshButtons();
                if(diagnosticsOpen)UpdateReport();
                if(ReportReady!=null)ReportReady(summary);
            }
        }
    }

    private void StartDemo(double initial)
    {
        if(!preview || !demo)return;
        if(transfer!=null){transfer.Dispose();transfer=null;}
        demoPlaying=true;demoStart=elapsed.Elapsed.TotalSeconds-initial*19.4;
        DemoAt(initial*19.4);
        SyncMotion();
    }

    // Exclusive to --engineer-design-preview radio. No download or game files.
    private void DemoAt(double second)
    {
        if(!demoPlaying||!preview||!demo)return;
        double t=second%30;
        if(t<19.4)
        {
            if(transfer==null)
            {
                state.Installed=state.CanRestore=false;
                state.CanInstall=state.Original=true;
                events.Clear();busy=true;
                transfer=new CancellationTokenSource();
                lastStage="";
                UpdateProgress(transfer,"download",0,0);
                RefreshButtons();
            }
            UpdateProgress(transfer,"download",Math.Min(EngineerBanks.PackBytes-1,(long)Math.Ceiling(EngineerBanks.PackBytes*t/19.4)),t);
            return;
        }
        if(transfer!=null){transfer.Dispose();transfer=null;RefreshButtons();}
        RadioPhase phase=t<22.2?RadioPhase.Verify:t<24.7?RadioPhase.Backup:t<27?RadioPhase.Install:RadioPhase.Done;
        if(content.Phase==phase)return;
        if(phase==RadioPhase.Done)
        {
            busy=false;state.Installed=state.CanRestore=true;
            state.Original=state.CanInstall=false;
            lastReport="Предпросмотр · установка не выполнялась.\r\n"+events.ToString();
            Present(state);
            RefreshButtons();
            if(diagnosticsOpen)UpdateReport();
        }
        else if(phase==RadioPhase.Verify)
            Display(phase,"Проверяем пакет","Сверяем размер и контрольную сумму SHA-256.",Megabytes(EngineerBanks.PackBytes),"Загрузка завершена");
        else if(phase==RadioPhase.Backup)
            Display(phase,"Сохраняем оригинал","Готовим пакет и проверяем резервную копию английской озвучки.",
                "2 аудиобанка","Не запускайте F1 25");
        else Display(phase,"Устанавливаем озвучку","Заменяем аудиобанки и сверяем их контрольные суммы.",
                "2 аудиобанка","Копия сохранена");
    }

    internal static EngineerVoicePanel CreatePreview(string home,string example)
    {
        string[] known={"supported","installed","english","unsupported","diagnostics","running","no-backup",
            "cleanup","downloading","radio","resume","cached","remove","verify","backup","install","restore","restored","error","legacy","info","consent","cancelled"};
        if(Array.IndexOf(known,example)<0)throw new ArgumentException("Неизвестное состояние предпросмотра.");
        string path=Path.GetFullPath(home);
        var w=new EngineerVoicePanel(path,path,true);
        bool installed=example=="installed"||example=="no-backup"||example=="remove";
        bool supported=example!="unsupported";
        var s=new EngineerBankStatus {
            LiveBytes=installed?170813194:91420562,BackupBytes=installed&&example!="no-backup"?91420562:0,
            Installed=installed,CanInstall=supported&&!installed,
            Original=supported&&!installed&&example!="legacy",Cleanup=example=="cleanup",NeedsOriginal=example=="no-backup",
            CanRestore=example=="installed"||example=="legacy"||example=="remove",GameRunning=example=="running",
            Message=supported?"Оба аудиобанка проверены.":"Версия аудиобанков не распознана. Сохраните отчёт через журнал лаунчера."
        };
        if(s.CanRestore)s.Message="Оба аудиобанка проверены. Удаление вернёт оригинальную английскую озвучку.";
        if(s.NeedsOriginal)s.Message="Выберите папку с оригинальными английскими аудиобанками. Без них удаление не выполняется.";
        if(installed){w.usage.Zip=EngineerBanks.PackBytes;w.usage.Verified=true;}
        if(example=="resume")w.usage.Partial=73400320;
        if(example=="cached"){w.usage.Zip=EngineerBanks.PackBytes;w.usage.Verified=true;}
        if(example=="resume"||example=="cached")s.Cleanup=true;
        w.Present(s);
        w.lastReport="Предпросмотр · 7 218 реплик\r\n\r\n"+Describe(s);
        w.RefreshButtons();
        if(example=="remove")w.ShowRemoveChoice(null);
        if(example=="diagnostics")w.ToggleDiagnostics();
        if(example=="info")w.ToggleInfo();
        if(example=="downloading"||example=="radio")
        {
            w.demo=example=="radio";
            w.busy=true;
            w.transfer=new CancellationTokenSource();
            w.UpdateProgress(w.transfer,"download",0,0);
            w.UpdateProgress(w.transfer,"download",(long)Math.Ceiling(EngineerBanks.PackBytes*.42),19.4*.42);
        }
        else if(example=="verify"||example=="backup"||example=="install")
        {
            w.demo=w.demoPlaying=w.busy=true;
            w.DemoAt(example=="verify"?20:example=="backup"?23:25);
            w.demoPlaying=w.demo=false;
        }
        else if(example=="consent"){
            w.busy=true;
            w.Display(RadioPhase.Consent,"Копия и установка","Если Windows запросит подтверждение, разрешите операцию.","","Ожидаем результат операции.");
        }
        else if(example=="restore"){
            w.busy=true;
            w.Display(RadioPhase.Restore,"Возвращаем оригинал","Проверяем английские аудиобанки и восстанавливаем файлы.",
                "2 аудиобанка","Не запускайте F1 25",true);
        }
        else if(example=="restored")
            w.Display(RadioPhase.Restored,"Оригинал возвращён","Русская озвучка инженера и её кэш удалены.",
                "2 из 2 аудиобанков","Текст, голос Макса и настройки сохранены.",true);
        else if(example=="error")
            w.Display(RadioPhase.Error,"Загрузка: ошибка","Соединение с GitHub Releases прервано. Проверьте подключение.",
                "","Подробности — в журнале.");
        else if(example=="cancelled")
            w.Display(RadioPhase.Stopped,"Операция отменена","Файлы игры не менялись.");
        w.RefreshButtons();
        return w;
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing&&!IsDisposed)
        {
            StopClip();
            if(decision!=null)decision.TrySetResult(false);
            motion.Stop(); motion.Dispose();
            tips.Dispose();
            if(preview&&transfer!=null){transfer.Dispose();transfer=null;}
            if(hero!=null)hero.Dispose();
            if(journalFont!=null)journalFont.Dispose();
        }
        base.Dispose(disposing);
    }

    public static int SelfTest(string home, string result)
    {
        int checks = 0;
        try
        {
            Action<bool,string> test = delegate(bool ok, string name)
            {
                if (!ok) throw new InvalidOperationException(name);
                checks++;
            };
            test(!MayApply(null) && !MayRestore(null), "unknown status blocked");
            test(CachedRevision("cached-1")==1&&CachedRevision("cached-128")==128,"stored revisions");
            foreach(var invalid in new[]{"cached-0","cached-01","cached-129","cached-1/","cached- 8","cached-+2"})
                test(CachedRevision(invalid)==0,"reject invalid revision");
            using(var w=CreatePreview(home,"supported")){
                w.usage.StoredRevision=1;w.ShowInstallChoice();
                test(w.offlineCopy.Visible&&!w.offlineCopy.Checked,"offline older package is opt in");
                w.Answer(false);
                test(w.CanLeave()&&!w.Asking,"can cancel offline offer");
            }
            test(RunElevated(new[] { "--engineer-commit", "other", home }) == 2, "unknown action blocked");
            test(RunElevated(new[] { "--engineer-commit", "install", home, "other.zip" }) == 2, "extra path blocked");
            test(EngineerDownload.Allowed(new Uri(EngineerDownload.Source)), "fixed release URL");
            test(!EngineerDownload.Allowed(new Uri("http://github.com/")), "HTTP blocked");
            test(!EngineerDownload.Allowed(new Uri("https://github.com.example.org/")), "other hosts blocked");
            test(!EngineerDownload.Allowed(new Uri("https://example.org@github.com/")), "user info blocked");
            test(!SafeDetail("https://example.org/file?sig=value").Contains("value"), "URL redaction");
            using (var w = new EngineerVoicePanel(Path.GetFullPath(home), Path.GetFullPath(home)))
            {
                test(!w.loaded&&!w.busy&&!w.OperationActive,"no implicit installation");
                w.LayoutRadio();w.LayoutRadio();
                test(w.report.Font.Height>0 && ReferenceEquals(w.report.Font,w.journalFont),"live journal font");
                test(w is UserControl && w.Parent==null,"not a top-level form");
            }
            using (var w = CreatePreview(home, "supported"))
            {
                test(w.CanLeave()&&!w.Asking,"tab navigation allowed");
                test(w.apply.Enabled && w.apply.Text == "Скачать и установить", "install action");
                test(!w.restore.Enabled, "no unnecessary restore");
                string before = w.LastReport;
                w.Run("install");
                test(w.LastReport == before && !w.busy, "preview does not run installer");
                bool called=false;
                w.Ask("Test","Test","OK",delegate { called=true; });
                test(w.Asking&&!w.apply.Enabled,"in-page confirmation");
                test(w.HandleEscape()&&!called&&!w.Asking,"escape never approves");
                w.ToggleDiagnostics();
                test(w.diagnosticsOpen && w.report.Text.Length != 0, "show log");
                test(w.HandleEscape()&&!w.diagnosticsOpen,"escape back from log");
                w.busy = true;
                w.RefreshButtons();
                test(!w.apply.Enabled && !w.commands.Enabled && !w.refresh.Enabled, "busy gates");
                test(w.CanLeave(),"demo can always be dismissed");
                w.busy = false;
            }
            using (var w = new EngineerVoicePanel(Path.GetFullPath(home),Path.GetFullPath(home)))
            {
                w.busy=true;
                test(!w.CanLeave(),"launcher stays open while committing");
                w.observing=true;
                test(w.CanLeave(),"read-only inspection permits navigation");
                w.observing=false;w.busy=false;
                test(w.CanLeave(),"launcher close restored");
            }
            using (var w = CreatePreview(home, "installed"))
            {
                test(!w.apply.Enabled && w.apply.Text == "Уже установлено", "no repeat download");
                test(w.restore.Enabled && w.restore.Text.Contains("Удалить") && w.restore.Text.Contains("английскую"), "local restore available");
                test(w.refresh.Right < w.restore.Left, "uninstall and check separated");
                test(w.content.Phase==RadioPhase.Done&&w.content.Percent==100,"confirmed installation only");
            }
            using (var w = CreatePreview(home, "no-backup"))
                test(w.content.Title.Contains("Нужна копия") && w.restore.Enabled && !w.apply.Enabled && w.restore.Text.Contains("Выбрать") && w.content.Note.Contains(".nfs"), "select originals");
            using (var w = CreatePreview(home, "unsupported"))
                test(!w.apply.Enabled && !w.restore.Enabled, "unsupported");
            using (var w = CreatePreview(home, "cleanup"))
            {
                test(w.apply.Enabled && w.restore.Enabled && w.restore.Text.Contains("Очистить"),"cache cleaning after interruption");
                test(w.refresh.Right < w.restore.Left && w.restore.Right < w.apply.Left,"three actions separated");
            }
            using (var w = CreatePreview(home, "running"))
            {
                test(!w.apply.Enabled && w.apply.Text == "Закройте игру", "running");
                test(w.content.Phase==RadioPhase.Locked&&w.content.Percent<0,"no false success in locked state");
            }
            using (var w = CreatePreview(home, "downloading"))
            {
                test(w.apply.Enabled && w.apply.Text == "Отменить загрузку", "can cancel");
                w.CancelTransfer();
                test(w.transfer == null && !w.busy && w.apply.Enabled, "cancelled preview resets controls");
            }
            using(var w=CreatePreview(home,"downloading"))
            {
                test(w.content.Percent==42 && w.content.Speed=="8,4 МБ/с" && w.content.Remaining=="Ещё 12 с","download rate and ETA");
                test(w.content.Amount=="68,4 из 162,9 МБ","size format");
                test(w.diagnostics.Enabled,"journal during download");
                w.ToggleDiagnostics();test(w.diagnosticsOpen&&w.report.Text.Contains("42 %"),"live log");
                w.ToggleDiagnostics();
                var token=w.transfer;
                w.UpdateProgress(token,"download",EngineerBanks.PackBytes-1,19.3);
                test(w.content.Percent==99,"not 100 before last byte");
                w.UpdateProgress(token,"download",EngineerBanks.PackBytes,19.4);
                test(w.content.Percent==100 && w.content.Speed=="","complete");
                w.UpdateProgress(token,"verify",EngineerBanks.PackBytes,19.5);
                test(w.content.Percent<0 && w.content.Step==1,"indeterminate verification");
                w.CancelTransfer();
                w.UpdateProgress(token,"download",1,20);
                test(w.content.Phase==RadioPhase.Stopped,"drop stale callback");
            }
            var rate=new RadioRate(10000000);
            rate.Observe(0,0);rate.Observe(1048576,1);
            test(rate.Speed(1)=="1,0 МБ/с"&&rate.Left(1)=="Ещё 9 с","monotonic estimator");
            test(rate.Speed(5)==""&&rate.Left(5)==""&&rate.Stalled(5),"hide stale rate");
            rate.Observe(0,6);
            test(!rate.Stalled(6)&&rate.Speed(6)=="","restart resets estimate");
            using(var w=CreatePreview(home,"radio"))
            {
                w.StartDemo(.42);
                test(w.demo && w.preview && w.transfer!=null,"offline demo");
                test(w.content.Percent==42,"demo entry at 42 percent");
                w.DemoAt(20);test(w.content.Phase==RadioPhase.Verify,"demo verification");
                w.DemoAt(23);test(w.content.Step==2,"demo backup");
                w.DemoAt(26);test(w.content.Step==3,"demo install");
                w.DemoAt(28);test(w.content.Percent==100 && !w.busy,"demo completed");
                w.DemoAt(31);test(w.content.Phase==RadioPhase.Download && w.content.Percent==5,"demo loops");
            }
            test(Math.Abs(TeamRadio.Seconds-2.43)<.002,"embedded reference length");
            var envelope=TeamRadio.Envelope(159);
            test(envelope.Length==159&&Array.Exists(envelope,delegate(float height){return height>29;}),"waveform from PCM");
            using(var w=CreatePreview(home,"cached")){
                test(w.usage.Verified&&w.usage.Remaining==0&&w.apply.Text=="Установить из кэша","offline action");
                test(w.restore.Enabled&&w.restore.Text=="Очистить файлы","cache removal independent");
                test(w.Footprint(w.state).Contains("Кэш")&&w.Footprint(w.state).Contains("В игре"),"actual disk categories");
            }
            using(var w=CreatePreview(home,"resume")){
                test(w.apply.Text=="Продолжить"&&w.usage.Remaining==EngineerBanks.PackBytes-73400320,"resume action");
                test(w.apply.Visible&&w.apply.Enabled,"retry enabled");
            }
            using(var w=CreatePreview(home,"remove")){
                test(w.Asking&&w.offlineCopy.Visible&&!w.offlineCopy.Checked&&!w.content.Visible,"explicit retain choice");
                w.offlineCopy.Checked=true;
                w.Answer(false);
                test(!w.Asking&&!w.offlineCopy.Visible&&w.state.Installed,"cancel uninstall");
            }
            using(var w=CreatePreview(home,"restored"))
                test(w.content.Undo&&w.content.Step==3&&w.apply.Enabled,"English restored state");
            using(var w=CreatePreview(home,"supported")){
                bool called=false;
                w.ConnectChecks(delegate{called=true;});
                test(w.refresh.AccessibleName=="Проверить всё"&&w.refresh.Text==w.refresh.AccessibleName,"garage entry point");
                w.refresh.PerformClick();test(called,"garage diagnostics not old status");
                w.AnimateHero(.27);test(w.heroTime==.27,"animated headset");
                w.AnimateHero(-1);test(w.heroTime<0,"static headset");
            }
            var f=new GarageFacts{Valid=true,SteamMatched=true,Configured="english",Mounted="japanese",
                AvailableBanks=3,Banks=new EngineerBankStatus{Installed=true,BackupVerified=true}};
            var report=GarageChecks.Evaluate(f,"");
            test(report.Rows.Count==6&&report.Rows[2].Code=="LAN-02","client download mismatch");
            test(report.Rows[3].Code=="AUD-OK"&&report.Rows[5].Code=="AIR-00","files versus live audio");
            f.OtherRunning=true;report=GarageChecks.Evaluate(f,"en");
            test(report.Rows[report.Focus].Code=="RUN-02","match active copy first");
            test(report.Rows[5].Code=="AIR-01"&&report.Rows[5].Advice.Contains("RUN-02"),"recommend specific action");
            f.ScanChanged=true;
            test(GarageChecks.Evaluate(f,"").Rows[0].Code=="DIR-05","changed during diagnosis");
            File.WriteAllText(result, "ENGINEER_VOICE_UI_PASS checks=" + checks +
                " host_calls=0 game_writes=false registry_writes=false\n", Encoding.UTF8);
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(result, "ENGINEER_VOICE_UI_FAIL " + SafeDetail(ex.Message) + "\n", Encoding.UTF8);
            return 1;
        }
    }
}
