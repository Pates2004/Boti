using System.ComponentModel;
using System.ServiceProcess;

namespace Boti;

internal sealed class Tray : ApplicationContext
{
    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon icon;
    private readonly Icon? image = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    private LiveWindow? status;
    private LiveWindow? log;

    internal Tray()
    {
        menu.Items.Add("Stan usługi", null, (_, _) => Run(() => ShowWindow(ref status, LiveWindow.ForStatus)));
        menu.Items.Add("Pokaż log na żywo", null, (_, _) => Run(() => ShowWindow(ref log, LiveWindow.ForLog)));
        menu.Items.Add("Ustawienia", null, (_, _) => Run(() => Program.Open("--settings", elevate: true)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Uruchom ponownie bota", null, (_, _) => Run(() => Program.Open("--restart-service", elevate: true)));
        menu.Items.Add("Zatrzymaj usługę bota", null, (_, _) => Run(() => Program.Open("--stop-service", elevate: true)));
        menu.Items.Add("Instrukcja", null, (_, _) => Run(Program.OpenInstructions));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Zakończ ikonę zasobnika", null, (_, _) => ExitThread());
        icon = new NotifyIcon
        {
            ContextMenuStrip = menu, Icon = image ?? SystemIcons.Application, Text = BotLabel(), Visible = true
        };
        icon.DoubleClick += (_, _) => Run(() => Program.Open("--settings", elevate: true));
        timer.Tick += (_, _) =>
        {
            string label = BotLabel();
            if (icon.Text != label)
                icon.Text = label;
        };
        timer.Start();
    }

    private static string BotLabel()
    {
        string label = Storage.ReadBotLabel().Replace('\r', ' ').Replace('\n', ' ').Replace('\0', ' ');
        return label.Length <= 63 ? label : label[..(char.IsHighSurrogate(label[62]) ? 62 : 63)];
    }

    private static void ShowWindow(ref LiveWindow? window, Func<LiveWindow> create)
    {
        if (window is null || window.IsDisposed)
        {
            window = create();
            window.Show();
        }
        if (window.WindowState == FormWindowState.Minimized)
            window.WindowState = FormWindowState.Normal;
        window.Activate();
    }

    private static void Run(Action operation)
    {
        try { operation(); }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223) { }
        catch (Exception error) { Ui.Error(null, error); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            status?.Dispose();
            log?.Dispose();
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
            image?.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class LiveWindow : Form
{
    private readonly TextBox details = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical
    };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    private readonly Func<string> read;

    private LiveWindow(string title, Func<string> refresh, bool log)
    {
        Text = $"{Storage.ReadBotLabel()} — {title}";
        AccessibleName = title;
        details.AccessibleName = title;
        read = refresh;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = log ? new(720, 425) : new(540, 155);
        MinimumSize = new(450, 180);
        var close = Ui.Button("&Zamknij", Close);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(12), ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(details, 0, 0);
        layout.Controls.Add(Ui.Buttons(close), 0, 1);
        Controls.Add(layout);
        CancelButton = close;
        timer.Tick += (_, _) => RefreshText();
        RefreshText();
        timer.Start();
    }

    internal static LiveWindow ForStatus() => new("Stan usługi pomocnika Windows", ReadStatus, false);
    internal static LiveWindow ForLog() => new("Dziennik pomocnika Windows", ReadLog, true);

    private static string ReadStatus() => WindowsService.Status() switch
    {
        ServiceControllerStatus.Running => "Usługa pomocnika Windows działa.",
        ServiceControllerStatus.StartPending => "Usługa pomocnika Windows jest uruchamiana.",
        ServiceControllerStatus.StopPending => "Usługa pomocnika Windows jest zatrzymywana.",
        ServiceControllerStatus.Stopped => "Usługa pomocnika Windows jest zatrzymana.",
        null => "Windows nie znalazł usługi pomocnika Boti.",
        _ => "Windows zgłasza inny stan usługi pomocnika."
    };

    private static string ReadLog()
    {
        try
        {
            using var file = new FileStream(Storage.LogPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > 65_536)
                file.Seek(-65_536, SeekOrigin.End);
            bool skipped = file.Position > 0;
            using var reader = new StreamReader(file);
            if (skipped)
                reader.ReadLine();
            return reader.ReadToEnd();
        }
        catch (FileNotFoundException) { return "Dziennik jest pusty."; }
        catch (DirectoryNotFoundException) { return "Dziennik jest pusty."; }
    }

    private void RefreshText()
    {
        string content;
        try { content = read(); }
        catch (Exception error) { content = error.Message; }
        if (details.Text == content)
            return;

        int position = details.SelectionStart;
        int length = details.SelectionLength;
        bool following = position + length == details.TextLength && length == 0;
        details.Text = content;
        if (following)
        {
            details.Select(details.TextLength, 0);
            details.ScrollToCaret();
        }
        else
            details.Select(Math.Min(position, details.TextLength), Math.Min(length, Math.Max(0, details.TextLength - position)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            timer.Dispose();
        base.Dispose(disposing);
    }
}
