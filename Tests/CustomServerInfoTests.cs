using All_in_One_Messenger.Models;
using System.Text.Json;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class CustomServerInfoTests
{
    [Fact]
    public void Notifications_are_off_by_default() => Assert.False(new CustomServerInfo().NotificationsEnabled);

    [Fact]
    public void Settings_saved_by_older_versions_start_with_notifications_off()
    {
        var s = JsonSerializer.Deserialize<CustomServerInfo>(
            """{"Id":"ZaloPage","Name":"Zalo","IsEnabled":true,"KeepRunning":true}""")!;

        Assert.False(s.NotificationsEnabled);
        Assert.True(s.IsEnabled);
    }

    [Fact]
    public void The_switch_survives_a_save()
    {
        var json = JsonSerializer.Serialize(new CustomServerInfo { NotificationsEnabled = true });

        Assert.True(JsonSerializer.Deserialize<CustomServerInfo>(json)!.NotificationsEnabled);
    }

    [Theory]
    [InlineData(true, "\uEA8F")]
    [InlineData(false, "\uE7ED")]
    public void The_bell_shows_the_state(bool enabled, string glyph) =>
        Assert.Equal(glyph, new CustomServerInfo().GetIconForNotifications(enabled));
}
