using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.ServiceProcess;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Boti;

internal static class WindowsService
{
    internal const string Name = "BotiWindowsAgent";
    private const string FirewallName = "Boti Windows — dostęp z TrueNAS";
    private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunEntry = "Boti Windows";
    private const int Port = 47839;
    private static readonly string Agent = Path.Combine(Storage.Root, "Agent", "BotiAgent.exe");
    private static readonly TimeSpan ServiceTimeout = TimeSpan.FromSeconds(20);

    internal static ServiceControllerStatus? Status()
    {
        try
        {
            using var service = new ServiceController(Name);
            return service.Status;
        }
        catch (InvalidOperationException error) when (error.InnerException is Win32Exception { NativeErrorCode: 1060 })
        {
            return null;
        }
    }

    internal static void RequireInstalledRoot()
    {
        InstallLocation.CheckInstalled(Storage.Root);
        if (!IsRegisteredAt(Storage.Root))
            throw new InvalidOperationException("Otwórz Boti z folderu zarejestrowanej usługi Windows.");
    }

    internal static bool IsRegisteredAt(string root)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{Name}");
        string? configuredBinary = (key?.GetValue("ImagePath") as string)?.Trim().Trim('"');
        return configuredBinary is not null &&
            string.Equals(Path.Combine(root, "Agent", "BotiAgent.exe"), configuredBinary, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool StopForUpgrade(string root)
    {
        InstallLocation.CheckInstalled(root);
        var state = Status();
        if (state is null)
            return false;
        if (!IsRegisteredAt(root))
            throw new InvalidOperationException("Usługa Boti jest zarejestrowana w innym folderze.");
        bool running = state is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending;
        Stop();
        return running;
    }

    internal static void ResumeUpgrade(string root)
    {
        InstallLocation.CheckInstalled(root);
        if (IsRegisteredAt(root))
            Start();
    }

    internal static string? Install(bool resume, bool keepStopped)
    {
        InstallLocation.CheckInstalled(Storage.Root);
        Storage.PrepareDirectories();
        if (!File.Exists(Agent))
            throw new InvalidOperationException("Brakuje pliku usługi BotiAgent.exe.");
        Settings? saved = null;
        string? warning = null;
        try { saved = Storage.Load(); }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            warning = Program.SetupErrorMessage(error);
        }
        var state = Status();
        if (state is not null && !IsRegisteredAt(Storage.Root))
            throw new InvalidOperationException("Usługa Boti jest zarejestrowana w innym folderze.");
        var verb = state is null ? "create" : "config";
        RunSc(verb, Name, "binPath=", $"\"{Agent}\"", "obj=", "LocalSystem",
            "start=", saved?.ServiceAutostart == true ? "auto" : "demand",
            "DisplayName=", "Boti — pomocnik Windows");
        using var installation = Registry.LocalMachine.CreateSubKey(@"Software\Boti Windows");
        installation.SetValue("InstallDirectory", Path.TrimEndingDirectorySeparator(Storage.Root));
        try
        {
            RunSc("description", Name, "Obsługuje stan i polecenia zasilania z aplikacji Boti na serwerze.");
            if (saved is not null)
            {
                SetFirewall(saved.NasIp);
                SetTrayAutostart(saved.TrayAutostart);
                if (resume || state is null && !keepStopped)
                {
                    var restoreLegacy = PauseLegacyTask();
                    try
                    {
                        Start();
                        CheckAgent(saved).GetAwaiter().GetResult();
                    }
                    catch
                    {
                        if (restoreLegacy is not null)
                        {
                            Stop();
                            restoreLegacy();
                        }
                        throw;
                    }
                }
            }
        }
        catch (Exception error) { warning = Program.SetupErrorMessage(error); }
        return warning;
    }

    internal static void Uninstall() => UninstallFrom(Storage.Root);

