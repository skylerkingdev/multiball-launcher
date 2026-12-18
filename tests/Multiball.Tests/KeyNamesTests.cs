using Multiball.Platform;

namespace Multiball.Tests;

public class KeyNamesTests
{
    [Fact]
    public void NamesTheKeysPeoplePick()
    {
        Assert.Equal("Media next track", KeyNames.Name(0xB0));
        Assert.Equal("F9", KeyNames.Name(0x78));
        Assert.Equal("Scroll Lock", KeyNames.Name(0x91));
        Assert.Equal("Q", KeyNames.Name('Q'));
        Assert.Equal("none", KeyNames.Name(0));
    }

    [Fact]
    public void RefusesKeysGamesHoldAllGame()
    {
        Assert.True(KeyNames.Usable(0xB0));
        Assert.True(KeyNames.Usable(0x78));
        foreach (var vk in new[] { 0x01, 0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B })
            Assert.False(KeyNames.Usable(vk));
    }
}
