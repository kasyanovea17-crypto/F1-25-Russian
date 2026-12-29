using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyFileVersion("0.33.2.10")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.33.2-r10")]
[assembly: System.Reflection.AssemblyProduct("F1 25 на русском · Гараж")]




// Preparation runs entirely in process. For a write operation on a non-elevated
// desktop, ask Windows to run this same executable with a fixed action and nonce.
// Validate the returned action, path, selected variant, stages, result and exit code.
static class TextEngineBridge {
 internal sealed class Outcome {internal int Code;internal string Output;internal Exception DiagnosticError;internal string NativeStages;}
 internal static bool Mutation(string action){if(action!="prepare"&&action!="install"&&action!="restore")throw new ArgumentException("Неизвестная операция установки.");return action!="prepare";}
 static void NoLinks(string path){string cursor=Path.GetFullPath(path);while(!String.IsNullOrEmpty(cursor)){if((File.Exists(cursor)||Directory.Exists(cursor))&&(File.GetAttributes(cursor)&FileAttributes.ReparsePoint)!=0)throw new IOException("Ссылка в пути установки отклонена: "+cursor);cursor=Path.GetDirectoryName(cursor);}}
 internal sealed class RuntimeLease:IDisposable {
  readonly List<FileStream> streams=new List<FileStream>();
  static readonly string[,] Pins=new string[,]{{"NativeText.cs","bbe59d0f65ba9ff44894b0afe4ffcca688c087d0604506cea35ea3a25bdcf111"},{"CatalogFeed.cs","6c268aaf7bd90025f0337c1ee426aed2b6c8bf74c32dd2d5cc25e995d49f7c40"},{"updates/catalog-seed.signed","e8bc2751cdc3e434fb2d6ffc6ff62b78313b3d9f6729f4b7f7c7567bad373f37"},{"Compatibility.cs","b033a17999d2781f333b300afc0645c0e72aa54a632ea481fcd37ed68e61c3f0"}};
  FileStream Hold(string home,string relative,long maximum){
   string full=Path.GetFullPath(Path.Combine(home,relative));if(!full.StartsWith(Path.GetFullPath(home).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Файл вышел из папки комплекта.");NoLinks(full);
   var stream=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read);streams.Add(stream);if(stream.Length<=0||stream.Length>maximum)throw new IOException("Размер файла комплекта не прошёл проверку: "+relative);return stream;
  }
  static string Hash(FileStream stream){using(var hash=System.Security.Cryptography.SHA256.Create()){string value=BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();stream.Position=0;return value;}}
  internal RuntimeLease(string home,string action="prepare"){try{
   Mutation(action);
   for(int n=0;n<Pins.GetLength(0);n++)if(Hash(Hold(home,Pins[n,0],4194304))!=Pins[n,1])throw new IOException("[PACKAGE_INTEGRITY] Модуль установки изменён: "+Pins[n,0]);
   Hold(home,"manifest.json",262144);var manifest=Updates.Read(Path.Combine(home,"manifest.json"));object raw;
   if(Updates.InstallContractHash(manifest)!="642c610a4c563ed360527e56de638d009bcd15157a3ad92de4faf59a180853ad")throw new InvalidDataException("[PACKAGE_INTEGRITY] Описание установки изменено. Операция остановлена.");
   Updates.ValidateMutableText(manifest,"0.15.6","96b28cbdbb82508b66c6ccc6c829501561237895d9c622512e169d5e66022161",new string[]{"8b39a89c1b88a7b4fead950e5ade103e4f0905ac38d19bb41376575488dd3347","d4c577bdc47540bd32f17c5f63045afd92445d41cad1cd9ddce4150e940db78d","1cf0970adfdf681b0d6e6a0501943106de2f010c241dad6f846143242d760c94","5b1a60cb2295794104144e3e40630b2472883ec1f077e261cd3f7852d81e9d7f","8c06bf5882fb185b4864f8e412f2de6d8bd6eb5087e88c99626113b489fee6fa","1dbf258f4707857fd37414f680dcdd54167ca89b4d0f6b4f99a40f32740d13e8","cfe0a0bb5db47707c9822572c62fcf206d351a9f2cef82a999777c449aac905e","6a3b951d07d3b77dfdced827e0d1422dfa49bc82868c5101075153a7ef84fe7e","e121be4a39a786c8e28a64fd190bf17e2a02b68140b1b28adcae81eee9da1c05","1f6c91f1cc7d1ffa13508e74ca08e65d504f8288f5fa98208794372c788e112b","45199bc7188adabce90453509bdab95b1fcfa2f41ad5092a859f815f105a50cb"});
   if(action=="restore")return; // Restore reads verified game backups, not installation payloads.
   if(!manifest.TryGetValue("payload",out raw)||!(raw is Dictionary<string,object>))throw new InvalidDataException("В комплекте отсутствует список ресурсов.");
   var payload=(Dictionary<string,object>)raw;if(payload.Count<1||payload.Count>64)throw new InvalidDataException("Неверный размер списка ресурсов.");
   foreach(var item in payload){string hash=Convert.ToString(item.Value);if(!Regex.IsMatch(item.Key,@"^[a-zA-Z0-9][a-zA-Z0-9._-]{0,100}$")||!Regex.IsMatch(hash,@"^[a-f0-9]{64}$"))throw new InvalidDataException("Неверное описание ресурса.");if(Hash(Hold(home,"payload/"+item.Key,67108864))!=hash)throw new InvalidDataException("Комплект повреждён: "+item.Key);}
   Updates.ValidateLanguage(Path.Combine(home,"payload","language-original-names.lng"),Path.Combine(home,"payload","language.lng"));
  }catch{Dispose();throw;}}
  public void Dispose(){foreach(var stream in streams)stream.Dispose();streams.Clear();}
 }
 static bool Elevated(){
  using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent())
   return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
 }
 static string ReplyPath(string id){
  if(!Regex.IsMatch(id??"",@"\A[a-f0-9]{32}\z"))throw new InvalidDataException("Неверный идентификатор установки.");
  string dir=Path.Combine(Path.GetFullPath(Path.GetTempPath()),"F1RU-Text-"+id);
  string file=Path.Combine(dir,"result.json");
  NativeText.NoLinks(file);
  if(!Directory.Exists(dir)||File.Exists(file)||Directory.Exists(file))
   throw new IOException("Проверьте учётную запись в запросе Windows: нет отдельной папки результата.");
  return file;
 }
 internal static ProcessStartInfo StartInfo(string home,string action,string game,string variant,string id){
  if(!Mutation(action))return null;
  if(!TranslationVariants.Valid(variant)||!Regex.IsMatch(id??"",@"\A[a-f0-9]{32}\z"))
   throw new ArgumentException("Неверные параметры установки.");
  string path=NativeText.GameDirectory(game);
  string program=Path.GetFullPath(typeof(TextEngineBridge).Assembly.Location);
  if(!String.Equals(Path.Combine(GameTextProfiles.CanonicalPath(home),"Launcher.exe"),program,StringComparison.OrdinalIgnoreCase))
   throw new InvalidDataException("Нужно открыть лаунчер из папки комплекта.");
  NativeText.NoLinks(program);
  string arguments="--text-commit "+action+" "+variant+" "+MaxVoiceWindow.Quote(path)+" "+id;
  return new ProcessStartInfo(program,arguments){UseShellExecute=true,Verb="runas",WorkingDirectory=Path.GetDirectoryName(program)};
 }
 // The privileged entry accepts a fixed operation and a nonce, never a command,
 // script, package directory, result path or an untrusted file list.
 internal static int Commit(string[] args){
  if(args==null||args.Length!=5||args[0]!="--text-commit"||(args[1]!="install"&&args[1]!="restore")||
     !TranslationVariants.Valid(args[2])||!Regex.IsMatch(args[4]??"",@"\A[a-f0-9]{32}\z"))return 2;
  try{
   if(!Elevated())return 5;
   string file=ReplyPath(args[4]),game=NativeText.GameDirectory(args[3]);
   string home=AppDomain.CurrentDomain.BaseDirectory;
   var stages=new List<string>();
   var outcome=NativeText.Run(home,args[1],game,args[2],delegate(string tag,string label){stages.Add(tag);});
   var data=new {schema=1,action=args[1],gamePath=game,translation=args[2],exitCode=outcome.Code,output=outcome.Output,stages=stages};
   byte[] bytes=new UTF8Encoding(false,true).GetBytes(new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=1048576}.Serialize(data));
   if(bytes.Length>1048576||!String.Equals(file,ReplyPath(args[4]),StringComparison.OrdinalIgnoreCase))return 1;
   using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
    stream.Write(bytes,0,bytes.Length);stream.Flush(true);
   }
   return outcome.Code;
  }catch(UnauthorizedAccessException){return 5;}catch(Exception){return 1;}
 }
 internal static int RestoreOriginal(string[] args){
  if(args==null||args.Length<1||args.Length>2||args[0]!="--restore-original")return 2;
  const string title="F1 25 · Возврат оригинала";
  try{
   string path;
   if(args.Length==2)path=args[1];
   else using(var picker=new FolderBrowserDialog{Description="Выберите папку F1 25 с файлом F1_25.exe",ShowNewFolderButton=false}){
    if(picker.ShowDialog()!=DialogResult.OK)return 1223;
    path=picker.SelectedPath;
   }
   path=NativeText.GameDirectory(path);
   if(MessageBox.Show("Вернуть оригинальные текст и шрифты в этой папке?\n\n"+path+"\n\nОзвучка не изменится.",title,
      MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return 1223;
   Outcome outcome=Execute(AppDomain.CurrentDomain.BaseDirectory,"restore",path,TranslationVariants.Russian);
   MessageBox.Show(outcome.Code==0?"Оригинал восстановлен.":outcome.Output,title,MessageBoxButtons.OK,
      outcome.Code==0?MessageBoxIcon.Information:MessageBoxIcon.Error);
   return outcome.Code;
  }catch(Exception ex){MessageBox.Show(StartupDiagnostics.Message(ex),title,MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
 }
 internal static Outcome ParseResult(string file,string action,string game,string variant,int code){
  NoLinks(file);if(!File.Exists(file))throw new IOException(SupportDiagnostics.MissingResult(code));
  if(new FileInfo(file).Length>1048576)throw new InvalidDataException("Отчёт установки слишком велик.");
  var json=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=1048576};Dictionary<string,object> data;
  try{data=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(file,Encoding.UTF8));}catch(ArgumentException ex){throw new InvalidDataException("Ответ установки не является корректным JSON.",ex);}catch(InvalidOperationException ex){throw new InvalidDataException("Ответ установки не является корректным JSON.",ex);}
  object schema,reportedAction,reportedGame,reportedVariant,reportedCode,reportedOutput;
  if(data==null||!data.TryGetValue("schema",out schema)||!(schema is int)||(int)schema!=1||!data.TryGetValue("action",out reportedAction)||!(reportedAction is string)||!data.TryGetValue("gamePath",out reportedGame)||!(reportedGame is string)||!data.TryGetValue("translation",out reportedVariant)||!(reportedVariant is string)||!data.TryGetValue("exitCode",out reportedCode)||!(reportedCode is int)||!data.TryGetValue("output",out reportedOutput)||!(reportedOutput is string))throw new InvalidDataException("В ответе установки отсутствуют обязательные поля либо неверны их типы.");
  string reportedPath;try{reportedPath=GameTextProfiles.CanonicalPath((string)reportedGame);}catch(ArgumentException ex){throw new InvalidDataException("Путь результата установки повреждён.",ex);}
  if((string)reportedAction!=action||(string)reportedVariant!=variant||!String.Equals(reportedPath,GameTextProfiles.CanonicalPath(game),StringComparison.OrdinalIgnoreCase)||(int)reportedCode!=code||(code!=0&&code!=1&&code!=3&&code!=5))throw new InvalidDataException("Ответ установки не соответствует выбранной операции.");
  string output=(string)reportedOutput;if(output.Length>262144)throw new InvalidDataException("Журнал установки повреждён.");
  if(code==0&&!Regex.IsMatch(output,@"(?m)^"+action.ToUpperInvariant()+@" PASS;"))throw new InvalidDataException("Модуль не подтвердил завершение операции.");
  object rawStages;var stages=new List<string>();
  if(data.TryGetValue("stages",out rawStages)){
   var values=rawStages as System.Collections.IEnumerable;
   if(values==null||values is string)throw new InvalidDataException("Неверные этапы операции.");
   foreach(object step in values){
    string value=step as string;
    if(stages.Count>=24||!Regex.IsMatch(value??"",@"\Anative\.[a-z]{1,24}\z"))throw new InvalidDataException("Неверный этап операции.");
    stages.Add(value);
   }
  }
  return new Outcome{Code=code,Output=output,NativeStages=String.Join(" → ",stages.ToArray())};
 }
 static void Cleanup(string owned){try{string full=Path.GetFullPath(owned),parent=Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');if(!String.Equals(Path.GetDirectoryName(full),parent,StringComparison.OrdinalIgnoreCase)||!Regex.IsMatch(Path.GetFileName(full),@"^F1RU-Text-[a-f0-9]{32}$"))return;NoLinks(full);string result=Path.Combine(full,"result.json");NoLinks(result);if(File.Exists(result))File.Delete(result);if(Directory.Exists(full)&&Directory.GetFileSystemEntries(full).Length==0)Directory.Delete(full);}catch(IOException){}catch(UnauthorizedAccessException){}}
 internal static Outcome Execute(string home,string action,string game,string variant){
  string operation=SupportDiagnostics.Begin("text",action,game);int observedExit=-1;
  try{var result=ExecuteCore(home,action,game,variant,operation,ref observedExit);SupportDiagnostics.End(operation,observedExit,result.Output,result.DiagnosticError);return result;}
  catch(Exception ex){SupportDiagnostics.End(operation,observedExit,"Текстовая операция остановлена.",ex);throw;}
 }
 static Outcome ExecuteCore(string home,string action,string game,string variant,string operation,ref int observedExit){
  bool mutation=Mutation(action);
  Action<string,string> notify=(tag,message)=>SupportDiagnostics.Stage(operation,tag,message);
  notify("package.verify","Проверка комплекта и профиля: "+variant+" · C# / r10");
  if(!mutation||Elevated()){
   var direct=NativeText.Run(home,action,game,variant,notify);
   observedExit=direct.Code;
   return direct;
  }
  string owned=null;
  try{
   using(var lease=new RuntimeLease(home,action)){
    string id=Guid.NewGuid().ToString("N");
    var start=StartInfo(home,action,game,variant,id);
    string dir=Path.Combine(Path.GetFullPath(Path.GetTempPath()),"F1RU-Text-"+id);
    NativeText.NoLinks(dir);
    if(File.Exists(dir)||Directory.Exists(dir))throw new IOException("Папка результата уже существует.");
    Directory.CreateDirectory(dir);owned=dir;
    string result=ReplyPath(id);
    notify("windows.consent","Ожидается подтверждение Windows.");
    using(var process=Process.Start(start)){
     if(process==null)throw new IOException("Windows не вернула процесс установки.");
     notify("native.wait","Выполняется операция с текстом. Ожидается результат.");
     process.WaitForExit();
     observedExit=process.ExitCode;
     notify("result.validate","Код процесса: "+observedExit);
     var outcome=ParseResult(result,action,game,variant,observedExit);
     if(!String.IsNullOrEmpty(outcome.NativeStages))notify("native.summary","Этапы модуля: "+outcome.NativeStages);
     return outcome;
    }
   }
  }catch(System.ComponentModel.Win32Exception ex){
   if(ex.NativeErrorCode!=1223)throw;
   observedExit=1223;
   return new Outcome{Code=1223,DiagnosticError=ex,Output="ОШИБКА: Запрос Windows отменён. Изменение файлов не начато."};
  }finally{if(owned!=null)Cleanup(owned);}
 }
}

static class Theme {
 public static readonly Color Background=Color.FromArgb(17,19,21),Surface=Color.FromArgb(25,28,32),Ink=Color.FromArgb(244,245,245),Muted=Color.FromArgb(157,164,170),Line=Color.FromArgb(48,53,59),Accent=Color.FromArgb(227,38,46);
}
static class Shape {
 public static GraphicsPath Round(Rectangle r,int radius){var p=new GraphicsPath();int d=Math.Max(2,Math.Min(radius*2,Math.Min(r.Width,r.Height)));p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;}
}
static class Glyphs {
 static readonly PrivateFontCollection fonts=new PrivateFontCollection();
 public static void Load(string home){if(fonts.Families.Length==0)fonts.AddFontFile(Path.Combine(home,"assets","bootstrap-icons.ttf"));}
 public static void Draw(Graphics g,int glyph,float size,Rectangle box,Color color){if(glyph==-1)glyph=0xf611;if(fonts.Families.Length==0)return;using(var f=new Font(fonts.Families[0],size,FontStyle.Regular,GraphicsUnit.Pixel))using(var b=new SolidBrush(color))using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})g.DrawString(char.ConvertFromUtf32(glyph),f,b,box,fmt);}
}
sealed class Card : Panel {
 public int Radius=12;
 public Card(){DoubleBuffered=true;BackColor=Theme.Surface;}
 protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);if(Width>24&&Height>24){var old=Region;using(var p=Shape.Round(ClientRectangle,Radius))Region=new Region(p);if(old!=null)old.Dispose();}}
 protected override void OnPaintBackground(PaintEventArgs e){e.Graphics.Clear(BackColor);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var p=Shape.Round(new Rectangle(0,0,Width-1,Height-1),Radius))using(var pen=new Pen(Theme.Line))e.Graphics.DrawPath(pen,p);RaceMotion.Frame(e.Graphics,Name,Width);}
}
sealed class ModalShade : Panel {
 public Bitmap Backdrop;
 public ModalShade(){DoubleBuffered=true;BackColor=Theme.Background;}
 protected override void OnPaintBackground(PaintEventArgs e){if(Backdrop!=null)e.Graphics.DrawImage(Backdrop,ClientRectangle);else base.OnPaintBackground(e);using(var b=new SolidBrush(Color.FromArgb(175,0,0,0)))e.Graphics.FillRectangle(b,ClientRectangle);}
 protected override void Dispose(bool disposing){if(disposing&&Backdrop!=null){Backdrop.Dispose();Backdrop=null;}base.Dispose(disposing);}
}
sealed class DarkMenuRenderer : ToolStripProfessionalRenderer {
 protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Theme.Surface);}
 protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){using(var b=new SolidBrush(e.Item.Selected?Color.FromArgb(45,49,55):Theme.Surface))e.Graphics.FillRectangle(b,new Rectangle(Point.Empty,e.Item.Size));}
 protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){e.TextColor=e.Item.Enabled?Theme.Ink:Theme.Muted;base.OnRenderItemText(e);}
 protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){using(var p=new Pen(Theme.Line))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);}
}
sealed class UiButton : Button {
 public int Glyph;public bool Selected,Navigation,Primary;public bool Contact=false;public Color Brand=Color.Black;bool hover;
 public UiButton(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;UseVisualStyleBackColor=false;BackColor=Theme.Surface;ForeColor=Theme.Ink;}
 protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
 protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;var saved=g.Save();
  if(Parent!=null){
   if(Parent is Launcher||Parent.BackgroundImage!=null||Parent.BackColor.A<255){
    g.SetClip(ClientRectangle,CombineMode.Intersect);g.TranslateTransform(-Left,-Top);
    InvokePaintBackground(Parent,new PaintEventArgs(g,new Rectangle(Left,Top,Width,Height)));
   }else using(var background=new SolidBrush(Parent.BackColor))g.FillRectangle(background,ClientRectangle);
  }
  g.Restore(saved);g.SmoothingMode=SmoothingMode.AntiAlias;
  Color bg=!Enabled?Color.FromArgb(38,41,45):Primary?(hover?Color.White:Color.FromArgb(242,243,243)):Navigation?(hover||Selected?Color.FromArgb(42,46,51):Color.Transparent):(hover||Selected?Color.FromArgb(47,52,58):Color.FromArgb(34,38,43));
  bool race=Parent!=null&&RaceMotion.RacePage(Parent.Name);
  if(race&&Primary&&Enabled)bg=hover?Color.FromArgb(245,34,55):Color.FromArgb(214,23,46);
  var bounds=new Rectangle(0,0,Math.Max(1,Width-1),Math.Max(1,Height-1));
  using(var p=Shape.Round(bounds,6)){using(var b=new SolidBrush(bg))g.FillPath(b,p);if(!Navigation&&!Primary)using(var pen=new Pen(Theme.Line))g.DrawPath(pen,p);if(Primary&&Enabled&&!race){var savedClip=g.Save();g.SetClip(p);using(var edge=new SolidBrush(Theme.Accent))g.FillRectangle(edge,Width-4,0,4,Height);g.Restore(savedClip);}}
  Color fg=!Enabled?Color.FromArgb(116,122,129):Primary?Color.FromArgb(19,21,23):Theme.Ink;
  if(race)fg=!Enabled?Color.FromArgb(154,161,174):Color.White;
  if(Glyph!=0)Glyphs.Draw(g,Glyph,Math.Max(16,Font.SizeInPoints*1.65f),Text.Length==0?ClientRectangle:new Rectangle(12,0,25,Height),fg);
  TextRenderer.DrawText(g,Text,Font,new Rectangle(Glyph!=0?43:12,0,Width-(Glyph!=0?53:24),Height),fg,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|(Navigation?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
  if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-9,Height-9),Primary&&!race?Color.Black:Theme.Ink,bg);
 }
}

