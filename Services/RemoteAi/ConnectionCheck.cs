using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace All_in_One_Messenger.Services.RemoteAi;

public enum ConnectionLevel { Good, Warning, Error }

public record ConnectionStatus(ConnectionLevel Level, string Text);

public static class ConnectionCheck
{
    /// <summary>
    /// Try the link and the token entered in the settings and explain the result.
    /// </summary>
    public static async Task<ConnectionStatus> RunAsync(HttpClient http, string? urlText, string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(urlText) || string.IsNullOrWhiteSpace(token))
            return new(ConnectionLevel.Error, "Nhập link và mã trước khi kiểm tra.");

        if (!RemoteAiSettings.TryParseUrl(urlText, out var url))
            return new(ConnectionLevel.Error, Describe(new RemoteAiException(RemoteAiError.NotDeployed, "")));

        try
        {
            var view = await new RemoteAiClient(http, url, token.Trim()).ViewAsync("", 0, ct);
            return view.IsHostOnline
                ? new(ConnectionLevel.Good, "Kết nối tốt. AI Server đang online.")
                : new(ConnectionLevel.Warning, "Kết nối tốt. AI Server đang offline.");
        }
        catch (RemoteAiException ex)
        {
            return new(ConnectionLevel.Error, Describe(ex));
        }
    }

    /// <summary>What to tell the user.</summary>
    public static string Describe(RemoteAiException ex) => ex.Kind switch
    {
        RemoteAiError.Unauthorized => "Sai mã. Lấy lại CLIENT_TOKEN trong Apps Script.",
        RemoteAiError.NotDeployed => "Link không đúng hoặc Web App chưa được deploy.",
        RemoteAiError.App => ex.Message,
        _ => "Không kết nối được tới Google."
    };
}
