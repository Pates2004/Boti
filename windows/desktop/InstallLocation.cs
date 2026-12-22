using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Boti;

internal static class InstallLocation
{
    internal const string Marker = ".boti-install";
    private const string ProductId = "DB49CF71-F01B-4B5A-A88C-8E9FC2D10217";
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier SystemAccount = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);
    private static readonly SecurityIdentifier TrustedInstaller = new(
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

    private const FileSystemRights ChangeAccess = FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
    private const FileSystemRights VolumeRootChanges = ChangeAccess | FileSystemRights.DeleteSubdirectoriesAndFiles |
        (FileSystemRights)0x50000000; // GENERIC_ALL or GENERIC_WRITE
    private const FileSystemRights FolderChanges = VolumeRootChanges | FileSystemRights.Delete |
        FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes |
        FileSystemRights.WriteExtendedAttributes;

    internal static string CheckDestination(string path, string? previous)
    {
        string full = CheckPath(path, createMissing: false, requireExisting: false);
        if (previous is not null && SamePath(full, previous))
        {
            CheckOwnedFiles(full);
            return full;
        }
        if (previous is not null)
        {
            string old = Path.TrimEndingDirectorySeparator(Path.GetFullPath(previous));
            if (full.StartsWith(old + '\\', StringComparison.OrdinalIgnoreCase) ||
                old.StartsWith(full + '\\', StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Stara i nowa instalacja muszą być w osobnych folderach.");
        }

        if (Directory.Exists(full) && !HasMarker(full) &&
            Directory.EnumerateFileSystemEntries(full).Any(entry => !IsProfileEntry(entry)))
            throw new InvalidOperationException("Wybierz nowy lub pusty folder przeznaczony dla Boti.");
        CheckOwnedFiles(full);
        return full;
    }

    internal static void PrepareDestination(string path, string? previous)
    {
        string destination = CheckDestination(path, previous);
        CheckPath(destination, createMissing: true, requireExisting: true);
        CheckDestination(destination, previous);
        Storage.Write(Path.Combine(destination, Marker), ProductId);
    }

    internal static void CheckInstalled(string path, bool includeFiles = true)
    {
        string full = CheckPath(path, createMissing: false, requireExisting: true);
        if (includeFiles)
            CheckOwnedFiles(full);
    }

    internal static bool SamePath(string first, string second) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), StringComparison.OrdinalIgnoreCase);

    internal static void CheckUninstaller(string previous, string uninstaller)
    {
        CheckInstalled(previous);
        if (!SamePath(Path.GetDirectoryName(Path.GetFullPath(uninstaller))!, previous) ||
            !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(uninstaller),
                @"\Aunins[0-9]{3,}\.exe\z", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new InvalidOperationException("Windows nie wskazuje prawidłowego dezinstalatora Boti.");
        CheckEntry(new FileInfo(uninstaller), FolderChanges);
        CheckEntry(new FileInfo(Path.ChangeExtension(uninstaller, ".dat")), FolderChanges);
    }

    private static bool HasMarker(string path)
    {
        var marker = new FileInfo(Path.Combine(path, Marker));
        if (!Exists(marker))
            return false;
        CheckEntry(marker, FolderChanges);
        return File.ReadAllText(marker.FullName) == ProductId;
    }

    internal static DirectorySecurity CreateDirectorySecurity(bool privateData)
    {
        var security = new DirectorySecurity();
        security.SetOwner(Administrators);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new(Administrators, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new(SystemAccount, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        if (!privateData)
            security.AddAccessRule(new(Users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    private static string CheckPath(string path, bool createMissing, bool requireExisting)
    {
        if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.AsSpan(2).Contains(':') || !Path.IsPathFullyQualified(path))
            throw new InvalidOperationException("Wybierz osobny folder na lokalnym dysku NTFS.");

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string volume = Path.GetPathRoot(full)!;
        var drive = new DriveInfo(volume);
        var device = new StringBuilder(1024);
        if (full == volume || drive.DriveType != DriveType.Fixed ||
            !string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase) ||
            QueryDosDevice(volume[..2], device, device.Capacity) == 0 ||
            !device.ToString().StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Wybierz osobny folder na lokalnym dysku NTFS.");

        CheckEntry(new DirectoryInfo(volume), VolumeRootChanges);
        string current = volume;
        foreach (string part in full[volume.Length..].Split('\\'))
        {
            if (part != part.TrimEnd(' ', '.'))
                throw new InvalidOperationException("Wpisz pełną nazwę folderu bez końcowej kropki lub spacji.");
            current = Path.Combine(current, part);
            var directory = new DirectoryInfo(current);
            if (!Exists(directory))
            {
                if (!createMissing)
                {
                    if (requireExisting)
                        throw new DirectoryNotFoundException("Folder instalacji Boti nie istnieje.");
                    return full;
                }
                directory.Create(CreateDirectorySecurity(privateData: false));
            }
            CheckEntry(directory, FolderChanges);
            var actual = new StringBuilder(32768);
            uint size = GetLongPathName(current, actual, actual.Capacity);
            if (size == 0 || size >= actual.Capacity ||
                !string.Equals(current, actual.ToString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Wpisz pełną ścieżkę folderu zamiast skróconej nazwy Windows.");
        }
        return full;
    }

    private static bool Exists(FileSystemInfo entry)
    {
        try { _ = File.GetAttributes(entry.FullName); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static bool IsProfileEntry(string entry) => Path.GetFileName(entry) is "Data" or "Logs" or "bot-name.txt";

    private static void CheckOwnedFiles(string path)
    {
        if (!Directory.Exists(path))
            return;

        foreach (string name in new[] { "Boti.exe", "Instrukcja.txt", "bot-name.txt", Marker })
        {
            var file = new FileInfo(Path.Combine(path, name));
            if (Exists(file))
                CheckEntry(file, FolderChanges);
        }
        foreach (string directory in new[] { "Agent", "Data", "Logs", "Licenses" })
        {
            var entry = new DirectoryInfo(Path.Combine(path, directory));
            if (Exists(entry))
                CheckTree(entry);
        }
    }

    private static void CheckTree(FileSystemInfo entry)
    {
        CheckEntry(entry, FolderChanges);
        if (entry is DirectoryInfo directory)
            foreach (var child in directory.EnumerateFileSystemInfos())
                CheckTree(child);
    }

    private static void CheckEntry(FileSystemInfo info, FileSystemRights forbidden)
    {
        var attributes = File.GetAttributes(info.FullName);
        if (attributes.HasFlag(FileAttributes.ReparsePoint) ||
            attributes.HasFlag(FileAttributes.Directory) != (info is DirectoryInfo))
            throw Unsafe(info.FullName);

        const AccessControlSections sections = AccessControlSections.Owner | AccessControlSections.Access;
        FileSystemSecurity acl = info is DirectoryInfo directory
            ? directory.GetAccessControl(sections)
            : ((FileInfo)info).GetAccessControl(sections);
        var owner = (SecurityIdentifier?)acl.GetOwner(typeof(SecurityIdentifier));
        if (!Trusted(owner))
            throw Unsafe(info.FullName);

        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow &&
                !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly) &&
                !Trusted((SecurityIdentifier)rule.IdentityReference) &&
                (rule.FileSystemRights & forbidden) != 0)
                throw Unsafe(info.FullName);
    }

    private static bool Trusted(SecurityIdentifier? sid) =>
        sid == Administrators || sid == SystemAccount || sid == TrustedInstaller;

    private static InvalidOperationException Unsafe(string path) => new(
        $"Windows nie gwarantuje ochrony tego folderu dla usługi Boti: {path}. Wybierz inny folder na lokalnym dysku NTFS.");

    [DllImport("kernel32.dll", EntryPoint = "QueryDosDeviceW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint QueryDosDevice(string deviceName, StringBuilder targetPath, int capacity);

    [DllImport("kernel32.dll", EntryPoint = "GetLongPathNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetLongPathName(string shortPath, StringBuilder longPath, int capacity);
}
