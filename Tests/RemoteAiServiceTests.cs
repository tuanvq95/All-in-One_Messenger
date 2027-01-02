using All_in_One_Messenger.Services.RemoteAi;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class RemoteAiServiceTests
{
    private static readonly string Online = DateTimeOffset.UnixEpoch.ToString("O");

    /// <summary>A Web App whose answers are released by the test, and a clock moved by the test.</summary>
    private sealed class World : IRemoteAiClient
    {
        private readonly List<(DateTimeOffset Due, TaskCompletionSource Wait)> _waits = [];
        private readonly List<TaskCompletionSource<ViewResult>> _held = [];
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

        public List<(string SessionId, long Since)> Views { get; } = [];
        public List<SubmitRequest> Submits { get; } = [];
        public List<JsonElement> Messages { get; } = [];
        public List<RemoteAiNotice> Notices { get; } = [];
        public Func<ViewResult> Answer { get; set; } = () => View(1);
        public Func<SubmitRequest, Task<SubmitResult>> Accept { get; set; } = r =>
            Task.FromResult(new SubmitResult { CommandId = r.CommandId, SessionId = r.SessionId ?? "s-new", Status = "PENDING", Error = "" });
        public bool Hold { get; set; }
        public bool Configured { get; set; } = true;
        public int InFlight => _held.Count(h => !h.Task.IsCompleted);
        public RemoteAiService Service { get; }

        public World()
        {
            Service = new RemoteAiService(() => Configured ? this : null, () => _now, (time, ct) =>
            {
                var wait = new TaskCompletionSource();
                ct.Register(() => wait.TrySetCanceled(ct));
                _waits.Add((_now + time, wait));
                return wait.Task;
            });
            Service.NoticeRaised += Notices.Add;
            Service.MessageForPage += m => Messages.Add(JsonDocument.Parse(m).RootElement);
        }

        public Task<ViewResult> ViewAsync(string sessionId, long since, CancellationToken ct)
        {
            Views.Add((sessionId, since));
            if (!Hold)
            {
                try { return Task.FromResult(Answer()); }
                catch (RemoteAiException ex) { return Task.FromException<ViewResult>(ex); }
            }
            _held.Add(new TaskCompletionSource<ViewResult>()); // ignores ct: the answer may already be on its way
            return _held[^1].Task;
        }

        public Task<SubmitResult> SubmitAsync(SubmitRequest request, CancellationToken ct)
        {
            Submits.Add(request);
            return Accept(request);
        }

        public void Release(int index, ViewResult view) => _held[index].SetResult(view);

        public void Advance(TimeSpan time)
        {
            var end = _now + time;
            while (_waits.Where(w => !w.Wait.Task.IsCompleted && w.Due <= end).OrderBy(w => w.Due).FirstOrDefault() is { Wait: not null } next)
            {
                _now = next.Due;
                next.Wait.SetResult();
            }
            _now = end;
        }

        public void Advance(int seconds) => Advance(TimeSpan.FromSeconds(seconds));

        public List<JsonElement> Of(string type) => Messages.Where(m => m.GetProperty("type").GetString() == type).ToList();
        public string? Connection => Of("connection").Last().GetProperty("state").GetString();

        public async Task<World> OpenedAsync(string sessionId = "a")
        {
            Service.SetTabVisible(true);
            await Service.OpenSessionAsync(sessionId);
            return this;
        }
    }

    private static ViewResult View(long rev, bool busy = false, string? lastContact = null) => new()
    {
        Rev = rev,
        ServerTime = Online,
        LastContact = lastContact ?? Online,
        Sessions = [Chat("a"), Chat("b"), Chat("s-new")],
        Active = busy ? [new("cmd-1", "a", "RUNNING")] : []
    };

    private static SessionInfo Chat(string id) => new(id, id, "claude", "p", "IDLE", "", Online);

    [Fact]
    public async Task Outputs_keep_their_place_on_the_way_to_the_page()
    {
        var output = JsonSerializer.Deserialize<OutputInfo>("""{"event_id":"e1","command_id":"c1","content":"x","after":"c2"}""",
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
        var w = await new World { Answer = () => View(1) with { Outputs = [output] } }.OpenedAsync();

        Assert.Equal("c2", w.Of("view").Single().GetProperty("data").GetProperty("outputs")[0].GetProperty("after").GetString());
    }

    [Fact]
    public async Task Limits_reach_the_page_without_an_extra_question()
    {
        var limits = new LimitsInfo("2027-01-02T10:00:00Z", [new LimitWindow("5 giờ", 42, "2027-01-02T15:00:00Z")]);
        var w = new World { Answer = () => View(1) with { Limits = limits } };
        await w.OpenedAsync();
        w.Answer = () => Unchanged(1) with { Limits = limits with { Windows = [new LimitWindow("5 giờ", 43, "")] } };
        await w.Service.RefreshAsync();
        w.Answer = () => Unchanged(1); // an AI Server that does not tell them
        await w.Service.RefreshAsync();

        Assert.Equal([42, 43], w.Of("limits").Select(m => m.GetProperty("windows")[0].GetProperty("percent").GetDouble()));
        w.Advance(3600);
        Assert.Equal(3, w.Views.Count); // limits are never a reason to ask
    }

    private static ViewResult Unchanged(long rev) => new() { Unchanged = true, Rev = rev, ServerTime = Online, LastContact = Online };

    private static SubmitRequest Hello(string id = "cmd-00000001") => new(id, "hello") { SessionId = "a" };

    [Fact]
    public async Task Nothing_pending_sends_no_request_for_an_hour()
    {
        var w = await new World().OpenedAsync();
        w.Advance(TimeSpan.FromHours(1));
        Assert.Single(w.Views);
    }

    [Fact]
    public async Task Opening_the_tab_sends_exactly_one_request()
    {
        var w = new World();
        w.Service.SetTabVisible(true); // the page is still loading and asks for its session itself
        Assert.Empty(w.Views);
        await w.Service.OpenSessionAsync("a");
        Assert.Single(w.Views);

        w.Service.SetTabVisible(false);
        w.Advance(60);
        w.Service.SetTabVisible(true);
        await w.Service.ResumeAsync(); // the window was activated at the same moment
        Assert.Equal([("a", 0L), ("a", 1L)], w.Views);
    }

    [Fact]
    public async Task Late_answer_for_the_previous_session_is_dropped()
    {
        var w = new World { Hold = true };
        w.Service.SetTabVisible(true);
        _ = w.Service.OpenSessionAsync("a");
        var second = w.Service.OpenSessionAsync("b");
        w.Release(0, View(7));
        w.Release(1, View(7));
        await second;

        Assert.Equal([("a", 0L), ("b", 0L)], w.Views);
        Assert.Equal("b", Assert.Single(w.Of("view")).GetProperty("sessionId").GetString());
    }

    [Fact]
    public async Task Switching_session_starts_from_since_zero()
    {
        var w = await new World { Answer = () => View(5) }.OpenedAsync();
        await w.Service.RefreshAsync();
        await w.Service.OpenSessionAsync("b");

        Assert.Equal([("a", 0L), ("a", 5L), ("b", 0L)], w.Views);
        Assert.Equal([true, false, true], w.Of("view").Select(v => v.GetProperty("reset").GetBoolean()));
    }

    [Fact]
    public async Task Only_one_request_is_in_flight()
    {
        var w = new World { Hold = true };
        w.Service.SetTabVisible(true);
        var first = w.Service.OpenSessionAsync("a");
        _ = w.Service.RefreshAsync();
        w.Service.SetTabVisible(false);
        w.Service.SetTabVisible(true);
        Assert.Equal(1, w.InFlight);

        w.Release(0, View(1, busy: true));
        await first;
        w.Advance(4);
        w.Advance(30);
        Assert.Equal(2, w.Views.Count);
        Assert.Equal(1, w.InFlight);
    }

    [Fact]
    public async Task Polls_while_a_command_runs_and_stops_when_it_is_done()
    {
        var w = await new World { Answer = () => View(1, busy: true) }.OpenedAsync();
        w.Answer = () => Unchanged(1);
        w.Advance(8);
        Assert.Equal(3, w.Views.Count);
        w.Answer = () => View(2);
        w.Advance(4);
        w.Advance(600);
        Assert.Equal(4, w.Views.Count);
        Assert.Equal(2, w.Of("view").Count); // "unchanged" is not sent to the page
    }

    [Fact]
    public async Task A_session_that_is_still_working_counts_as_pending()
    {
        var w = await new World { Answer = () => View(1) with { Sessions = [new("a", "", "claude", "p", "RUNNING", "", "")] } }.OpenedAsync();
        w.Advance(4);
        Assert.Equal(2, w.Views.Count);
    }

    [Fact]
    public async Task Nobody_looking_and_no_notifications_sends_nothing()
    {
        var w = await new World { Answer = () => View(1, busy: true) }.OpenedAsync();
        w.Service.SetTabVisible(false);
        w.Advance(600);
        Assert.Single(w.Views);

        w.Service.NotificationsEnabled = true;
        w.Advance(15);
        Assert.Equal(2, w.Views.Count);
    }

    [Fact]
    public async Task Sending_reports_the_result_and_starts_polling()
    {
        var w = await new World().OpenedAsync();
        await w.Service.SendAsync(Hello());

        var result = Assert.Single(w.Of("sendResult"));
        Assert.Equal("""{"type":"sendResult","commandId":"cmd-00000001","ok":true,"sessionId":"a","status":"PENDING","error":""}""", result.GetRawText());
        Assert.Single(w.Views);
        w.Advance(4);
        Assert.Equal(2, w.Views.Count);
    }

    [Fact]
    public async Task A_command_answered_at_once_is_read_at_once()
    {
        var w = await new World { Accept = r => Task.FromResult(new SubmitResult { CommandId = r.CommandId, SessionId = "a", Status = "DONE" }) }.OpenedAsync();
        await w.Service.SendAsync(Hello());
        Assert.Equal(2, w.Views.Count);
    }

    [Fact]
    public async Task An_older_answer_does_not_stop_polling_for_a_new_command()
    {
        var w = new World { Hold = true };
        w.Service.SetTabVisible(true);
        var open = w.Service.OpenSessionAsync("a");
        await w.Service.SendAsync(Hello());
        w.Release(0, View(1)); // asked before the command was sent: knows nothing about it
        await open;

        w.Advance(4);
        Assert.Equal(2, w.Views.Count);
    }

    [Fact]
    public async Task A_command_answered_at_once_while_a_view_is_on_its_way_does_not_start_polling()
    {
        var w = await new World { Answer = () => View(6) }.OpenedAsync();
        w.Hold = true;
        var open = w.Service.OpenSessionAsync("b");
        w.Accept = r => Task.FromResult(new SubmitResult { CommandId = r.CommandId, SessionId = "a", Status = "FAILED", Error = "Lệnh không hợp lệ" });
        _ = w.Service.SendAsync(Hello());
        w.Hold = false;
        w.Answer = () => View(6) with { Unchanged = true };
        w.Release(0, View(6));
        await open;

        int views = w.Views.Count;
        w.Advance(TimeSpan.FromHours(1));
        Assert.Equal(views, w.Views.Count);
    }

    [Fact]
    public async Task An_unexpected_error_does_not_block_the_next_message()
    {
        var w = await new World().OpenedAsync();
        w.Accept = _ => throw new InvalidOperationException("x");
        await w.Service.SendAsync(Hello());
        w.Accept = r => Task.FromResult(new SubmitResult { CommandId = r.CommandId, SessionId = "a", Status = "PENDING" });
        await w.Service.SendAsync(Hello());
        Assert.Equal([false, true], w.Of("sendResult").Select(m => m.GetProperty("ok").GetBoolean()));
    }

    [Fact]
    public async Task Messages_are_sent_one_after_another()
    {
        var first = new TaskCompletionSource<SubmitResult>();
        var w = await new World().OpenedAsync();
        w.Accept = _ => first.Task;
        _ = w.Service.SendAsync(Hello("cmd-00000001"));
        var second = w.Service.SendAsync(Hello("cmd-00000002"));
        Assert.Single(w.Submits);

        first.SetException(new RemoteAiException(RemoteAiError.Network, "offline"));
        w.Accept = _ => Task.FromResult(new SubmitResult { Status = "PENDING" });
        await second;

        Assert.Equal(["cmd-00000001", "cmd-00000002"], w.Submits.Select(s => s.CommandId));
        var failed = w.Of("sendResult")[0];
        Assert.False(failed.GetProperty("ok").GetBoolean());
        Assert.Equal("Không kết nối được tới Google.", failed.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData(RemoteAiError.Network, "network", "Không kết nối được tới Google.")]
    [InlineData(RemoteAiError.Unauthorized, "unauthorized", "Sai mã. Lấy lại CLIENT_TOKEN trong Apps Script.")]
    [InlineData(RemoteAiError.NotDeployed, "notConfigured", "Link không đúng hoặc Web App chưa được deploy.")]
    [InlineData(RemoteAiError.App, "network", "server error")]
    public async Task A_problem_is_shown_and_polling_slows_down(RemoteAiError kind, string state, string text)
    {
        var w = await new World { Answer = () => View(1, busy: true) }.OpenedAsync();
        w.Answer = () => throw new RemoteAiException(kind, "server error");
        w.Advance(4); // fails
        Assert.Equal(state, w.Connection);
        Assert.Equal(text, w.Of("connection").Last().GetProperty("message").GetString());

        w.Advance(4);
        Assert.Equal(2, w.Views.Count);
        w.Answer = () => Unchanged(1);
        w.Advance(1);
        Assert.Equal(3, w.Views.Count);
        Assert.Equal("ok", w.Connection);
        w.Advance(4);
        Assert.Equal(4, w.Views.Count);
    }

    [Fact]
    public async Task The_first_read_is_tried_again_after_a_network_problem()
    {
        var w = await new World { Answer = () => throw new RemoteAiException(RemoteAiError.Network, "") }.OpenedAsync();
        w.Answer = () => View(1);
        w.Advance(5);
        w.Advance(600);
        Assert.Equal([("a", 0L), ("a", 0L)], w.Views);
    }

    [Fact]
    public async Task Offline_computer_is_reported()
    {
        var w = await new World { Answer = () => View(1, busy: true, lastContact: DateTimeOffset.UnixEpoch.AddSeconds(-150).ToString("O")) }.OpenedAsync();
        Assert.Equal("hostOffline", w.Connection);
        w.Advance(59);
        Assert.Single(w.Views);
    }

    [Fact]
    public async Task Without_a_connection_nothing_is_sent()
    {
        var w = await new World { Configured = false }.OpenedAsync();
        Assert.Equal("notConfigured", w.Connection);
        await w.Service.SendAsync(Hello());
        Assert.False(w.Of("sendResult")[0].GetProperty("ok").GetBoolean());
        Assert.Empty(w.Views);
    }

    [Fact]
    public async Task Changing_the_connection_reads_everything_again()
    {
        var w = await new World { Answer = () => View(9) }.OpenedAsync();
        w.Service.SetTabVisible(false);
        w.Service.Reconnect();
        w.Service.SetTabVisible(true);
        Assert.Equal([("a", 0L), ("a", 0L)], w.Views);
    }

    [Fact]
    public async Task A_numbering_that_restarted_replaces_the_conversation()
    {
        var w = await new World { Answer = () => View(9) }.OpenedAsync();
        w.Answer = () => View(2);
        await w.Service.RefreshAsync();
        Assert.True(w.Of("view")[1].GetProperty("reset").GetBoolean());
    }

    [Fact]
    public async Task A_reloaded_page_gets_everything_again_with_one_request()
    {
        var w = await new World { Answer = () => View(9) }.OpenedAsync();
        w.Service.ResetPage();
        w.Service.SetTabVisible(true);
        await w.Service.OpenSessionAsync("a");
        Assert.Equal([("a", 0L), ("a", 0L)], w.Views);
    }

    [Fact]
    public async Task Leaving_for_a_new_chat_sends_nothing()
    {
        var w = await new World().OpenedAsync();
        await w.Service.OpenSessionAsync("");
        Assert.Single(w.Views);
    }

    /// <summary>The tab was opened, a command runs, then the user went to another tab.</summary>
    private static async Task<World> LeftWhileBusyAsync(bool notifications = true)
    {
        var w = new World { Answer = () => View(1, busy: true) };
        w.Service.NotificationsEnabled = notifications;
        w.Service.SetWindowActive(true);
        await w.OpenedAsync();
        w.Service.SetTabVisible(false);
        w.Notices.Clear();
        w.Views.Clear();
        return w;
    }

    [Fact]
    public async Task Reply_ready_is_raised_once_when_a_command_leaves_active()
    {
        var w = await LeftWhileBusyAsync();
        w.Advance(15);
        Assert.Empty(w.Notices);
        w.Answer = () => View(2);
        w.Advance(15);
        w.Advance(600);
        Assert.Equal([RemoteAiNotice.ReplyReady], w.Notices);
        Assert.Equal(1, w.Service.UnreadSessions);
        Assert.Equal([("", 1L), ("", 1L)], w.Views); // only the lists, and nothing once all is done
    }

    [Fact]
    public async Task A_command_sent_just_before_leaving_is_waited_for()
    {
        var w = new World { Hold = true };
        w.Service.NotificationsEnabled = true;
        w.Service.SetTabVisible(true);
        w.Release(0, View(1)); // the question at start
        var open = w.Service.OpenSessionAsync("a");
        await w.Service.SendAsync(Hello());
        w.Service.SetTabVisible(false);
        w.Release(1, View(1)); // does not know the command yet
        await open;
        Assert.Empty(w.Notices);

        w.Hold = false;
        w.Answer = () => View(5);
        w.Advance(15);
        Assert.Equal([RemoteAiNotice.ReplyReady], w.Notices);
    }

    [Fact]
    public async Task A_deleted_chat_is_not_a_new_reply()
    {
        var w = await LeftWhileBusyAsync();
        w.Answer = () => View(2) with { Sessions = [Chat("b")] };
        w.Advance(15);
        Assert.Empty(w.Notices);
        Assert.Equal(0, w.Service.UnreadSessions);
    }

    [Fact]
    public async Task Deleting_a_chat_takes_its_unread_mark_away()
    {
        var w = await LeftWhileBusyAsync();
        w.Answer = () => View(2) with { Active = [new("cmd-2", "b", "RUNNING")] }; // the chat "a" is done
        w.Advance(15);
        Assert.Equal(1, w.Service.UnreadSessions);
        w.Answer = () => View(3) with { Sessions = [Chat("b")], Active = [new("cmd-2", "b", "RUNNING")] };
        w.Advance(15);
        Assert.Equal(0, w.Service.UnreadSessions);
    }

    [Fact]
    public async Task More_work_in_the_same_chat_delays_the_notice()
    {
        var w = await LeftWhileBusyAsync();
        w.Answer = () => View(2) with { Active = [new("cmd-1", "a", "RUNNING"), new("cmd-ok", "a", "PENDING")] };
        w.Advance(15);
        w.Answer = () => View(3, busy: true); // the "/ok" is done, the turn goes on
        w.Advance(15);
        Assert.Empty(w.Notices);
    }

    [Fact]
    public async Task Approval_needed_is_raised_once_per_approval()
    {
        var w = await LeftWhileBusyAsync();
        w.Answer = () => View(2, busy: true) with { Approvals = [new("q1", "a", "x")] };
        w.Advance(15);
        w.Answer = () => View(3, busy: true) with { Approvals = [new("q1", "a", "x")] };
        w.Advance(15);
        Assert.Equal([RemoteAiNotice.ApprovalNeeded], w.Notices);

        w.Answer = () => View(4, busy: true) with { Approvals = [new("q2", "b", "y")] };
        w.Advance(15);
        Assert.Equal(2, w.Notices.Count);
        Assert.Equal(2, w.Service.UnreadSessions);
    }

    [Fact]
    public async Task No_notice_while_the_tab_is_visible_and_the_window_is_active()
    {
        var w = await LeftWhileBusyAsync();
        w.Service.SetTabVisible(true);
        w.Answer = () => View(2, busy: true) with { Approvals = [new("q1", "a", "x")] };
        w.Advance(4);
        Assert.Empty(w.Notices);

        w.Service.SetWindowActive(false); // another program is in front
        w.Answer = () => View(3);
        w.Advance(4);
        Assert.Equal([RemoteAiNotice.ReplyReady], w.Notices);
        w.Service.SetWindowActive(true);
        Assert.Equal(0, w.Service.UnreadSessions);
    }

    [Fact]
    public async Task No_notice_and_no_polling_when_notifications_are_off()
    {
        var w = await LeftWhileBusyAsync(notifications: false);
        w.Answer = () => View(2);
        w.Advance(600);
        Assert.Empty(w.Views);
        w.Service.SetWindowActive(false);
        w.Service.SetTabVisible(true);
        Assert.Empty(w.Notices);
    }

    [Fact]
    public async Task Page_unloaded_still_raises_notices()
    {
        var w = await LeftWhileBusyAsync();
        w.Service.ResetPage();
        w.Messages.Clear();
        w.Answer = () => View(2);
        w.Advance(15);
        Assert.Equal([RemoteAiNotice.ReplyReady], w.Notices);
        Assert.Empty(w.Messages); // nobody would read them
    }

    [Fact]
    public async Task A_page_that_comes_back_gets_what_it_missed()
    {
        var w = await LeftWhileBusyAsync();
        w.Messages.Clear();
        w.Answer = () => View(2, busy: true);
        w.Advance(15);
        Assert.Empty(w.Messages); // a suspended page could lose it
        w.Service.SetTabVisible(true);
        Assert.Equal([("", 1L), ("a", 1L)], w.Views);
        Assert.Single(w.Of("view"));
    }

    [Fact]
    public async Task Coming_back_during_a_background_request_still_updates_the_page()
    {
        var w = await LeftWhileBusyAsync();
        w.Hold = true;
        w.Advance(15);
        w.Service.SetTabVisible(true);
        w.Release(0, View(2));
        await Task.Yield();
        Assert.Equal([("", 1L), ("a", 1L)], w.Views);
    }

    [Fact]
    public void Turning_the_bell_on_asks_once_whether_something_is_pending()
    {
        var w = new World { Answer = () => View(1) with { Approvals = [new("q1", "a", "x")] } };
        w.Service.NotificationsEnabled = true;
        w.Service.NotificationsEnabled = true;
        w.Advance(TimeSpan.FromHours(1));
        Assert.Equal([("", 0L)], w.Views);
        Assert.Equal([RemoteAiNotice.ApprovalNeeded], w.Notices);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_first_look_in_the_background_survives_a_change(bool reconnect)
    {
        var w = new World { Hold = true };
        w.Service.NotificationsEnabled = true;
        if (reconnect) w.Service.Reconnect();
        else w.Service.ResetPage(); // the bell also closes the page
        w.Hold = false;
        w.Answer = () => View(1) with { Approvals = [new("q1", "a", "x")] };
        w.Release(0, View(1)); // thrown away
        await Task.Yield();
        w.Advance(TimeSpan.FromHours(1));
        Assert.Equal([("", 0L), ("", 0L)], w.Views);
        Assert.Equal([RemoteAiNotice.ApprovalNeeded], w.Notices);
    }

    [Fact]
    public async Task A_chat_opened_while_hidden_does_not_get_the_answer_for_the_one_before()
    {
        var w = new World { Hold = true };
        w.Service.SetTabVisible(true);
        var open = w.Service.OpenSessionAsync("x");
        w.Service.SetTabVisible(false);
        await w.Service.OpenSessionAsync("y");
        w.Service.SetTabVisible(true);
        w.Hold = false;
        w.Release(0, View(1));
        await open;
        Assert.Equal([("x", 0L), ("y", 0L)], w.Views);
        Assert.Equal(["y"], w.Of("view").Select(m => m.GetProperty("sessionId").GetString()));
    }

    [Fact]
    public async Task A_command_answered_by_the_web_app_asks_nothing_while_hidden()
    {
        var w = await new World().OpenedAsync();
        var slow = new TaskCompletionSource<SubmitResult>();
        w.Accept = _ => slow.Task;
        var send = w.Service.SendAsync(Hello());
        w.Service.SetTabVisible(false);
        slow.SetResult(new SubmitResult { CommandId = "cmd-00000001", SessionId = "a", Status = "DONE" });
        await send;
        Assert.Single(w.Views);
        w.Service.SetTabVisible(true);
        Assert.Equal(2, w.Views.Count);
    }

    [Fact]
    public async Task A_page_opened_while_hidden_asks_when_it_is_shown()
    {
        var w = new World();
        await w.Service.OpenSessionAsync("a");
        Assert.Empty(w.Views);
        w.Service.SetTabVisible(true);
        Assert.Equal([("a", 0L)], w.Views);
    }

    [Fact]
    public async Task A_late_send_result_does_not_poll_for_a_finished_command()
    {
        var w = await new World { Answer = () => View(1, busy: true) }.OpenedAsync();
        var slow = new TaskCompletionSource<SubmitResult>();
        w.Accept = _ => slow.Task;
        var send = w.Service.SendAsync(Hello());
        w.Answer = () => View(2); // sent, run and finished before its own answer arrives
        w.Advance(4);
        slow.SetResult(new SubmitResult { CommandId = "cmd-00000001", SessionId = "a", Status = "PENDING" });
        await send;
        w.Answer = () => Unchanged(2);
        w.Advance(4);
        int views = w.Views.Count;
        w.Advance(600);
        Assert.Equal(views, w.Views.Count);
    }

    [Fact]
    public async Task The_view_message_uses_camel_case()
    {
        var w = await new World { Answer = () => View(3) with { Outputs = [new("e1", "cmd-1", "chào <b>")] } }.OpenedAsync();
        var data = w.Of("view")[0].GetProperty("data");
        Assert.Equal("cmd-1", data.GetProperty("outputs")[0].GetProperty("commandId").GetString());
        Assert.Equal("chào <b>", data.GetProperty("outputs")[0].GetProperty("content").GetString());
    }
}
