using System.Security.Cryptography.X509Certificates;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Boti;

if (args.Length is < 1 or > 2)
    throw new ArgumentException("Pass an empty directory for mock profiles and optionally a new installation path to check.");
string fixture = Path.GetFullPath(args[0]);
if (Directory.Exists(fixture) && Directory.EnumerateFileSystemEntries(fixture).Any())
    throw new ArgumentException("The fixture directory must be empty.");

string unique = $"Boti checker {Guid.NewGuid():N}";
string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
string defaultVolume = Path.Combine(programFiles, unique);
Check(InstallLocation.CheckDestination(defaultVolume, null) == defaultVolume, "New Program Files folder");
Check(!Directory.Exists(defaultVolume), "Directory validation does not create folders");
string systemDrive = Path.GetPathRoot(programFiles)!;
string custom = Path.Combine(systemDrive, unique);
Check(InstallLocation.CheckDestination(custom, null) == custom, "Custom folder on a local NTFS volume");
Check(!Directory.Exists(custom), "Custom path check does not create folders");
if (args.Length == 2)
{
    Check(InstallLocation.CheckDestination(args[1], null) == Path.GetFullPath(args[1]), "Additional local installation path");
    Check(!Directory.Exists(args[1]), "Additional path check does not create folders");
}
Reject(() => InstallLocation.CheckDestination(systemDrive, null), "Volume root");
Reject(() => InstallLocation.CheckDestination(Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), unique), null), "User-controlled parent");
Reject(() => InstallLocation.CheckDestination(Path.Combine(defaultVolume, "child"), defaultVolume), "Overlapping folders");
Reject(() => InstallLocation.CheckDestination(@"\\server\share\boti", null), "Network path");

var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
foreach (bool privateData in new[] { false, true })
{
    var permissions = InstallLocation.CreateDirectorySecurity(privateData);
    Check(permissions.AreAccessRulesProtected, "New directory has explicit protected permissions");
    var allowed = permissions.GetAccessRules(true, false, typeof(SecurityIdentifier))
        .OfType<FileSystemAccessRule>().Where(rule => rule.IdentityReference == users).ToArray();
    Check(privateData ? allowed.Length == 0 :
        allowed.Length == 1 && (allowed[0].FileSystemRights & FileSystemRights.Write) == 0,
        "Standard users get read access only outside the private profile");
}

// Test fresh setup with the current account's ACL, so this check does not need elevation.
Directory.CreateDirectory(fixture);
using (var currentUser = WindowsIdentity.GetCurrent())
{
    var permissions = new DirectorySecurity();
    permissions.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
    permissions.AddAccessRule(new(currentUser.User!, FileSystemRights.FullControl,
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
    string freshData = Path.Combine(fixture, "fresh", "Data");
    Directory.CreateDirectory(Path.GetDirectoryName(freshData)!);
    Storage.PrepareDataDirectory(freshData, permissions);
    Check(Directory.Exists(freshData), "Fresh protected Data folder is created and accepted");
    string fixtureProfile = Path.Combine(freshData, "fixture.txt");
    File.WriteAllText(fixtureProfile, "fixture");
    Storage.PrepareDataDirectory(freshData, permissions);
    Check(File.ReadAllText(fixtureProfile) == "fixture", "Preparing Data again preserves existing files");
}

string oldRoot = Path.Combine(fixture, "original office");
string newRoot = Path.Combine(fixture, "moved office");
foreach (string folder in new[] { oldRoot, newRoot })
{
    Directory.CreateDirectory(Path.Combine(folder, "Data"));
    Directory.CreateDirectory(Path.Combine(folder, "Logs"));
}
string oldSettings = Path.Combine(oldRoot, "Data", "settings.json");
string newSettings = Path.Combine(newRoot, "Data", "settings.json");
var network = new NetworkSettings("192.0.2.50", "192.0.2.10", "192.0.2.255", "020000000012");
var seed = new Settings("123456:example_token", 4567891230123, "mock-adapter", "/mnt/tank/boti",
    true, false, new("Boti fixture", "FixtureBotiBot"), network, new string('x', 43), null!, null!);
var (secret, certificate, key) = Storage.Identity(network, seed);
var original = seed with { Secret = secret, Certificate = certificate, PrivateKey = key };
Storage.Write(oldSettings, JsonSerializer.Serialize(original, Storage.Json));
File.WriteAllText(Path.Combine(oldRoot, "bot-name.txt"), original.Bot.Label);
File.WriteAllText(Path.Combine(oldRoot, "Logs", "agent.log.1"), "Fixture log");

InstallMigration.CopyProfile(oldRoot, newRoot);
var moved = Storage.Load(newSettings) ?? throw new Exception("Missing migrated profile.");
Check(moved == original, "Configuration, access secret, token, certificate and key preserved");
using var identity = X509Certificate2.CreateFromPem(moved.Certificate, moved.PrivateKey);
Check(identity.HasPrivateKey && identity.MatchesHostname(network.Host, false, false), "Migrated TLS identity");
var before = Storage.Deployment(original);
var after = Storage.Deployment(moved);
foreach (var (name, value) in before)
    Check(after[name] == value, $"Unchanged server file {name}");
Check(File.ReadAllText(Path.Combine(newRoot, "bot-name.txt")) == original.Bot.Label, "Tray label migrated");
Check(File.ReadAllText(Path.Combine(newRoot, "Logs", "agent.log.1")) == "Fixture log", "Log migrated");
InstallMigration.CopyProfile(oldRoot, newRoot);
Check(Storage.Load(newSettings) == original, "Retry with an identical profile");

var conflicting = original with { ChatId = original.ChatId + 1 };
Storage.Write(newSettings, JsonSerializer.Serialize(conflicting, Storage.Json));
Reject(() => InstallMigration.CopyProfile(oldRoot, newRoot), "Different destination profile");
Check(Storage.Load(newSettings) == conflicting && Storage.Load(oldSettings) == original, "Both profiles survive a conflict");
Console.WriteLine("OK: destination checks, profile relocation, retries and stable server configuration.");

static void Reject(Action action, string test)
{
    try { action(); }
    catch (InvalidOperationException) { return; }
    throw new Exception($"Should have rejected: {test}");
}

static void Check(bool success, string test)
{
    if (!success)
        throw new Exception($"Failed: {test}");
}
