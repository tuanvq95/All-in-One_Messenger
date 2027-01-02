using System;
using System.Collections.Generic;
using System.Globalization;

namespace All_in_One_Messenger.Services.RemoteAi;

// The format is set by the Web App: remote-ai-cli/appsscript/ClientApi.js.

public record ProjectInfo(string ProjectId, string Name);
public record SessionInfo(string SessionId, string Title, string Provider, string ProjectId, string Status, string Mode, string LastUsed);
public record SampleInfo(string Name, string Description);
public record ActiveCommand(string CommandId, string SessionId, string Status);
public record ApprovalInfo(string ApprovalId, string SessionId, string Detail);
public record CommandInfo(string CommandId, string Text, string Status, string Reply, string Ts);
public record LimitWindow(string Label, double Percent, string ResetsAt);

/// <summary>How much of the Claude plan is used. The AI Server reads it without sending a prompt.</summary>
public record LimitsInfo(string ReadAt, IReadOnlyList<LimitWindow> Windows);
/// <param name="After">The last command typed before this output, or null from an older Web App.</param>
public record OutputInfo(string EventId, string CommandId, string Content, string? After = null);

/// <summary>
/// Changes since the last view. When Unchanged, only the revision, the times and the limits are filled in.
/// </summary>
public record ViewResult
{
    private static readonly TimeSpan OnlineTime = TimeSpan.FromSeconds(150);

    public bool Unchanged { get; init; }
    public long Rev { get; init; }
    public string? LastContact { get; init; }
    public string? ServerTime { get; init; }

    /// <summary>Null when the AI Server has not read them, or is too old to do so.</summary>
    public LimitsInfo? Limits { get; init; }

    public IReadOnlyList<ProjectInfo> Projects { get; init; } = [];
    public IReadOnlyList<SessionInfo> Sessions { get; init; } = [];
    public IReadOnlyList<SampleInfo> Samples { get; init; } = [];
    public IReadOnlyList<ActiveCommand> Active { get; init; } = [];
    public IReadOnlyList<ApprovalInfo> Approvals { get; init; } = [];
    public IReadOnlyList<CommandInfo> Commands { get; init; } = [];
    public IReadOnlyList<OutputInfo> Outputs { get; init; } = [];

    /// <summary>Compares two times of the server, so the clock of this computer does not matter.</summary>
    public bool IsHostOnline =>
        TryParseTime(LastContact, out var contact) && TryParseTime(ServerTime, out var now) && now - contact < OnlineTime;

    private static bool TryParseTime(string? text, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);
}

public record NewSession(string ProjectId, string Provider, string Title);

/// <summary>Set either SessionId or NewSession.</summary>
public record SubmitRequest(string CommandId, string Text)
{
    public string? SessionId { get; init; }
    public NewSession? NewSession { get; init; }
    public string? ApprovalId { get; init; }
}

public record SubmitResult
{
    public string? CommandId { get; init; }
    public string? SessionId { get; init; }
    public string? Status { get; init; }
    public string? Error { get; init; }
    public bool Duplicate { get; init; }
}
