using All_in_One_Messenger.Helper;
using All_in_One_Messenger.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class DefaultServersTests
{
    [Fact]
    public void A_new_install_has_the_three_chats_and_a_hidden_Claude()
    {
        var servers = new List<CustomServerInfo>();

        Assert.True(DefaultServers.AddMissing(servers));

        Assert.Equal([AppConst.TabMessenger, AppConst.TabZalo, AppConst.TabTeams, AppConst.TabClaude], servers.OrderBy(s => s.Order).Select(s => s.Id));
        Assert.Equal([true, true, true, false], servers.OrderBy(s => s.Order).Select(s => s.IsEnabled));
        Assert.Equal(("Claude", "builtin:claude"), (servers[^1].Name, servers[^1].IconName));
        Assert.All(servers, s => Assert.False(s.NotificationsEnabled));
    }

    [Fact]
    public void After_an_update_Claude_goes_last_and_the_rest_is_kept()
    {
        var servers = new List<CustomServerInfo>();
        DefaultServers.AddMissing(servers);
        servers.RemoveAll(s => s.Id == AppConst.TabClaude);
        servers.Add(new CustomServerInfo { Id = "ab12cd34", Name = "Mine", Order = 7 });

        Assert.True(DefaultServers.AddMissing(servers));
        Assert.False(DefaultServers.AddMissing(servers));

        Assert.Equal(["ab12cd34", AppConst.TabClaude], servers.OrderBy(s => s.Order).Select(s => s.Id).TakeLast(2));
        Assert.Equal(5, servers.Count);
    }

    // Version 1.0.9 opens every tab it does not know as a website and fails to start when the URL is not valid
    [Fact]
    public void Every_default_row_has_a_url_that_older_versions_can_read()
    {
        var servers = new List<CustomServerInfo>();
        DefaultServers.AddMissing(servers);

        Assert.All(servers, s => Assert.True(Uri.TryCreate(s.Url, UriKind.Absolute, out _), s.Id));
    }

    [Fact]
    public void Default_servers_are_matched_by_id()
    {
        var mine = new CustomServerInfo { Name = "Zalo" };

        Assert.False(CustomServerInfo.IsDefaultServer(mine.Id));
        Assert.True(CustomServerInfo.IsDefaultServer(AppConst.TabZalo));
        Assert.True(CustomServerInfo.IsDefaultServer(AppConst.TabClaude));
    }
}
