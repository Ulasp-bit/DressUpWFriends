using System.Reflection;
using DressUpWFriends.Shared;
using Microsoft.AspNetCore.SignalR;

namespace DressUpWFriends.Relay.Tests;

/// <summary>
/// En SignalR el nombre de cada método del hub es el nombre del método C#, así que el compilador
/// no puede atarlo a <see cref="Protocol.Methods"/>. Estas pruebas lo garantizan.
/// </summary>
public class ProtocolContractTests
{
    private static readonly string[] HubMethods = typeof(RelayHub)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(m => !m.IsSpecialName && m.Name is not (nameof(Hub.OnConnectedAsync) or nameof(Hub.OnDisconnectedAsync)))
        .Select(m => m.Name)
        .ToArray();

    [Fact]
    public void Every_protocol_method_exists_on_the_hub()
    {
        Assert.Empty(Protocol.Methods.All.Except(HubMethods));
    }

    [Fact]
    public void Hub_exposes_nothing_outside_the_protocol()
    {
        // Un método público "extra" en el hub sería llamable desde internet sin estar documentado.
        Assert.Empty(HubMethods.Except(Protocol.Methods.All));
    }

    [Fact]
    public void Every_method_constant_is_listed_in_All()
    {
        var constants = typeof(Protocol.Methods)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!);
        Assert.Equal(constants.Order(), Protocol.Methods.All.Order());
    }
}
