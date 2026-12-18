using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Tests;

public class RelayChoiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(Configuration.DefaultRelay)] // lo que guardaban las versiones anteriores
    [InlineData(Configuration.DefaultRelay + "/")]
    public void Without_an_own_relay_the_default_is_used_and_not_shown(string? saved)
    {
        Assert.Equal("", RelayChoice.Custom(saved));
        Assert.Equal(Configuration.DefaultRelay, RelayChoice.Address(saved));
    }

    [Fact]
    public void Your_own_relay_replaces_the_default()
    {
        Assert.Equal("https://relay.example.com", RelayChoice.Custom(" https://relay.example.com "));
        Assert.Equal("https://relay.example.com", RelayChoice.Address(" https://relay.example.com "));
    }
}