    internal static void UninstallFrom(string root)
    {
        InstallLocation.CheckInstalled(root);
        if (Status() is not null)
        {
            if (!IsRegisteredAt(root))
                throw new InvalidOperationException("Usługa Boti jest zarejestrowana w innym folderze.");
            Stop();
            RunSc("delete", Name);
        }
        RemoveFirewall();
        SetTrayAutostart(false);
    }

    internal static void Stop()
    {
        using var service = new ServiceController(Name);
        if (service.Status == ServiceControllerStatus.StartPending)
            service.WaitForStatus(ServiceControllerStatus.Running, ServiceTimeout);
        if (service.Status is not (ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending))
            service.Stop();
        service.WaitForStatus(ServiceControllerStatus.Stopped, ServiceTimeout);
    }

    private static void Start()
    {
        using var service = new ServiceController(Name);
        if (service.Status == ServiceControllerStatus.StopPending)
            service.WaitForStatus(ServiceControllerStatus.Stopped, ServiceTimeout);
        if (service.Status == ServiceControllerStatus.Stopped)
            service.Start();
        service.WaitForStatus(ServiceControllerStatus.Running, ServiceTimeout);
    }

    internal static async Task Restart()
    {
        RequireInstalledRoot();
        var settings = Storage.Load() ?? throw new InvalidOperationException("Najpierw zapisz ustawienia Boti.");
        Stop();
        Start();
        await CheckAgent(settings);
    }

    internal static async Task Save(Settings settings, Settings? previous)
    {
        RequireInstalledRoot();
        Storage.PrepareDirectories();
        bool wasRunning = Status() is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending;
        bool needsRestart = previous is null || previous.Network != settings.Network ||
            previous.Certificate != settings.Certificate || previous.Secret != settings.Secret;
        Action? restoreLegacy = null;
        bool settingsWritten = false;
        try
        {
            if (needsRestart && wasRunning)
                Stop();
            if (previous is null)
                restoreLegacy = PauseLegacyTask();
            Storage.Write(Storage.SettingsPath, JsonSerializer.Serialize(settings, Storage.Json));
            settingsWritten = true;
            SetFirewall(settings.NasIp);
            RunSc("config", Name, "start=", settings.ServiceAutostart ? "auto" : "demand");
            if (previous is null || wasRunning && needsRestart)
            {
                Start();
                await CheckAgent(settings);
            }
            SetTrayAutostart(settings.TrayAutostart);
            Storage.Write(Storage.BotLabelPath, settings.Bot.Label);
        }
        catch (Exception failure)
        {
            try
            {
                if (needsRestart && Status() is (ServiceControllerStatus.Running or ServiceControllerStatus.StartPending))
                    Stop();
                if (previous is null)
                {
                    if (settingsWritten)
                        File.Delete(Storage.SettingsPath);
                    RemoveFirewall();
                    RunSc("config", Name, "start=", "demand");
                    SetTrayAutostart(false);
                    restoreLegacy?.Invoke();
                }
                else
                {
                    if (settingsWritten)
                        Storage.Write(Storage.SettingsPath, JsonSerializer.Serialize(previous, Storage.Json));
                    SetFirewall(previous.NasIp);
                    RunSc("config", Name, "start=", previous.ServiceAutostart ? "auto" : "demand");
                    SetTrayAutostart(previous.TrayAutostart);
                    if (wasRunning && needsRestart)
                        Start();
                }
            }
            catch (Exception)
            {
                throw new InvalidOperationException(
                    "Zapis ustawień nie powiódł się. Windows nie przywrócił w pełni poprzedniego stanu usługi.", failure);
            }
            throw;
        }
    }

