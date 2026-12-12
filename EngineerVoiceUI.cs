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

sealed class EngineerVoiceWindow : Form
{
    private static readonly Color Ink = Color.FromArgb(23, 25, 30);
    private static readonly Color Paper = Color.FromArgb(248, 248, 246);
    private static readonly Color Grey = Color.FromArgb(83, 88, 98);
    private static readonly Color Line = Color.FromArgb(218, 220, 224);
    private static readonly Color Red = Color.FromArgb(199, 27, 42);
    private static readonly Color Green = Color.FromArgb(18, 111, 75);

    private readonly string game;
    private readonly bool preview;
    private readonly Label stateTitle, description, backup, progressText;
    private readonly Button apply, refresh, restore, diagnostics, close;
    private readonly TextBox report;
    private readonly Panel content, bar, fill;
    private EngineerBankStatus state;
    private bool busy, diagnosticsOpen, installOnOpen;
    private CancellationTokenSource transfer;

    public string LastReport { get { return report.Text; } }

    // Called only for the launcher's explicit "Скачать и установить" button.
    // Merely opening the voice window must never initiate a transfer.
    internal void RequestInstallOnOpen()
    {
        if (!preview && !Visible && !busy) installOnOpen = true;
    }

    public EngineerVoiceWindow(string packageHome, string gamePath) : this(packageHome, gamePath, false) { }

    private EngineerVoiceWindow(string packageHome, string gamePath, bool previewOnly)
    {
        if (!Path.IsPathRooted(packageHome) || !Path.IsPathRooted(gamePath))
            throw new ArgumentException("Укажите полные пути к лаунчеру и игре.");
        game = Path.GetFullPath(gamePath);
        preview = previewOnly;
        Text = "Голос инженера";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 484);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = Paper;
        ForeColor = Ink;
        Font = new Font("Segoe UI", 10.5f);

        Panel head = Block(this, 0, 0, 620, 108, Ink);
        Block(head, 29, 25, 24, 3, Red);
        Caption(head, "ОЗВУЧКА    /    F1 25", 61, 16, 264, 20, 9, true, Color.Gainsboro);
        Caption(head, "Голос инженера", 25, 40, 400, 48, 22, true, Color.White);
        Caption(head, "7 218", 421, 25, 151, 38, 19, true, Color.White).TextAlign = ContentAlignment.MiddleRight;
        Caption(head, "реплик на русском", 391, 62, 181, 24, 10, false, Color.Gainsboro).TextAlign = ContentAlignment.MiddleRight;

        content = Block(this, 1, 108, 618, 314, Paper);
        Caption(content, "Русский инженер", 25, 18, 300, 32, 14, true, Ink);
        Caption(content, "Два аудиобанка  /  " + Megabytes(EngineerBanks.PackBytes), 319, 21, 270, 26, 10, false, Grey)
            .TextAlign = ContentAlignment.MiddleRight;
        Caption(content, "В Steam или EA app выберите язык игры English. Перевод текста, голос Макса и остальные звуки останутся без изменений.",
                26, 57, 564, 46, 10.5f, false, Grey);
        Block(content, 29, 113, 560, 1, Line);
        stateTitle = Caption(content, "Проверка аудиобанков", 26, 127, 560, 29, 12.5f, true, Ink);
        description = Caption(content, "", 26, 162, 565, 64, 10.5f, false, Grey);
        backup = Caption(content, "", 26, 227, 566, 24, 9.5f, false, Grey);
        progressText = Caption(content, "", 26, 206, 562, 23, 10, true, Ink);
        bar = Block(content, 29, 236, 560, 5, Line);
        fill = Block(bar, 0, 0, 1, 5, Red);
        progressText.Visible = bar.Visible = false;

        apply = ActionButton(content, "Скачать и установить", 28, 259, 242, 43, true);
        restore = ActionButton(content, "Вернуть из копии", 280, 259, 175, 43, false);
        refresh = ActionButton(content, "Проверить", 465, 259, 124, 43, false);

