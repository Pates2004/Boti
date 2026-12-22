using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;

namespace Boti;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string? command = args.FirstOrDefault();
        if (command == "--setup-check-runtime")
            return 0;
        if (command is "--setup-install" or "--setup-stop" or "--setup-remove")
            return Setup(command, args);

        ApplicationConfiguration.Initialize();
        try
        {
            if (command is "--settings" or "--restart-service" or "--stop-service")
            {
                if (!IsAdministrator())
                {
                    Open(command, elevate: true);
                    return 0;
                }
                WindowsService.RequireInstalledRoot();
                if (command == "--settings")
                {
                    using var mutex = new Mutex(true, @"Local\Boti.Settings", out bool first);
                    if (first)
                    {
                        using var window = new SettingsWindow();
                        Application.Run(window);
                    }
                    else
                        Ui.Info(null, "Ustawienia Boti są już otwarte w tej sesji.");
                }
                else if (command == "--restart-service")
                {
                    WindowsService.Restart().GetAwaiter().GetResult();
                    Ui.Info(null, "Usługa pomocnika Boti działa i odpowiada.");
                }
                else
                {
                    WindowsService.Stop();
                    Ui.Info(null, "Usługa pomocnika Boti została zatrzymana.");
                }
                return 0;
            }
            if (command == "--tray")
            {
                using var mutex = new Mutex(true, @"Local\Boti.Tray", out bool first);
                if (first)
                {
                    using var tray = new Tray();
                    Application.Run(tray);
                }
                return 0;
            }
            if (command is null)
            {
                Open("--tray");
                if (!File.Exists(Storage.BotLabelPath))
                    Open("--settings", elevate: !IsAdministrator());
                else
                {
                    using var status = LiveWindow.ForStatus();
                    Application.Run(status);
                }
                return 0;
            }
            return 2;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223) { return 1223; }
        catch (Exception error)
        {
            Ui.Error(null, error);
            return 1;
        }
    }

    private static int Setup(string command, string[] arguments)
    {
        if (!IsAdministrator())
            return 5;
        try
        {
            WindowsService.RequireInstalledRoot();
            switch (command)
            {
                case "--setup-install":
                    WindowsService.Install(arguments.Contains("--resume"));
                    return 0;
                case "--setup-stop":
                    var state = WindowsService.Status();
                    if (state is null or ServiceControllerStatus.Stopped)
                        return 0;
                    WindowsService.Stop();
                    return state is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending ? 10 : 0;
                case "--setup-remove":
                    WindowsService.Uninstall();
                    return 0;
                default:
                    return 2;
            }
        }
        catch { return 1; }
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static void Open(string argument, bool elevate = false)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = elevate
        };
        if (elevate)
            start.Verb = "runas";
        start.ArgumentList.Add(argument);
        using var process = Process.Start(start);
    }

    internal static void OpenInstructions()
    {
        using var process = Process.Start(new ProcessStartInfo(Storage.Instructions) { UseShellExecute = true });
    }
}

internal static class Ui
{
    internal static Button Button(string title, Action run)
    {
        var button = new Button { Text = title, AutoSize = true };
        button.Click += (_, _) => run();
        return button;
    }

    internal static FlowLayoutPanel Buttons(params Control[] controls)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = false, Margin = new(0, 8, 0, 0), Dock = DockStyle.Fill
        };
        panel.Controls.AddRange(controls);
        return panel;
    }

    internal static void Info(IWin32Window? owner, string message) =>
        MessageBox.Show(owner, message, "Boti", MessageBoxButtons.OK, MessageBoxIcon.Information);

    internal static void Error(IWin32Window? owner, Exception error) =>
        MessageBox.Show(owner, error.Message, "Boti", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
