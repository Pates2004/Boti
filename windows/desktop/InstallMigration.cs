using System.Diagnostics;

namespace Boti;

internal static class InstallMigration
{
    private static readonly string[] ProfileFiles =
    [
        Path.Combine("Data", "settings.json"), "bot-name.txt",
        Path.Combine("Logs", "agent.log"), Path.Combine("Logs", "agent.log.1"),
        Path.Combine("Logs", "agent.log.2")
    ];

    internal static void CheckSource(string previous, string uninstaller)
    {
        InstallLocation.CheckInstalled(previous);
        if (uninstaller.Length > 0)
            InstallLocation.CheckUninstaller(previous, uninstaller);
        _ = Storage.Load(Path.Combine(previous, ProfileFiles[0]));
    }

    internal static bool Relocate(string previous, string uninstaller)
    {
        string destination = Storage.Root;
        if (InstallLocation.SamePath(previous, destination))
            throw new InvalidOperationException("Źródło i cel przenoszenia wskazują tę samą instalację.");
        InstallLocation.CheckInstalled(destination);
        CheckSource(previous, uninstaller);
        bool running = WindowsService.StopForUpgrade(previous);
        try
        {
            Storage.PrepareDirectories();
            CopyProfile(previous, destination);
            if (uninstaller.Length > 0)
            {
                var start = new ProcessStartInfo(uninstaller) { WorkingDirectory = previous };
                start.ArgumentList.Add("/VERYSILENT");
                start.ArgumentList.Add("/SUPPRESSMSGBOXES");
                start.ArgumentList.Add("/NORESTART");
                using var process = Process.Start(start) ??
                    throw new InvalidOperationException("Nie udało się uruchomić poprzedniego dezinstalatora Boti.");
                process.WaitForExit();
                if (process.ExitCode != 0 || WindowsService.IsRegisteredAt(previous))
                    throw new InvalidOperationException("Poprzednia instalacja Boti nie została odinstalowana.");
            }
            else if (WindowsService.IsRegisteredAt(previous))
                WindowsService.UninstallFrom(previous);
            return running;
        }
        catch
        {
            if (running)
                WindowsService.ResumeUpgrade(previous);
            throw;
        }
    }

    internal static void CopyProfile(string previous, string destination)
    {
        foreach (string relative in ProfileFiles)
        {
            string source = Path.Combine(previous, relative);
            string contents;
            try { contents = File.ReadAllText(source); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            string target = Path.Combine(destination, relative);
            if (!File.Exists(target))
                Storage.Write(target, contents);
            else if (relative == ProfileFiles[0] && File.ReadAllText(target) != contents)
                throw new InvalidOperationException("Wybrany folder zawiera już inny profil Boti.");
        }
    }

    internal static void RemoveMigratedCopies(string previous, string destination)
    {
        if (!Directory.Exists(previous) || InstallLocation.SamePath(previous, destination))
            return;
        InstallLocation.CheckInstalled(previous);
        foreach (string relative in ProfileFiles)
        {
            string source = Path.Combine(previous, relative);
            string target = Path.Combine(destination, relative);
            if (File.Exists(source) && File.Exists(target) && File.ReadAllText(source) == File.ReadAllText(target))
                File.Delete(source);
        }

        foreach (string relative in new[] { "Data", "Logs", "" })
        {
            string directory = Path.Combine(previous, relative);
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                Directory.Delete(directory);
        }
    }
}
