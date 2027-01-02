using All_in_One_Messenger.Helper;
using System;
using System.IO;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class ServerIconTests
{
    [Fact]
    public void The_built_in_logo_is_read_from_the_app_folder() =>
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Assets", "claude.png"), ServerIcon.ResolvePath(AppConst.DefaultClaudeIcon));

    [Theory]
    [InlineData("\uE774")]
    [InlineData(@"C:\icons\mine.png")]
    public void Other_icons_stay_the_same(string icon) => Assert.Equal(icon, ServerIcon.ResolvePath(icon));
}
