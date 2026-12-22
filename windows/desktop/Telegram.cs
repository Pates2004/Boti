using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Boti;

internal static class Telegram
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    internal static string ValidateToken(string token)
    {
        if (!Regex.IsMatch(token, @"\A[0-9]+:[A-Za-z0-9_-]+\z"))
            throw new InvalidOperationException("Wpisz token bota otrzymany od BotFather.");
        return token;
    }

    internal static bool ValidId(long id) => id > 0 && id < (1L << 52);

    internal static async Task<BotIdentity> GetBot(string token, CancellationToken cancellationToken)
    {
        JsonElement profile = await Call(token, "getMe", new { }, cancellationToken);
        return new(profile.GetProperty("first_name").GetString() ?? "",
            profile.GetProperty("username").GetString() ?? "Boti");
    }

    internal static string NewChallenge() => "BOTI-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4));

    internal static async Task<long> FindChat(string token, string challenge, CancellationToken cancellationToken)
    {
        var arguments = new Dictionary<string, object>
        {
            ["timeout"] = 5,
            ["allowed_updates"] = new[] { "message" }
        };
        while (true)
        {
            JsonElement updates = await Call(token, "getUpdates", arguments, cancellationToken);
            foreach (JsonElement update in updates.EnumerateArray())
            {
                arguments["offset"] = update.GetProperty("update_id").GetInt64() + 1;
                if (!update.TryGetProperty("message", out var message) ||
                    !message.TryGetProperty("text", out var text) || text.GetString() != challenge ||
                    !message.TryGetProperty("chat", out var chat) || chat.GetProperty("type").GetString() != "private" ||
                    !message.TryGetProperty("from", out var sender) || sender.GetProperty("is_bot").GetBoolean())
                    continue;

                long id = chat.GetProperty("id").GetInt64();
                if (ValidId(id) && sender.GetProperty("id").GetInt64() == id)
                    return id;
            }
        }
    }

    private static async Task<JsonElement> Call(
        string token, string method, object arguments, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await Client.PostAsJsonAsync(
                $"https://api.telegram.org/bot{ValidateToken(token)}/{method}", arguments, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Conflict)
                throw new InvalidOperationException("Telegram zgłasza konflikt odbioru. Na czas odczytu Chat ID zatrzymaj aplikację Boti na serwerze.");
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
                throw new InvalidOperationException("Telegram odrzucił token. Sprawdź token w BotFather.");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Telegram zwrócił kod {(int)response.StatusCode}.");
            using var payload = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
            if (!payload.RootElement.GetProperty("ok").GetBoolean())
                throw new InvalidOperationException("Telegram odrzucił żądanie.");
            return payload.RootElement.GetProperty("result").Clone();
        }
        catch (Exception error) when (error is HttpRequestException or JsonException)
        {
            // Request exceptions may include the URL with the token.
            throw new InvalidOperationException("Nie udało się połączyć z Telegramem.");
        }
    }
}
