using System.Globalization;
using System.Text.Json;

namespace Boti;

internal sealed class SettingsWindow : Form
{
    private readonly TextBox token = new() { UseSystemPasswordChar = true };
    private readonly TextBox chat = new();
    private readonly TextBox nas = new();
    private readonly TextBox serverFolder = new();
    private readonly ComboBox ethernet = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox serviceAutostart = new() { Text = "Uruchamiaj usługę wraz z &Windowsem", AutoSize = true };
    private readonly CheckBox trayAutostart = new() { Text = "Pokazuj &ikonę po zalogowaniu do Windows", AutoSize = true };
    private readonly TableLayoutPanel fields = new() { Dock = DockStyle.Fill, ColumnCount = 3, AutoScroll = true };
    private readonly Label status = new() { AutoSize = true, AccessibleName = "Stan konfiguracji" };
    private readonly Button save = new() { Text = "&Zapisz", AutoSize = true };
    private readonly Button export = new() { Text = "&Eksportuj pliki serwera", AutoSize = true };
    private Settings? current;
    private TelegramIdentityCache? identity;
    private CancellationTokenSource? pairing;
    private bool busy;

    internal SettingsWindow()
    {
        current = Storage.Load();
        Text = "Boti — ustawienia";
        AccessibleName = "Ustawienia Boti";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new(755, 395);
        MinimumSize = new(690, 385);
        fields.ColumnStyles.Add(new(SizeType.AutoSize));
        fields.ColumnStyles.Add(new(SizeType.Percent, 100));
        fields.ColumnStyles.Add(new(SizeType.AutoSize));
        AddField("&Token bota", token, Ui.Button("Sprawdź &token", async () => await CheckToken()));
        AddField("Prywatny &Chat ID", chat, Ui.Button("&Odczytaj Chat ID", async () => await FindChat()));
        AddField("&Adres serwera", nas);
        AddField("&Karta Ethernet", ethernet);
        AddField("Ścieżka &folderu na serwerze", serverFolder);
        AddWide(Ui.Button("Importuj &telegram.json", ImportTelegram));
        AddWide(serviceAutostart);
        AddWide(trayAutostart);

        var close = Ui.Button("Za&mknij", Close);
        var footer = Ui.Buttons(save, export, close);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(12), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(fields, 0, 0);
        layout.Controls.Add(status, 0, 1);
        layout.Controls.Add(footer, 0, 2);
        Controls.Add(layout);

        token.Text = current?.Token ?? "";
        chat.Text = current?.ChatId.ToString(CultureInfo.InvariantCulture) ?? "";
        nas.Text = current?.NasIp ?? Storage.LegacyNas() ?? "";
        serverFolder.Text = current?.Dataset ?? "";
        var adapters = Network.Adapters(current?.AdapterId);
        ethernet.Items.AddRange(adapters);
        if (adapters.Length > 0)
            ethernet.DropDownWidth = Math.Max(ethernet.DropDownWidth,
                adapters.Max(adapter => TextRenderer.MeasureText(adapter.ToString(), ethernet.Font).Width) +
                SystemInformation.VerticalScrollBarWidth + 8);
        ethernet.SelectedItem = adapters.FirstOrDefault(adapter => adapter.Id == current?.AdapterId)
            ?? adapters.FirstOrDefault();
        serviceAutostart.Checked = current?.ServiceAutostart ?? true;
        trayAutostart.Checked = current?.TrayAutostart ?? true;
        if (current is not null)
            identity = new(current.Token, current.Bot);
        status.Text = current is null ? "Ustawienia czekają na zapis." : $"{current.Bot.Label} (@{current.Bot.Username})";

        foreach (var box in new[] { token, chat, nas, serverFolder })
            box.TextChanged += (_, _) => UpdateButtons();
        ethernet.SelectedIndexChanged += (_, _) => UpdateButtons();
        serviceAutostart.CheckedChanged += (_, _) => UpdateButtons();
        trayAutostart.CheckedChanged += (_, _) => UpdateButtons();
        save.Click += async (_, _) => await Save();
        export.Click += (_, _) => ShowExport();
        AcceptButton = save;
        CancelButton = close;
        Shown += (_, _) => token.Focus();
        FormClosing += (_, e) =>
        {
            if (busy)
            {
                pairing?.Cancel();
                e.Cancel = true;
            }
        };
        UpdateButtons();
    }

    private sealed record TelegramIdentityCache(string Token, BotIdentity Bot);

    private bool SavedFieldsMatch() => current is not null &&
        current.Token == token.Text.Trim() && current.ChatId.ToString(CultureInfo.InvariantCulture) == chat.Text.Trim() &&
        current.NasIp == nas.Text.Trim() && current.AdapterId == (ethernet.SelectedItem as EthernetAdapter)?.Id &&
        current.Dataset == serverFolder.Text.Trim() && current.ServiceAutostart == serviceAutostart.Checked &&
        current.TrayAutostart == trayAutostart.Checked;

    private void UpdateButtons()
    {
        fields.Enabled = save.Enabled = !busy;
        export.Enabled = !busy && SavedFieldsMatch();
        UseWaitCursor = busy && pairing is null;
    }

    private async Task<BotIdentity> ResolveBot(string entered, CancellationToken cancellationToken)
    {
        if (identity?.Token == entered)
            return identity.Bot;
        BotIdentity bot = await Telegram.GetBot(entered, cancellationToken);
        identity = new(entered, bot);
        return bot;
    }

    private async Task CheckToken() => await Run(async () =>
    {
        string entered = Telegram.ValidateToken(token.Text.Trim());
        BotIdentity bot = await Telegram.GetBot(entered, CancellationToken.None);
        identity = new(entered, bot);
        status.Text = $"{bot.Label} (@{bot.Username})";
        Ui.Info(this, $"Telegram potwierdził token bota @{bot.Username}.");
    });