sealed partial class Launcher : Form {
 readonly string home=AppDomain.CurrentDomain.BaseDirectory;
 readonly Color muted=Theme.Muted,accent=Theme.Accent,green=Color.FromArgb(84,206,105);
 readonly ToolTip contactTips=new ToolTip();readonly Dictionary<string,Panel> pages=new Dictionary<string,Panel>();
 const string TelegramUrl="https://t.me/Arete_Eudaimonia_Ataraxia",SteamUrl="https://steamcommunity.com/profiles/76561198993070335/",MailUrl="mailto:sobesednik617@gmail.com",GuideUrl="https://steamcommunity.com/sharedfiles/filedetails/?id=3800786076";
 TextBox path,logBox;CheckBox ready,installUpdate;Button prepare,install,restore,browse,help,details,saveReport,errorReport,closeButton,minimize,checkUpdate,applyUpdate,recoverUpdate,downloadRelease;
 bool reportBusy;
 Label statusTitle,statusText,phase,packageVersion,updateMessage;ProgressBar progress;bool busy,prepared;Image backdrop;TextUpdate candidate;GameTextProfile detectedProfile;
 ComboBox translation;Label translationHint;string translationPreferencePath;
 ComboBox voice;Label voiceStatus,voiceSummary;Button voiceSteam,voiceRefresh,engineerVoiceButton;bool testing;string voicePreferencePath;
 string lastLog="Операции ещё не выполнялись. Игра автоматически не запускается.";string currentPage="install";
 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool ReleaseCapture();
 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);

 ModalShade shade;Panel header,footer;Button settingsButton,voiceButton,moreButton,folderButton,installCancel,restoreCancel,journal;ComboBox settingsVoice;TextBox dialogStatus;Label errorHint,operationTitle,successText,settingsPathError;ContextMenuStrip moreMenu;Image headerMark;bool installed,changingVoice,overlayOpen,previewPending,loadingFolder,folderAmbiguous;string folderPreferencePath;Control returnFocus;
 Launcher(bool testMode){
  testing=testMode;string prefs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Karsvein","F1RU");translationPreferencePath=Path.Combine(prefs,"text-variant.txt");voicePreferencePath=Path.Combine(prefs,"voice-language.txt");folderPreferencePath=Path.Combine(prefs,"game-folder.txt");
  Glyphs.Load(home);Text="F1 25 · На русском · 0.33.2-r10 · Гараж";AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(960,640);FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.CenterScreen;BackColor=Theme.Background;ForeColor=Theme.Ink;Font=new Font("Segoe UI",10.5f);DoubleBuffered=true;KeyPreview=true;
  string hero=Path.Combine(home,"assets","redesign","hero-branded.png"),mark=Path.Combine(home,"assets","redesign","header-source.jpg");if(File.Exists(hero))using(var image=Image.FromFile(hero))backdrop=new Bitmap(image);if(File.Exists(mark))using(var image=Image.FromFile(mark))headerMark=new Bitmap(image);
  header=new Panel{Bounds=new Rectangle(0,0,960,48),BackColor=Theme.Background};Controls.Add(header);header.Paint+=(a,e)=>{var saved=e.Graphics.Save();e.Graphics.ScaleTransform(header.Width/960f,header.Height/48f);if(headerMark!=null)e.Graphics.DrawImage(headerMark,new Rectangle(34,16,118,18),54,26,188,29,GraphicsUnit.Pixel);using(var pen=new Pen(accent))e.Graphics.DrawLine(pen,171,16,171,34);e.Graphics.Restore(saved);};header.MouseDown+=DragWindow;
  careButton=ButtonAt(header,"Состояние игры",348,7,166,34,false);
  ((UiButton)careButton).Navigation=true;careButton.Click+=(a,e)=>ShowPage("care");
  voiceButton=ButtonAt(header,"Озвучка",520,7,124,34,false,0xf611);((UiButton)voiceButton).Navigation=true;voiceButton.Click+=(a,e)=>ShowPage("voice");
  settingsButton=ButtonAt(header,"Параметры",650,7,140,34,false,0xf3e5);((UiButton)settingsButton).Navigation=true;settingsButton.Click+=(a,e)=>ShowPage("settings");
  moreButton=ButtonAt(header,"Ещё",797,7,70,34,false);((UiButton)moreButton).Navigation=true;moreButton.Click+=(a,e)=>moreMenu.Show(moreButton,new Point(0,moreButton.Height));
  minimize=ButtonAt(header,"",875,8,34,32,false,0xf2ea);((UiButton)minimize).Navigation=true;minimize.AccessibleName="Свернуть";minimize.Click+=(a,e)=>WindowState=FormWindowState.Minimized;
  closeButton=ButtonAt(header,"",917,8,34,32,false,0xf659);((UiButton)closeButton).Navigation=true;closeButton.AccessibleName="Закрыть";closeButton.Click+=(a,e)=>Close();
  moreMenu=new ContextMenuStrip{BackColor=Theme.Surface,ForeColor=Theme.Ink,Renderer=new DarkMenuRenderer(),ShowImageMargin=false,Font=Font,Padding=new Padding(6)};
  foreach(var entry in new[]{new[]{"Обновления","updates"},new[]{"Вернуть оригинал","restore"},new[]{"Инструкция","help"},new[]{"Журнал операций","log"},new[]{"О проекте и контакты","about"}}){string target=entry[1];var item=new ToolStripMenuItem(entry[0]){Padding=new Padding(12,7,12,7)};item.Click+=(a,e)=>ShowPage(target);moreMenu.Items.Add(item);}
  help=ButtonAt(this,"Инструкция",32,494,144,38,false,0xf444);((UiButton)help).Navigation=true;help.Click+=(a,e)=>ShowPage("help");
  journal=ButtonAt(this,"Журнал",190,494,120,38,false,0xf194);((UiButton)journal).Navigation=true;journal.Click+=(a,e)=>ShowPage("log");
  footer=new Panel{Bounds=new Rectangle(0,546,960,94),BackColor=Theme.Background};Controls.Add(footer);footer.Paint+=(a,e)=>{using(var pen=new Pen(Theme.Line))e.Graphics.DrawLine(pen,0,0,footer.Width,0);};
  phase=LabelAt(footer,"",34,31,10,10,10.5f,FontStyle.Regular,green);phase.BackColor=accent;using(var circle=Shape.Round(new Rectangle(0,0,10,10),5))phase.Region=new Region(circle);
  statusTitle=LabelAt(footer,"Выберите папку игры",60,25,355,25,12,FontStyle.Bold,Theme.Ink);statusTitle.AutoEllipsis=true;
  statusText=LabelAt(footer,"Русский текст · Steam / EA app",60,53,355,24,10.5f,FontStyle.Regular,muted);statusText.AutoEllipsis=true;
  folderButton=ButtonAt(footer,"Папка игры",450,25,190,39,false,0xf3d8);((UiButton)folderButton).Navigation=true;folderButton.Click+=(a,e)=>ShowPage("settings");
  prepare=ButtonAt(footer,"Проверить игру",676,19,260,49,true);prepare.Font=new Font("Segoe UI",13,FontStyle.Bold);prepare.Click+=(a,e)=>PrimaryAction();
  shade=new ModalShade{Bounds=new Rectangle(0,0,960,640),Visible=false,TabStop=false};Controls.Add(shade);
  pages["install"]=new Panel();BuildInstall();LoadGameFolder();BuildVoice();BuildUpdates();BuildRestore();BuildHelp();BuildLog();BuildAbout();BuildResultPages();BuildCare();
  RefreshTranslation();RefreshVoice();RefreshVersions();ShowPage("install");RefreshControls();
  Activated+=(a,e)=>{if(!busy)RefreshVoice();};
  Shown+=(a,e)=>{
   if(!testing&&PendingUpdate){
    string recovery=SupportDiagnostics.Begin("text","startup.rollback","");
    try{
     string status=Updates.RecoverLocal(home);
     SupportDiagnostics.End(recovery,0,status.Length>0?status:"Для игровой операции требуется подтверждение.",null);
     if(status.Length>0){lastLog=logBox.Text=status;InvalidatePreparation();RefreshControls();}
    }catch(Exception ex){
     SupportDiagnostics.End(recovery,-1,"Возврат локального пакета остановлен.",ex);
     lastLog=logBox.Text=StartupDiagnostics.Message(ex);
     SetStatus("Нужно восстановление",lastLog,accent);ShowPage("error");return;
    }
   }
   if(path.Text.Length==0||folderAmbiguous)ShowPage("settings");
   else if(!testing&&ink!=null)ink.FirstLook();
   else if(!testing&&!PendingUpdate)ScanCare(true,false);
   else prepare.Focus();
   if(!testing&&autoProfiles.Checked)CheckProfiles();
  };
  if(!testing){
   SupportDiagnostics.SignedFont=delegate(bool old,string hash){return PackFeed.Load().KnownFont(old,hash);};
   OpenInk();InitWatch();
  }
 }
 void LoadGameFolder(){
  loadingFolder=true;
  try{
   if(testing){path.Text=@"C:\F1RU-UI-Test";return;}
   string saved="";
   try{if(File.Exists(folderPreferencePath)&&new FileInfo(folderPreferencePath).Length<=32768)saved=File.ReadAllText(folderPreferencePath).Trim();}catch(IOException){}catch(UnauthorizedAccessException){}
   var found=GameLocation.Find(saved,LaunchContext.Directory(home));path.Text=found.Path;
   folderAmbiguous=found.Ambiguous&&found.Source!=GameLocation.SavedSource;
   lastLog="Автоматический поиск папки F1 25\r\n"+found.Diagnostics;string discovery=SupportDiagnostics.Begin("launcher","game.discover",found.Path);SupportDiagnostics.End(discovery,0,lastLog,null);if(logBox!=null)logBox.Text=lastLog;
   if(path.Text.Length==0)SetStatus("Выберите папку игры","Автопоиск не нашёл установленную F1 25",muted);
   else if(folderAmbiguous)SetStatus("Найдено несколько установок","Выберите нужную папку в параметрах",accent);
   else{
    SetStatus(found.Source==GameLocation.SavedSource?"Папка игры выбрана":"Игра найдена",found.Source+" · проверьте совместимость",muted);
    if(found.Source!=GameLocation.SavedSource)try{SaveFolder();}catch(IOException ex){lastLog+="\r\nПуть не сохранён: "+ex.Message;}catch(UnauthorizedAccessException ex){lastLog+="\r\nПуть не сохранён: "+ex.Message;}
   }
  }catch(Exception ex){RecordUiFailure("game.discover",ex);path.Text="";lastLog="Автопоиск папки: "+ex.Message;SetStatus("Выберите папку игры","Укажите папку установленной F1 25",muted);}
  finally{loadingFolder=false;if(logBox!=null)logBox.Text=lastLog;}
 }
 void DragWindow(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left&&!busy){ReleaseCapture();SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero);}}
 Panel Page(string id,string title,int height=430,int width=560){var p=new Card{Bounds=new Rectangle((960-width)/2,(640-height)/2,width,height),Name=id,Visible=false};shade.Controls.Add(p);pages[id]=p;
  bool race=RaceMotion.RacePage(id);
  LabelAt(p,title,race?68:24,21,id=="error"?356:id=="success"?202:width-(race?124:80),32,17,FontStyle.Bold,Theme.Ink);var close=ButtonAt(p,"",width-50,18,30,30,false,0xf659);((UiButton)close).Navigation=true;close.AccessibleName="Закрыть: "+title;close.Click+=(a,e)=>ShowPage("install");return p;}
 void CaptureShade(){if(overlayOpen)return;if(shade.Backdrop!=null){shade.Backdrop.Dispose();shade.Backdrop=null;}var snapshot=new Bitmap(ClientSize.Width,ClientSize.Height);DrawToBitmap(snapshot,ClientRectangle);shade.Backdrop=snapshot;}
 void ShowPage(string id){
  if(!pages.ContainsKey(id)||busy&&id!="progress")return;
  MotionState(id);
  if(RoutePit(id))return;
  if(RouteGarage(id))return;
  if(RouteBoard(id))return;
  bool main=id=="install";if(!main&&!overlayOpen){var focused=FocusedChild(this);if(focused!=null)returnFocus=focused;CaptureShade();}
  if(id=="care"){
   careRepair.Enabled=careFonts.Enabled=!PendingUpdate&&path.Text.Trim().Length>0;
   if(!String.Equals(careGame,path.Text.Trim(),StringComparison.OrdinalIgnoreCase))careSummary.Text="Нажмите «Сравнить файлы» для выбранной папки.";
  }
  currentPage=id;foreach(var item in pages)if(item.Key!="install")item.Value.Visible=item.Key==id;overlayOpen=!main;shade.Visible=!main;if(overlayOpen)shade.BringToFront();RefreshControls();
  if(!main){
   shade.BringToFront();pages[id].BringToFront();if(id=="log")RenderJournal(false);
   Control focus=id=="settings"?(Control)path:id=="confirm"?(Control)installCancel:id=="restore"?restoreCancel:id=="updates"?(downloadRelease.Visible?(Control)downloadRelease:matchGame.Visible?matchGame:checkUpdate):null;
   if(focus!=null&&focus.CanSelect)focus.Select();else foreach(Control child in pages[id].Controls)if(child.Enabled&&child.CanSelect){child.Select();break;}
  }else if(returnFocus!=null&&returnFocus.CanFocus)returnFocus.Focus();else prepare.Focus();
 }
 static Control FocusedChild(Control root){if(root.Focused)return root;foreach(Control child in root.Controls)if(child.ContainsFocus||child.Focused){var found=FocusedChild(child);if(found!=null)return found;}return null;}
 void PrimaryAction(){if(busy)return;returnFocus=prepare;if(path.Text.Trim().Length==0){ShowPage("settings");return;}if(PendingUpdate){ShowPage("updates");return;}if(installed){ShowPage("updates");return;}if(!prepared){if(!testing)Run("prepare");return;}ShowPage("confirm");}
 ComboBox ComboAt(Control parent,int x,int y,int width,string name){var c=new ComboBox{Bounds=new Rectangle(x,y,width,32),DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(34,38,43),ForeColor=Theme.Ink,Font=Font,AccessibleName=name,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=25};parent.Controls.Add(c);c.DrawItem+=(a,e)=>{if(e.Index<0)return;using(var b=new SolidBrush((e.State&DrawItemState.Selected)!=0?Color.FromArgb(51,56,63):c.BackColor))e.Graphics.FillRectangle(b,e.Bounds);TextRenderer.DrawText(e.Graphics,c.Items[e.Index].ToString(),c.Font,new Rectangle(e.Bounds.X+8,e.Bounds.Y,e.Bounds.Width-14,e.Bounds.Height),Theme.Ink,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);};return c;}
 void BrowseFolder(){if(busy||testing)return;using(var d=new FolderBrowserDialog()){d.Description="Выберите папку установленной F1 25 (с game.dat и F1_25.exe)";if(Directory.Exists(path.Text))d.SelectedPath=path.Text;if(d.ShowDialog(this)==DialogResult.OK)path.Text=d.SelectedPath;}}
 TextBox careSummary;
 Button careRepair,careFonts,careOnline,careButton;
 CheckBox autoProfiles;
 Label onlineState;
 bool onlineBusy;
 string careGame="";
 SupportDiagnostics.CareSnapshot careSnapshot;
 bool careFailed;
 void ChooseCareFonts(){
  if(busy||PendingUpdate||path.Text.Trim().Length==0)return;
  try{FontChoice.Show(this,home,path.Text.Trim(),testing);}
  catch(Exception ex){RecordUiFailure("fonts.open",ex);MessageBox.Show(this,ex.Message,"Шрифты");}
  if(!testing){InvalidatePreparation();ScanCare(false,false);}
 }
 void SaveAutoProfiles(){
  if(testing)return;
  try{
   SupportDiagnostics.SetOnline(autoProfiles.Checked);
   if(autoProfiles.Checked)CheckProfiles();
   else onlineState.Text="Автопроверка отключена. Локальный каталог сохранён.";
  }catch(Exception ex){autoProfiles.Checked=SupportDiagnostics.OnlineEnabled();onlineState.Text=ex.Message;}
 }
 void BuildCare(){
  var p=Page("care","Состояние игры",566,760);
  LabelAt(p,"Сравнение при запуске и по кнопке. Подробности прошлых проверок — в журнале.",24,64,712,30,10,FontStyle.Regular,muted);
  careSummary=new TextBox{Bounds=new Rectangle(24,100,712,220),ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,WordWrap=true,BackColor=Theme.Background,ForeColor=Theme.Ink,BorderStyle=BorderStyle.FixedSingle,AccessibleName="Изменения файлов",Text="Выберите папку игры и нажмите «Сравнить файлы»."};p.Controls.Add(careSummary);
  ButtonAt(p,"Сравнить файлы",24,334,208,40,false).Click+=(s,e)=>ScanCare(false,false);
  careRepair=ButtonAt(p,"Исправить проблемы",242,334,260,40,true);
  careRepair.Click+=(s,e)=>ScanCare(false,true);
  careFonts=ButtonAt(p,"Шрифты",512,334,224,40,false);
  careFonts.Click+=(s,e)=>ChooseCareFonts();
  autoProfiles=new CheckBox{Bounds=new Rectangle(24,395,470,30),Text="При запуске проверять подписанные профили на GitHub",Checked=!testing&&SupportDiagnostics.OnlineEnabled(),ForeColor=Theme.Ink};p.Controls.Add(autoProfiles);
  autoProfiles.Click+=(s,e)=>SaveAutoProfiles();
  careOnline=ButtonAt(p,"Проверить профили",512,388,224,38,false);careOnline.Click+=(s,e)=>CheckProfiles();
  onlineState=LabelAt(p,"Без подключения используется локальный каталог. Отчёты не отправляются.",24,433,712,48,10,FontStyle.Regular,muted);
  onlineState.TextChanged+=(s,e)=>{if(ink!=null&&!ink.IsDisposed)ink.Invalidate();};
  ButtonAt(p,"Обновить текст перевода",24,498,344,40,false).Click+=(s,e)=>ShowPage("updates");
  ButtonAt(p,"Журнал и отчёт",392,498,344,40,false).Click+=(s,e)=>ShowPage("log");
 }
 void CheckProfiles(){
  if(testing||onlineBusy)return;
  onlineBusy=true;UpdateComponents(PendingUpdate);careOnline.Enabled=false;onlineState.Text="Проверяем подписанный каталог GitHub…";
  ThreadPool.QueueUserWorkItem(delegate{
   string op=SupportDiagnostics.Begin("catalog","github",""),message;
   try{message=OnlineProfiles.Check(home,CatalogFeed.Import);SupportDiagnostics.End(op,0,message,null);}
   catch(Exception ex){message="Локальный каталог сохранён. "+ex.Message;SupportDiagnostics.End(op,-1,message,ex);}
   if(!IsDisposed&&IsHandleCreated)try{BeginInvoke((Action)delegate{onlineBusy=false;careOnline.Enabled=true;onlineState.Text=message;UpdateComponents(PendingUpdate);if(ink!=null)ink.Invalidate();contactTips.SetToolTip(onlineState,message);});}catch(InvalidOperationException){}
  });
 }
 static string SaveCareCopy(string package,string game){
  using(var lease=new TextEngineBridge.RuntimeLease(package))return TranslationRepair.Run(package,game,false);
 }
 void ScanCare(bool startup,bool repair){
  if(testing||busy)return;
  string game=path.Text.Trim();
  if(game.Length==0){ShowPage("settings");return;}
  if(repair&&(PendingUpdate||!Confirm("Восстановить перевод?","Закройте игру. Восстановим только текст и шрифты из проверенной копии. Ручные правки могут быть заменены. Прежние файлы сохраним. Настройки и озвучку не меняем.")))return;
  InvalidatePreparation();
  bool snapshot=!PendingUpdate;
  var scanPit=startup&&snapshot?BeginPit("scan"):null;
  busy=true;RefreshControls();SetStatus(repair?"Восстанавливаем перевод…":"Сравниваем файлы…","Проверяем локальные файлы. Дождитесь результата.",accent);
  ThreadPool.QueueUserWorkItem(delegate{
   string op=SupportDiagnostics.Begin("care",repair?"repair":"compare",game),result="",title="Файлы проверены";bool ok=true;
   SupportDiagnostics.CareSnapshot evidence=null;
   try{
    if(repair){
     SupportDiagnostics.Stage(op,"repair.verify","Проверка резервной копии и состояния игры");
     using(var lease=new TextEngineBridge.RuntimeLease(home))result=TranslationRepair.Run(home,game,true)+"\r\n\r\n";
     SupportDiagnostics.Stage(op,"repair.result",result);title="Восстановление проверено";
    }
    SupportDiagnostics.Stage(op,"inventory.compare","Сравнение со снимком этой установки");
    if(startup&&snapshot) {
     try {
      if(EngineerBanks.RecoverInterrupted(game)){
       result+="Незавершённая установка озвучки отменена. Оба аудиобанка проверены.\r\n";
       SupportDiagnostics.Stage(op,"voice.rollback","Восстановлены исходные аудиобанки.");
      }
     } catch(Exception ex) {
      result+="Нужно проверить озвучку: "+StartupDiagnostics.Message(ex)+"\r\n";
      SupportDiagnostics.Stage(op,"voice.rollback.blocked",result);
     }
    }
    string comparison=SupportDiagnostics.CompareProgress(home,game,SupportDiagnostics.CareDirectory(),out evidence,
       delegate(int n,int total){if(scanPit!=null)scanPit.Gauge=n*500/total;});
    result+=comparison;
    if(snapshot){
     if(scanPit!=null)scanPit.Step=1;
     SupportDiagnostics.Stage(op,"backup.verify","Проверка локальной копии перевода");
     result+="\r\n"+SaveCareCopy(home,game);
    }
    SupportDiagnostics.End(op,0,result,null);
   }catch(Exception ex){ok=false;title="Нужна проверка";result+="\r\n"+StartupDiagnostics.Message(ex);SupportDiagnostics.End(op,-1,result,ex);}
   if(!IsDisposed&&IsHandleCreated)try{BeginInvoke((Action)delegate{
    busy=false;careGame=game;careSnapshot=evidence;careFailed=!ok;careSummary.Text=SupportDiagnostics.Redact(result.Trim());careSummary.Select(0,0);careSummary.ScrollToCaret();
    lastLog=result;RefreshControls();
    string first=careSummary.Text.Split('\r','\n')[0];
    if(startup&&ok&&evidence!=null){
     if(evidence.VersionChanged){
      title="Версия F1 25 изменилась";
      first=evidence.Unknown>0?"Повторите проверку после обновления":evidence.Matches?"Текст и шрифты на месте":"Проверьте перевод в разделе «Статус»";
     }else if(evidence.Changed>0)title="Есть изменения · Состояние игры";
    }
    SetStatus(title,first,ok?muted:accent);ShowPage(startup?"install":"care");
   });}catch(InvalidOperationException){}
  });
 }

 void BuildInstall(){var p=Page("settings","Параметры",500);
  LabelAt(p,"Папка F1 25",24,75,500,24,10.5f,FontStyle.Regular,muted);path=new TextBox{Bounds=new Rectangle(24,104,460,28),BorderStyle=BorderStyle.FixedSingle,Font=Font,BackColor=Color.FromArgb(34,38,43),ForeColor=Theme.Ink,AccessibleName="Папка игры F1 25"};p.Controls.Add(path);
  path.TextChanged+=(a,e)=>{if(!loadingFolder)folderAmbiguous=false;careGame="";installed=false;InvalidatePreparation();ready.Checked=false;if(settingsPathError!=null){settingsPathError.Text="";settingsPathError.Visible=false;}RefreshTranslation();RefreshControls();RefreshVoice();if(!loadingFolder)SetStatus(path.Text.Length==0?"Выберите папку игры":"Нужна проверка файлов",path.Text.Length==0?"Укажите папку установленной F1 25":"Путь изменён · проверьте совместимость",muted);contactTips.SetToolTip(path,path.Text);if(folderButton!=null)contactTips.SetToolTip(folderButton,path.Text);};
  browse=ButtonAt(p,"",492,100,44,36,false,0xf3d8);browse.AccessibleName="Выбрать папку игры";browse.Click+=(a,e)=>BrowseFolder();
  settingsPathError=LabelAt(p,"",24,137,512,22,10.5f,FontStyle.Regular,accent);settingsPathError.AutoEllipsis=true;settingsPathError.Visible=false;settingsPathError.AccessibleName="Ошибка выбора папки игры";
  LabelAt(p,"Вариант перевода",24,161,500,24,10.5f,FontStyle.Regular,muted);translation=ComboAt(p,24,191,512,"Вариант перевода");translation.Items.AddRange(new object[]{"Русский перевод","Русский + имена на английском"});translation.SelectedIndex=!testing&&TranslationVariants.Load(translationPreferencePath)==TranslationVariants.OriginalNames?1:0;
  translationHint=LabelAt(p,"",24,235,512,47,10.5f,FontStyle.Regular,muted);translation.SelectedIndexChanged+=(a,e)=>{installed=false;InvalidatePreparation();ready.Checked=false;try{if(!testing&&!savingGarage)TranslationVariants.Save(translationPreferencePath,SelectedTranslation);SetStatus("Вариант перевода выбран","Повторите проверку выбранной папки",accent);}catch(Exception ex){SetStatus("Выбор не сохранён",ex.Message,accent);}RefreshTranslation();RefreshControls();};
  LabelAt(p,"Язык озвучки в игре",24,302,500,24,10.5f,FontStyle.Regular,muted);settingsVoice=ComboAt(p,24,332,512,"Язык озвучки в параметрах");settingsVoice.Items.AddRange(new object[]{"Английская / English","Японская / Japanese"});settingsVoice.SelectedIndex=0;settingsVoice.SelectedIndexChanged+=(a,e)=>{if(!changingVoice&&voice!=null){changingVoice=true;voice.SelectedIndex=settingsVoice.SelectedIndex;changingVoice=false;}};
  LabelAt(p,"Русский текст не меняет язык голосов.\nШрифт входит в этот EXE.",24,378,512,46,10.5f,FontStyle.Regular,muted);
  var done=ButtonAt(p,"Готово",326,443,210,38,true);done.Click+=(a,e)=>CompleteSettings();
  var cancel=ButtonAt(p,"На главный экран",24,443,193,38,false);cancel.Click+=(a,e)=>ShowPage("install");
  p=Page("confirm","Подготовка к установке",350);LabelAt(p,"Закройте игру и дождитесь загрузки выбранного\nязыка в Steam или EA app.",24,77,512,52,11,FontStyle.Regular,muted);
  voiceSummary=LabelAt(p,"",24,146,512,25,11,FontStyle.Regular,Theme.Ink);ready=new CheckBox{Bounds=new Rectangle(24,190,512,42),Text="Язык выбран, игра закрыта",BackColor=Theme.Surface,ForeColor=Theme.Ink,Font=Font,AccessibleName="Подтверждение подготовки"};p.Controls.Add(ready);ready.CheckedChanged+=(a,e)=>RefreshControls();
  installCancel=ButtonAt(p,"Отмена",24,288,172,38,false);installCancel.Click+=(a,e)=>ShowPage("install");install=ButtonAt(p,"Установить перевод",220,288,316,38,true);install.Click+=(a,e)=>InstallConfirmed();
 }
 void CompleteSettings(){
  if(busy)return;
  try{
   string directory=GameTextProfiles.CanonicalPath(path.Text);
   if(!GameLocation.IsGameDirectory(directory))throw new IOException("Выберите папку с F1_25.exe и game.dat.");
   if(!testing)SaveFolder();settingsPathError.Visible=false;ShowPage("install");
  }catch(Exception ex){
   settingsPathError.Text=ex.Message;settingsPathError.Visible=true;contactTips.SetToolTip(settingsPathError,ex.Message);
   lastLog="Проверка папки игры: "+ex.Message;if(logBox!=null)logBox.Text=lastLog;SetStatus("Проверьте папку игры",ex.Message,accent);path.Focus();
  }
 }
 void SaveFolder(){Directory.CreateDirectory(Path.GetDirectoryName(folderPreferencePath));string temp=folderPreferencePath+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(temp,GameTextProfiles.CanonicalPath(path.Text),Encoding.UTF8);if(File.Exists(folderPreferencePath))File.Replace(temp,folderPreferencePath,null);else File.Move(temp,folderPreferencePath);}finally{if(File.Exists(temp))File.Delete(temp);}}

 string SelectedTranslation { get { return translation!=null&&translation.SelectedIndex==1?TranslationVariants.OriginalNames:TranslationVariants.Russian; } }
 void InvalidatePreparation(){installed=false;prepared=false;candidate=null;detectedProfile=null;if(installUpdate!=null)installUpdate.Checked=false;RefreshVersions();}
 bool CanUpdateText { get { return prepared&&detectedProfile!=null&&detectedProfile.Stable&&detectedProfile.Matches(path.Text,SelectedTranslation)&&SelectedTranslation==TranslationVariants.Russian; } }
 void RefreshTranslation(){
  bool original=SelectedTranslation==TranslationVariants.OriginalNames;
  if(translationHint!=null)translationHint.Text=original?"Пилоты, команды и трассы — как в оригинале.\nОстальной текст и субтитры — на русском.":"Обычная русская версия текста.\nШрифты и выбор озвучки не меняются.";
  if(updateMessage!=null){
   if(detectedProfile==null)updateMessage.Text="Сначала проверьте игру. По версии F1 25 подберём подходящий пакет текста. Проверка ничего не устанавливает.";
   else if(detectedProfile.CatalogPlatform!=null)updateMessage.Text="Каталог подтвердил совместимость с профилем "+detectedProfile.GameVersion+". Языковые файлы для этой сборки уже входят в комплект.";
   else if(!detectedProfile.Stable)updateMessage.Text=detectedProfile.DisplayGame+" · текст "+detectedProfile.TextVersion+".\nЭтот перевод обновляется только новым\nEXE лаунчера через Releases на GitHub.\nКанал текста 1.26 к этой версии не применяется.";
   else updateMessage.Text=original?"Вариант с оригинальными именами входит в\nновый EXE лаунчера. Обновляйте его через\nReleases на GitHub. Обычный канал текста\nне заменяет этот вариант.":"Для русского текста можно проверить GitHub или открыть сохранённый пакет без интернета. Шрифты и голос инженера обновляются отдельно.";
  }
  RefreshVersions();
 }

 string SelectedVoice { get { return voice!=null&&voice.SelectedIndex==1?"japanese":"english"; } }
 static string VoiceTitle(string language){return language=="english"?"Английская / English":language=="japanese"?"Японская / Japanese":"Не определён";}
 static string ParseSteamVoice(string text){
  // Only UserConfig is the selected launch language. MountedConfig can lag it.
  var section=Regex.Match(text,"\"UserConfig\"\\s*\\{([^{}]*)\\}",RegexOptions.IgnoreCase);
  if(!section.Success)return "";
  var lang=Regex.Match(section.Groups[1].Value,"\"language\"\\s*\"([a-z]+)\"",RegexOptions.IgnoreCase);
  return lang.Success?lang.Groups[1].Value.ToLowerInvariant():"";
 }
 static string LoadVoice(string file){try{string value=File.ReadAllText(file).Trim();return value=="english"||value=="japanese"?value:"";}catch(IOException){return "";}catch(UnauthorizedAccessException){return "";}}
 static void SaveVoice(string file,string value){
  if(value!="english"&&value!="japanese")throw new ArgumentException("Unsupported voice language");
  Directory.CreateDirectory(Path.GetDirectoryName(file));string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{File.WriteAllText(temp,value,Encoding.UTF8);if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);}finally{if(File.Exists(temp))File.Delete(temp);}
 }
 static string DetectClient(string game){
  try{var dir=Directory.GetParent(game.Trim().TrimEnd('\\'));if(dir!=null&&dir.Parent!=null&&File.Exists(Path.Combine(dir.Parent.FullName,"appmanifest_3059520.acf")))return "Steam";
   if(Directory.Exists(Path.Combine(game,"_Installer")))return "EA app";
  }catch(ArgumentException){}catch(IOException){}catch(UnauthorizedAccessException){}
  return "Steam / EA app";
 }
 string ClientName { get { return DetectClient(path.Text.Trim()); } }
 string SteamVoice(){
  if(testing)return "";
  try{var dir=Directory.GetParent(path.Text.Trim().TrimEnd('\\'));if(dir==null||dir.Parent==null)return "";string f=Path.Combine(dir.Parent.FullName,"appmanifest_3059520.acf");if(!File.Exists(f)||new FileInfo(f).Length>1048576)return "";return ParseSteamVoice(File.ReadAllText(f));}catch(Exception){return "";}
 }

 void BuildVoice(){var p=Page("voice","Озвучка",560);LabelAt(p,"Язык голосов",24,75,512,24,10.5f,FontStyle.Regular,muted);voice=ComboAt(p,24,106,512,"Язык озвучки");voice.Items.AddRange(new object[]{"Английская / English","Японская / Japanese"});string saved=testing?"":LoadVoice(voicePreferencePath);if(saved.Length==0)saved=SteamVoice();voice.SelectedIndex=saved=="japanese"?1:0;settingsVoice.SelectedIndex=voice.SelectedIndex;
  voiceStatus=LabelAt(p,"",24,155,512,70,10.5f,FontStyle.Regular,muted);voiceSteam=ButtonAt(p,"Выбрать язык в клиенте",24,231,306,38,false);voiceSteam.Click+=(a,e)=>{string tip=LanguageClient(false);if(tip.Length>0)voiceStatus.Text=tip;};
  voiceRefresh=ButtonAt(p,"Проверить",346,231,190,38,false);voiceRefresh.Click+=(a,e)=>RefreshVoice();
  p.Controls.Add(new Panel{Bounds=new Rectangle(24,292,512,1),BackColor=Theme.Line});speechButton=ButtonAt(p,"Голосовые команды",24,314,512,42,false,0xf490);speechButton.Click+=(a,e)=>ShowVoiceChild(false);
  engineerVoiceButton=ButtonAt(p,"Голос инженера · выбор озвучки",24,368,512,42,false,0xf611);engineerVoiceButton.Click+=(a,e)=>ShowEngineerVoiceChild();
  var maxVoice=ButtonAt(p,"Русский голос Макса · тест",24,420,512,42,false,0xf611);maxVoice.Click+=(a,e)=>ShowVoiceChild(true);LabelAt(p,"Русские команды, инженер и Макс работают на базе English.\nВыбор озвучки не меняет вариант текстового перевода.",24,478,512,50,10.5f,FontStyle.Regular,muted);
  voice.SelectedIndexChanged+=(a,e)=>{installed=false;InvalidatePreparation();ready.Checked=false;RefreshTranslation();if(!changingVoice){changingVoice=true;settingsVoice.SelectedIndex=voice.SelectedIndex;changingVoice=false;}try{if(!testing&&!savingGarage)SaveVoice(voicePreferencePath,SelectedVoice);SetStatus("Выбор озвучки сохранён","Примените язык в клиенте и проверьте файлы",accent);}catch(Exception ex){SetStatus("Выбор не сохранён",ex.Message,accent);}RefreshVoice();RefreshControls();};RefreshVoice();
 }
 void ShowVoiceChild(bool max){if(busy)return;pages["voice"].Visible=false;try{if(max){using(var window=testing?MaxVoiceWindow.CreatePreview(home,"supported"):new MaxVoiceWindow(home,path.Text.Trim())){window.ShowDialog(this);if(window.LastReport.Length>0){lastLog=window.LastReport;logBox.Text=lastLog;}}}else OpenSpeech();}finally{ShowPage("voice");}}

 void ShowEngineerVoiceChild(){
  if(busy)return;
  if(!testing&&(String.IsNullOrWhiteSpace(path.Text)||!Directory.Exists(path.Text.Trim()))){ShowPage("settings");settingsPathError.Text="Сначала выберите папку установленной F1 25.";settingsPathError.Visible=true;return;}
  if(ink==null)OpenInk();
  ShowPage("install");
  ink.PickTab(1);
 }

 void RefreshVoice(){
  if(voiceStatus==null)return;
  string client=ClientName,actual=SteamVoice();voiceSummary.Text="Озвучка: "+VoiceTitle(SelectedVoice);
  voiceSteam.Text=client=="Steam"?"Открыть выбор языка в Steam":"Как выбрать язык в EA app / Steam";
  if(client!="Steam")voiceStatus.Text=client+": язык не проверяется автоматически.\nВыберите English или Japanese в свойствах\nигры клиента и дождитесь загрузки файлов.";
  else voiceStatus.Text=actual==SelectedVoice?"В Steam выбран нужный язык.\nДождитесь загрузки файлов; затем проверьте\nрадио и комментарии в настройках игры.":actual.Length==0?"Язык Steam пока не определён. Откройте\nсвойства игры и выберите нужный язык.":"В Steam: "+VoiceTitle(actual)+".\nДля смены выберите "+(SelectedVoice=="english"?"English":"Japanese")+" в свойствах игры.";
 }


 void BuildUpdates(){
  var p=Page("updates","Обновления",526,680);
  packageVersion=LabelAt(p,"",24,67,632,27,11,FontStyle.Bold,Theme.Ink);
  updateMessage=LabelAt(p,"",24,101,632,94,10.5f,FontStyle.Regular,muted);updateMessage.AutoEllipsis=true;
  matchGame=ButtonAt(p,"Проверить игру",24,202,306,42,true,0xf130);
  matchGame.Click+=(s,e)=>PrepareUpdates();
  checkUpdate=ButtonAt(p,"Проверить перевод",24,202,306,42,true,0xf130);
  checkUpdate.Click+=(a,e)=>{if(!testing)CheckUpdates();};
  downloadRelease=ButtonAt(p,"Новый EXE · GitHub Releases",24,202,306,42,true,0xf1c6);
  downloadRelease.Click+=(a,e)=>OpenContact(TextUpdate.Repository+"/releases");
  cachedText=ButtonAt(p,"Проверить кэш без сети",344,202,312,42,false);
  cachedText.Click+=(a,e)=>ReviewText(true);
  installUpdate=new CheckBox{Bounds=new Rectangle(24,254,632,36),Text="Также установить перевод в игру (игра закрыта)",BackColor=Theme.Surface,ForeColor=Theme.Ink,Font=Font};p.Controls.Add(installUpdate);
  applyUpdate=ButtonAt(p,"Обновить перевод",24,293,306,40,false);applyUpdate.Click+=(a,e)=>{if(!testing)ApplyUpdate();};
  recoverUpdate=ButtonAt(p,"Восстановить пакет",344,293,312,40,false);recoverUpdate.Click+=(a,e)=>{if(!testing)RecoverUpdate();};
  LabelAt(p,"Озвучка, шрифты и профили",24,361,326,32,11,FontStyle.Bold,Theme.Ink);
  indexButton=ButtonAt(p,"Проверить пакеты",427,355,229,42,false);
  indexButton.Click+=(s,e)=>CheckResources();
  resourceStatus=LabelAt(p,"Загрузятся только изменённые ресурсы.",24,401,632,32,10,FontStyle.Regular,muted);
  resourceStatus.AutoEllipsis=true;
  packageFonts=ButtonAt(p,"Шрифты",24,444,192,44,false);packageFonts.Click+=(a,e)=>SelectComponent("fonts");
  packageEngineer=ButtonAt(p,"Голос инженера",230,444,207,44,false);packageEngineer.Click+=(a,e)=>SelectComponent("engineer");
  profileButton=ButtonAt(p,"Профили игры",451,444,205,44,false);profileButton.Click+=(a,e)=>SelectComponent("profiles");
 }
 void BuildRestore(){var p=Page("restore","Вернуть оригинал",340);LabelAt(p,"Будет восстановлен исходный game.dat.\nРусский текст и дополнительный шрифт удалятся.\n\nСохранения и резервная копия останутся.\nШтатные шрифты не меняются. Закройте игру.",24,79,512,149,11,FontStyle.Regular,muted);restoreCancel=ButtonAt(p,"Отмена",24,277,166,40,false);restoreCancel.Click+=(a,e)=>ShowPage("install");restore=ButtonAt(p,"Восстановить оригинал",206,277,330,40,true);restore.Click+=(a,e)=>{if(!testing)Run("restore");};}
 void BuildHelp(){var p=Page("help","Инструкция",500,640);var steam=ButtonAt(p,"Steam",24,72,140,34,false);var ea=ButtonAt(p,"EA app",176,72,140,34,false);var text=LabelAt(p,"",24,125,592,276,11,FontStyle.Regular,muted);Action<bool> show=steamClient=>{((UiButton)steam).Selected=steamClient;((UiButton)ea).Selected=!steamClient;text.Text="1. Выберите язык игры в клиенте:\n   "+(steamClient?"Steam → F1 25 → Свойства → Общие → Язык.":"EA app → F1 25 → Управление → Свойства → Язык.")+"\n2. Выберите English либо Japanese. Дождитесь загрузки.\n3. Закройте игру. Укажите её папку в «Параметрах».\n4. Проверьте совместимость и установите перевод.\n5. Запускайте игру через свой клиент.\n\nШрифт входит в этот EXE.\nЯпонский также поддерживается, но не обязателен.\n\nВ аудионастройках игры проверьте язык радио и комментариев.";steam.Invalidate();ea.Invalidate();};steam.Click+=(a,e)=>show(true);ea.Click+=(a,e)=>show(false);show(true);var guide=ButtonAt(p,"Руководство в Steam",24,436,592,40,false,0xf194);guide.Click+=(a,e)=>OpenContact(GuideUrl);}
 UiButton currentTab,historyTab;
 TextBox logFind,reportNote;
 Label journalHint;
 bool historyVisible;
 void BuildLog(){
  var p=Page("log","Журнал и отчёт",592,800);
  LabelAt(p,SupportDiagnostics.BuildLabel(),24,58,306,25,10,FontStyle.Bold,Theme.Ink);
  LabelAt(p,"ZIP хранится на компьютере. Перед отправкой проверьте его.",332,58,444,25,9.5f,FontStyle.Regular,muted);
  currentTab=(UiButton)ButtonAt(p,"Последний результат",24,90,178,34,false);
  historyTab=(UiButton)ButtonAt(p,"История операций",208,90,166,34,false);
  currentTab.Click+=(a,e)=>RenderJournal(false);historyTab.Click+=(a,e)=>RenderJournal(true);
  var refresh=ButtonAt(p,"Обновить",380,90,104,34,false);refresh.Click+=(a,e)=>RenderJournal(historyVisible);
  logFind=new TextBox{Bounds=new Rectangle(500,94,178,26),MaxLength=160,BackColor=Theme.Background,ForeColor=Theme.Ink,BorderStyle=BorderStyle.FixedSingle,AccessibleName="Поиск по открытому журналу"};p.Controls.Add(logFind);
  contactTips.SetToolTip(logFind,"Ctrl+F — поиск, Enter или F3 — следующее совпадение");
  logFind.KeyDown+=(a,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;FindInJournal();}};
  var find=ButtonAt(p,"Найти",684,90,92,34,false);find.Click+=(a,e)=>FindInJournal();
  logBox=new TextBox{Bounds=new Rectangle(24,136,752,258),Multiline=true,ReadOnly=true,HideSelection=false,ScrollBars=ScrollBars.Vertical,WordWrap=true,BorderStyle=BorderStyle.FixedSingle,BackColor=Color.FromArgb(17,19,21),ForeColor=Theme.Ink,Font=new Font("Consolas",10.5f),AccessibleName="Последний результат"};p.Controls.Add(logBox);
  LabelAt(p,"Комментарий для ZIP (необязательно): что сделали, чего ожидали и что произошло. Без паролей.",24,405,752,23,10,FontStyle.Regular,muted);
  reportNote=new TextBox{Bounds=new Rectangle(24,432,752,54),Multiline=true,AcceptsReturn=true,MaxLength=1500,ScrollBars=ScrollBars.Vertical,WordWrap=true,BorderStyle=BorderStyle.FixedSingle,BackColor=Theme.Background,ForeColor=Theme.Ink,AccessibleName="Комментарий к отчёту, до 1500 символов"};p.Controls.Add(reportNote);
  journalHint=LabelAt(p,"",24,494,752,30,10,FontStyle.Regular,muted);journalHint.AutoEllipsis=true;
  details=ButtonAt(p,"Копировать открытый раздел",24,532,366,40,false);
  details.Click+=(a,e)=>{if(testing)return;try{Clipboard.SetText(JournalForCopy());JournalHint("Текст раздела скопирован. Комментарий добавляется только в ZIP.");}catch(Exception ex){RecordUiFailure("clipboard",ex);MessageBox.Show(this,"Журнал остался в окне. Повторите копирование или сохраните отчёт.","Буфер обмена недоступен");}};
  saveReport=ButtonAt(p,"Сохранить отчёт",402,532,374,40,true);saveReport.Click+=(a,e)=>SaveSupportReport();
  RenderJournal(false);
 }
 void JournalHint(string text){journalHint.Text=text;contactTips.SetToolTip(journalHint,text);}
 void RenderJournal(bool history){
  historyVisible=history;currentTab.Primary=!history;historyTab.Primary=history;
  currentTab.Invalidate();historyTab.Invalidate();
  string text=history?SupportDiagnostics.HistoryText():lastLog;
  logBox.AccessibleName=history?"История операций":"Последний результат";
  logBox.Text=String.IsNullOrWhiteSpace(text)?"Записей пока нет.":SupportDiagnostics.Redact(text).Replace("\r\n","\n").Replace("\n","\r\n");
  logBox.Select(0,0);logBox.ScrollToCaret();
  JournalHint(history?"Сначала новые операции. Ctrl+F — поиск, F3 — следующее совпадение.":"Для разбора ошибки сохраните ZIP: в него войдут история и диагностика.");
 }
 void FindInJournal(){
  string query=logFind.Text,text=logBox.Text;
  if(String.IsNullOrWhiteSpace(query)){JournalHint("Введите текст или код ошибки для поиска.");logFind.Focus();return;}
  int start=Math.Min(text.Length,logBox.SelectionStart+logBox.SelectionLength);
  int index=text.IndexOf(query,start,StringComparison.OrdinalIgnoreCase);bool wrapped=index<0;
  if(wrapped)index=text.IndexOf(query,StringComparison.OrdinalIgnoreCase);
  if(index<0){JournalHint("В открытом разделе совпадений нет.");return;}
  logBox.Select(index,query.Length);logBox.ScrollToCaret();logBox.Focus();
  JournalHint((wrapped?"Поиск продолжен с начала. ":"")+"F3 — следующее совпадение.");
 }
 string JournalForCopy(){return SupportDiagnostics.BuildLabel()+"\r\n"+SupportDiagnostics.Redact(logBox.Text);}
 void RecordUiFailure(string action,Exception ex){if(testing)return;string op=SupportDiagnostics.Begin("launcher",action,path==null?"":path.Text.Trim());SupportDiagnostics.End(op,-1,"Ошибка интерфейса.",ex);}
 void SaveSupportReport(){
  if(testing||busy||reportBusy)return;
  string destination;
  using(var dialog=new SaveFileDialog{InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),Title="Сохранить диагностический отчёт",Filter="Диагностический архив (*.zip)|*.zip",DefaultExt="zip",AddExtension=true,OverwritePrompt=true,FileName="F1RU_Report_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+"_"+Guid.NewGuid().ToString("N").Substring(0,6)+".zip"}){
   if(dialog.ShowDialog(this)!=DialogResult.OK)return;destination=dialog.FileName;
  }
  // Existing files are never replaced by the exporter, even after a dialog confirmation.
  if(File.Exists(destination)){MessageBox.Show(this,"Выберите новое имя: существующий отчёт останется без изменений.","Сохранить отчёт");return;}
  string game=path.Text.Trim(),latest=lastLog,note=reportNote.Text.Trim();reportNote.Enabled=false;reportBusy=true;busy=true;RefreshControls();SetStatus("Собираем отчёт…","Читаем сведения о программе и последних операциях. Файлы игры не меняются.",accent);
  ThreadPool.QueueUserWorkItem(delegate{
   string result=null;Exception failure=null;
   try{result=SupportDiagnostics.ExportWithNote(destination,home,game,latest,note);}catch(Exception ex){failure=ex;RecordReportFailure(ex);}
   if(!IsDisposed)BeginInvoke((Action)delegate{
    busy=false;reportBusy=false;reportNote.Enabled=true;RefreshControls();ShowPage("log");
    if(failure==null){reportNote.Clear();JournalHint("Отчёт сохранён: "+result);SetStatus("Отчёт сохранён",result,green);}
    else{SetStatus("Отчёт не сохранён",StartupDiagnostics.Message(failure),accent);MessageBox.Show(this,StartupDiagnostics.Message(failure)+"\n\nВыберите другую доступную папку и повторите сохранение.","Сохранить отчёт");}
   });
  });
 }
 static void RecordReportFailure(Exception ex){string operation=SupportDiagnostics.Begin("diagnostics","export","");SupportDiagnostics.End(operation,-1,"Сохранение отчёта прервано.",ex);}
 void BuildAbout(){var p=Page("about","О проекте",450);LabelAt(p,"F1 25 — русский текст и субтитры\nАвтор и разработчик: Karsvein\nЛаунчер "+TextUpdate.LauncherVersion+"-r10\n"+SupportDiagnostics.BuildLabel()+"\n\nТочные профили: 1.18, 1.20, 1.24, 1.26, 1.27.\nШрифт входит в этот EXE.\nШтатные шрифты, EXE и античит не меняются.\nЗамечания к переводу: EDITORIAL_NOTES.json.",24,79,512,218,11,FontStyle.Regular,muted);var git=ButtonAt(p,"GitHub · исходный код и релизы",24,304,512,40,false,0xf3ed);git.Click+=(a,e)=>OpenContact(TextUpdate.Repository);
  ContactAt(p,"Telegram",24,366,0xf5b3,TelegramUrl);ContactAt(p,"Steam",200,366,0xf6c1,SteamUrl);ContactAt(p,"Почта",376,366,0xf32c,MailUrl);
 }
 void ContactAt(Control parent,string title,int x,int y,int glyph,string url){var b=ButtonAt(parent,title,x,y,160,40,false,glyph);contactTips.SetToolTip(b,url);b.Click+=(a,e)=>OpenContact(url);}
 const string DefaultErrorHint="Откройте журнал. Если нужна помощь, сохраните отчёт и передайте ZIP разработчику.";
 static string ErrorReason(string output){string reason=(output??"").Trim();const string marker="ОШИБКА:";int at=reason.LastIndexOf(marker,StringComparison.OrdinalIgnoreCase);return at<0?reason:reason.Substring(at+marker.Length).Trim();}
 static string NextStep(int code,string reason){
  string guidance=SupportDiagnostics.SecurityStep(reason);if(guidance.Length!=0)return guidance;
  if(reason.IndexOf("[EA_PROFILE]",StringComparison.Ordinal)>=0)return "Для новой установки нужен обновлённый профиль. Сохраните ZIP-отчёт. Не удаляйте файлы EA или уже установленный перевод.";
  if(code==1223)return "Чтобы продолжить, повторите операцию и подтвердите запрос Windows.";
  if(reason.StartsWith("[CLASSIC_FONT]",StringComparison.Ordinal))return "Если нужен классический шрифт, оставьте установку как есть. Этот каталог предназначен для штатных игровых файлов.";
  if(code==3)return "Закройте игру. Выберите «Меню» → «Вернуть оригинал», затем повторите проверку.";
  if(reason.IndexOf("занят",StringComparison.OrdinalIgnoreCase)>=0||reason.IndexOf("другим процессом",StringComparison.OrdinalIgnoreCase)>=0||
     reason.IndexOf("закройте F1",StringComparison.OrdinalIgnoreCase)>=0)
   return "Закройте F1 25, дождитесь завершения обновлений в Steam или EA app и повторите проверку.";
  if(reason.IndexOf("недостаточно места",StringComparison.OrdinalIgnoreCase)>=0||reason.IndexOf("нет места",StringComparison.OrdinalIgnoreCase)>=0)
   return "Освободите место на указанном диске. Сохраните оригиналы игры и повторите установку.";
  if(reason.IndexOf("загрузка прервана",StringComparison.OrdinalIgnoreCase)>=0)
   return "Проверьте подключение. Откройте нужный компонент заново, чтобы продолжить загрузку с сохранённого места.";
  if(reason.IndexOf("подпись",StringComparison.OrdinalIgnoreCase)>=0||reason.IndexOf("SHA-256",StringComparison.OrdinalIgnoreCase)>=0)
   return "Сверьте источник пакета и повторите проверку. Если ошибка повторится, сохраните ZIP-отчёт для разработчика.";
  if(reason.IndexOf("профилю совместимости",StringComparison.OrdinalIgnoreCase)>=0||reason.IndexOf("профиль совместимости",StringComparison.OrdinalIgnoreCase)>=0)return "Сохраните отчёт и передайте ZIP разработчику, чтобы проверить совместимость вашей версии игры.";
  return DefaultErrorHint;
 }
 void BuildResultPages(){var p=Page("error","Операция не завершена",400);
  failedStrip=new SignalStrip("error",new Rectangle(429,12,74,74)){BackColor=Theme.Surface};p.Controls.Add(failedStrip);
  LabelAt(p,"Причина",24,69,395,25,10.5f,FontStyle.Bold,Theme.Ink);
  dialogStatus=new TextBox{Bounds=new Rectangle(39,109,486,104),Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,WordWrap=true,BorderStyle=BorderStyle.None,BackColor=Color.FromArgb(17,19,23),ForeColor=Theme.Ink,Font=Font,AccessibleName="Причина ошибки полностью",ShortcutsEnabled=true};p.Controls.Add(dialogStatus);
  LabelAt(p,"Что дальше",24,239,512,25,10.5f,FontStyle.Bold,Theme.Ink);errorHint=LabelAt(p,DefaultErrorHint,24,269,512,56,10.5f,FontStyle.Regular,muted);var log=ButtonAt(p,"Журнал",24,336,132,40,false,0xf444);log.Click+=(a,e)=>ShowPage("log");errorReport=ButtonAt(p,"Сохранить отчёт",168,336,212,40,false);errorReport.Click+=(a,e)=>SaveSupportReport();var ok=ButtonAt(p,"Закрыть",392,336,144,40,true);ok.Click+=(a,e)=>ShowPage("install");p=Page("success","Готово",300,520);doneStrip=new SignalStrip("success",new Rectangle(276,12,160,58)){BackColor=Theme.Surface};p.Controls.Add(doneStrip);successText=LabelAt(p,"",24,81,472,120,11,FontStyle.Regular,muted);var done=ButtonAt(p,"На главный экран",24,237,472,40,true);done.Click+=(a,e)=>ShowPage("install");p=Page("progress","Выполняется операция",325,520);jobProgress=new SignalStrip("check",new Rectangle(24,188,472,78)){BackColor=Theme.Surface};p.Controls.Add(jobProgress);operationTitle=LabelAt(p,"",24,81,472,30,13,FontStyle.Bold,Theme.Ink);LabelAt(p,"Не закрывайте лаунчер. Исходные файлы сохраняются.\nИгра автоматически не запускается.",24,126,472,60,11,FontStyle.Regular,muted);progress=new ProgressBar{Bounds=new Rectangle(24,284,472,4),Style=ProgressBarStyle.Marquee,MarqueeAnimationSpeed=30,Visible=false};p.Controls.Add(progress);foreach(Control c in p.Controls)if(c is UiButton){c.Enabled=false;}}
 bool Confirm(string title,string message){if(testing)return false;Panel previous=pages.ContainsKey(currentPage)?pages[currentPage]:null;if(previous!=null)previous.Visible=false;try{using(var dialog=new Form{Text=title,ClientSize=new Size(520,270),FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.CenterParent,BackColor=Theme.Surface,ForeColor=Theme.Ink,Font=Font,KeyPreview=true,AutoScaleMode=AutoScaleMode.Dpi}){LabelAt(dialog,title,24,24,472,34,17,FontStyle.Bold,Theme.Ink);LabelAt(dialog,message,24,85,472,95,11,FontStyle.Regular,muted);var no=ButtonAt(dialog,"Отмена",24,207,220,40,false);no.DialogResult=DialogResult.Cancel;var yes=ButtonAt(dialog,"Продолжить",260,207,236,40,true);yes.DialogResult=DialogResult.OK;dialog.CancelButton=no;dialog.AcceptButton=no;dialog.Shown+=(a,e)=>no.Focus();dialog.KeyDown+=(a,e)=>{if(e.KeyCode==Keys.Escape){dialog.DialogResult=DialogResult.Cancel;dialog.Close();}};return dialog.ShowDialog(this)==DialogResult.OK;}}finally{if(previous!=null)previous.Visible=true;}}

 bool IsContact(string s){return s==TelegramUrl||s==SteamUrl||s==MailUrl||s==GuideUrl||s==TextUpdate.Repository||s==TextUpdate.Repository+"/releases";}
 void OpenContact(string s){if(testing||!IsContact(s))return;try{Process.Start(new ProcessStartInfo(s){UseShellExecute=true});}catch(Exception ex){MessageBox.Show(this,"Адрес: "+s+"\n\n"+ex.Message,"Открыть ссылку");}}
 Label LabelAt(Control parent,string text,int x,int y,int w,int h,float size,FontStyle style,Color color){var l=new Label{Text=text,Bounds=new Rectangle(x,y,w,h),Font=new Font("Segoe UI",size,style),ForeColor=color,BackColor=Color.Transparent,UseMnemonic=false};parent.Controls.Add(l);return l;}
 Button ButtonAt(Control parent,string text,int x,int y,int w,int h,bool primary,int glyph=0){var b=new UiButton{Primary=primary,Glyph=glyph,Text=text,Bounds=new Rectangle(x,y,w,h),Font=new Font("Segoe UI",10.5f,FontStyle.Regular),AccessibleName=text};parent.Controls.Add(b);return b;}
 void RefreshVersions(){if(packageVersion!=null)packageVersion.Text=detectedProfile==null?"Игра: версия ещё не проверена":detectedProfile.DisplayGame+" · текст "+detectedProfile.TextVersion;}

 bool PendingUpdate {get{return (testing&&previewPending)||File.Exists(Path.Combine(home,"update-pending.json"));}}
 void RefreshControls(){if(prepare==null||install==null||restore==null)return;bool pending=PendingUpdate;UpdateComponents(pending);bool mainAvailable=!busy&&!overlayOpen;header.Enabled=mainAvailable;footer.Enabled=mainAvailable;if(journal!=null)journal.Enabled=mainAvailable;prepare.Enabled=!busy;prepare.Text=pending?"Восстановить пакет":installed?"Перевод установлен":prepared?"Установить перевод":path.Text.Trim().Length==0?"Выбрать папку игры":"Проверить игру";install.Enabled=!busy&&!pending&&prepared&&ready.Checked;restore.Enabled=!busy&&!pending;browse.Enabled=!busy;path.Enabled=!busy;ready.Enabled=!busy;help.Enabled=mainAvailable;details.Enabled=!busy;if(saveReport!=null)saveReport.Enabled=!busy&&!reportBusy;if(errorReport!=null)errorReport.Enabled=!busy&&!reportBusy;checkUpdate.Enabled=!busy&&!pending&&CanUpdateText;bool fullArchive=SelectedTranslation==TranslationVariants.OriginalNames||(detectedProfile!=null&&!detectedProfile.Stable);bool needsMatch=!fullArchive&&!pending&&!CanUpdateText;
  matchGame.Visible=needsMatch;matchGame.Enabled=!busy&&needsMatch;
  matchGame.Text=path.Text.Trim().Length==0?"Выбрать папку игры":"Проверить игру";
  matchGame.AccessibleName=matchGame.Text;
  checkUpdate.Visible=!fullArchive&&!needsMatch;downloadRelease.Visible=fullArchive;downloadRelease.Enabled=!busy;applyUpdate.Enabled=!busy&&!pending&&CanUpdateText&&candidate!=null&&candidate.Available;recoverUpdate.Enabled=!busy&&pending;installUpdate.Enabled=!busy&&!pending&&CanUpdateText;translation.Enabled=!busy&&!pending;voice.Enabled=!busy;settingsVoice.Enabled=!busy;if(voiceSteam!=null)voiceSteam.Enabled=!busy;if(voiceRefresh!=null)voiceRefresh.Enabled=!busy;if(speechButton!=null)speechButton.Enabled=!busy;progress.Visible=busy;closeButton.Enabled=!busy;minimize.Enabled=!busy;settingsButton.Enabled=!busy;voiceButton.Enabled=!busy;moreButton.Enabled=!busy;folderButton.Enabled=!busy;AcceptButton=currentPage=="confirm"?installCancel:currentPage=="restore"?restoreCancel:currentPage=="install"?prepare:null;RefreshInk();}
 void SetStatus(string title,string text,Color color,string hint=null){if(statusTitle==null)return;statusTitle.Text=title;statusText.Text=text.Length>120?text.Substring(0,117)+"…":text;phase.BackColor=color;contactTips.SetToolTip(statusText,text);if(dialogStatus!=null){
   bool scroll=text.Length>220||TextRenderer.MeasureText(text,dialogStatus.Font,new Size(Math.Max(80,dialogStatus.Width-16),Int32.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height>dialogStatus.Height-8;
   dialogStatus.ScrollBars=scroll?ScrollBars.Vertical:ScrollBars.None;
   dialogStatus.Text=text;dialogStatus.Select(0,0);dialogStatus.ScrollToCaret();
  }if(errorHint!=null)errorHint.Text=hint??NextStep(-1,text);if(operationTitle!=null)operationTitle.Text=title;if(successText!=null)successText.Text=title+"\n\n"+text;if(busy&&pages.ContainsKey("progress"))ShowPage("progress");if(ink!=null)ink.Invalidate();}

 void ShowLog(){ShowPage("log");}
 void StartJob(string title,Func<string> job,Action done){
  if(busy||testing)return;
  string jobPage=currentPage;
  string operation=SupportDiagnostics.Begin("launcher",title,path.Text.Trim());
  busy=true;SetStatus(title,"Дождитесь завершения операции.",accent);RefreshControls();
  ThreadPool.QueueUserWorkItem(delegate{
   string result;bool ok=true;
   try{result=job();}
   catch(Exception ex){ok=false;result=StartupDiagnostics.Message(ex);SupportDiagnostics.End(operation,-1,result,ex);}
   if(ok)SupportDiagnostics.End(operation,0,result,null);
   if(IsDisposed||Disposing||!IsHandleCreated)return;
   try{BeginInvoke((Action)delegate{
    if(IsDisposed||Disposing)return;
    busy=false;
    try{
     lastLog=result;logBox.Text=result;
     SetStatus(ok?"Готово":"Операция не завершена",result,ok?green:Color.FromArgb(171,63,28));
     RefreshVersions();if(jobPage=="updates")updateMessage.Text=result;
     if(ok&&done!=null)done();
    }catch(Exception ex){
     ok=false;RecordUiFailure("updates.result",ex);
     lastLog=logBox.Text=StartupDiagnostics.Message(ex);
     SetStatus("Повторите проверку",lastLog,accent);
    }
    RefreshControls();ShowPage(ok?jobPage:"error");
   });}catch(InvalidOperationException){}
  });
 }
 void CheckUpdates(){ReviewText(false);}
 static string EngineInstall(string h,string game){var result=TextEngineBridge.Execute(h,"install",game,TranslationVariants.Russian);if(result.Code!=0)throw new IOException(result.Output);return result.Output;}
 void ApplyUpdate(){if(!CanUpdateText||candidate==null||!candidate.Available||busy)return;bool apply=installUpdate.Checked;string game=path.Text.Trim();if(game.IndexOf('"')>=0||game.Length==0){SetStatus("Проверьте папку","Укажите полный путь к F1 25.",accent);return;}if(textStore==null)return;if(!Confirm("Обновить перевод?","Применить перевод "+candidate.Version+(textStore.FromDisk?" из кэша?":"?")+"\n"+(apply?"Пакет будет также установлен в выбранную папку игры. Закройте игру.":"Обновится пакет в лаунчере. Игра останется без изменений.")))return;
  StartJob("Обновляем перевод…",delegate{return Updates.Apply(home,candidate,textStore.Fetch,game,apply,EngineInstall);},delegate{careGame="";InvalidatePreparation();updateMessage.Text="Перевод обновлён до "+Updates.LocalVersion(home)+". Перед установкой снова проверьте совместимость.";});
 }
 void RecoverUpdate(){if(busy)return;if(!Confirm("Восстановить обновление?","Будет возвращён предыдущий пакет перевода.\nЕсли обновлялась игра, вернётся и прежний текст. Закройте игру."))return;StartJob("Восстанавливаем пакет…",delegate{return Updates.Recover(home,EngineInstall);},delegate{InvalidatePreparation();updateMessage.Text="Предыдущий пакет восстановлен.";});}

 protected override void OnPaintBackground(PaintEventArgs e){e.Graphics.Clear(Theme.Background);if(backdrop!=null){e.Graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;e.Graphics.DrawImage(backdrop,ClientRectangle);}using(var pen=new Pen(Theme.Line))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);}
 protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);if(ClientSize.Width>32&&ClientSize.Height>32){var previous=Region;using(var clip=Shape.Round(ClientRectangle,20))Region=new Region(clip);if(previous!=null)previous.Dispose();}}
 protected override void OnKeyDown(KeyEventArgs e){if(currentPage=="log"&&e.Control&&e.KeyCode==Keys.F){e.Handled=true;e.SuppressKeyPress=true;logFind.Focus();logFind.SelectAll();return;}if(currentPage=="log"&&e.KeyCode==Keys.F3){e.Handled=true;e.SuppressKeyPress=true;FindInJournal();return;}if(e.KeyCode==Keys.Escape){e.Handled=true;e.SuppressKeyPress=true;if(!busy){if(moreMenu.Visible)moreMenu.Close();else if(currentPage!="install")ShowPage("install");}return;}base.OnKeyDown(e);}

 protected override void OnFormClosing(FormClosingEventArgs e){if(busy||(ink!=null&&!ink.CanClose())){e.Cancel=true;return;}base.OnFormClosing(e);}
 protected override void Dispose(bool disposing){if(disposing){contactTips.Dispose();if(moreMenu!=null)moreMenu.Dispose();if(headerMark!=null)headerMark.Dispose();if(backdrop!=null)backdrop.Dispose();}base.Dispose(disposing);}
  void ApplyResult(string action,int code,string output,string expectedGame=null,string expectedVariant=null){
  bool toUpdates=reviewAfterPrepare&&action=="prepare";reviewAfterPrepare=false;
  busy=false;if(action!="prepare")careGame="";
  try{if((expectedGame!=null&&!String.Equals(GameTextProfiles.CanonicalPath(expectedGame),GameTextProfiles.CanonicalPath(path.Text),StringComparison.OrdinalIgnoreCase))||(expectedVariant!=null&&expectedVariant!=SelectedTranslation)){InvalidatePreparation();RefreshTranslation();RefreshControls();SetStatus("Выбор изменён","Повторите проверку выбранной папки и варианта.",accent);if(pitWork!=null)ShowPage("install");return;}}
  catch(Exception ex){RecordUiFailure("text.result.validate",ex);code=1;output+="\r\nОШИБКА: "+StartupDiagnostics.Message(ex);}
  const string classicPair="LOCAL_STATE classic_font exe_sha256=46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389 dat_sha256=070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2";
  if(action=="prepare"&&code==0&&Regex.IsMatch(output??"", @"(?:^|\n)"+classicPair+@"\r?\nFONT_CHECK_OK [^\r\n]+(?:\r?\n)?\z")&&output.IndexOf("ОШИБКА:",StringComparison.OrdinalIgnoreCase)<0){
   installed=false;InvalidatePreparation();RefreshTranslation();
   lastLog=output.TrimEnd()+"\r\nКод завершения: 0";logBox.Text=lastLog;
   SetStatus("Шрифт проверен","Классический v0.28 · без изменений",green);
   RefreshVersions();RefreshControls();if(!testing||pitWork!=null)ShowPage("install");return;
  }
  if(code==0&&(action=="prepare"||action=="install")){
   try{detectedProfile=GameTextProfiles.Parse(output,path.Text,SelectedTranslation);}
   catch(Exception ex){RecordUiFailure("text.result.validate",ex);code=1;output+="\r\nОШИБКА: "+StartupDiagnostics.Message(ex);}
  }
  const string eaMismatch="Файл не соответствует профилю совместимости; исходный файл сохранён: EAAntiCheat.GameServiceLauncher.exe";
  if(action=="prepare"&&code==1&&String.Equals(ErrorReason(output),eaMismatch,StringComparison.OrdinalIgnoreCase)){
   output=output.TrimEnd()+"\r\nОШИБКА: Версия компонента EA не совпадает с профилем игры. Файл: EAAntiCheat.GameServiceLauncher.exe. Проверка остановлена до установки перевода. Это сообщение не означает, что повреждены текст или шрифты. Сохраните ZIP-отчёт в журнале для проверки совместимости.";
  }
  lastLog=output+"\r\nКод завершения: "+code;
  if(code==1223){logBox.Text=lastLog;RefreshTranslation();SetStatus("Запрос Windows отменён","Операция не начата. Прежнее состояние файлов сохранено.",muted,NextStep(code,""));RefreshVersions();RefreshControls();if(!testing||pitWork!=null)ShowPage("error");return;}
  if(code==0){
   if(action=="prepare"){candidate=null;prepared=true;RefreshTranslation();SetStatus("Файлы совместимы",detectedProfile.DisplayGame+" · перевод "+detectedProfile.TextVersion+". "+(ready.Checked?"Можно устанавливать.":"Подтвердите подготовку галочкой."),green);}
   else if(action=="install"){installed=true;prepared=true;RefreshTranslation();SetStatus("Перевод установлен",detectedProfile.DisplayGame+" · перевод "+detectedProfile.TextVersion+". Запускайте игру через свой клиент.",green);}
   else{installed=false;InvalidatePreparation();RefreshTranslation();SetStatus("Оригинал восстановлен","Перевод удалён. Язык можно сменить в клиенте игры.",green);}
  }else{installed=false;InvalidatePreparation();RefreshTranslation();string reason=ErrorReason(output);SetStatus(code==3?"Нужно восстановление":"Операция не завершена",reason.Length==0?"Подробности — в журнале операции.":reason,Color.FromArgb(172,73,12),NextStep(code,reason));}
  RefreshVersions();RefreshControls();if(!testing||pitWork!=null)ShowPage(code!=0?"error":toUpdates?"updates":action=="prepare"?"confirm":"success");
 }

 void Run(string action){
  if(testing)return;
  if(action=="install"&&(!prepared||detectedProfile==null||!detectedProfile.Matches(path.Text,SelectedTranslation)))return;
  if(action=="prepare")InvalidatePreparation();
  if(action!="restore"){string actual=SteamVoice();if(actual.Length>0&&actual!=SelectedVoice){prepared=false;RefreshControls();ShowPage("voice");SetStatus("Язык Steam отличается","Примените выбранную озвучку в Steam или измените выбор здесь.",accent);return;}}
  string variant=SelectedTranslation;string game=path.Text.Trim();if(game.Length==0||game.IndexOf('"')>=0){SetStatus("Проверьте папку игры","Укажите полный путь к установленной F1 25.",accent);return;}
  try{game=GameTextProfiles.CanonicalPath(game);}catch(Exception ex){RecordUiFailure("game.path.validate",ex);InvalidatePreparation();RefreshControls();SetStatus("Проверьте папку игры",ex.Message,accent);return;}
  if(!File.Exists(Path.Combine(home,"NativeText.cs"))||!File.Exists(Path.Combine(home,"manifest.json"))){RecordUiFailure("package.preflight",new FileNotFoundException("[PACKAGE_MISSING] В комплекте отсутствует NativeText.cs или manifest.json."));SetStatus("Комплект неполный","Проверьте «Журнал защиты». Не возвращайте файлы из карантина.",accent);return;}
  var pit=BeginPit(action);
  busy=true;RefreshControls();SetStatus(action=="prepare"?"Проверяем файлы…":action=="install"?"Устанавливаем перевод…":"Восстанавливаем оригинал…","Дождитесь завершения. Идёт проверка файлов.",accent);
  ThreadPool.QueueUserWorkItem(delegate{
   int code=-1;string output;
   string catalogNote="";
   if(action=="prepare"){
    string op=SupportDiagnostics.Begin("catalog","local.check",game);
    try{catalogNote=CatalogFeed.Refresh(home)+"\r\nКаталог рядом с EXE: "+CatalogFeed.Import(home,LaunchContext.Directory(home));SupportDiagnostics.End(op,0,catalogNote,null);}
    catch(Exception ex){SupportDiagnostics.End(op,-1,"Чтение локального каталога.",ex);catalogNote="Локальный каталог недоступен. Для известных сборок остаётся встроенная проверка. "+StartupDiagnostics.Message(ex);}
   }
   if(pit!=null&&action=="prepare")pit.Detail=1;
   try{var result=TextEngineBridge.Execute(home,action,game,variant);output=result.Output;code=result.Code;}
   catch(Exception ex){output=StartupDiagnostics.Message(ex);}
   if(action=="prepare"&&code==1&&String.Equals(ErrorReason(output),"Файл не соответствует профилю совместимости; исходный файл сохранён: EAAntiCheat.GameServiceLauncher.exe",StringComparison.OrdinalIgnoreCase)){
    output=output.TrimEnd()+"\r\nОШИБКА: "+FontChoice.DescribeTranslation(game);
   }
   if(code==0&&action=="install"){
    if(pit!=null)pit.Step=2;
    string backupOp=SupportDiagnostics.Begin("care","backup",game);
    try{string info=SaveCareCopy(home,game);SupportDiagnostics.End(backupOp,0,info,null);output+="\r\n"+info;}
    catch(Exception ex){if(pit!=null)pit.CopyWarning=true;SupportDiagnostics.End(backupOp,-1,"Перевод установлен, но дополнительная копия не создана.",ex);output+="\r\nКопия не создана: "+ex.Message;}
   }
   string scan=null;SupportDiagnostics.CareSnapshot evidence=null;bool scanFailed=false;
   if(action=="prepare"){
    if(pit!=null)pit.Detail=2;
    string scanOp=code==0?SupportDiagnostics.Begin("care","compare",game):null;
    try{
     scan=SupportDiagnostics.CompareProgress(home,game,SupportDiagnostics.CareDirectory(),out evidence,
        delegate(int n,int total){if(pit!=null)pit.Gauge=n*333/total;});
     if(code==0)scan+="\r\n"+SaveCareCopy(home,game);
     if(scanOp!=null)SupportDiagnostics.End(scanOp,0,scan,null);
    }catch(Exception ex){scanFailed=true;scan=(scan??"")+"\r\nСравнение или копирование не завершено: "+ex.Message;if(scanOp!=null)SupportDiagnostics.End(scanOp,-1,scan,ex);}
   }
   if(code!=0&&scan!=null)output="Сравнение файлов:\r\n"+scan+"\r\n"+output;
   if(catalogNote.Length!=0)output=catalogNote+"\r\n"+output;
   if(!IsDisposed)BeginInvoke((Action)delegate{if(scan!=null){careGame=game;careSnapshot=evidence;careFailed=scanFailed;careSummary.Text=SupportDiagnostics.Redact(scan);}ApplyResult(action,code,output,game,variant);});
  });
 }

 const string CurrentProfileLine="PROFILE game=1.26 records=56134 text=0.15.5 channel=stable";
 static bool ContainsText(Control parent,string text){if(parent.Text.Contains(text))return true;foreach(Control child in parent.Controls)if(ContainsText(child,text))return true;return false;}
 int checks=0;void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
 void SelfTest(){
  // Never leave a synthetic Steam manifest in a real installation or its cache.
  string qa=Path.Combine(Path.GetTempPath(),"F1RU-UI-"+Guid.NewGuid().ToString("N"));
  NativeText.NoLinks(qa);
  if(Directory.Exists(qa)||File.Exists(qa))throw new IOException("Test directory exists.");
  Directory.CreateDirectory(qa);
  try{RunSelfTest(qa);}
  finally{
   foreach(string rel in new[]{@"client-detection\steamapps\appmanifest_3059520.acf","variant-pref-test.txt"}){
    string item=Path.Combine(qa,rel);
    NativeText.NoLinks(item);
    if(File.Exists(item))File.Delete(item);
   }
   foreach(string rel in new[]{@"client-detection\ea\_Installer",@"client-detection\ea",
     @"client-detection\steamapps\common\F1 25\_Installer",@"client-detection\steamapps\common\F1 25",
     @"client-detection\steamapps\common",@"client-detection\steamapps","client-detection",""}){
    string dir=Path.Combine(qa,rel);
    NativeText.NoLinks(dir);
    if(Directory.Exists(dir)&&Directory.GetFileSystemEntries(dir).Length==0)Directory.Delete(dir,false);
   }
  }
 }
 void RunSelfTest(string qa){
  Check(testing&&!prepared&&detectedProfile==null&&!installed&&!ready.Checked,"startup folder never grants installation readiness");
  Check(saveReport!=null&&errorReport!=null&&saveReport.Text=="Сохранить отчёт"&&errorReport.Text=="Сохранить отчёт","report export available in log and error");
  ShowPage("care");Check(currentPage=="care"&&careRepair.Text=="Исправить проблемы"&&!autoProfiles.Checked,"care page local by default");ShowPage("install");
  Check(ContainsText(pages["about"],SupportDiagnostics.BuildLabel())&&ContainsText(pages["log"],SupportDiagnostics.BuildLabel()),"same build label in About and Journal");
  RenderJournal(false);
  Check(JournalForCopy()==SupportDiagnostics.BuildLabel()+"\r\n"+SupportDiagnostics.Redact(lastLog)&&logBox.WordWrap,"support copy includes identity and redacted log; long lines wrap");
  string initialLog=lastLog;lastLog="First first operator@example.invalid";reportNote.Text="Comment for ZIP";RenderJournal(false);
  Check(!logBox.Text.Contains("example.invalid")&&!JournalForCopy().Contains(reportNote.Text),"display redacted and comment separate");
  logFind.Text="FIRST";FindInJournal();FindInJournal();Check(logBox.SelectionStart==6&&logBox.SelectionLength==5,"case-insensitive find next");
  FindInJournal();Check(logBox.SelectionStart==0&&logBox.SelectionLength==5,"find wraps");
  RenderJournal(true);Check(historyTab.Primary&&!currentTab.Primary&&lastLog.Contains("First")&&reportNote.Text=="Comment for ZIP"&&JournalForCopy().Contains(logBox.Text),"history preserves latest result and pending note");
  lastLog=initialLog;logFind.Clear();reportNote.Clear();RenderJournal(false);
  string aliasLine="CATALOG_PROFILE platform=ea template=1.27 source=signed\nPROFILE game=1.27 records=56134 text=0.15.6 channel=stable";
  ApplyResult("prepare",0,aliasLine);Check(detectedProfile!=null&&detectedProfile.CatalogPlatform=="ea"&&!CanUpdateText&&statusText.Text.Contains("профиль 1.27"),"catalog alias is distinct from measured game version and stable text updates");
  ApplyResult("prepare",0,aliasLine.Replace("template=1.27","template=1.26"));Check(!prepared&&detectedProfile==null,"broken catalog protocol denied");
  string classic="LOCAL_STATE classic_font exe_sha256=46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389 dat_sha256=070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2\r\nFONT_CHECK_OK Шрифт обнаружен.\r\n";
  ApplyResult("prepare",0,"Каталог актуален.\r\n"+classic);
  Check(statusTitle.Text=="Шрифт проверен"&&!prepared&&!install.Enabled&&detectedProfile==null,"classic diagnostic only");
  Check(lastLog.Contains("Код завершения: 0")&&!lastLog.Contains("ОШИБКА"),"classic journal success");
  ApplyResult("prepare",0,classic.Replace("070df27","170df27"));Check(!prepared&&statusTitle.Text!="Шрифт проверен","unknown pair rejected");
  ApplyResult("prepare",1,"ОШИБКА: [CLASSIC_FONT] сбой");Check(!prepared&&statusTitle.Text!="Шрифт проверен","real failures remain visible");
  bool beforeReport=busy;SaveSupportReport();Check(busy==beforeReport&&!reportBusy,"preview never opens report dialog or exports");
  busy=true;RefreshControls();Check(!saveReport.Enabled&&!errorReport.Enabled,"report export disabled during operation");busy=false;RefreshControls();
  Check(!TextEngineBridge.Mutation("prepare")&&TextEngineBridge.Mutation("install")&&TextEngineBridge.Mutation("restore"),"text mutation privilege routing");
  Check(TextEngineBridge.StartInfo(home,"prepare",Path.GetFullPath(home),"russian",null)==null,"native inspection runs in process");
  var textInstall=TextEngineBridge.StartInfo(home,"install",Path.GetFullPath(home),"russian",Guid.NewGuid().ToString("N"));
  Check(textInstall.UseShellExecute&&textInstall.Verb=="runas"&&!textInstall.RedirectStandardOutput,"install requests Windows consent");
  Check(textInstall.FileName==typeof(TextEngineBridge).Assembly.Location&&textInstall.Arguments.StartsWith("--text-commit install russian "),"text uses own native worker");
  Check(TextEngineBridge.Commit(new[]{"--text-commit","prepare","russian",home,"bad"})==2,"inspection cannot run as a text commit");
  Check(TextEngineBridge.Commit(new[]{"--text-commit","install","other",home,Guid.NewGuid().ToString("N")})==2,"commit rejects unknown variant");
  bool unknownTextAction=false;try{TextEngineBridge.Mutation("other");}catch(ArgumentException){unknownTextAction=true;}Check(unknownTextAction,"text rejects arbitrary actions");
  ApplyResult("install",1223,"ОШИБКА: Запрос Windows отменён.");Check(!prepared&&statusTitle.Text=="Запрос Windows отменён","cancel is not reported as access denied");
  ApplyResult("install",0,CurrentProfileLine);ApplyResult("restore",1223,"ОШИБКА: Запрос Windows отменён.");Check(installed&&prepared&&statusTitle.Text=="Запрос Windows отменён","cancel preserves known previous installation state");InvalidatePreparation();
  ApplyResult("prepare",3,"ОШИБКА: [RECOVERY_REQUIRED] Выполните восстановление.");Check(!prepared&&statusTitle.Text=="Нужно восстановление"&&restore.Enabled,"pending recovery offers explicit restore");

  Check(errorHint.Text.Contains("Вернуть оригинал"),"recovery shows exact navigation");
  string eaRaw="ОШИБКА: Файл не соответствует профилю совместимости; исходный файл сохранён: EAAntiCheat.GameServiceLauncher.exe";
  ApplyResult("prepare",1,eaRaw);
  Check(!prepared&&dialogStatus.Text.Contains("Версия компонента EA")&&lastLog.Contains(eaRaw)&&lastLog.Contains("ZIP"),"EA mismatch explained without losing evidence");
  ApplyResult("prepare",1,eaRaw.Replace("EAAntiCheat.GameServiceLauncher.exe","other.dat"));
  Check(!dialogStatus.Text.Contains("Версия компонента EA")&&dialogStatus.Text.Contains("other.dat"),"other mismatches unchanged");
  string fullCause="Файл не соответствует профилю совместимости: "+new string('x',210)+" конечное имя";
  ApplyResult("prepare",1,"Начало проверки\r\nОШИБКА: "+fullCause);
  Check(dialogStatus.Text==fullCause&&dialogStatus.ReadOnly&&dialogStatus.Multiline&&dialogStatus.ScrollBars==ScrollBars.Vertical&&dialogStatus.WordWrap,"error dialog preserves and scrolls complete cause");
  Check(statusText.Text.Length<=120&&contactTips.GetToolTip(statusText)==fullCause&&lastLog.Contains("Начало проверки")&&lastLog.Contains(fullCause),"compact footer and complete original journal");
  Check(errorHint.Text.Contains("совместимость")&&errorHint.Text.Contains("ZIP"),"compatibility offers local report");
  ApplyResult("install",1223,"ОШИБКА: Запрос отменён.");Check(errorHint.Text.Contains("подтвердите запрос Windows")&&!dialogStatus.Text.Contains("конечное имя"),"cancellation replaces former cause and action");
  ApplyResult("prepare",1,"Неожиданная ошибка чтения.");Check(dialogStatus.Text=="Неожиданная ошибка чтения."&&errorHint.Text==DefaultErrorHint,"unknown failure clears earlier advice");
  ApplyResult("prepare",1,"ОШИБКА: ");Check(dialogStatus.Text=="Подробности — в журнале операции."&&errorHint.Text==DefaultErrorHint,"empty reason has fallback");
  Check(statusTitle.Right+16<=folderButton.Left,"footer title and folder have separate columns");
  Check(statusText.Right+16<=folderButton.Left&&!statusText.Bounds.IntersectsWith(folderButton.Bounds),"footer status cannot paint over folder");
  Check(folderButton.Right+16<=prepare.Left,"folder and main action have separate columns");
  ShowPage("voice");Check(!header.Enabled&&!footer.Enabled&&!help.Enabled&&!journal.Enabled,"modal blocks background keyboard targets");Check(Controls.GetChildIndex(shade)==0,"modal shade above header and footer");
  OnKeyDown(new KeyEventArgs(Keys.Escape));Check(currentPage=="install"&&header.Enabled&&footer.Enabled&&help.Enabled&&journal.Enabled,"Esc restores main keyboard targets");
  Check(IsContact(TelegramUrl)&&IsContact(SteamUrl)&&IsContact(MailUrl)&&IsContact(GuideUrl)&&IsContact(TextUpdate.Repository)&&!IsContact("https://example.com"),"contact destinations");
  Check(Text.Contains("0.33.2")&&TextUpdate.LauncherVersion=="0.33.2","launcher version");
  Check(ContainsText(this,"Японский также поддерживается, но не обязателен.")&&!ContainsText(this,"Японский нужен для шрифта"),"optional Japanese base");
  Check(ContainsText(this,"Шрифт входит в этот EXE.")&&ContainsText(this,"Будет восстановлен исходный game.dat."),"native package information");
  Check(ClientSize==new Size(960,640),"window size");foreach(Control c in Controls)Check(c.Left>=0&&c.Top>=0&&c.Right<=Width&&c.Bottom<=Height,"inside frame: "+c.Text);
  foreach(string page in new[]{"install","voice","updates","restore","help","log","about"}){ShowPage(page);Check(currentPage==page&&(page=="install"?!overlayOpen:pages[page].Parent==shade),"navigation "+page);}ShowPage("install");
  Check(ContainsText(this,"Русский голос Макса · тест"),"optional Max voice entry");Check(ContainsText(this,"Голос инженера · выбор озвучки"),"optional engineer voice choice");Check(engineerVoiceButton.Bottom<=420&&pages["voice"].Height==560,"engineer entry and Max entry do not overlap");Check(voice.Items.Count==2&&SelectedVoice=="english","English default and Japanese option");Check(speechButton!=null&&speechButton.Text=="Голосовые команды","speech entry on voice page");
  Check(ParseSteamVoice("\"UserConfig\" { \"language\" \"english\" } \"MountedConfig\" { \"language\" \"japanese\" }")=="english","selected language beats mounted language");
  Check(ParseSteamVoice("\"MountedConfig\" { \"language\" \"japanese\" }")=="","no guessing from mounted language");
  Check(ParseSteamVoice("\"UserConfig\" { \"language\" \"japanese\" }")=="japanese","Japanese detected");
  Check(ParseSteamVoice("broken")=="","malformed config");
  string clientTest=Path.Combine(qa,"client-detection");Directory.CreateDirectory(clientTest);
  string eaPath=Path.Combine(clientTest,"ea");Directory.CreateDirectory(Path.Combine(eaPath,"_Installer"));
  string steamPath=Path.Combine(clientTest,"steamapps","common","F1 25");Directory.CreateDirectory(Path.Combine(steamPath,"_Installer"));
  File.WriteAllText(Path.Combine(clientTest,"steamapps","appmanifest_3059520.acf"),"test");
  Check(DetectClient(eaPath)=="EA app","EA client detection");Check(DetectClient(steamPath)=="Steam","Steam manifest takes precedence");
  Check(DetectClient(Path.Combine(clientTest,"missing"))=="Steam / EA app","unknown client not guessed");
  string savedPath=path.Text;path.Text=eaPath;RefreshVoice();Check(voiceStatus.Text.Contains("EA app")&&voiceSteam.Text.Contains("EA app"),"EA language instructions");path.Text=savedPath;
  string testPrefs=Path.Combine(Path.GetTempPath(),"f1ru-voice-test-"+Guid.NewGuid().ToString("N"),"voice.txt");
  try{SaveVoice(testPrefs,"japanese");Check(LoadVoice(testPrefs)=="japanese","Japanese preference roundtrip");SaveVoice(testPrefs,"english");Check(LoadVoice(testPrefs)=="english","atomic preference replacement");File.WriteAllText(testPrefs,"invalid");Check(LoadVoice(testPrefs)=="","invalid preference");bool rejected=false;try{SaveVoice(testPrefs,"other");}catch(ArgumentException){rejected=true;}Check(rejected,"invalid write rejected");}finally{if(File.Exists(testPrefs))File.Delete(testPrefs);Directory.Delete(Path.GetDirectoryName(testPrefs));}
  ready.Checked=true;ApplyResult("prepare",0,CurrentProfileLine);voice.SelectedIndex=1;Check(SelectedVoice=="japanese"&&!prepared&&!ready.Checked&&!install.Enabled,"voice change invalidates readiness");Check(voiceSummary.Text.Contains("Японская"),"Japanese summary");voice.SelectedIndex=0;Check(voiceSummary.Text.Contains("Английская"),"English summary");
  Check(translation.Items.Count==2&&SelectedTranslation==TranslationVariants.Russian,"translation default");
  ready.Checked=true;ApplyResult("prepare",0,CurrentProfileLine);translation.SelectedIndex=1;
  Check(SelectedTranslation==TranslationVariants.OriginalNames&&!prepared&&!ready.Checked&&!install.Enabled,"variant change invalidates readiness");
  Check(SelectedVoice=="english"&&translationHint.Text.Contains("Пилоты"),"variant independent from voice");
  Check(!checkUpdate.Enabled&&!applyUpdate.Enabled&&!installUpdate.Enabled,"standard updater does not replace original names");
  Check(translation.Bottom<translationHint.Top&&translationHint.Bottom<settingsVoice.Top,"translation controls do not overlap");
  string prefs=Path.Combine(qa,"variant-pref-test.txt");
  TranslationVariants.Save(prefs,TranslationVariants.OriginalNames);Check(TranslationVariants.Load(prefs)==TranslationVariants.OriginalNames,"variant preference roundtrip");
  TranslationVariants.Save(prefs,TranslationVariants.Russian);Check(TranslationVariants.Load(prefs)==TranslationVariants.Russian,"variant preference overwrite");
  File.WriteAllText(prefs,"unknown");Check(TranslationVariants.Load(prefs)==TranslationVariants.Russian,"invalid variant falls back");
  bool invalid=false;try{TranslationVariants.Save(prefs,"../bad");}catch(ArgumentException){invalid=true;}Check(invalid,"invalid variant rejected");File.Delete(prefs);
  busy=true;RefreshControls();Check(!translation.Enabled,"variant frozen while busy");busy=false;
  translation.SelectedIndex=0;Check(!checkUpdate.Enabled&&SelectedVoice=="english","standard update awaits recheck");
  Check(!install.Enabled,"initial gate");ready.Checked=true;Check(!install.Enabled,"checkbox alone");ApplyResult("prepare",0,CurrentProfileLine);Check(install.Enabled,"prepared");path.Text+="_test";Check(!prepared&&!install.Enabled,"path invalidation");busy=true;RefreshControls();Check(!checkUpdate.Enabled&&!applyUpdate.Enabled&&!prepare.Enabled&&!restore.Enabled&&!path.Enabled&&!voice.Enabled&&!voiceSteam.Enabled&&!voiceRefresh.Enabled,"busy");var closing=new FormClosingEventArgs(CloseReason.UserClosing,false);OnFormClosing(closing);Check(closing.Cancel,"busy close");
  ApplyResult("install",1,"ОШИБКА: Тест");Check(!prepared&&!install.Enabled,"failed install");ApplyResult("prepare",0,CurrentProfileLine);ApplyResult("install",0,CurrentProfileLine);Check(statusTitle.Text=="Перевод установлен","installed");ApplyResult("restore",0,"PASS");Check(!install.Enabled&&statusTitle.Text=="Оригинал восстановлен","restored");
  Check(detectedProfile==null&&!checkUpdate.Enabled&&!installUpdate.Enabled,"unknown profile updater gate");
  ready.Checked=true;ApplyResult("prepare",0,"PROFILE game=1.18 records=56439 text=0.15.5.118 channel=pinned");
  Check(prepared&&install.Enabled&&detectedProfile.GameVersion=="1.18","1.18 preparation");
  Check(packageVersion.Text.Contains("1.18")&&packageVersion.Text.Contains("0.15.5.118"),"1.18 exact displayed version");
  Check(!checkUpdate.Enabled&&!applyUpdate.Enabled&&!installUpdate.Enabled&&updateMessage.Text.Contains("EXE"),"1.18 pinned UI update gate");Check(downloadRelease.Enabled&&IsContact(TextUpdate.Repository+"/releases"),"legacy full archive link available");
  ApplyResult("prepare",0,"PROFILE game=1.24 records=55991 text=0.15.5.124 channel=pinned");
  Check(prepared&&install.Enabled&&packageVersion.Text.Contains("0.15.5.124")&&!checkUpdate.Enabled,"1.24 preparation and pinning");
  ApplyResult("prepare",0,"PROFILE game=1.20 records=55991 text=0.15.6.120 channel=pinned");
  Check(prepared&&install.Enabled&&detectedProfile.GameVersion=="1.20"&&packageVersion.Text.Contains("0.15.6.120")&&!checkUpdate.Enabled,"1.20 preparation and pinning");
  ApplyResult("prepare",0,CurrentProfileLine);candidate=new TextUpdate{Available=true};RefreshControls();
  Check(checkUpdate.Enabled&&applyUpdate.Enabled&&installUpdate.Enabled,"current profile stable UI regression");
  path.Text+="_different";Check(detectedProfile==null&&candidate==null&&!prepared&&!applyUpdate.Enabled,"path clears profile and candidate");
  ApplyResult("prepare",0,CurrentProfileLine);candidate=new TextUpdate{Available=true};translation.SelectedIndex=1;
  Check(detectedProfile==null&&candidate==null&&!prepared&&!install.Enabled,"variant clears profile and candidate");
  ApplyResult("prepare",0,"PROFILE game=1.26 records=56134 text=0.15.5.1 channel=stable");
  Check(packageVersion.Text.Contains("0.15.5.1")&&!checkUpdate.Enabled,"original-names exact displayed text version");
  translation.SelectedIndex=0;ApplyResult("prepare",0,"PREPARE PASS");Check(!prepared&&detectedProfile==null,"missing structured profile rejected");
  ApplyResult("prepare",0,"PROFILE game=1.18 records=56134 text=0.15.5.118 channel=pinned");Check(!prepared&&detectedProfile==null,"mismatched profile count rejected");
  ApplyResult("prepare",0,CurrentProfileLine+"\r\n"+CurrentProfileLine);Check(!prepared,"duplicate profile rejected");
  ApplyResult("prepare",0,CurrentProfileLine);ApplyResult("install",1,CurrentProfileLine+"\r\nОШИБКА: fixture");Check(detectedProfile==null&&!prepared,"failed operation cannot retain profile");
  ApplyResult("prepare",0,CurrentProfileLine,path.Text+"_old",SelectedTranslation);Check(detectedProfile==null&&!prepared,"stale path result rejected");
  string validPath=path.Text;path.Text=@"C:\bad|path";ApplyResult("prepare",1,"Invalid fixture path",path.Text,SelectedTranslation);Check(detectedProfile==null&&!prepared&&statusTitle.Text=="Операция не завершена","invalid path result does not crash UI");path.Text=validPath;

  ApplyResult("prepare",0,CurrentProfileLine);ready.Checked=true;candidate=new TextUpdate{Available=true};previewPending=true;RefreshControls();Check(!checkUpdate.Enabled&&!applyUpdate.Enabled&&!installUpdate.Enabled&&!install.Enabled&&!restore.Enabled&&recoverUpdate.Enabled&&prepare.Text=="Восстановить пакет","interrupted update blocks writes and exposes recovery");previewPending=false;RefreshControls();ShowPage("confirm");Check(AcceptButton==installCancel,"install confirmation defaults to cancel");ShowPage("restore");Check(AcceptButton==restoreCancel,"restore confirmation defaults to cancel");
  Check(BackColor==Theme.Background&&ForeColor==Theme.Ink,"dark main palette");Check(Font.SizeInPoints==10.5f,"readable minimum base text");Check(backdrop!=null&&headerMark!=null,"verified reference artwork present");
  ShowPage("settings");Check(overlayOpen&&currentPage=="settings","settings overlay");OnKeyDown(new KeyEventArgs(Keys.Escape));Check(!overlayOpen&&currentPage=="install","Esc returns home");
  foreach(string id in new[]{"settings","confirm","voice","updates","restore","help","log","about","error","success","progress"}){ShowPage(id);Check(currentPage==id,"designed view "+id);Panel panel=pages[id];Check(panel.Left>=0&&panel.Top>=0&&panel.Right<=960&&panel.Bottom<=640,"modal bounds "+id);foreach(Control control in panel.Controls)Check(control.Left>=0&&control.Top>=0&&control.Right<=panel.Width&&control.Bottom<=panel.Height,"modal content bounds "+id+" / "+control.Text);}
  ShowPage("install");Check(!Confirm("test","test"),"test mode cannot approve mutation");bool prior=busy;Run("prepare");Check(busy==prior,"preview cannot execute backend");

 }

 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool SetProcessDPIAware();
 internal void DesignState(string state){
  path.Text=@"C:\F1RU-UI-Test";
  if(state=="settings-error"){path.Text=@"C:\bad|path";ShowPage("settings");CompleteSettings();return;}
  if(state=="interrupted"){previewPending=true;ShowPage("updates");updateMessage.Text="Предыдущее обновление было прервано. Верните прежний пакет, прежде чем продолжать установку.";return;}
  if(state=="original-updates"){translation.SelectedIndex=1;ApplyResult("prepare",0,"PROFILE game=1.26 records=56134 text=0.15.5.1 channel=stable");ShowPage("updates");return;}
  if(state=="first-launch"){path.Text="";ShowPage("settings");return;}
  if(state=="ready"||state=="confirm"||state=="installed"||state=="legacy120"||state=="updates"||state=="error"||state=="installing"){ready.Checked=true;ApplyResult("prepare",0,state=="legacy120"?"PROFILE game=1.20 records=55991 text=0.15.6.120 channel=pinned":CurrentProfileLine);}
  if(state=="installed"){ApplyResult("install",0,CurrentProfileLine);ShowPage("success");}
  else if(state=="error"){ApplyResult("install",1,"ОШИБКА: Структура игровых ресурсов изменилась. Нужен новый профиль совместимости, файлы сохранены.");ShowPage("error");}
  else if(state=="installing"){busy=true;RefreshControls();SetStatus("Устанавливаем перевод…","Дождитесь завершения проверки и записи файлов.",accent);}
  else if(state=="legacy120"||state=="updates")ShowPage("updates");
  else if(state=="original-names"){translation.SelectedIndex=1;ShowPage("settings");}
  else if(state=="confirm"){ready.Checked=false;ShowPage("confirm");}
  else if(pages.ContainsKey(state))ShowPage(state);else ShowPage("install");
 }
 static int fatalDiagnosticExit;
 static void RecordFatal(Exception ex){string operation=SupportDiagnostics.Begin("launcher","unhandled","");SupportDiagnostics.End(operation,-1,"Необработанное исключение; приложение завершает работу.",ex);}
 [STAThread]static int Main(string[] args){
  if(args.Length>0)return RunApplication(args);
  AppDomain.CurrentDomain.UnhandledException+=(sender,eventArgs)=>RecordFatal(eventArgs.ExceptionObject as Exception);
  Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
  Application.ThreadException+=(sender,eventArgs)=>{fatalDiagnosticExit=1;RecordFatal(eventArgs.Exception);MessageBox.Show("Работа лаунчера прервана.\nДля диагностики повторно откройте лаунчер: «Журнал» → «Сохранить отчёт».","F1 25 на русском");Application.Exit();};
  try{int code=RunApplication(args);return fatalDiagnosticExit!=0?fatalDiagnosticExit:code;}
  catch(Exception ex){RecordFatal(ex);MessageBox.Show(StartupDiagnostics.Message(ex)+"\n\nДля диагностики после повторного запуска откройте «Журнал» → «Сохранить отчёт».","F1 25 на русском");return 1;}
 }
 static int RunApplication(string[] args){SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  if(args.Length>0&&args[0]=="--text-commit")return TextEngineBridge.Commit(args);
  if(args.Length>0&&args[0]=="--restore-original")return TextEngineBridge.RestoreOriginal(args);
  if(args.Length>0&&args[0]=="--engineer-commit")return EngineerVoicePanel.RunElevated(args);
  if(args.Length==2&&args[0]=="--catalog-self-test"){
   try{
    string here=AppDomain.CurrentDomain.BaseDirectory;var m=Updates.Read(Path.Combine(here,"manifest.json"));int checkedPairs=0;
    foreach(object item in (System.Collections.IEnumerable)m["native_profiles"]){
     var p=item as Dictionary<string,object>;if(p==null||!p.ContainsKey("game_version")||Convert.ToString(p["game_version"])!="1.27")continue;
     string exe=Convert.ToString(p["exe_sha256"]),stock=Convert.ToString(p["dat_original"]),installed=Convert.ToString(p["dat_installed"]);
     foreach(string dat in new string[]{stock,installed}){var row=CatalogFeed.Match(here,exe,dat);if(row.Length!=5||row[0]!=Convert.ToString(p["platform"])||row[1]!=exe||row[2]!=exe||row[3]!=stock||row[4]!=installed)throw new InvalidDataException("Seed identity mismatch");checkedPairs++;}
    }
    if(checkedPairs!=4)throw new InvalidDataException("Expected exactly four known pairs");
    File.WriteAllText(args[1],"CATALOG_PACKAGE_PASS exact_pairs=4 game_writes=0 network_calls=0",Encoding.UTF8);return 0;
   }catch(Exception ex){File.WriteAllText(args[1],StartupDiagnostics.Message(ex),Encoding.UTF8);return 1;}
  }
  if(args.Length==2&&args[0]=="--launch-context-self-test"){
   try{string directory=LaunchContext.Directory(AppDomain.CurrentDomain.BaseDirectory);File.WriteAllText(args[1],new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{status="PASS",singleExe=Environment.GetEnvironmentVariable("F1RU_SINGLE_EXE")=="1",buildLabel=SupportDiagnostics.BuildLabel(),launcherDirectory=directory,packageDirectory=AppDomain.CurrentDomain.BaseDirectory,gameWrites=0,registryWrites=0,gameLaunched=false}),Encoding.UTF8);return 0;}
   catch(Exception ex){File.WriteAllText(args[1],"LAUNCH_CONTEXT_FAIL "+ex.Message,Encoding.UTF8);return 1;}
  }
  if(args.Length==2&&args[0]=="--engineer-voice-self-test")return EngineerVoicePanel.SelfTest(AppDomain.CurrentDomain.BaseDirectory,args[1]);
  if(args.Length==2&&args[0]=="--engineer-design-preview"){using(var w=new Launcher(true)){w.PreviewRadio(args[1]);Application.Run(w);}return 0;}
  if(args.Length==2&&args[0]=="--max-voice-self-test")return MaxVoiceWindow.SelfTest(AppDomain.CurrentDomain.BaseDirectory,args[1]);
  if(args.Length==2&&args[0]=="--speech-self-test")return SpeechWindow.SelfTest(AppDomain.CurrentDomain.BaseDirectory,args[1]);
  if(args.Length==3&&args[0]=="--speech-host-test")return SpeechWindow.HostTest(AppDomain.CurrentDomain.BaseDirectory,args[1],args[2]);
  if(args.Length==2&&args[0]=="--max-design-preview"){Glyphs.Load(AppDomain.CurrentDomain.BaseDirectory);using(var w=MaxVoiceWindow.CreatePreview(AppDomain.CurrentDomain.BaseDirectory,args[1]))Application.Run(w);return 0;}
  if(args.Length==2&&args[0]=="--speech-design-preview"){Glyphs.Load(AppDomain.CurrentDomain.BaseDirectory);using(var w=SpeechWindow.CreatePreview(AppDomain.CurrentDomain.BaseDirectory,args[1]))Application.Run(w);return 0;}
  bool first;using(var mutex=new Mutex(true,"Local\\Karsvein-F1RU-021",out first)){if(!first&&args.Length==0){MessageBox.Show("Лаунчер уже открыт.","F1 25");return 1;}
   if(args.Length==0)SupportDiagnostics.Initialize(AppDomain.CurrentDomain.BaseDirectory);
   using(var f=new Launcher(args.Length>0)){
    if(args.Length==2&&args[0]=="--ink-self-test")return f.InkTest(args[1]);
    if(args.Length==2&&args[0]=="--self-test"){try{f.SelfTest();File.WriteAllText(args[1],"UI_TEST_PASS checks="+f.checks+" real_game_writes=false",Encoding.UTF8);return 0;}catch(Exception ex){File.WriteAllText(args[1],ex.ToString());return 1;}}
    if(args.Length==2&&args[0]=="--design-preview")f.Shown+=(a,e)=>f.DesignState(args[1]);else if(args.Length>0)return 2;
    Application.Run(f);return 0;
   }
  }
 }
}


