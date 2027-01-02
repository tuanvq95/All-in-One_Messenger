using System;
using All_in_One_Messenger.Services.RemoteAi;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class PollScheduleTests
{
    [Theory]
    // visible, notifications, work, online, seconds since change, errors -> delay (-1: do not ask)
    [InlineData(true, true, false, true, 0, 0, -1)]    // nothing to wait for
    [InlineData(true, true, false, true, 0, 3, -1)]
    [InlineData(false, false, true, true, 0, 0, -1)]   // nobody would see the answer
    [InlineData(false, false, true, true, 0, 2, -1)]
    [InlineData(true, false, true, true, 0, 1, 5)]     // problems: wait longer each time
    [InlineData(true, false, true, true, 0, 2, 10)]
    [InlineData(true, false, true, false, 0, 4, 40)]
    [InlineData(true, false, true, true, 0, 5, 60)]
    [InlineData(true, false, true, true, 0, 10, 60)]
    [InlineData(true, false, true, true, 0, 5000, 60)]
    [InlineData(true, false, true, false, 0, 0, 60)]   // the other computer is offline
    [InlineData(false, true, true, false, 0, 0, 60)]
    [InlineData(false, true, true, true, 0, 0, 15)]    // only waiting for the notification
    [InlineData(true, false, true, true, 119, 0, 4)]
    [InlineData(true, false, true, true, 120, 0, 10)]  // a long turn
    public void Follows_the_table(bool visible, bool notifications, bool work, bool online, int sinceChange, int errors, int expected)
    {
        var state = new PollState(visible, notifications, work, online, TimeSpan.FromSeconds(sinceChange), errors);
        Assert.Equal(expected < 0 ? null : TimeSpan.FromSeconds(expected), PollSchedule.NextDelay(state));
    }
}
