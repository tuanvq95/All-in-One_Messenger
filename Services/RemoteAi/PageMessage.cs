using System;
using System.Text.Json;

namespace All_in_One_Messenger.Services.RemoteAi;

/// <summary>
/// A message of the chat page. Which properties are filled in depends on the type.
/// </summary>
public record PageMessage(string Type)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string? SessionId { get; init; }
    public string? CommandId { get; init; }
    public NewSession? NewSession { get; init; }
    public string? ApprovalId { get; init; }
    public string? Text { get; init; }
    public string? Url { get; init; }

    /// <summary>
    /// Returns null for text that is not a message.
    /// </summary>
    public static PageMessage? Parse(string raw)
    {
        try
        {
            var message = JsonSerializer.Deserialize<PageMessage>(raw, JsonOptions);
            return message?.Type is null ? null : message;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public SubmitRequest ToRequest() => new(CommandId ?? "", Text ?? "")
    {
        SessionId = NullIfEmpty(SessionId),
        NewSession = NewSession,
        ApprovalId = NullIfEmpty(ApprovalId)
    };

    /// <summary>
    /// Other links could start a program.
    /// </summary>
    public static bool IsWebLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var link) && (link.Scheme == Uri.UriSchemeHttps || link.Scheme == Uri.UriSchemeHttp);

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;
}