// Font changes are a reversible transition between two published localization
// layouts, not a new game profile. Unknown files and unsupported builds fail closed.
internal static class FontChoice {
 const string Modern="bc4554d1e5c13b594a34409fb79bc677f2257ae74fdbf3de2ef52819ef72732b",Classic="49f786c9f63d75d91d51fc1e5fe108b94456e3b3c1b5e3d0e0ca8a81363baf4c";
 const string ModernDat="9c93b8251d0c6f576c2e346247edb47a789da2837f7e2da4fedb2d434986cdec",ClassicDat="070df27be57f5bd00c3b80d2c30773047a9c781d6ede7fc75556c2df8cf8cdc2";
 const string Original="a9ba34ba392fe5e3c78949619666267d76746d522691426bedde1e5666afa7ec";
 const string Ui=@"2025_asset_groups\ui_package\",Target=Ui+"fonts_russian_r_p.erp";
 // Read-only evidence for the error dialog. Never authorizes an installation.
 internal static string DescribeTranslation(string game){
  string text,version="не определена";
  try{version=System.Diagnostics.FileVersionInfo.GetVersionInfo(PathAt(game,"EAAntiCheat.GameServiceLauncher.exe")).FileVersion??version;}
  catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}
  try{
   string d=Hash(PathAt(game,"game.dat"));
   if(d==Original)text="Найден оригинальный game.dat Steam 1.27.";
   else if(d!=ModernDat&&d!=ClassicDat)text="Состояние перевода не определено для этой версии game.dat.";
   else{
    string font=Hash(PathAt(game,Target));
    text=font==(d==ModernDat?Modern:Classic)
      ?"Русский перевод уже на диске. Шрифт: "+(d==ModernDat?"современный.":"классический.")
      :"Русский game.dat найден, но шрифт не совпадает с ним.";
   }
  }catch(Exception ex){text="Проверка текста и шрифта не завершена: "+ex.GetType().Name+" (0x"+ex.HResult.ToString("X8")+").";}
  return text+"\r\n[EA_PROFILE] Версия компонента EA не совпадает с профилем игры. EAAntiCheat.GameServiceLauncher.exe: "+version+". Установка остановлена.";
 }
 internal static string ClassicDatFor(string modernDat){return modernDat==ModernDat?ClassicDat:"";}
 static void Need(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
 static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","").ToLowerInvariant();}
 static string Hash(Stream s){using(var h=System.Security.Cryptography.SHA256.Create())return Hex(h.ComputeHash(s));}
 static string Hash(string path){using(var f=File.OpenRead(path))return Hash(f);}
 static string Hash(byte[] bytes){using(var s=new MemoryStream(bytes,false))return Hash(s);}
 static string PathAt(string root,string relative){
  Need(!String.IsNullOrWhiteSpace(root)&&Path.IsPathRooted(root),"Выберите папку игры.");
  string full=Path.GetFullPath(Path.Combine(root,relative));
  Need(!full.StartsWith(@"\\",StringComparison.Ordinal)&&full.IndexOf(':',2)<0,"Нужна локальная папка.");
  for(string p=full;!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p)){
   try{Need((File.GetAttributes(p)&FileAttributes.ReparsePoint)==0,"Путь содержит ссылку: "+p);}
   catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
  }
  return full;
 }
 static byte[] Asset(string name){
  using(var s=typeof(FontChoice).Assembly.GetManifestResourceStream("F1RU.FontChoice.zip")){
   Need(s!=null&&s.Length<4000000&&Hash(s)=="dd42c41014d9f8cb9327cb5be7c2b4c54729941c0e9c78d05ccbcf562a7c9714","Повреждён комплект шрифтов.");s.Position=0;
   using(var zip=new System.IO.Compression.ZipArchive(s,System.IO.Compression.ZipArchiveMode.Read)){
    var e=zip.GetEntry(name);Need(e!=null&&e.Length<4000000,"Нет ресурса шрифта.");
    using(var src=e.Open())using(var dst=new MemoryStream()){src.CopyTo(dst);return dst.ToArray();}
   }
  }
 }
 internal static byte[] ClassicBytes(){var bytes=Asset("classic.erp");Need(Hash(bytes)==Classic,"Повреждён классический шрифт.");return bytes;}
 static byte[] FontBytes(string home,bool classic){
  if(classic)return ClassicBytes();
  string p=PathAt(home,@"payload\fonts_russian_r_p.erp");Need(new FileInfo(p).Length==3848436,"Неверный размер шрифта.");
  byte[] b=File.ReadAllBytes(p);Need(Hash(b)==Modern,"Повреждён современный шрифт.");return b;
 }
 // Reconstruct the three sample lines from glyphs and their original atlas metrics.
 static Bitmap Preview(bool classic){
  var image=new Bitmap(600,186);
  using(var g=Graphics.FromImage(image))using(var r=new BinaryReader(new MemoryStream(Asset(classic?"classic.preview":"modern.preview")))){
   g.Clear(Color.FromArgb(21,24,28));g.InterpolationMode=InterpolationMode.HighQualityBicubic;
   for(int line=0;line<3;line++){
    int width=r.ReadInt32(),count=r.ReadInt32();float scale=Math.Min(0.70f,560f/width);
    for(int j=0;j<count;j++){
     int x=r.ReadInt32(),y=r.ReadInt32(),w=r.ReadInt32(),h=r.ReadInt32();
     using(var tile=new Bitmap(w,h)){
      for(int py=0;py<h;py++)for(int px=0;px<w;px++)tile.SetPixel(px,py,Color.FromArgb(Math.Max(0,Math.Min(255,(r.ReadByte()-111)*8)),245,245,249));
      g.DrawImage(tile,16+x*scale,3+line*60+y*scale,w*scale,h*scale);
     }
    }
   }
  }
  return image;
 }
 static void Closed(){
  foreach(string name in new[]{"F1_25","F1_25_dx12"})foreach(var p in Process.GetProcessesByName(name))using(p)throw new IOException("Закройте F1 25 перед сменой шрифта.");
 }
 static void Verify(string path,string expected){Need(Hash(path)==expected,"Контрольная сумма не совпала: "+Path.GetFileName(path));}
 static void Guard(string game,List<FileStream> held){
  var entries=new Dictionary<string,string>{
   {"F1_25.exe","46009bd31f49d93a92d73cbd0b66131d2b37964a92da7293168d3c3a872d9389"},
   {"EAAntiCheat.cfg","a470ffdb8b308a896eea300fa0224940ee3d3df1bd7c277a94402ad91d6530f5"},
   {"EAAntiCheat.GameServiceLauncher.exe","b8c1df3cd45f362df88c5a5aa3aeca23e06be1a48c09b292bede7aedf2d87a0d fd6fe2849ac3ded893af219407657e3bd8995fbebc38b5a63cb58976e2791a25 0596c7790193648594f748900d08b16d209aa02d738a501a684e54192984ecb2"},
   {Ui+"fonts_russian.erp","31ef1c1a5067bcd88cc54febcbfe48999e151b8e82dcc63903559f1576922a44"},
   {Ui+"fonts_japanese.erp","a60f5a509f2fdb22ef4e5530652ef5386a065e48f75e6eeab243d32e7dada413"},
   {Ui+"fonts_efigs_r_p.erp","6fcd0415d4c1ca48b83dfd3137487844847457347bb72fed2ec421ca38c897d7"}
  };
  foreach(var pair in entries){
   string p=PathAt(game,pair.Key);var f=File.OpenRead(p);held.Add(f);
   Need(Array.IndexOf(pair.Value.Split(' '),Hash(f))>=0,"Файл не совпадает с профилем Steam 1.27: "+pair.Key);
   if(pair.Key.EndsWith(".exe",StringComparison.Ordinal))TranslationRepair.RequirePublisher(p);
  }
 }
 static void CopyChecked(string source,string target,string expected){
  if(!File.Exists(target)){
   string tmp=Path.Combine(Path.GetDirectoryName(target),Guid.NewGuid().ToString("N")+".tmp");File.Copy(source,tmp,false);
   try{Verify(tmp,expected);File.Move(tmp,target);}finally{if(File.Exists(tmp))File.Delete(tmp);}
  }
  Verify(target,expected);
 }
 static void ReplaceFrom(string source,string target,string expected){
  string tmp=Path.Combine(Path.GetDirectoryName(target),Guid.NewGuid().ToString("N")+".tmp");File.Copy(source,tmp,false);
  try{Verify(tmp,expected);File.Replace(tmp,target,null);}finally{if(File.Exists(tmp))File.Delete(tmp);}
 }
 static bool Recognized(PackFeed feed,bool old,string sha){
  return sha==(old?Classic:Modern)||feed.KnownFont(old,sha);
 }
 static byte[] DownloadFont(PackFeed.Item item,string op,Action<string,double> phase){
  string target=Path.Combine(PackFeed.Root,"fonts",item.FileName);
  bool cached=item.Fetch(target,delegate(string kind,long received){
   phase(kind,received/(double)item.Size);
  },CancellationToken.None);
  SupportDiagnostics.Stage(op,cached?"font.cache":"font.download",cached?"Взято из проверенного кэша.":"Получен только нужный шрифт.");
  return ReadUpdate(target,item);
 }
 internal static byte[] ReadUpdate(string target,PackFeed.Item item){
  Resumable.Local(target);
  using(var f=File.Open(target,FileMode.Open,FileAccess.Read,FileShare.Read)){
   Need(f.Length==item.Size&&Hash(f)==item.Hash,"Проверка обновления шрифта не пройдена.");
   f.Position=0;
   using(var reader=new BinaryReader(f)){
    var b=reader.ReadBytes(item.Size);
    Need(b.Length==item.Size&&BitConverter.ToUInt32(b,0)==0x4b505245&&BitConverter.ToUInt32(b,4)==3,"Неизвестная версия шрифта.");
    return b;
   }
  }
 }
 static void Apply(string home,string game,bool classic,string op,PackFeed.Item update,bool offline,Action<string,double> phase){
  Closed();var held=new List<FileStream>();
  try{
   SupportDiagnostics.Stage(op,"font.profile","Steam 1.27 · проверка подписей и контрольных сумм");
   Guard(game,held);
   string folder=PathAt(game,".f1ru-v25-"+Original);
   Verify(PathAt(folder,"game.dat"),Original);
   using(File.Open(PathAt(folder,"operation.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
    Need(!File.Exists(PathAt(folder,"pending.json")),"Сначала завершите восстановление перевода.");
    string dat=PathAt(game,"game.dat"),font=PathAt(game,Target),before=Hash(dat),oldFont=Hash(font);
    Need(before==ClassicDat||before==ModernDat,"Сначала установите совместимый русский перевод для Steam 1.27.");
    var feed=PackFeed.Load();
    Need(Recognized(feed,true,oldFont)||Recognized(feed,false,oldFont),"Неизвестный шрифт. Сначала проверьте файлы перевода.");
    string expectedOld=before==ClassicDat?Classic:Modern,after=classic?ClassicDat:ModernDat,newFont=classic?Classic:Modern;
    string savedDat=PathAt(folder,(before==ClassicDat?"font-classic.dat":"font-modern.dat")),savedFont=PathAt(folder,(before==ClassicDat?"font-classic.erp":"font-modern.erp"));
    if(!Recognized(feed,before==ClassicDat,oldFont)){
     // Only recover a split pair when both backups prove this exact prior state.
     Verify(savedDat,before);Verify(savedFont,expectedOld);Closed();Verify(dat,before);Verify(font,oldFont);
     ReplaceFrom(savedFont,font,expectedOld);Verify(font,expectedOld);oldFont=expectedOld;
    }
    if(update!=null){
     Need(feed.KnownFont(classic,update.Hash)&&(offline||feed.Font(classic).Hash==update.Hash),
          "Индекс шрифтов изменился. Заново откройте раздел «Шрифты».");
     newFont=update.Hash;
    }
    if(before==after&&newFont==oldFont)return;
    if(oldFont!=expectedOld)savedFont=PathAt(folder,"font-saved-"+oldFont+".erp");
    // A same-layout update is a single file replacement. Never accept a
    // length, archive record or patch instruction from the online channel.
    byte[] bytes;
    if(update==null)bytes=FontBytes(home,classic);
    else if(offline){
     bytes=ReadUpdate(Path.Combine(PackFeed.Root,"fonts",update.FileName),update);
     SupportDiagnostics.Stage(op,"font.offline","Выбран проверенный шрифт без сети.");
    }else bytes=DownloadFont(update,op,phase);
    phase("install",.5);
    Closed();Verify(dat,before);Verify(font,oldFont);
    SupportDiagnostics.Stage(op,"font.backup","Сохранение предыдущего комплекта");
    CopyChecked(dat,savedDat,before);CopyChecked(font,savedFont,oldFont);
    string id=Guid.NewGuid().ToString("N"),staged=PathAt(folder,id+".dat"),asset=PathAt(folder,id+".erp");
    bool madeDat=false,madeFont=false,changedDat=false,changedFont=false;
    try{
     if(before!=after){
     File.Copy(savedDat,staged,false);madeDat=true;
     // The two verified localized archives differ only in the Russian font resource length record.
     using(var f=File.Open(staged,FileMode.Open,FileAccess.Write,FileShare.None)){
      f.Position=93448016;string record=classic?"bcff6a592fc8ebd440bac181a85dfa1e":"f5c6c02579793a28c791a4488933f901";
      for(int i=0;i<32;i+=2)f.WriteByte(Convert.ToByte(record.Substring(i,2),16));f.Flush(true);
     }
     Verify(staged,after);
     }
     using(var f=File.Open(asset,FileMode.CreateNew,FileAccess.Write,FileShare.None)){madeFont=true;f.Write(bytes,0,bytes.Length);f.Flush(true);}
     Verify(asset,newFont);Verify(font,oldFont);Verify(dat,before);Closed();
     phase("install",.75);
     SupportDiagnostics.Stage(op,"font.commit","Замена шрифта и проверка результата");
     File.Replace(asset,font,null);changedFont=true;
     if(before!=after){File.Replace(staged,dat,null);changedDat=true;}
     Verify(font,newFont);Verify(dat,after);
    }catch{
     if(changedDat){Verify(dat,after);ReplaceFrom(savedDat,dat,before);}
     if(changedFont){Verify(font,newFont);ReplaceFrom(savedFont,font,oldFont);}
     throw;
    }finally{if(madeDat&&File.Exists(staged))File.Delete(staged);if(madeFont&&File.Exists(asset))File.Delete(asset);}
   }
  }finally{foreach(var stream in held)stream.Dispose();}
 }
 static string Problem(Exception ex){
  return ex is UnauthorizedAccessException?"Windows отказала в доступе. Проверьте права записи в папку игры. "+ex.Message:ex.Message;
 }
 public static void Show(IWin32Window owner,string home,string game,bool testing){
  using(var f=new Form())using(var first=Preview(false))using(var second=Preview(true)){
   f.Text="Шрифт в игре";f.ClientSize=new Size(686,463);f.StartPosition=FormStartPosition.CenterParent;f.FormBorderStyle=FormBorderStyle.FixedDialog;
   f.MaximizeBox=false;f.MinimizeBox=false;f.AutoScaleDimensions=new SizeF(96,96);f.AutoScaleMode=AutoScaleMode.Dpi;
   f.Font=new Font("Segoe UI",10);f.BackColor=Color.FromArgb(29,33,38);f.ForeColor=Color.White;
   var modern=new RadioButton{Text="Современный",Bounds=new Rectangle(24,18,170,36),Checked=true};
   var classic=new RadioButton{Text="Классический · v0.28",Bounds=new Rectangle(199,18,231,36)};
   var source=new ComboBox{AccessibleName="Источник шрифта",Bounds=new Rectangle(446,23,216,30),
       DropDownStyle=ComboBoxStyle.DropDownList,Visible=false,FlatStyle=FlatStyle.Flat,
       BackColor=Color.FromArgb(47,51,58),ForeColor=Color.White};
   PackFeed offers=null;
   var saved=new PackFeed.Item[2];
   var revisions=new int[2];
   Action chooseSource=delegate{
    int i=classic.Checked?1:0;
    source.Items.Clear();
    source.Visible=offers!=null&&offers.Font(classic.Checked)!=null;
    if(!source.Visible)return;
    source.Items.Add("Последний · r"+offers.FontVersion(classic.Checked));
    if(saved[i]!=null)source.Items.Add("Без сети · r"+revisions[i]);
    source.Items.Add("Встроенный · r1");
    source.SelectedIndex=0;
   };
   classic.CheckedChanged+=delegate{chooseSource();};
   var picture=new PictureBox{Bounds=new Rectangle(24,61,638,194),SizeMode=PictureBoxSizeMode.Zoom,Image=first};
   var display=new SignalStrip("check",new Rectangle(68,113,550,84)){Visible=false,BackColor=f.BackColor};
   f.Controls.Add(display);
   modern.CheckedChanged+=delegate{picture.Image=modern.Checked?first:second;};
   var help=new Label{Text="Образец из игровых шрифтов. В игре масштаб может отличаться. Смена доступна после установки перевода для Steam 1.27 с английским языком игры.",Bounds=new Rectangle(24,268,638,52)};
   var state=new Label{Text="Определяем установленный шрифт…",Bounds=new Rectangle(24,328,638,69)};
   var apply=new Button{Text="Применить шрифт",Enabled=false,Bounds=new Rectangle(24,400,310,40),BackColor=Color.White,ForeColor=Color.Black,FlatStyle=FlatStyle.Flat};
   var close=new Button{Text="Закрыть",Bounds=new Rectangle(352,400,310,40),FlatStyle=FlatStyle.Flat};
   f.Controls.AddRange(new Control[]{modern,classic,source,picture,help,state,apply,close});close.Click+=delegate{f.Close();};
   bool busy=false;f.FormClosing+=(s,e)=>{if(busy)e.Cancel=true;};
   f.Shown+=delegate{
    if(testing){state.Text="Предпросмотр. Файлы игры не изменяются.";return;}
    busy=true;close.Enabled=modern.Enabled=classic.Enabled=false;
    ThreadPool.QueueUserWorkItem(delegate{
     bool can=false,isClassic=false;string message;
     try{
      string d=Hash(PathAt(game,"game.dat"));
      Need(d==ModernDat||d==ClassicDat,"Нет подходящего установленного перевода Steam 1.27. Доступен только просмотр.");
      string a=Hash(PathAt(game,Target));var feed=PackFeed.Load();
      string cache=Path.Combine(PackFeed.Root,"fonts");
      for(int i=0;i<2;i++)saved[i]=feed.CachedFont(i==1,cache,out revisions[i]);
      offers=feed;
      Need(Recognized(feed,true,a)||Recognized(feed,false,a),"Файл шрифта не опознан. Проверьте перевод.");
      isClassic=d==ClassicDat;can=true;
      message=!Recognized(feed,isClassic,a)?"Файлы не совпадают. При применении проверим предыдущую копию.":"Сейчас установлен: "+(isClassic?"классический · v0.28":"современный")+". Для возврата выберите другой вариант.";
     }catch(Exception ex){message=Problem(ex);}
     f.BeginInvoke((Action)delegate{busy=false;close.Enabled=modern.Enabled=classic.Enabled=true;classic.Checked=isClassic;modern.Checked=!isClassic;chooseSource();state.Text=message;apply.Enabled=can;});
    });
   };
   apply.Click+=delegate{
    if(testing||busy||offers==null)return;
    bool choice=classic.Checked;
    int style=choice?1:0;
    bool local=source.Visible&&source.Items.Count==3&&source.SelectedIndex==1;
    PackFeed.Item update=local?saved[style]:source.Visible&&source.SelectedIndex==0?offers.Font(choice):null;
    if(MessageBox.Show(f,"Закройте игру. Лаунчер сохранит текущую пару файлов и при необходимости заменит шрифт и его запись в game.dat. "+
       (update!=null&&!local?"Если нужного шрифта нет в кэше, загрузим только его с GitHub. ":"")+"Продолжить?","Смена шрифта",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
    busy=true;source.Enabled=apply.Enabled=close.Enabled=classic.Enabled=modern.Enabled=false;state.Text="Проверяем файлы шрифта…";
    picture.Visible=false;display.Kind="check";display.Visible=true;
    Action<string,double> phase=delegate(string kind,double fraction){
     f.BeginInvoke((Action)delegate{
      if(!busy||f.IsDisposed)return;
      display.Kind=kind=="install"?"install":kind=="download"||kind=="resume"||kind=="retry"?"download":"check";
      display.Fraction=fraction;display.Invalidate();
      state.Text=kind=="install"?"Сохраняем резервную копию и применяем шрифт…":
         kind=="retry"?"Связь прервалась. Возобновляем загрузку…":
         display.Kind=="download"?"Загружаем выбранный шрифт · "+(int)(fraction*100)+" %":"Проверяем целостность шрифта…";
     });
    };
    ThreadPool.QueueUserWorkItem(delegate{
     string op=SupportDiagnostics.Begin("font",choice?"classic":"modern",game),message;
     bool installed=false;
     try{
      Apply(home,game,choice,op,update,local,phase);installed=true;
      message="Проверено. Установлен "+(choice?"классический шрифт":"современный шрифт")+
              " · r"+(update==null?1:local?revisions[style]:offers.FontVersion(choice))+".";
      SupportDiagnostics.End(op,0,message,null);
     }
     catch(Exception ex){message=Problem(ex);SupportDiagnostics.End(op,1,message,ex);}
     f.BeginInvoke((Action)delegate{
      display.Visible=false;picture.Visible=true;state.Text=message;busy=false;
      if(installed&&update!=null&&!local&&File.Exists(Path.Combine(PackFeed.Root,"fonts",update.FileName))){
       saved[style]=update;revisions[style]=offers.FontVersion(choice);chooseSource();
      }
      source.Enabled=apply.Enabled=close.Enabled=classic.Enabled=modern.Enabled=true;
     });
    });
   };
   f.ShowDialog(owner);
  }
 }
}

