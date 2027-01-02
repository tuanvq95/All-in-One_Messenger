using All_in_One_Messenger.Services.RemoteAi;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class PageMessageTests
{
    [Fact]
    public void Reads_a_message_for_an_open_chat()
    {
        var request = PageMessage.Parse("""{"type":"send","commandId":"c1","sessionId":"s1","newSession":null,"text":"chào","approvalId":""}""")!.ToRequest();

        Assert.Equal(new SubmitRequest("c1", "chào") { SessionId = "s1" }, request);
    }

    [Fact]
    public void Reads_the_first_message_of_a_new_chat()
    {
        var request = PageMessage.Parse("""{"type":"send","commandId":"c1","sessionId":"","newSession":{"projectId":"p","provider":"codex","title":""},"text":"/ok","approvalId":"q1"}""")!.ToRequest();

        Assert.Equal(new SubmitRequest("c1", "/ok") { NewSession = new NewSession("p", "codex", ""), ApprovalId = "q1" }, request);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"action":"x"}""")]
    [InlineData("""{"type":1}""")]
    public void Ignores_everything_else(string raw) => Assert.Null(PageMessage.Parse(raw));

    [Theory]
    [InlineData("https://a.test/x?y=1", true)]
    [InlineData("http://a.test", true)]
    [InlineData("file:///c:/windows/system32/calc.exe", false)]
    [InlineData("ms-settings:display", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("calc.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_web_links_may_leave_the_app(string? url, bool allowed) => Assert.Equal(allowed, PageMessage.IsWebLink(url));
}