        report = new TextBox {
            Bounds = new Rectangle(29, 131, 562, 278), BackColor = Color.White, ForeColor = Ink,
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
            BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 10), Visible = false,
            AccessibleName = "Журнал проверки аудиобанков"
        };
        Controls.Add(report);
        Block(this, 29, 427, 562, 1, Line);
        diagnostics = ActionButton(this, "Журнал", 29, 437, 115, 36, false);
        close = ActionButton(this, "Закрыть", 466, 437, 125, 36, false);
        CancelButton = close;
        apply.Click += delegate
        {
            if (transfer != null) { CancelTransfer(); return; }
            if (preview || busy || !MayApply(state)) return;
            if (Confirm("Закройте игру. Лаунчер сохранит текущие аудиобанки и установит русскую озвучку инженера. Если копии пакета нет в кэше, потребуется скачать " +
                        Megabytes(EngineerBanks.PackBytes) + ". Продолжить?")) Run("install");
        };
        restore.Click += delegate
        {
            if (preview || busy || !MayRestore(state)) return;
            if (Confirm("Вернуть оба аудиобанка из проверенной резервной копии? Это та версия, которая была до установки пакета. Подключение к сети не требуется."))
                Run("restore");
        };
        refresh.Click += delegate { Run("status"); };
        diagnostics.Click += delegate { ToggleDiagnostics(); };
        close.Click += delegate { Close(); };
        Shown += delegate
        {
            close.Focus();
            string action = installOnOpen ? "install" : "status";
            installOnOpen = false;
            if (!preview) Run(action);
        };
        RefreshButtons();
    }

    private static string Megabytes(long bytes)
    {
        return (bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + " МБ";
    }

    private bool Confirm(string message)
    {
        return !preview && MessageBox.Show(this, message, Text, MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) == DialogResult.OK;
    }

    private static Panel Block(Control p, int x, int y, int w, int h, Color color)
    {
        var panel = new Panel { Bounds = new Rectangle(x, y, w, h), BackColor = color };
        p.Controls.Add(panel);
        return panel;
    }

    private static Label Caption(Control p, string text, int x, int y, int w, int h, float size, bool bold, Color color)
    {
        var label = new Label {
            Text = text, UseMnemonic = false, Bounds = new Rectangle(x, y, w, h), AutoEllipsis = true,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = color, BackColor = p.BackColor
        };
        p.Controls.Add(label);
        return label;
    }

    private static Button ActionButton(Control p, string text, int x, int y, int w, int h, bool primary)
    {
        var b = new Button {
            Text = text, Bounds = new Rectangle(x, y, w, h), UseVisualStyleBackColor = false,
            FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, BackColor = primary ? Red : Color.White,
            ForeColor = primary ? Color.White : Ink, Font = new Font("Segoe UI", 10, FontStyle.Bold)
        };
        b.FlatAppearance.BorderSize = primary ? 0 : 1;
        b.FlatAppearance.BorderColor = Line;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(175, 18, 33) : Color.FromArgb(236, 237, 240);
        b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(152, 12, 24) : Line;
        p.Controls.Add(b);
        return b;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (var pen = new Pen(Line))
            e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void ToggleDiagnostics()
    {
        if (busy) return;
        diagnosticsOpen = !diagnosticsOpen;
        content.Visible = !diagnosticsOpen;
        report.Visible = diagnosticsOpen;
        diagnostics.Text = diagnosticsOpen ? "Назад" : "Журнал";
        if (diagnosticsOpen) { report.BringToFront(); report.Select(0, 0); report.ScrollToCaret(); }
    }

    internal static bool MayApply(EngineerBankStatus s)
    {
        return s != null && !s.GameRunning && !s.Installed && s.CanInstall;
    }

    internal static bool MayRestore(EngineerBankStatus s)
    {
        return s != null && !s.GameRunning && s.CanRestore;
    }

    private void RefreshButtons()
    {
        bool cancel = transfer != null;
        bool running = state != null && state.GameRunning;
        bool installed = state != null && state.Installed;
        apply.Enabled = cancel ? !transfer.IsCancellationRequested : !busy && MayApply(state);
        apply.Text = cancel ? (apply.Enabled ? "Отменить загрузку" : "Отмена…") :
                     installed ? "Уже установлено" : running ? "Закройте игру" : "Скачать и установить";
        apply.BackColor = apply.Enabled ? Red : Color.FromArgb(228, 229, 231);
        apply.ForeColor = apply.Enabled ? Color.White : Grey;
        restore.Enabled = !busy && MayRestore(state);
        refresh.Enabled = diagnostics.Enabled = close.Enabled = !busy;
        bar.Visible = progressText.Visible = cancel;
        backup.Visible = !busy && !cancel;
    }

    private static string BackupInfo(EngineerBankStatus s)
    {
        if (s.GameRunning) return "Установка и возврат доступны только при закрытой игре.";
        if (s.CanRestore) return "Резервная копия доступна. Для возврата интернет не нужен.";
        if (s.Installed) return "Без резервной копии возврат через лаунчер недоступен.";
        return s.CanInstall ? "Перед заменой лаунчер сохранит текущую озвучку." : "Файлы игры не изменены.";
    }

    private void Present(EngineerBankStatus s)
    {
        state = s;
        stateTitle.ForeColor = s.Installed ? Green : s.CanInstall ? Ink : Red;
        stateTitle.Text = s.Installed ? "Русский инженер установлен" :
                          s.CanInstall ? "Озвучка готова к установке" : "Установка недоступна";
        string detail = s.Message;
        if (s.Installed && !s.CanRestore)
            detail = "Пакет уже в игре. Повторная загрузка не нужна. Чтобы вернуться к штатной озвучке без копии, можно восстановить файлы игры в Steam или EA app. Это затронет и другие моды.";
        else if (s.Installed)
            detail = "Оба аудиобанка проверены. Повторно скачивать пакет не нужно.";
        if (s.GameRunning)
        {
            stateTitle.Text = s.Installed ? "Русский инженер установлен" : "Игра запущена";
            stateTitle.ForeColor = s.Installed ? Green : Ink;
            detail = "Чтобы изменить озвучку, закройте F1 25 и нажмите «Проверить».";
        }
        description.Text = detail;
        backup.Text = BackupInfo(s);
    }

    private void CancelTransfer()
    {
        if (transfer == null || transfer.IsCancellationRequested) return;
        transfer.Cancel();
        stateTitle.Text = "Отменяем загрузку…";
        if (preview)
        {
            transfer.Dispose();
            transfer = null;
            busy = false;
            Present(state);
        }
        RefreshButtons();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = e.SuppressKeyPress = true;
            if (busy) CancelTransfer(); else if (diagnosticsOpen) ToggleDiagnostics(); else Close();
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy) { CancelTransfer(); e.Cancel = true; return; }
        base.OnFormClosing(e);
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

    private static EngineerBankStatus Commit(string action, string root)
    {
        var status = EngineerBanks.Inspect(root);
        if (action == "restore")
        {
            if (!MayRestore(status)) throw new InvalidOperationException("Возврат недоступен. Проверьте состояние игры и резервной копии.");
            return EngineerBanks.Restore(root);
        }
        if (action != "install") throw new ArgumentException("Неизвестное действие.");
        if (status.Installed) return status;
        if (!MayApply(status)) throw new InvalidOperationException("Состояние игры изменилось. Закройте игру и повторите проверку.");
        string archive = EngineerDownload.CachePath;
        // This lease also guards the time between validation and reading ZIP members.
        using (EngineerDownload.OpenVerified(archive, CancellationToken.None))
            return EngineerBanks.Install(root, archive);
    }

    // The CLI can only perform a local, pinned bank operation. It never downloads.
    internal static int RunElevated(string[] args)
    {
        if (args == null || args.Length != 3 || args[0] != "--engineer-commit" ||
            (args[1] != "install" && args[1] != "restore")) return 2;
        try
        {
            if (!IsAdministrator()) return 5;
            var result = Commit(args[1], LocalGamePath(args[2]));
            return result.Installed == (args[1] == "install") ? 0 : 3;
        }
        catch (UnauthorizedAccessException) { return 5; }
        catch (FileNotFoundException) { return 6; }
        catch (DirectoryNotFoundException) { return 6; }
        catch (InvalidDataException) { return 7; }
        catch (InvalidOperationException) { return 8; }
        catch (IOException) { return 9; }
        catch (Exception) { return 1; }
    }

    private static EngineerBankStatus CommitWithConsent(string action, string root, string operation)
    {
        string path = LocalGamePath(root);
        try { return Commit(action, path); }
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
                using (EngineerDownload.OpenVerified(EngineerDownload.CachePath, CancellationToken.None)) { }
            }
            else if (!MayRestore(current)) throw;
        }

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

    private void UpdateProgress(CancellationTokenSource owner, string stage, long bytes)
    {
        if (owner != transfer || owner.IsCancellationRequested) return;
        stateTitle.Text = stage == "download" ? "Загружаем озвучку" :
                          stage == "corrupt" ? "Кэш повреждён" : "Проверяем архив";
        description.Text = stage == "download" ? "Источник: GitHub Releases. Загрузку можно отменить." :
                           stage == "corrupt" ? "Скачаем новую копию пакета." : "Сверяем размер и контрольную сумму SHA-256.";
        int percent = (int)Math.Min(100L, Math.Round(bytes * 100.0 / EngineerBanks.PackBytes));
        if (bytes < EngineerBanks.PackBytes && percent == 100) percent = 99;
        progressText.Text = stage == "download" ? Megabytes(bytes) + " из " + Megabytes(EngineerBanks.PackBytes) +
                                "    ·    " + percent + " %" : EngineerDownload.Archive;
        fill.Width = Math.Max(1, bar.ClientSize.Width * percent / 100);
    }

    private async Task Acquire(string operation)
    {
        using (var active = new CancellationTokenSource())
        {
            transfer = active;
            RefreshButtons();
            UpdateProgress(active, "cache", 0);
            try
            {
                bool hit = await Task.Run(delegate
                {
                    return EngineerDownload.Ensure(delegate(string stage, long bytes)
                    {
                        if (stage != "download" || bytes == 0)
                            SupportDiagnostics.Stage(operation, "archive." + stage, "Пакет " + EngineerDownload.Archive);
                        BeginInvoke((Action)delegate { UpdateProgress(active, stage, bytes); });
                    }, active.Token);
                });
                active.Token.ThrowIfCancellationRequested();
                SupportDiagnostics.Stage(operation, "archive.valid", hit ? "Кэш проверен." : "Загруженный пакет проверен.");
            }
            finally { transfer = null; RefreshButtons(); }
        }
    }

    private static string SafeDetail(string text)
    {
        if (String.IsNullOrEmpty(text)) return "";
        if (text.IndexOf("://", StringComparison.Ordinal) >= 0) return "Подробности сетевого ответа скрыты.";
        return SupportDiagnostics.Redact(text);
    }

    private static string Describe(EngineerBankStatus s)
    {
        if (s == null) return "Состояние не определено.";
        return SafeDetail(s.Message) + "\r\nУстановлено: " + s.Installed + "; доступна установка: " + s.CanInstall +
               "; доступен возврат: " + s.CanRestore + "; игра запущена: " + s.GameRunning + ".";
    }

    private async void Run(string action)
    {
        if (busy || preview) return;
        busy = true;
        RefreshButtons();
        stateTitle.Text = "Проверяем аудиобанки…";
        stateTitle.ForeColor = Ink;
        description.Text = "Сверяем файлы на диске. Игра и настройки не меняются.";
        string operation = SupportDiagnostics.Begin("engineer_voice", action, game);
        string step = "Проверка";
        int code = 0;
        string issue = "";
        try
        {
            SupportDiagnostics.Stage(operation, "banks.inspect", "Проверка аудиобанков без записи.");
            state = null;
            state = await Task.Run(() => EngineerBanks.Inspect(game));
            bool install = action == "install";
            if (install && MayApply(state))
            {
                step = "Загрузка";
                await Acquire(operation);
            }
            if ((install && MayApply(state)) || (action == "restore" && MayRestore(state)))
            {
                step = install ? "Установка" : "Восстановление";
                stateTitle.Text = install ? "Устанавливаем озвучку…" : "Возвращаем аудиобанки…";
                description.Text = "Не запускайте игру. Если Windows запросит разрешение на запись, подтвердите действие.";
                SupportDiagnostics.Stage(operation, "banks." + action, step + " и контроль файлов.");
                state = await Task.Run(() => CommitWithConsent(action, game, operation));
                if (state.Installed != install)
                    throw new InvalidDataException("Проверка после изменения аудиобанков не подтвердила результат.");
            }
            else if (action != "status" && !(install && state.Installed))
            {
                code = 3;
                issue = "Действие недоступно. Повторите проверку.";
            }
            Present(state);
            if (action == "restore" && !state.Installed && code == 0)
            {
                stateTitle.Text = "Предыдущая озвучка восстановлена";
                stateTitle.ForeColor = Green;
            }
        }
        catch (Exception e)
        {
            var native = e as Win32Exception;
            bool consentCancelled = native != null && native.NativeErrorCode == 1223;
            bool cancelled = e is OperationCanceledException || consentCancelled;
            code = cancelled ? 1223 : native == null ? 1 : native.NativeErrorCode;
            issue = consentCancelled ? "Запрос Windows отменён." :
                    cancelled ? "Загрузка отменена. Озвучка в игре не менялась." : SafeDetail(e.Message);
            if (!cancelled && step != "Загрузка") state = null;
            stateTitle.ForeColor = cancelled ? Ink : Red;
            stateTitle.Text = cancelled ? "Операция отменена" : step + ": ошибка";
            description.Text = issue;
            backup.Text = state == null ? "Проверьте папку игры и повторите проверку." : BackupInfo(state);
        }
        finally
        {
            string summary = "Голос инженера · 7 218 реплик\r\n" + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss") +
                "    /    " + step + "    /    Код: " + code + "\r\n\r\n" +
                (issue.Length > 0 ? issue + "\r\n" : "") + Describe(state) +
                "\r\n\r\nАрхив: " + EngineerDownload.Archive + "\r\nБайт: " + EngineerBanks.PackBytes +
                "\r\nSHA-256: " + EngineerBanks.PackSha256;
            report.Text = summary;
            SupportDiagnostics.End(operation, code, summary, null);
            busy = false;
            RefreshButtons();
        }
    }

    internal static EngineerVoiceWindow CreatePreview(string home, string example)
    {
        if (example != "supported" && example != "installed" && example != "english" &&
            example != "unsupported" && example != "diagnostics" && example != "running" &&
            example != "no-backup" && example != "downloading")
            throw new ArgumentException("Неизвестное состояние предпросмотра.");
        string path = Path.GetFullPath(home);
        var w = new EngineerVoiceWindow(path, path, true);
        bool installed = example == "installed" || example == "no-backup";
        bool supported = example != "unsupported";
        var s = new EngineerBankStatus
        {
            Installed = installed, CanInstall = supported && !installed,
            CanRestore = example == "installed", GameRunning = example == "running",
            Message = supported ? "Оба аудиобанка проверены. Можно установить русскую озвучку инженера." :
                      "Версия аудиобанков не распознана. Сохраните отчёт через журнал лаунчера."
        };
        w.Present(s);
        w.report.Text = "Предпросмотр · 7 218 реплик\r\n\r\n" + Describe(s);
        w.RefreshButtons();
        if (example == "diagnostics") w.ToggleDiagnostics();
        if (example == "downloading")
        {
            w.busy = true;
            w.transfer = new CancellationTokenSource();
            w.UpdateProgress(w.transfer, "download", EngineerBanks.PackBytes * 3 / 5);
            w.RefreshButtons();
        }
        return w;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && preview && transfer != null)
        {
            transfer.Dispose();
            transfer = null;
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
            test(RunElevated(new[] { "--engineer-commit", "other", home }) == 2, "unknown action blocked");
            test(RunElevated(new[] { "--engineer-commit", "install", home, "other.zip" }) == 2, "extra path blocked");
            test(EngineerDownload.Allowed(new Uri(EngineerDownload.Source)), "fixed release URL");
            test(!EngineerDownload.Allowed(new Uri("http://github.com/")), "HTTP blocked");
            test(!EngineerDownload.Allowed(new Uri("https://github.com.example.org/")), "other hosts blocked");
            test(!EngineerDownload.Allowed(new Uri("https://example.org@github.com/")), "user info blocked");
            test(!SafeDetail("https://example.org/file?sig=value").Contains("value"), "URL redaction");
            using (var w = new EngineerVoiceWindow(Path.GetFullPath(home), Path.GetFullPath(home)))
            {
                test(!w.installOnOpen, "normal open checks only");
                w.RequestInstallOnOpen();
                test(w.installOnOpen && !w.busy, "explicit quick action deferred until shown");
            }
            using (var w = CreatePreview(home, "supported"))
            {
                w.RequestInstallOnOpen();
                test(!w.installOnOpen, "preview cannot queue download");
                test(w.apply.Enabled && w.apply.Text == "Скачать и установить", "install action");
                test(!w.restore.Enabled, "no unnecessary restore");
                string before = w.LastReport;
                w.Run("install");
                test(w.LastReport == before && !w.busy, "preview does not run installer");
                test(!w.Confirm("test"), "preview never confirms");
                test(w.CancelButton == w.close, "Escape closes");
                w.ToggleDiagnostics();
                test(w.diagnosticsOpen && w.report.Text.Length != 0, "show log");
                w.ToggleDiagnostics();
                test(!w.diagnosticsOpen, "hide log");
                w.busy = true;
                w.RefreshButtons();
                test(!w.apply.Enabled && !w.close.Enabled && !w.refresh.Enabled, "busy gates");
                var closing = new FormClosingEventArgs(CloseReason.UserClosing, false);
                w.OnFormClosing(closing);
                test(closing.Cancel, "busy close veto");
                w.busy = false;
            }
            using (var w = CreatePreview(home, "installed"))
            {
                test(!w.apply.Enabled && w.apply.Text == "Уже установлено", "no repeat download");
                test(w.restore.Enabled, "local restore available");
            }
            using (var w = CreatePreview(home, "no-backup"))
                test(!w.restore.Enabled && !w.apply.Enabled && w.backup.Text.Contains("Без резервной"), "no backup");
            using (var w = CreatePreview(home, "unsupported"))
                test(!w.apply.Enabled && !w.restore.Enabled, "unsupported");
            using (var w = CreatePreview(home, "running"))
                test(!w.apply.Enabled && w.apply.Text == "Закройте игру", "running");
            using (var w = CreatePreview(home, "downloading"))
            {
                test(w.apply.Enabled && w.apply.Text == "Отменить загрузку", "can cancel");
                w.CancelTransfer();
                test(w.transfer == null && !w.busy && w.apply.Enabled, "cancelled preview resets controls");
            }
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
