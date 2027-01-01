using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace All_in_One_Messenger.Services.RemoteAi;

/// <summary>
/// Keeps the chat page up to date, and only asks the Web App while something is pending.
/// Call it from one thread only (the UI thread).
/// </summary>
/// <param name="connect">Returns null while the link or the token is missing.</param>
public class RemoteAiService(Func<IRemoteAiClient?> connect, Func<DateTimeOffset>? now = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private static readonly TimeSpan FreshTime = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.UtcNow);
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    // What the page shows. _since is the number of the last answer for that session.
    private bool _pageReady;
    private string _sessionId = "";
    private long _since;

    private bool _tabVisible;
    private bool _notificationsEnabled;
    private bool _hasWork;
    private bool _hostOnline = true;
    private int _errors;
    private DateTimeOffset _lastChange;
    private DateTimeOffset _lastAnswer;

    // A running request answers the question of its version; other answers are thrown away
    private int _version;
    private int _sentCount;
    private bool _running;
    private bool _runAgain;
    private Task _run = Task.CompletedTask;
    private CancellationTokenSource _request = new();
    private CancellationTokenSource _timer = new();
    private Task _sending = Task.CompletedTask;

    /// <summary>A message for the chat page, as JSON.</summary>
    public event Action<string>? MessageForPage;

    public bool NotificationsEnabled
    {
        get => _notificationsEnabled;
        set
        {
            _notificationsEnabled = value;
            Schedule();
        }
    }

    /// <summary>
    /// Show another session, or no session ("") for a new chat.
    /// </summary>
    public Task OpenSessionAsync(string sessionId)
    {
        bool listsAreKnown = _pageReady && _since > 0;
        _pageReady = true;
        _sessionId = sessionId;
        if (sessionId.Length == 0 && listsAreKnown && !_running) return Task.CompletedTask;

        _since = 0;
        _lastChange = _now();
        DropRequest();
        return RunAsync(again: true);
    }

    /// <summary>
    /// Ask once now.
    /// </summary>
    public Task RefreshAsync() => _pageReady ? RunAsync(again: false) : Task.CompletedTask;

    /// <summary>
    /// The user came back to the window: ask once, unless the last answer is only seconds old.
    /// </summary>
    public Task ResumeAsync() =>
        _tabVisible && _now() - _lastAnswer >= FreshTime ? RefreshAsync() : Task.CompletedTask;

    public void SetTabVisible(bool visible)
    {
        if (_tabVisible == visible) return;

        _tabVisible = visible;
        _lastChange = _now();
        if (visible) _ = RefreshAsync();
        else Schedule();
    }

    /// <summary>
    /// The page was closed or loaded again: it knows nothing and will ask for its session.
    /// </summary>
    public void ResetPage()
    {
        _pageReady = false;
        _since = 0;
        DropRequest();
        _timer.Cancel();
    }

    /// <summary>
    /// The link or the token has changed, so the numbers of the old Web App mean nothing.
    /// </summary>
    public void Reconnect()
    {
        _since = 0;
        _hasWork = false;
        _errors = 0;
        _lastAnswer = default;
        DropRequest();
        _timer.Cancel();
        if (_pageReady && _tabVisible) _ = RunAsync(again: true);
    }

    /// <summary>
    /// Send a command after the ones before it. The result goes to the page as a message.
    /// </summary>
    public Task SendAsync(SubmitRequest request) => _sending = SendAfterAsync(_sending, request);

    private async Task SendAfterAsync(Task previous, SubmitRequest request)
    {
        await previous;

        SubmitResult result;
        try
        {
            var client = connect() ?? throw new RemoteAiException(RemoteAiError.NotDeployed, "Not configured.");
            result = await client.SubmitAsync(request, CancellationToken.None);
        }
        catch (RemoteAiException ex)
        {
            PostNotSent(request, ConnectionCheck.Describe(ex));
            return;
        }
        catch (Exception) // must not stop the messages after it
        {
            PostNotSent(request, "App gặp lỗi khi gửi.");
            return;
        }

        Post(new { Type = "sendResult", request.CommandId, Ok = true, result.SessionId, result.Status, Error = result.Error ?? "" });
        _errors = 0;
        _lastChange = _now();

        if (result.Status is "DONE" or "FAILED")
        {
            if (_pageReady) _ = RunAsync(again: true); // answered by the Web App itself, e.g. /help
        }
        else
        {
            // The answer above already holds the status, so the next look can wait its turn
            _sentCount++;
            _hasWork = true;
            Schedule();
        }
    }

    private void PostNotSent(SubmitRequest request, string error) =>
        Post(new { Type = "sendResult", request.CommandId, Ok = false, request.SessionId, Status = "", Error = error });

    private void DropRequest()
    {
        _version++;
        _request.Cancel();
    }

    /// <param name="again">True when an answer that is already on its way would be too old.</param>
    private Task RunAsync(bool again)
    {
        if (_running)
        {
            _runAgain |= again;
            return _run;
        }

        _running = true;
        return _run = RunLoopAsync();
    }

    private async Task RunLoopAsync()
    {
        _timer.Cancel();
        try
        {
            do
            {
                _runAgain = false;
                await AskAsync();
            } while (_runAgain);
        }
        finally
        {
            _running = false;
        }

        Schedule();
    }

    private async Task AskAsync()
    {
        int version = _version;
        int sentCount = _sentCount;

        var client = connect();
        if (client is null)
        {
            _hasWork = false;
            PostConnection("notConfigured", null);
            return;
        }

        _request = new CancellationTokenSource();
        try
        {
            var view = await client.ViewAsync(_sessionId, _since, _request.Token);
            if (version != _version) return;

            Apply(view);
            if (sentCount != _sentCount) _hasWork = true; // this answer may not know the newest command
        }
        catch (OperationCanceledException) when (version != _version)
        {
        }
        catch (RemoteAiException ex)
        {
            if (version != _version) return;

            _errors++;
            if (_since == 0 && ex.Kind == RemoteAiError.Network) _hasWork = true; // the page is still empty: keep trying
            PostConnection(ex.Kind switch
            {
                RemoteAiError.Unauthorized => "unauthorized",
                RemoteAiError.NotDeployed => "notConfigured",
                _ => "network"
            }, ConnectionCheck.Describe(ex));
        }
    }

    private void Apply(ViewResult view)
    {
        _errors = 0;
        _lastAnswer = _now();
        _hostOnline = view.IsHostOnline;

        if (!view.Unchanged)
        {
            bool reset = _since == 0 || view.Rev < _since;
            _since = view.Rev;
            _lastChange = _now();
            _hasWork = view.Active.Count > 0 || view.Sessions.Any(s => s.Status is "CREATING" or "RUNNING" or "PENDING_APPROVAL");
            Post(new { Type = "view", SessionId = _sessionId, Reset = reset, Data = view });
        }

        PostConnection(_hostOnline ? "ok" : "hostOffline", null, view.LastContact);
    }

    private void Schedule()
    {
        _timer.Cancel();
        if (!_pageReady || _running) return;

        var state = new PollState(_tabVisible, _notificationsEnabled, _hasWork, _hostOnline, _now() - _lastChange, _errors);
        if (PollSchedule.NextDelay(state) is not { } time) return;

        _timer = new CancellationTokenSource();
        _ = RunLaterAsync(time, _timer.Token);
    }

    private async Task RunLaterAsync(TimeSpan time, CancellationToken ct)
    {
        try { await _delay(time, ct); }
        catch (OperationCanceledException) { return; }

        if (!ct.IsCancellationRequested) await RunAsync(again: false);
    }

    private void PostConnection(string state, string? message, string? lastContact = null) =>
        Post(new { Type = "connection", State = state, LastContact = lastContact, Message = message });

    private void Post(object message) => MessageForPage?.Invoke(JsonSerializer.Serialize(message, JsonOptions));
}