    private static async Task CheckAgent(Settings settings)
    {
        using var expected = X509Certificate2.CreateFromPem(settings.Certificate);
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, received, _, _) =>
                received is not null && received.RawData.AsSpan().SequenceEqual(expected.RawData)
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.Secret);
        try
        {
            using var result = await client.GetAsync($"https://127.0.0.1:{Port}/status");
            if (result.StatusCode != HttpStatusCode.OK)
                throw new InvalidOperationException("Pomocnik Boti odrzucił lokalną próbę połączenia.");
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException("Pomocnik Boti nie odpowiedział na lokalną próbę HTTPS.", error);
        }
    }

    private static void SetFirewall(string address)
    {
        dynamic policy = FirewallPolicy();
        dynamic rule;
        try { rule = policy.Rules.Item(FirewallName); }
        catch (FileNotFoundException) { rule = NewFirewallRule(policy, address); }
        catch (COMException error) when (error.HResult == unchecked((int)0x80070002))
        {
            rule = NewFirewallRule(policy, address);
        }
        rule.RemoteAddresses = address;
        rule.ApplicationName = Agent;
        rule.Enabled = true;
    }

    private static dynamic NewFirewallRule(dynamic policy, string address)
    {
        dynamic rule = CreateCom("HNetCfg.FWRule");
        rule.Name = FirewallName;
        rule.Direction = 1;
        rule.Action = 1;
        rule.Protocol = 6;
        rule.Profiles = int.MaxValue;
        rule.LocalPorts = Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        rule.RemoteAddresses = address;
        rule.ApplicationName = Agent;
        rule.Enabled = true;
        policy.Rules.Add(rule);
        return rule;
    }

    private static void RemoveFirewall()
    {
        dynamic policy = FirewallPolicy();
        policy.Rules.Remove(FirewallName);
    }

    private static dynamic FirewallPolicy() => CreateCom("HNetCfg.FwPolicy2");

    private static object CreateCom(string type) =>
        Activator.CreateInstance(Type.GetTypeFromProgID(type) ??
            throw new InvalidOperationException("Windows nie udostępnia wymaganej funkcji zarządzania."))!;

    private static void SetTrayAutostart(bool enabled)
    {
        using var key = Registry.LocalMachine.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(RunEntry, $"\"{Environment.ProcessPath}\" --tray");
        else
            key.DeleteValue(RunEntry, throwOnMissingValue: false);
    }

    private static Action? PauseLegacyTask()
    {
        dynamic scheduler = CreateCom("Schedule.Service");
        scheduler.Connect();
        dynamic folder = scheduler.GetFolder("\\");
        dynamic task;
        try { task = folder.GetTask("Boti Windows Agent"); }
        catch (FileNotFoundException) { return null; }
        catch (COMException error) when (error.HResult == unchecked((int)0x80070002)) { return null; }

        XDocument xml = XDocument.Parse((string)task.Xml);
        string? arguments = xml.Descendants().FirstOrDefault(element => element.Name.LocalName == "Arguments")?.Value;
        if (arguments?.Contains(Path.Combine(Storage.LegacyRoot, "agent.py"), StringComparison.OrdinalIgnoreCase) != true)
            throw new InvalidOperationException("Znaleziono inne zadanie Windows o nazwie starszego pomocnika Boti.");
        bool enabled = task.Enabled;
        bool running = (int)task.State == 4;
        task.Enabled = false;
        if (running)
        {
            task.Stop(0);
            for (int attempt = 0; (int)task.State == 4 && attempt < 20; attempt++)
                Thread.Sleep(100);
            if ((int)task.State == 4)
            {
                task.Enabled = enabled;
                throw new InvalidOperationException("Nie udało się zatrzymać starszego pomocnika Boti.");
            }
        }
        return () =>
        {
            task.Enabled = enabled;
            if (running && enabled)
                task.Run(null);
        };
    }

    private static void RunSc(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Nie udało się uruchomić sc.exe.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(12_000) || process.ExitCode != 0)
        {
            string detail = process.HasExited ? $" {output.GetAwaiter().GetResult().Trim()} {errors.GetAwaiter().GetResult().Trim()}" : "";
            throw new InvalidOperationException("Windows odrzucił zmianę usługi Boti." + detail);
        }
    }
}
