using All_in_One_Messenger.Services.RemoteAi;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class RemoteAiClientTests
{
    private const string Token = "secret-token-123";
    private static readonly SubmitRequest Hello = new("cmd-00000001", "hello") { SessionId = "s1" };

    /// <summary>Answers each request with the next step; the last step repeats.</summary>
    private sealed class FakeServer(params Func<HttpResponseMessage>[] steps) : HttpMessageHandler
    {
        public List<JsonElement> Bodies { get; } = [];
        public List<Uri> Urls { get; } = [];
        public List<HttpMethod> Methods { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Urls.Add(request.RequestUri!);
            Methods.Add(request.Method);
            Bodies.Add(request.Content is null ? default : JsonDocument.Parse(await request.Content.ReadAsStringAsync(ct)).RootElement);
            return steps[Math.Min(Bodies.Count, steps.Length) - 1]();
        }
    }

    private static Func<HttpResponseMessage> Answer(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        () => new HttpResponseMessage(status) { Content = new StringContent(text) };

    private static Func<HttpResponseMessage> Redirect(HttpStatusCode status, string target) => () =>
    {
        var response = new HttpResponseMessage(status);
        response.Headers.Location = new Uri(target);
        return response;
    };

    private static Func<HttpResponseMessage> Offline => () => throw new HttpRequestException("no network");

    private static RemoteAiClient Connect(FakeServer server, List<TimeSpan>? waits = null) =>
        new(new HttpClient(server), new Uri("https://script.google.com/macros/s/x/exec"), Token,
            (time, _) => { waits?.Add(time); return Task.CompletedTask; });

    private static Task<RemoteAiException> Fails(FakeServer server) =>
        Assert.ThrowsAsync<RemoteAiException>(() => Connect(server).ViewAsync("", 0, default));

    [Fact]
    public async Task Submit_sends_the_command_with_the_token_in_the_body_only()
    {
        var server = new FakeServer(Answer("""{"success":true,"command_id":"cmd-00000001","session_id":"s1","status":"PENDING","error":"","duplicate":false}"""));

        var result = await Connect(server).SubmitAsync(Hello, default);

        Assert.Equal("""{"command_id":"cmd-00000001","text":"hello","session_id":"s1","token":"secret-token-123","action":"submit"}""", server.Bodies[0].GetRawText());
        Assert.DoesNotContain(Token, server.Urls[0].ToString());
        Assert.Equal(("s1", "PENDING", false), (result.SessionId, result.Status, result.Duplicate));
    }

    [Fact]
    public async Task Submit_can_open_a_new_session()
    {
        var server = new FakeServer(Answer("""{"success":true}"""));

        await Connect(server).SubmitAsync(new("cmd-00000001", "hi") { NewSession = new("p1", "claude", "") }, default);

        Assert.Equal("""{"project_id":"p1","provider":"claude","title":""}""", server.Bodies[0].GetProperty("new_session").GetRawText());
        Assert.False(server.Bodies[0].TryGetProperty("session_id", out _));
    }

    [Fact]
    public async Task Submit_retries_network_errors_with_the_same_command_id()
    {
        var waits = new List<TimeSpan>();
        var server = new FakeServer(Offline, Answer("busy", HttpStatusCode.ServiceUnavailable), Answer("""{"success":true,"status":"PENDING"}"""));

        await Connect(server, waits).SubmitAsync(Hello, default);

        Assert.Equal(Enumerable.Repeat("cmd-00000001", 3), server.Bodies.Select(b => b.GetProperty("command_id").GetString()));
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], waits);
    }

    [Fact]
    public async Task Submit_gives_up_after_three_network_errors()
    {
        var server = new FakeServer(Offline);

        var error = await Assert.ThrowsAsync<RemoteAiException>(() => Connect(server).SubmitAsync(Hello, default));

        Assert.Equal((RemoteAiError.Network, 3), (error.Kind, server.Bodies.Count));
    }

    [Fact]
    public async Task Submit_does_not_retry_app_errors()
    {
        var server = new FakeServer(Answer("""{"success":false,"error":"Tin quá dài (tối đa 45.000 ký tự)"}"""));

        var error = await Assert.ThrowsAsync<RemoteAiException>(() => Connect(server).SubmitAsync(Hello, default));

        Assert.Equal((RemoteAiError.App, "Tin quá dài (tối đa 45.000 ký tự)", 1), (error.Kind, error.Message, server.Bodies.Count));
    }

    [Theory]
    [InlineData("<!DOCTYPE html><title>Sign in</title>", HttpStatusCode.OK)]
    [InlineData("<html>not found</html>", HttpStatusCode.NotFound)]
    [InlineData("[]", HttpStatusCode.OK)]
    [InlineData("", HttpStatusCode.OK)]
    public async Task Html_answer_becomes_NotDeployed(string text, HttpStatusCode status) =>
        Assert.Equal(RemoteAiError.NotDeployed, (await Fails(new FakeServer(Answer(text, status)))).Kind);

    [Fact]
    public async Task The_answer_is_fetched_from_the_redirect_without_the_token()
    {
        var server = new FakeServer(
            Redirect(HttpStatusCode.Found, "https://script.googleusercontent.com/macros/echo?k=1"),
            Answer("""{"success":true,"rev":5}"""));

        var view = await Connect(server).ViewAsync("", 0, default);

        Assert.Equal(5, view.Rev);
        Assert.Equal([HttpMethod.Post, HttpMethod.Get], server.Methods);
        Assert.Equal("https://script.googleusercontent.com/macros/echo?k=1", server.Urls[1].ToString());
        Assert.Equal(JsonValueKind.Undefined, server.Bodies[1].ValueKind);
    }

    [Theory]
    [InlineData(HttpStatusCode.TemporaryRedirect, "https://other.test/", 1)]
    [InlineData(HttpStatusCode.PermanentRedirect, "https://other.test/", 1)]
    [InlineData(HttpStatusCode.Found, "http://other.test/", 1)]
    [InlineData(HttpStatusCode.Found, "https://script.google.com/loop", 6)]
    public async Task Other_redirects_are_refused(HttpStatusCode status, string target, int requests)
    {
        var server = new FakeServer(Redirect(status, target));

        Assert.Equal((RemoteAiError.NotDeployed, requests), ((await Fails(server)).Kind, server.Urls.Count));
    }

    [Fact]
    public async Task The_http_client_never_repeats_a_request_on_its_own()
    {
        using var listener = new HttpListener();
        int port = Random.Shared.Next(20000, 60000);
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                var context = await listener.GetContextAsync();
                if (context.Request.Url!.AbsolutePath == "/")
                {
                    context.Response.StatusCode = 307;
                    context.Response.RedirectLocation = $"http://localhost:{port}/other";
                }
                context.Response.Close();
            }
        });

        using var http = RemoteAiClient.CreateHttp();
        using var response = await http.PostAsync($"http://localhost:{port}/", new StringContent(Token));

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
    }

    [Fact]
    public async Task Unauthorized_is_reported() =>
        Assert.Equal(RemoteAiError.Unauthorized, (await Fails(new FakeServer(Answer("""{"success":false,"error":"unauthorized"}""")))).Kind);

    [Fact]
    public async Task A_timeout_is_a_network_error() =>
        Assert.Equal(RemoteAiError.Network, (await Fails(new FakeServer(() => throw new TaskCanceledException()))).Kind);

    [Fact]
    public async Task Cancelling_is_not_an_error()
    {
        using var stop = new CancellationTokenSource();
        var server = new FakeServer(() => { stop.Cancel(); throw new TaskCanceledException(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Connect(server).ViewAsync("", 0, stop.Token));
    }

    [Fact]
    public async Task Token_never_appears_in_exception_text()
    {
        var error = await Fails(new FakeServer(Answer($$"""{"success":false,"error":"bad value {{Token}}"}""")));

        Assert.DoesNotContain(Token, error.ToString());
    }

    [Fact]
    public async Task View_reads_every_field()
    {
        var server = new FakeServer(Answer("""
            {"success":true,"rev":42,"last_contact":"2027-01-01T10:00:00.000Z","server_time":"2027-01-01T10:01:00.000Z",
             "projects":[{"project_id":"p1","name":"Proj"}],
             "sessions":[{"session_id":"s1","title":"T","provider":"claude","project_id":"p1","status":"IDLE","mode":"default","last_used":"2027-01-01T09:00:00.000Z"}],
             "samples":[{"name":"/review","description":"d"}],
             "active":[{"command_id":"c2","session_id":"s1","status":"PENDING"}],
             "approvals":[{"approval_id":"a1","session_id":"s1","detail":"run"}],
             "commands":[{"command_id":"c1","text":"hi","status":"DONE","reply":"ok","ts":"2027-01-01T09:00:00.000Z"}],
             "outputs":[{"event_id":"e1","command_id":"c1","content":"xong"}]}
            """));

        var view = await Connect(server).ViewAsync("s1", 7, default);

        Assert.Equal("""{"session_id":"s1","since":7,"token":"secret-token-123","action":"view"}""", server.Bodies[0].GetRawText());
        Assert.Equal(42, view.Rev);
        Assert.Equal(new ProjectInfo("p1", "Proj"), view.Projects.Single());
        Assert.Equal(new SessionInfo("s1", "T", "claude", "p1", "IDLE", "default", "2027-01-01T09:00:00.000Z"), view.Sessions.Single());
        Assert.Equal(new SampleInfo("/review", "d"), view.Samples.Single());
        Assert.Equal(new ActiveCommand("c2", "s1", "PENDING"), view.Active.Single());
        Assert.Equal(new ApprovalInfo("a1", "s1", "run"), view.Approvals.Single());
        Assert.Equal(new CommandInfo("c1", "hi", "DONE", "ok", "2027-01-01T09:00:00.000Z"), view.Commands.Single());
        Assert.Equal(new OutputInfo("e1", "c1", "xong"), view.Outputs.Single());
    }

    [Theory]
    [InlineData("2027-01-01T10:00:00.000Z", "2027-01-01T10:02:29.000Z", true)]
    [InlineData("2027-01-01T10:00:00.000Z", "2027-01-01T10:02:30.000Z", false)]
    [InlineData("", "2027-01-01T10:00:00.000Z", false)]
    public async Task Machine_A_is_online_for_150_seconds_after_its_last_contact(string contact, string now, bool online)
    {
        var server = new FakeServer(Answer($$"""{"success":true,"unchanged":true,"rev":1,"last_contact":"{{contact}}","server_time":"{{now}}"}"""));

        var view = await Connect(server).ViewAsync("", 1, default);

        Assert.Equal((true, online, 0), (view.Unchanged, view.IsHostOnline, view.Sessions.Count));
    }

    [Fact]
    public async Task View_reads_the_limits_when_there_are_any()
    {
        var server = new FakeServer(
            Answer("""{"success":true,"unchanged":true,"rev":1,"limits":{"read_at":"t","windows":[{"label":"Tuần","percent":6.5,"resets_at":""}]}}"""),
            Answer("""{"success":true,"unchanged":true,"rev":1,"limits":null}"""));
        var client = Connect(server);

        var limits = (await client.ViewAsync("", 1, default)).Limits!;

        Assert.Equal(("t", new LimitWindow("Tuần", 6.5, "")), (limits.ReadAt, limits.Windows.Single()));
        Assert.Null((await client.ViewAsync("", 1, default)).Limits);
    }
}
