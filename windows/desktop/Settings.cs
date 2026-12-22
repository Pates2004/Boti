using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Boti;

internal sealed record BotIdentity(string Name, string Username)
{
    public string Label => string.IsNullOrWhiteSpace(Name) ? $"@{Username}" : Name.Trim();
}

internal sealed record NetworkSettings(string NasIp, string Host, string Broadcast, string Mac);

internal sealed record Settings(
    string Token, long ChatId, string AdapterId, string Dataset, bool ServiceAutostart,
    bool TrayAutostart, BotIdentity Bot, NetworkSettings Network, string Secret,
    string Certificate, string PrivateKey)
{
    // The Windows service only reads these four fields.
    public string NasIp => Network.NasIp;
}

internal static class Storage
{
    internal static readonly string Root = AppContext.BaseDirectory;
    internal static readonly string Data = Path.Combine(Root, "Data");
    internal static readonly string SettingsPath = Path.Combine(Data, "settings.json");
    internal static readonly string BotLabelPath = Path.Combine(Root, "bot-name.txt");
    internal static readonly string Instructions = Path.Combine(Root, "Instrukcja.txt");
    internal static readonly string LogPath = Path.Combine(Root, "Logs", "agent.log");
    internal static readonly string LegacyRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Boti");
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    internal static void PrepareDirectories()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        var directory = Directory.CreateDirectory(Data);
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("Katalog ustawień musi znajdować się bezpośrednio w folderze programu.");
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            acl.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        directory.SetAccessControl(acl);
    }

    internal static Settings? Load()
    {
        if (!File.Exists(SettingsPath))
            return null;
        return JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath), Json)
            ?? throw new InvalidDataException("Plik ustawień Boti jest nieprawidłowy.");
    }

    internal static string ReadBotLabel()
    {
        try
        {
            using var file = new FileStream(BotLabelPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            string label = reader.ReadToEnd().Trim();
            return label.Length == 0 ? "Boti" : label;
        }
        catch (IOException) { return "Boti"; }
        catch (UnauthorizedAccessException) { return "Boti"; }
    }

    internal static string? LegacyNas()
    {
        string path = Path.Combine(LegacyRoot, "agent.json");
        if (!File.Exists(path))
            return null;
        using var config = JsonDocument.Parse(File.ReadAllText(path));
        return config.RootElement.GetProperty("nas_ip").GetString();
    }

    internal static (string Secret, string Certificate, string Key) Identity(
        NetworkSettings network, Settings? previous)
    {
        string? secret = previous?.Secret;
        string? certificate = previous?.Certificate;
        string? key = previous?.PrivateKey;
        if (previous is null && File.Exists(Path.Combine(LegacyRoot, "agent.json")))
        {
            using var legacy = JsonDocument.Parse(File.ReadAllText(Path.Combine(LegacyRoot, "agent.json")));
            secret = legacy.RootElement.GetProperty("secret").GetString();
            certificate = File.ReadAllText(Path.Combine(LegacyRoot, "agent.crt"));
            key = File.ReadAllText(Path.Combine(LegacyRoot, "agent.key"));
        }
        secret ??= Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=')
            .Replace('+', '-').Replace('/', '_');
        if (!Regex.IsMatch(secret, @"\A[A-Za-z0-9_-]{43}\z"))
            throw new InvalidDataException("Zapisany klucz pomocnika Boti ma nieprawidłowy format.");

        if (certificate is not null && key is not null)
        {
            using var existing = X509Certificate2.CreateFromPem(certificate, key);
            if (existing.NotAfter.ToUniversalTime() > DateTime.UtcNow.AddDays(7) &&
                existing.MatchesHostname(network.Host, allowWildcards: false, allowCommonName: false) &&
                existing.MatchesHostname("127.0.0.1", allowWildcards: false, allowCommonName: false))
                return (secret, certificate, key);
        }

        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Boti Windows", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var altNames = new SubjectAlternativeNameBuilder();
        altNames.AddIpAddress(IPAddress.Parse(network.Host));
        altNames.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(altNames.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddYears(10));
        return (secret, created.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    internal static void Write(string path, string content)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".boti-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, content, new UTF8Encoding(false));
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    internal static IReadOnlyDictionary<string, string> Deployment(Settings settings)
    {
        string compose = Resource("compose.yaml");
        const string placeholder = "/mnt/TWOJA_PULA/boti";
        if (!compose.Contains(placeholder, StringComparison.Ordinal))
            throw new InvalidDataException("Szablon Compose nie zawiera ścieżki folderu na serwerze.");

        // Compose expands dollar signs in YAML values, including quoted paths.
        string hostFolder = JsonSerializer.Serialize(settings.Dataset.Replace("$", "$$", StringComparison.Ordinal));

        return new Dictionary<string, string>
        {
            ["bot.py"] = Resource("bot.py"),
            ["telegram.json"] = JsonSerializer.Serialize(new { token = settings.Token, chat_id = settings.ChatId }, Json),
            ["windows.json"] = JsonSerializer.Serialize(new
            {
                host = settings.Network.Host, mac = settings.Network.Mac, broadcast = settings.Network.Broadcast,
                secret = settings.Secret, certificate = settings.Certificate
            }, Json),
            ["compose.yaml"] = compose.Replace(placeholder, hostFolder, StringComparison.Ordinal)
        };
    }

    private static string Resource(string name)
    {
        using var stream = typeof(Storage).Assembly.GetManifestResourceStream($"Boti.{name}")
            ?? throw new FileNotFoundException($"Brakuje pliku {name} w instalacji Boti.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

internal sealed record EthernetAdapter(string Id, string Name, string Description)
{
    public override string ToString() =>
        string.IsNullOrWhiteSpace(Description) || string.Equals(Description, Name, StringComparison.OrdinalIgnoreCase)
            ? Name
            : $"{Description} ({Name})";
}

internal static class Network
{
    internal static EthernetAdapter[] Adapters(string? savedAdapterId) => NetworkInterface.GetAllNetworkInterfaces()
        .Where(adapter => IsEthernet(adapter) &&
            (adapter.Id == savedAdapterId || LanAddresses(adapter).Any()))
        .OrderByDescending(adapter => adapter.OperationalStatus == OperationalStatus.Up)
        .Select(adapter => new EthernetAdapter(adapter.Id, adapter.Name, adapter.Description)).ToArray();

    private static bool IsEthernet(NetworkInterface adapter) => adapter.NetworkInterfaceType is
        NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or
        NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT;

    private static IEnumerable<UnicastIPAddressInformation> LanAddresses(NetworkInterface adapter) =>
        adapter.GetIPProperties().UnicastAddresses
            .Where(item => item.Address.AddressFamily == AddressFamily.InterNetwork &&
                !item.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal));

    internal static NetworkSettings Read(string nas, string adapterId)
    {
        if (!IPAddress.TryParse(nas, out var address) || address.AddressFamily != AddressFamily.InterNetwork ||
            address.ToString() != nas || IPAddress.IsLoopback(address))
            throw new InvalidOperationException("Wpisz adres IPv4 serwera, na przykład 192.168.0.50.");

        var adapter = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(candidate => candidate.Id == adapterId && IsEthernet(candidate));
        if (adapter is null || adapter.OperationalStatus != OperationalStatus.Up)
            throw new InvalidOperationException("Wybierz podłączoną kartę Ethernet.");

        var matches = LanAddresses(adapter)
            .Where(item => item.PrefixLength is > 0 and <= 30 && SameSubnet(item, address)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("Karta Ethernet musi mieć jeden pasujący adres IPv4 w podsieci serwera.");

        var match = matches[0];
        byte[] host = match.Address.GetAddressBytes(), mask = match.IPv4Mask.GetAddressBytes();
        var subnet = new IPAddress(host.Zip(mask, (value, bit) => (byte)(value & bit)).ToArray());
        var broadcast = new IPAddress(host.Zip(mask, (value, bit) => (byte)(value | (255 ^ bit))).ToArray());
        if (address.Equals(match.Address) || address.Equals(subnet) || address.Equals(broadcast))
            throw new InvalidOperationException("Wpisz adres należący do serwera, na którym uruchomisz bota.");

        byte[] mac = adapter.GetPhysicalAddress().GetAddressBytes();
        if (mac.Length != 6)
            throw new InvalidOperationException("Nie udało się odczytać adresu MAC karty Ethernet.");
        return new(address.ToString(), match.Address.ToString(), broadcast.ToString(), Convert.ToHexString(mac));
    }

    private static bool SameSubnet(UnicastIPAddressInformation item, IPAddress destination)
    {
        byte[] mask = item.IPv4Mask.GetAddressBytes();
        return item.Address.GetAddressBytes().Select((value, index) => value & mask[index])
            .SequenceEqual(destination.GetAddressBytes().Select((value, index) => value & mask[index]));
    }

    internal static string ValidateServerFolder(string entered)
    {
        string folder = entered.TrimEnd('/');
        if (!folder.StartsWith('/') || folder.Any(char.IsControl) ||
            folder.Split('/').Skip(1).Any(piece => piece.Length == 0 || piece is "." or ".."))
            throw new InvalidOperationException("Wpisz pełną ścieżkę folderu na serwerze, na przykład /srv/boti.");
        return folder;
    }
}
