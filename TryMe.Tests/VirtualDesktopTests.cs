using TryMe;

namespace TryMe.Tests;

public class VirtualDesktopTests
{
    static byte[] Id(byte n) => Enumerable.Repeat(n, 16).ToArray();
    static string Hex(byte n) => Convert.ToHexString(Id(n));
    static readonly byte[] Both = [.. Id(1), .. Id(2)];

    [Fact] public void The_desktop_in_front() => Assert.True(VirtualDesktop.IsHere(Hex(2), Id(2), Both));
    [Fact] public void Another_one_waits() => Assert.False(VirtualDesktop.IsHere(Hex(1), Id(2), Both));
    [Fact] public void A_removed_one_is_not_waited_for() => Assert.True(VirtualDesktop.IsHere(Hex(3), Id(2), Both));
    [Fact] public void A_user_with_one_desktop() => Assert.True(VirtualDesktop.IsHere(null, null, null));
    [Fact] public void An_entry_of_an_older_version() => Assert.True(VirtualDesktop.IsHere(null, Id(1), Both));
    [Fact] public void Only_one_desktop_is_left_and_Windows_names_none() => Assert.True(VirtualDesktop.IsHere(Hex(1), null, null));
    [Fact] public void Without_the_list_it_waits() => Assert.False(VirtualDesktop.IsHere(Hex(1), Id(2), null));
}