    private async Task FindChat() => await Run(async () =>
    {
        string entered = Telegram.ValidateToken(token.Text.Trim());
        BotIdentity bot = await ResolveBot(entered, CancellationToken.None);
        string challenge = Telegram.NewChallenge();
        if (MessageBox.Show(this, $"Wyślij w prywatnym czacie z @{bot.Username} wiadomość {challenge}. " +
                "Potem kliknij OK, aby odczytać identyfikator.", "Odczyt Chat ID",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            return;

        using var search = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        pairing = search;
        UpdateButtons();
        status.Text = "Czekam na wiadomość w Telegramie.";
        try
        {
            long id = await Telegram.FindChat(entered, challenge, search.Token);
            chat.Text = id.ToString(CultureInfo.InvariantCulture);
            status.Text = "Odczytano prywatny Chat ID.";
        }
        finally { pairing = null; }
    });

    private void ImportTelegram()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Wybierz zapisane ustawienia Telegrama",
            Filter = "Ustawienia Telegrama (telegram.json)|telegram.json|Pliki JSON (*.json)|*.json"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            using var saved = JsonDocument.Parse(File.ReadAllText(dialog.FileName));
            string entered = Telegram.ValidateToken(saved.RootElement.GetProperty("token").GetString() ?? "");
            long id = saved.RootElement.GetProperty("chat_id").GetInt64();
            if (!Telegram.ValidId(id))
                throw new InvalidOperationException("Plik zawiera nieprawidłowy prywatny Chat ID.");
            token.Text = entered;
            chat.Text = id.ToString(CultureInfo.InvariantCulture);
            status.Text = "Wczytano token i Chat ID. Zapisz ustawienia, aby ich użyć.";
        }
        catch (Exception error) { Ui.Error(this, error); }
    }

    private async Task Save() => await Run(async () =>
    {
        string entered = Telegram.ValidateToken(token.Text.Trim());
        if (!long.TryParse(chat.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long id) ||
            !Telegram.ValidId(id))
            throw new InvalidOperationException("Wpisz dodatni, liczbowy identyfikator prywatnego czatu.");
        if (ethernet.SelectedItem is not EthernetAdapter adapter)
            throw new InvalidOperationException("Wybierz kartę Ethernet.");
        NetworkSettings network = Network.Read(nas.Text.Trim(), adapter.Id);
        string target = Network.ValidateServerFolder(serverFolder.Text.Trim());
        BotIdentity bot = await ResolveBot(entered, CancellationToken.None);
        var old = current;
        var (secret, certificate, key) = await Task.Run(() => Storage.Identity(network, old));
        var saved = new Settings(entered, id, adapter.Id, target, serviceAutostart.Checked,
            trayAutostart.Checked, bot, network, secret, certificate, key);
        await Task.Run(() => WindowsService.Save(saved, old));
        current = saved;
        chat.Text = id.ToString(CultureInfo.InvariantCulture);
        serverFolder.Text = target;
        status.Text = $"Zapisano ustawienia {bot.Label}. Możesz wyeksportować pliki serwera.";
        Ui.Info(this, status.Text);
    });

    private void ShowExport()
    {
        if (current is null || !SavedFieldsMatch())
            return;
        using var destination = new FolderBrowserDialog
        {
            Description = "Wybierz folder na pliki wdrożeniowe Boti",
            UseDescriptionForTitle = true
        };
        if (destination.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            if (Path.GetFullPath(destination.SelectedPath).TrimEnd('\\').StartsWith(
                    Path.TrimEndingDirectorySeparator(Storage.Root) + "\\", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFullPath(destination.SelectedPath).TrimEnd('\\').Equals(
                    Path.TrimEndingDirectorySeparator(Storage.Root), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Wybierz folder poza zainstalowanymi plikami Boti.");
            var files = Storage.Deployment(current);
            string[] collisions = files.Keys.Where(name => File.Exists(Path.Combine(destination.SelectedPath, name))).ToArray();
            if (collisions.Length > 0 &&
                MessageBox.Show(this, "Zastąpić istniejące pliki " + string.Join(", ", collisions) + "?",
                    "Eksport plików serwera", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            foreach (var (name, content) in files)
                Storage.Write(Path.Combine(destination.SelectedPath, name), content);
            Ui.Info(this, "Wyeksportowano pliki Boti. Wgraj pliki aplikacji do folderu na serwerze i użyj compose.yaml zgodnie z instrukcją wdrożenia.");
        }
        catch (Exception error) { Ui.Error(this, error); }
    }

    private async Task Run(Func<Task> action)
    {
        busy = true;
        UpdateButtons();
        try { await action(); }
        catch (OperationCanceledException) { status.Text = "Oczekiwanie na odpowiedź zostało zakończone."; }
        catch (Exception error) { Ui.Error(this, error); }
        finally { busy = false; UpdateButtons(); }
    }

    private void AddField(string title, Control field, Control? action = null)
    {
        int row = fields.RowCount++;
        var label = new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.Left, TabIndex = row * 3 };
        field.AccessibleName = title.Replace("&", "");
        field.TabIndex = row * 3 + 1;
        field.Dock = DockStyle.Fill;
        fields.Controls.Add(label, 0, row);
        fields.Controls.Add(field, 1, row);
        if (action is null)
            fields.SetColumnSpan(field, 2);
        else
        {
            action.TabIndex = row * 3 + 2;
            fields.Controls.Add(action, 2, row);
        }
    }

    private void AddWide(Control control)
    {
        int row = fields.RowCount++;
        control.TabIndex = row * 3;
        fields.Controls.Add(control, 0, row);
        fields.SetColumnSpan(control, 3);
    }
}
