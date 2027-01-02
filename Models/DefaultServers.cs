using All_in_One_Messenger.Helper;
using System.Collections.Generic;
using System.Linq;

namespace All_in_One_Messenger.Models;

public static class DefaultServers
{
    private static readonly (string Id, string Name, string Url, string Icon, int Order)[] Chats =
    [
        (AppConst.TabMessenger, AppConst.AppIdMessenger, "https://www.messenger.com/",   "\uE8BD", 0),
        (AppConst.TabZalo,      AppConst.AppIdZalo,      "https://chat.zalo.me/",        "\uEC42", 1),
        (AppConst.TabTeams,     AppConst.AppIdTeams,     "https://teams.microsoft.com/", "\uE902", 2),
    ];

    /// <summary>
    /// Add the built-in tabs that are not in the list yet. Returns true when something was added.
    /// </summary>
    public static bool AddMissing(List<CustomServerInfo> servers)
    {
        int count = servers.Count;

        foreach (var (id, name, url, icon, order) in Chats.Reverse())
        {
            if (!servers.Any(s => s.Id == id))
                servers.Insert(0, new CustomServerInfo { Id = id, Name = name, Url = url, IconName = icon, Order = order });
        }

        // Hidden until the user turns it on
        if (!servers.Any(s => s.Id == AppConst.TabClaude))
            servers.Add(new CustomServerInfo
            {
                Id = AppConst.TabClaude,
                Name = AppConst.AppIdClaude,
                Url = AppConst.ClaudeUrl, // version 1.0.9 and older fail to start when a URL is not valid
                IconName = AppConst.DefaultClaudeIcon,
                Order = servers.Max(s => s.Order) + 1,
                IsEnabled = false
            });

        return servers.Count > count;
    }
}
