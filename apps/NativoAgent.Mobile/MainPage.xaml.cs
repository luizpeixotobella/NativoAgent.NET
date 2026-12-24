using System.Text;
using System.Text.Json;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Media;
using Microsoft.Maui.Storage;

namespace NativoAgent.Mobile;

public partial class MainPage : ContentPage
{
    private readonly RelayClient _relay = new();
    private readonly List<string> _deviceIds = new();
    private readonly List<string> _chatIds = new();
    private bool _agentConnectionReady;
    private CancellationTokenSource? _agentPolling;
    private string? _lastFinishedRunId;
    private readonly List<Editor> _chatBubbles = new();
    private bool _refreshingChats;
    private string? _pendingChatAttachment;
    private readonly SemaphoreSlim _chatSendGate = new(1, 1);
    private Task _initialConnectionLoad = Task.CompletedTask;
    public MainPage()
    {
        InitializeComponent();
        ActionPicker.SelectedIndex = 0;
        PairingInbox.PairingArrived += OnPairingArrived;
        _initialConnectionLoad = LoadSettingsAsync();
        _ = ConfirmPairingAfterLoadAsync();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_agentPolling is not null) return;
        var polling = new CancellationTokenSource();
        _agentPolling = polling;
        _ = MonitorChatAgentAsync(polling);
    }

    protected override void OnDisappearing()
    {
        _agentPolling?.Cancel();
        _agentPolling = null;
        base.OnDisappearing();
    }

    private async Task MonitorChatAgentAsync(CancellationTokenSource polling)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            while (await timer.WaitForNextTickAsync(polling.Token))
            {
                if (!_agentConnectionReady) continue;
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(polling.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(8));
                    await RefreshAgentRunAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (polling.IsCancellationRequested) { break; }
                catch (Exception)
                {
                    AgentRunStatus.Text = "Sem atualização · tentando novamente em 5 segundos";
                }
            }
        }
        catch (OperationCanceledException) when (polling.IsCancellationRequested) { }
        finally { polling.Dispose(); }
    }

    private async Task ConfirmPairingAfterLoadAsync()
    {
        await _initialConnectionLoad;
        await ConfirmPendingPairingAsync();
    }

    private void OnPairingArrived()
    {
        MainThread.BeginInvokeOnMainThread(async () => await ConfirmPairingAfterLoadAsync());
    }

    private async Task ConfirmPendingPairingAsync()
    {
        var pending = PairingInbox.Take();
        if (pending is null) return;
        var (url, token) = pending.Value;
        string host = Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : "private server";
        bool accepted = await DisplayAlert("Private relay pairing",
            $"A computer with authorized USB debugging access offered relay settings for {host}. Accept and save this connection?",
            "Accept", "Cancel");
        if (!accepted) return;
        UrlEntry.Text = url;
        TokenEntry.Text = token;
        await SecureStorage.Default.SetAsync("relay_url", url);
        await SecureStorage.Default.SetAsync("relay_token", token);
        StatusLabel.Text = "Connection settings received. Tap Connect to verify the relay.";
    }

    private async Task LoadSettingsAsync()
    {
        try
        {
            UrlEntry.Text = await SecureStorage.Default.GetAsync("relay_url") ?? "";
            TokenEntry.Text = await SecureStorage.Default.GetAsync("relay_token") ?? "";
        }
        catch (Exception) { StatusLabel.Text = "Credentials are unavailable. Configure the connection again."; }
    }

    private async Task RunSafeAsync(Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex)
        {
            StatusLabel.Text = "Error";
            ChatStatus.Text = "Error: " + ex.Message;
            OutputEditor.Text = ex.Message;
        }
    }

    private async void ConnectClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        _agentConnectionReady = false;
        _relay.Configure(UrlEntry.Text ?? "", TokenEntry.Text ?? "");
        using var devices = await _relay.GetAsync("api/devices");
        _deviceIds.Clear(); DevicePicker.Items.Clear();
        foreach (var device in devices.RootElement.EnumerateArray())
        {
            string id = device.GetProperty("id").GetString() ?? "";
            bool online = device.GetProperty("online").GetBoolean();
            _deviceIds.Add(id);
            DevicePicker.Items.Add(id + (online ? " · online" : " · offline"));
        }
        if (_deviceIds.Count > 0) DevicePicker.SelectedIndex = 0;
        await SecureStorage.Default.SetAsync("relay_url", UrlEntry.Text ?? "");
        await SecureStorage.Default.SetAsync("relay_token", TokenEntry.Text ?? "");
        ConnectionLabel.Text = "Connected over HTTPS · " + _deviceIds.Count + " device(s)";
        StatusLabel.Text = "Connection established";
        using var status = await _relay.GetAsync("api/chat/status");
        string provider = status.RootElement.TryGetProperty("provider", out var providerProperty)
            ? providerProperty.GetString() ?? "oauth" : "oauth";
        bool configured = status.RootElement.GetProperty("loggedIn").GetBoolean();
        bool providerOnline = !status.RootElement.TryGetProperty("providerOnline", out var onlineProperty) || onlineProperty.GetBoolean();
        ChatStatus.Text = !configured
            ? $"Chat provider '{provider}' is not configured. Run the host setup wizard."
            : !providerOnline ? $"Chat provider '{provider}' is configured but its model server is offline/loading."
            : $"Chat provider: {provider} · " + status.RootElement.GetProperty("model").GetString();
        bool agentEnabled = status.RootElement.TryGetProperty("toolsEnabled", out var agentProperty) &&
            agentProperty.ValueKind == JsonValueKind.True;
        AgentModeSwitch.IsEnabled = agentEnabled;
        AgentModeSwitch.IsToggled = agentEnabled;
        AgentModeLabel.Text = agentEnabled
            ? "Agent Mode ativo: a IA continua trabalhando sem Missions ou Resume."
            : "Agent Mode disabled or Worker offline. Configure it on the host.";
        await RefreshChatSessionsAsync();
        _agentConnectionReady = true;
        await RefreshAgentRunAsync();
    });

    private async Task RefreshAgentRunAsync(CancellationToken cancellationToken = default)
    {
        if (ChatPicker.SelectedIndex < 0 || ChatPicker.SelectedIndex >= _chatIds.Count) return;
        string id = _chatIds[ChatPicker.SelectedIndex];
        using var result = await _relay.GetAsync($"api/chat/sessions/{id}/agent", cancellationToken);
        JsonElement run = result.RootElement;
        string status = run.GetProperty("status").GetString() ?? "idle";
        string latest = run.TryGetProperty("latest", out var latestNode) ? latestNode.GetString() ?? "" : "";
        int calls = run.TryGetProperty("actions", out var actionsNode) ? actionsNode.GetInt32() : 0;
        string lastTool = run.TryGetProperty("lastTool", out var toolNode) ? toolNode.GetString() ?? "" : "";
        AgentRunStatus.Text = $"Agente: {status} · {calls} ações · {DateTime.Now:HH:mm:ss}\n{latest}";
        AgentLastTool.Text = lastTool.Length > 0 ? "Ferramenta atual: " + lastTool : "";
        StopAgentButton.IsEnabled = status is "running" or "stopping";
        string? runId = run.TryGetProperty("id", out var idNode) ? idNode.GetString() : null;
        bool finished = status is "completed" or "stopped" or "interrupted" or "error";
        bool saved = run.TryGetProperty("resultSaved", out var savedNode) && savedNode.ValueKind == JsonValueKind.True;
        if (runId is not null && finished && saved && _lastFinishedRunId != runId)
        {
            _lastFinishedRunId = runId;
            await RefreshChatSessionsAsync(id);
        }
    }

    private async void StopAgentClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        if (ChatPicker.SelectedIndex < 0 || ChatPicker.SelectedIndex >= _chatIds.Count)
            throw new InvalidOperationException("Selecione uma conversa.");
        string id = _chatIds[ChatPicker.SelectedIndex];
        using var result = await _relay.PostAsync($"api/chat/sessions/{id}/agent/stop", new { });
        await RefreshAgentRunAsync();
    });

    private async Task RefreshChatSessionsAsync(string? preferredId = null)
    {
        _refreshingChats = true;
        try
        {
            int oldIndex = ChatPicker.SelectedIndex;
            string? previous = preferredId ?? (oldIndex >= 0 && oldIndex < _chatIds.Count ? _chatIds[oldIndex] : null);
            using var threads = await _relay.GetAsync("api/chat/sessions");
            ChatPicker.Items.Clear();
            _chatIds.Clear();
            foreach (JsonElement thread in threads.RootElement.EnumerateArray())
            {
                string id = thread.GetProperty("id").GetString() ?? "";
                _chatIds.Add(id);
                ChatPicker.Items.Add(thread.GetProperty("title").GetString() ?? "Conversation");
            }
            int index = previous is null ? -1 : _chatIds.IndexOf(previous);
            if (index < 0 && _chatIds.Count > 0) index = 0;
            ChatPicker.SelectedIndex = index;
        }
        finally { _refreshingChats = false; }
        await LoadChatAsync();
    }

    private async Task LoadChatAsync()
    {
        ChatMessages.Children.Clear();
        _chatBubbles.Clear();
        if (ChatPicker.SelectedIndex < 0 || ChatPicker.SelectedIndex >= _chatIds.Count) return;
        using var doc = await _relay.GetAsync("api/chat/sessions/" + _chatIds[ChatPicker.SelectedIndex]);
        foreach (var item in doc.RootElement.GetProperty("messages").EnumerateArray())
            AddChatBubble(item.GetProperty("role").GetString() ?? "",
                item.GetProperty("text").GetString() ?? "");
        await ScrollToChatEndAsync();
    }

    private Editor AddChatBubble(string role, string text)
    {
        bool mine = role == "user";
        var editor = new Editor
        {
            Text = text,
            IsReadOnly = true,
            AutoSize = EditorAutoSizeOption.TextChanges,
            MinimumHeightRequest = 44,
            FontSize = 14,
            BackgroundColor = Color.FromArgb(mine ? "#284568" : "#20344D"),
            TextColor = Color.FromArgb("#FFFFFF"),
            HorizontalOptions = LayoutOptions.Fill,
        };
        var row = new HorizontalStackLayout { Spacing = 8 };
        row.Children.Add(new Label
        {
            Text = mine ? "You" : "Agent",
            TextColor = Color.FromArgb("#E5F0FF"),
            FontAttributes = FontAttributes.Bold,
            HorizontalOptions = LayoutOptions.FillAndExpand,
            VerticalTextAlignment = TextAlignment.Center
        });
        var copyButton = new Button
        {
            Text = "Copy reply",
            FontSize = 11,
            BackgroundColor = Color.FromArgb("#355577"),
            TextColor = Colors.White
        };
        copyButton.Clicked += async (_, _) =>
        {
            await Clipboard.Default.SetTextAsync(editor.Text ?? "");
            ChatStatus.Text = "Reply copied. You can also select a smaller excerpt in the response field.";
        };
        row.Children.Add(copyButton);
        var bubble = new VerticalStackLayout
        {
            Spacing = 4,
            Padding = new Thickness(7, 8),
            BackgroundColor = Color.FromArgb(mine ? "#182C43" : "#1A273B")
        };
        bubble.Children.Add(row);
        bubble.Children.Add(editor);
        ChatMessages.Children.Add(bubble);
        _chatBubbles.Add(editor);
        return editor;
    }

    private async void CopyConversationClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        string content = string.Join("\n\n", _chatBubbles.Select((x, i) =>
            (i % 2 == 0 ? "Message: " : "Reply: ") + x.Text));
        await Clipboard.Default.SetTextAsync(content);
        ChatStatus.Text = "Conversation copied to clipboard.";
    });

    private async Task ScrollToChatEndAsync()
    {
        await Task.Yield();
        await ChatScroll.ScrollToAsync(ChatMessages, ScrollToPosition.End, false);
    }

    private async void NewChatClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        using var doc = await _relay.PostAsync("api/chat/sessions", new { });
        string id = doc.RootElement.GetProperty("id").GetString() ?? "";
        await RefreshChatSessionsAsync(id);
        ChatStatus.Text = "New conversation ready.";
    });

    private async void RefreshChatClicked(object sender, EventArgs e) =>
        await RunSafeAsync(() => RefreshChatSessionsAsync());

    private async void ChatSelected(object sender, EventArgs e)
    {
        if (!_refreshingChats) await RunSafeAsync(async () =>
        {
            await LoadChatAsync();
            if (_agentConnectionReady) await RefreshAgentRunAsync();
        });
    }

    private void ClearChatAttachmentClicked(object sender, EventArgs e)
    {
        _pendingChatAttachment = null;
        ChatAttachmentLabel.Text = "No attachment selected for the next message.";
    }

    private async void ChatSendClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        if (!await _chatSendGate.WaitAsync(0)) return;
        try
        {
            if (ChatPicker.SelectedIndex < 0 || ChatPicker.SelectedIndex >= _chatIds.Count)
                throw new InvalidOperationException("Create a conversation using New.");
            string text = ChatInput.Text?.Trim() ?? "";
            if (text.Length == 0) throw new InvalidOperationException("Enter a message.");
            string id = _chatIds[ChatPicker.SelectedIndex];
            string? attachment = _pendingChatAttachment;
            string requestText = AgentModeSwitch.IsToggled &&
                !text.StartsWith("/agent ", StringComparison.OrdinalIgnoreCase)
                ? "/agent " + text : text;
            bool isAgent = requestText.StartsWith("/agent ", StringComparison.OrdinalIgnoreCase);
            if (isAgent && attachment is not null)
                throw new InvalidOperationException("Agent Mode accepts text only. Clear the attachment or send it in regular chat with OAuth.");
            if (isAgent)
            {
                using var run = await _relay.PostAsync($"api/chat/sessions/{id}/agent",
                    new { message = requestText[7..] });
                ChatInput.Text = "";
                _lastFinishedRunId = null;
                ChatStatus.Text = "Agente trabalhando em segundo plano. Status automático abaixo.";
                await RefreshChatSessionsAsync(id);
                await RefreshAgentRunAsync();
                return;
            }
            ChatInput.Text = "";
            ChatStatus.Text = "The agent is replying...";
            AddChatBubble("user", text + (attachment is null ? "" : " · attachment included"));
            var bubble = AddChatBubble("assistant", "...");
            await ScrollToChatEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(12));
            string answer;
            try
            {
                answer = await _relay.StreamChatAsync(id, requestText, attachment,
                    delta => MainThread.BeginInvokeOnMainThread(() => bubble.Text = delta), timeout.Token,
                    onStatus: status => MainThread.BeginInvokeOnMainThread(() => ChatStatus.Text = status));
            }
            catch
            {
                // The server persists only completed turns. Retain any visible partial
                // answer locally to help the user understand an interrupted stream.
                string visible = bubble.Text ?? "";
                bubble.Text = visible.Length > 0 && visible != "..."
                    ? visible + "\n\n[Response interrupted. Refresh history before retrying.]"
                    : "Could not complete the response. Check the relay status and try again.";
                if (string.IsNullOrEmpty(ChatInput.Text)) ChatInput.Text = text;
                ChatStatus.Text = "Connection interrupted. Refresh history before retrying.";
                throw;
            }
            bubble.Text = answer;
            await ScrollToChatEndAsync();
            if (_pendingChatAttachment == attachment) _pendingChatAttachment = null;
            if (_pendingChatAttachment is null) ChatAttachmentLabel.Text = "No attachment selected for the next message.";
            ChatStatus.Text = "Response received. History saved on the relay.";
            await RefreshChatSessionsAsync(id);
        }
        finally { _chatSendGate.Release(); }
    });

    private async void RunClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        if (DevicePicker.SelectedIndex < 0) throw new InvalidOperationException("Select a worker device.");
        string action = ActionPicker.SelectedItem?.ToString() ?? "system.info";
        string argument = ArgumentEntry.Text ?? "";
        object args = action switch
        {
            "browser.open" => new { url = argument },
            "shell.run" => new { command = argument },
            "process.start" or "process.status" or "process.stop" => JsonSerializer.Deserialize<JsonElement>(string.IsNullOrWhiteSpace(argument) ? "{}" : argument),
            _ => new { }
        };
        using var response = await _relay.PostAsync("api/jobs", new { device = _deviceIds[DevicePicker.SelectedIndex], action, args });
        string id = response.RootElement.GetProperty("id").GetString() ?? "";
        StatusLabel.Text = "Task " + id[..Math.Min(8, id.Length)] + " submitted";
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        while (!deadline.IsCancellationRequested)
        {
            await Task.Delay(1800);
            using var result = await _relay.GetAsync("api/jobs/" + id);
            var root = result.RootElement;
            string state = root.GetProperty("status").GetString() ?? "";
            if (state is not ("done" or "failed")) continue;
            string output = root.GetProperty("result").ValueKind == JsonValueKind.String ? root.GetProperty("result").GetString() ?? "" : "No output";
            StatusLabel.Text = state;
            if (output.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal))
            {
                byte[] imageBytes = Convert.FromBase64String(output["data:image/jpeg;base64,".Length..]);
                ResultImage.Source = ImageSource.FromStream(() => new MemoryStream(imageBytes));
                ResultImage.IsVisible = true;
                OutputEditor.Text = "Browser screenshot from Worker.";
            }
            else { ResultImage.IsVisible = false; OutputEditor.Text = output; }
            return;
        }
        StatusLabel.Text = "The task is still running after 150 seconds. Check its status later.";
    });

    private async Task UploadAsync(string filename, Func<Task<Stream>> streamFactory)
    {
        StatusLabel.Text = "Uploading " + filename;
        await using var stream = await streamFactory();
        using var uploaded = await _relay.UploadAsync(filename, stream);
        string id = uploaded.RootElement.GetProperty("id").GetString() ?? "";
        StatusLabel.Text = "Attachment received by relay";
        OutputEditor.Text = $"File: {filename}\nID: {id}\nOn the relay CLI: /inspect {id}\nTo inspect it in chat, send a message to the agent.";
        _pendingChatAttachment = id;
        ChatAttachmentLabel.Text = "Attachment ready for the next message: " + filename;
    }

    private async void PickFileClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        FileResult? file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Select file, screenshot, or video" });
        if (file is not null) await UploadAsync(file.FileName, file.OpenReadAsync);
    });
    private async void PickPhotoClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        FileResult? photo = (await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { SelectionLimit = 1 })).FirstOrDefault();
        if (photo is not null) await UploadAsync(photo.FileName, photo.OpenReadAsync);
    });
    private async void CapturePhotoClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        FileResult? photo = await MediaPicker.Default.CapturePhotoAsync();
        if (photo is not null) await UploadAsync(photo.FileName, photo.OpenReadAsync);
    });
    private async void CaptureScreenClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        if (!Screenshot.Default.IsCaptureSupported) throw new NotSupportedException("App screenshot capture is unavailable.");
        var capture = await Screenshot.Default.CaptureAsync();
        await UploadAsync("agent-app-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png", () => capture.OpenReadAsync());
    });
    private async void ListUploadsClicked(object sender, EventArgs e) => await RunSafeAsync(async () =>
    {
        using var result = await _relay.GetAsync("api/attachments");
        var lines = result.RootElement.EnumerateArray().Select(item =>
            $"{item.GetProperty("id").GetString()}  {item.GetProperty("fileName").GetString()}  {item.GetProperty("size").GetInt64() / 1024} KiB");
        OutputEditor.Text = string.Join("\n", lines);
        StatusLabel.Text = "Relay attachment inbox";
    });
}
