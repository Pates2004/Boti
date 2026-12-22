using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.ServiceProcess;
using System.Text.Json;

namespace Boti;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string? command = args.FirstOrDefault();
        if (command == "--setup-check-runtime")
            return 0;
        if (command?.StartsWith("--setup-", StringComparison.Ordinal) == true)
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
        string? report = null;
        if (arguments.Length > 2 && arguments[^2] == "--setup-report")
        {
            report = arguments[^1];
            arguments = arguments[..^2];
        }
        try
        {
            if (!IsAdministrator())
                throw new UnauthorizedAccessException("Instalator Boti wymaga uprawnień administratora.");
            switch (command)
            {
                case "--setup-check-directory":
                case "--setup-prepare":
                {
                    if (arguments.Length != 3)
                        return 2;
                    string? previous = string.IsNullOrEmpty(arguments[2]) ? null : arguments[2];
                    if (command == "--setup-prepare")
                        InstallLocation.PrepareDestination(arguments[1], previous);
                    else
                        InstallLocation.CheckDestination(arguments[1], previous);
                    return 0;
                }
                case "--setup-install":
                {
                    string? warning = WindowsService.Install(arguments.Contains("--resume"), arguments.Contains("--keep-stopped"));
                    return warning is null ? 0 : ReportSetupError(report, warning, 11);
                }
                case "--setup-stop":
                    return WindowsService.StopForUpgrade(arguments.ElementAtOrDefault(1) ?? Storage.Root) ? 10 : 0;
                case "--setup-resume-at":
                    WindowsService.ResumeUpgrade(arguments[1]);
                    return 0;
                case "--setup-relocate":
                    return InstallMigration.Relocate(arguments[1], arguments[2]) ? 10 : 0;
                case "--setup-check-source":
                    InstallMigration.CheckSource(arguments[1], arguments[2]);
                    return 0;
                case "--setup-clean-source":
                    WindowsService.RequireInstalledRoot();
                    InstallMigration.RemoveMigratedCopies(arguments[1], Storage.Root);
                    return 0;
                case "--setup-remove":
                    WindowsService.Uninstall();
                    return 0;
                default:
                    return 2;
            }
        }
        catch (Exception error) { return ReportSetupError(report, SetupErrorMessage(error), 1); }
    }

    internal static string SetupErrorMessage(Exception error) => error switch
    {
        JsonException => "Plik ustawień Boti zawiera nieprawidłowy JSON.",
        InvalidOperationException { InnerException: Win32Exception native } => $"{error.Message} {native.Message}",
        _ => error.Message
    };

    private static int ReportSetupError(string? path, string message, int exitCode)
    {
        if (path is not null)
        {
            try { File.WriteAllText(path, message, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return exitCode;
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
