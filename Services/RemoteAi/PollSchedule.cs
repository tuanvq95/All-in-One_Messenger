using System;

namespace All_in_One_Messenger.Services.RemoteAi;

public record PollState(bool TabVisible, bool NotificationsEnabled, bool HasActiveWork, bool HostOnline, TimeSpan SinceLastChange, int Errors);

public static class PollSchedule
{
    private const int MaxSeconds = 60;

    /// <summary>
    /// How long to wait before asking the Web App again, or null when there is nothing to ask for.
    /// </summary>
    public static TimeSpan? NextDelay(PollState s)
    {
        if (!s.HasActiveWork) return null;
        if (!s.TabVisible && !s.NotificationsEnabled) return null;

        int seconds =
            s.Errors > 0 ? (int)Math.Min(MaxSeconds, 5 * Math.Pow(2, s.Errors - 1))
            : !s.HostOnline ? MaxSeconds
            : !s.TabVisible ? 15
            : s.SinceLastChange >= TimeSpan.FromMinutes(2) ? 10
            : 4;
        return TimeSpan.FromSeconds(seconds);
    }
}
