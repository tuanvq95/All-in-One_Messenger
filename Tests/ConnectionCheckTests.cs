using All_in_One_Messenger.Services.RemoteAi;
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class ConnectionCheckTests
{
    private const string Url = "https://script.google.com/macros/s/x/exec";

    private sealed class FakeServer(Func<string> answer) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(answer()) });
        }
    }

    private static string Online(string contact) =>
        $$"""{"success":true,"unchanged":true,"rev":0,"last_contact":"{{contact}}","server_time":"2027-01-01T10:10:00Z"}""";

    [Theory]
    [InlineData("2027-01-01T10:09:00Z", ConnectionLevel.Good, "Kết nối tốt. AI Server đang online.")]
    [InlineData("2027-01-01T10:00:00Z", ConnectionLevel.Warning, "Kết nối tốt. AI Server đang offline.")]
    public Task A_working_link_says_whether_machine_A_is_online(string contact, ConnectionLevel level, string text) =>
        Expect(() => Online(contact), level, text);

    [Fact]
    public Task A_wrong_token_says_where_to_find_it() => Expect(
        () => """{"success":false,"error":"unauthorized"}""", ConnectionLevel.Error, "Sai mã. Lấy lại CLIENT_TOKEN trong Apps Script.");

    [Fact]
    public Task A_page_instead_of_an_answer_means_not_deployed() => Expect(
        () => "<!DOCTYPE html>", ConnectionLevel.Error, "Link không đúng hoặc Web App chưa được deploy.");

    [Fact]
    public Task No_network() => Expect(
        () => throw new HttpRequestException(), ConnectionLevel.Error, "Không kết nối được tới Google.");

    [Fact]
    public Task Errors_of_the_web_app_are_shown_as_they_are() => Expect(
        () => """{"success":false,"error":"spreadsheet not configured"}""", ConnectionLevel.Error, "spreadsheet not configured");

    [Theory]
    [InlineData("https://evil.test/exec", "t", "Link không đúng hoặc Web App chưa được deploy.")]
    [InlineData("", "t", "Nhập link và mã trước khi kiểm tra.")]
    [InlineData(Url, " ", "Nhập link và mã trước khi kiểm tra.")]
    public async Task Nothing_is_sent_when_the_input_is_wrong(string url, string token, string text)
    {
        var server = new FakeServer(() => Online(""));

        var status = await ConnectionCheck.RunAsync(new HttpClient(server), url, token, default);

        Assert.Equal((new ConnectionStatus(ConnectionLevel.Error, text), 0), (status, server.Requests));
    }

    private static async Task Expect(Func<string> answer, ConnectionLevel level, string text) =>
        Assert.Equal(new ConnectionStatus(level, text), await ConnectionCheck.RunAsync(new HttpClient(new FakeServer(answer)), Url, "token-123", default));
}
