using All_in_One_Messenger.Helper;
using System;
using System.Linq;
using Xunit;

namespace All_in_One_Messenger.Tests;

public class TabMemoryTests
{
    private static IdleTab<string> Asleep(string name, double minutes) => new(name, TimeSpan.FromMinutes(minutes), IsAsleep: true);
    private static IdleTab<string> Awake(string name, double minutes) => new(name, TimeSpan.FromMinutes(minutes), IsAsleep: false);

    [Fact]
    public void A_sleeping_tab_stays_for_four_hours()
    {
        Assert.Empty(TabMemory.TabsToClose([Asleep("a", 239)], 0.5));
        Assert.Equal(["a"], TabMemory.TabsToClose([Asleep("a", 240), Asleep("b", 20)], 0.5));
    }

    [Fact]
    public void A_tab_that_cannot_sleep_is_closed_after_ten_minutes()
    {
        Assert.Empty(TabMemory.TabsToClose([Awake("a", 9)], 0.5));
        Assert.Equal(["a"], TabMemory.TabsToClose([Awake("a", 10), Asleep("b", 11)], 0.5));
    }

    [Fact]
    public void Lack_of_memory_closes_the_longest_unused_tab_only()
    {
        Assert.Equal(["b"], TabMemory.TabsToClose([Asleep("a", 5), Asleep("b", 30), Asleep("c", 12)], 0.85));
        Assert.Empty(TabMemory.TabsToClose(Enumerable.Empty<IdleTab<string>>(), 1));
    }

    [Fact]
    public void Lack_of_memory_does_not_close_a_tab_that_was_just_left()
    {
        Assert.Empty(TabMemory.TabsToClose([Asleep("a", 9), Awake("b", 1)], 0.99));
    }

    [Fact]
    public void Forgotten_tabs_are_enough_for_one_round()
        => Assert.Equal(["b"], TabMemory.TabsToClose([Asleep("a", 5), Asleep("b", 300)], 0.95));

    [Fact]
    public void Windows_tells_how_much_is_used() => Assert.InRange(TabMemory.ReadLoad(), 0.01, 1);
}
