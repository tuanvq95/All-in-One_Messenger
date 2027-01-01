using All_in_One_Messenger.Services.RemoteAi;
using System;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class RemoteAiSettingsTests
{
    [Theory]
    [InlineData("https://script.google.com/macros/s/AKfy/exec", true)]
    [InlineData("  https://script.google.com/a/macros/corp.test/s/AKfy/exec \n", true)]
    [InlineData("http://script.google.com/macros/s/AKfy/exec", false)]
    [InlineData("https://script.google.com/macros/s/AKfy/dev", false)]
    [InlineData("https://evil.test/macros/s/AKfy/exec", false)]
    [InlineData("https://script.google.com@evil.test/exec", false)]
    [InlineData("https://script.google.com/macros/s/AKfy/edit?next=/exec", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Url_must_be_an_exec_link(string? text, bool valid)
    {
        Assert.Equal(valid, RemoteAiSettings.TryParseUrl(text, out var url));
        Assert.Equal(valid, url is not null);
    }

    [Fact]
    public void Token_round_trips_and_garbage_returns_null()
    {
        var stored = RemoteAiSettings.Protect("secret-token-123");

        Assert.DoesNotContain("secret", stored);
        Assert.Equal("secret-token-123", RemoteAiSettings.Unprotect(stored));
        Assert.Null(RemoteAiSettings.Unprotect("not base64!"));
        Assert.Null(RemoteAiSettings.Unprotect(Convert.ToBase64String([1, 2, 3])));
        Assert.Null(RemoteAiSettings.Unprotect(null));
    }
}
