using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace All_in_One_Messenger.Services.RemoteAi;

public enum RemoteAiNotice
{
    ReplyReady,
    ApprovalNeeded
}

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


    private readonly HashSet<string> _unread = [];
    private bool _windowActive;
    private bool _tabVisible;
    private bool _notificationsEnabled;
    private bool _hasWork;
    private bool _hostOnline = true;
    private int _errors;
    private DateTimeOffset _lastChange;
    private DateTimeOffset _lastAnswer;

    // What is pending, also while the page is hidden or closed. _rev is the number of the last answer of all.
    private long _rev;
    private ViewResult? _last;
    private readonly Dictionary<string, (string SessionId, int Sent)> _unfinished = [];
    private HashSet<string> _approvals = [];

    // A running request answers the question of its version; other answers are thrown away
    private int _version;
    private int _sentCount;
    private bool _running;
    private bool _askingForPage;
    private bool _runAgain;
    private Task _run = Task.CompletedTask;
    private CancellationTokenSource _request = new();
    private CancellationTokenSource _timer = new();
    private Task _sending = Task.CompletedTask;

    /// <summary>A message for the chat page, as JSON.</summary>
    public event Action<string>? MessageForPage;

    /// <summary>Something happened while nobody was looking. Only raised while notifications are on.</summary>
    public event Action<RemoteAiNotice>? NoticeRaised;

    /// <summary>Chats with a new reply or a request for approval that nobody has looked at.</summary>
    public int UnreadSessions => _unread.Count;

    public bool NotificationsEnabled
    {
        get => _notificationsEnabled;
        set
        {
            if (_notificationsEnabled == value) return;

            _notificationsEnabled = value;
            if (!value) _unread.Clear();
            WatchInBackground();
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
        if (!_tabVisible) return Task.CompletedTask; // asks when it is shown

        return RunAsync(again: true);
    }

    /// <summary>
    /// Ask once now.
    /// </summary>
    public Task RefreshAsync() => _pageReady ? RunAsync(again: !_askingForPage) : Task.CompletedTask;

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
        if (IsWatched) _unread.Clear();
        if (visible && _pageReady) _ = RefreshAsync();
        else Schedule();
    }

    public void SetWindowActive(bool active)
    {
        _windowActive = active;
        if (IsWatched) _unread.Clear();
    }

    private bool IsWatched => _tabVisible && _windowActive;
    private bool IsPageShown => _tabVisible && _pageReady;

    /// <summary>
    /// The page was closed or loaded again: it knows nothing and will ask for its session.
    /// </summary>
    public void ResetPage()
    {
        _pageReady = false;
        _since = 0;
        DropRequest();
        Schedule();
    }

    /// <summary>
    /// The link or the token has changed, so the numbers of the old Web App mean nothing.
    /// </summary>
    public void Reconnect()
    {
        _since = 0;
        _rev = 0;
        _last = null;
        _unfinished.Clear();
        _approvals.Clear();
        _unread.Clear();
        _hasWork = false;
        _errors = 0;
        _lastAnswer = default;
        DropRequest();
        _timer.Cancel();
        if (IsPageShown) _ = RunAsync(again: true);
        else WatchInBackground();
    }

    /// <summary>
    /// Nobody looks at the page: ask once whether something is pending, unless that is known.
    /// </summary>
    private void WatchInBackground()
    {
        if (NeedsFirstLook) _ = RunAsync(again: false);
        else Schedule();
    }

    private bool NeedsFirstLook => _notificationsEnabled && !_tabVisible && _rev == 0;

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
            if (IsPageShown) _ = RunAsync(again: true); // answered by the Web App itself, e.g. /help
        }
        else
        {
            // The answer above already holds the status, so the next look can wait its turn
            _sentCount++;
            _unfinished[request.CommandId] = (result.SessionId ?? "", _sentCount);
            _hasWork = true;
            Schedule();
        }
    }

    private void PostNotSent(SubmitRequest request, string error) =>
        Post(new { Type = "sendResult", request.CommandId, Ok = false, request.SessionId, Status = "", Error = error });

    private void DropRequest()
    {
        _version++;
        _askingForPage = false;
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
                int version = _version;
                await AskAsync();
                if (version != _version) _runAgain |= NeedsFirstLook; // nobody else would ask again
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
        _askingForPage = IsPageShown;

        var client = connect();
        if (client is null)
        {
            _hasWork = false;
            if (_askingForPage) PostConnection("notConfigured", null);
            return;
        }

        _request = new CancellationTokenSource();
        try
        {
            // A hidden page may be suspended and a closed one cannot listen: then only the lists are read
            var view = _askingForPage
                ? await client.ViewAsync(_sessionId, _since, _request.Token)
                : await client.ViewAsync("", _rev, _request.Token);
            if (version != _version) return;

            _askingForPage &= IsPageShown; // hidden in the meantime: it asks again when it comes back
            Apply(view, sentCount);
            if (sentCount != _sentCount) _hasWork = true; // this answer may not know the newest command
        }
        catch (OperationCanceledException) when (version != _version)
        {
        }
        catch (RemoteAiException ex)
        {
            if (version != _version) return;

            _errors++;
            if ((_askingForPage ? _since : _rev) == 0 && ex.Kind == RemoteAiError.Network) _hasWork = true; // nothing known yet: keep trying
            if (_askingForPage) PostConnection(ex.Kind switch
            {
                RemoteAiError.Unauthorized => "unauthorized",
                RemoteAiError.NotDeployed => "notConfigured",
                _ => "network"
            }, ConnectionCheck.Describe(ex));
        }
    }

    /// <param name="sentCount">How many commands had been sent when the question was asked.</param>
    private void Apply(ViewResult view, int sentCount)
    {
        _errors = 0;
        _hostOnline = view.IsHostOnline;

        if (!view.Unchanged)
        {
            _lastChange = _now();
            _last = view;
            if (view.Rev < _rev) _since = 0; // the numbering has started again
            _rev = view.Rev;
        }
        if (_last is not null) UpdateWork(_last, sentCount);
        if (!_askingForPage) return;

        _lastAnswer = _now();
        if (!view.Unchanged)
        {
            bool reset = _since == 0;
            _since = view.Rev;
            Post(new { Type = "view", SessionId = _sessionId, Reset = reset, Data = view });
        }
        if (view.Limits is not null) Post(new { Type = "limits", view.Limits.ReadAt, view.Limits.Windows });
        PostConnection(_hostOnline ? "ok" : "hostOffline", null, view.LastContact);
    }

    private void UpdateWork(ViewResult view, int sentCount)
    {
        _hasWork = view.Active.Count > 0 || view.Sessions.Any(s => s.Status is "CREATING" or "RUNNING" or "PENDING_APPROVAL");

        var active = view.Active.ToDictionary(c => c.CommandId, c => c.SessionId);
        var finished = _unfinished.Where(c => !active.ContainsKey(c.Key) && c.Value.Sent <= sentCount).ToList();
        foreach (var command in finished) _unfinished.Remove(command.Key);
        foreach (var (commandId, sessionId) in active) _unfinished[commandId] = (sessionId, 0);

        var busy = _unfinished.Values.Select(c => c.SessionId).ToHashSet();
        var existing = view.Sessions.Select(s => s.SessionId).ToHashSet();
        var ready = finished.Select(c => c.Value.SessionId).Where(id => !busy.Contains(id) && existing.Contains(id)).ToHashSet();
        var waiting = view.Approvals.Where(a => !_approvals.Contains(a.ApprovalId)).Select(a => a.SessionId).ToHashSet();
        _approvals = view.Approvals.Select(a => a.ApprovalId).ToHashSet();
        _unread.IntersectWith(existing); // the others were deleted

        if (!_notificationsEnabled || IsWatched) return;
        _unread.UnionWith(ready);
        _unread.UnionWith(waiting);
        if (ready.Count > 0) NoticeRaised?.Invoke(RemoteAiNotice.ReplyReady);
        if (waiting.Count > 0) NoticeRaised?.Invoke(RemoteAiNotice.ApprovalNeeded);
    }

    private void Schedule()
    {
        _timer.Cancel();
        if (_running || (_tabVisible && !_pageReady)) return; // a page that loads asks by itself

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
