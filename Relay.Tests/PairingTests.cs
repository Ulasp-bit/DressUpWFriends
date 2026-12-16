using DressUpWFriends.Shared;
using Microsoft.AspNetCore.SignalR;

namespace DressUpWFriends.Relay.Tests;

public class PairingTests : IAsyncLifetime
{
    private readonly RelayFixture relay = new();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await relay.DisposeAsync();

    [Fact]
    public async Task Health_endpoint_responds_ok()
    {
        var response = await relay.Http.GetAsync("/health");
        Assert.True(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Code_pairs_two_players_and_both_are_notified()
    {
        var dressee = await relay.ConnectAsync("Vestido");
        var dresser = await relay.ConnectAsync("Vestidor");

        var code = await dressee.Invoke<string>(Protocol.Methods.CreatePairCode);
        Assert.Matches("^[A-Z2-9]{6}$", code);

        await dresser.Invoke<object>(Protocol.Methods.JoinPair, code);

        // Ambos se enteran, pero el relay no les dice (ni sabe) quién es el otro.
        Assert.True(await dressee.Paired.NextAsync());
        Assert.True(await dresser.Paired.NextAsync());
    }

    [Fact]
    public async Task Failed_codes_are_limited_per_ip_even_when_reconnecting()
    {
        var dressee = await relay.ConnectAsync("Vestido");
        var code = await dressee.Invoke<string>(Protocol.Methods.CreatePairCode);

        // Un atacante prueba códigos y se reconecta tras cada intento para "resetear" el límite.
        for (var i = 0; i < 5; i++)
        {
            var attacker = await relay.ConnectAsync($"Atacante{i}");
            await Assert.ThrowsAsync<HubException>(() => attacker.Invoke<object>(Protocol.Methods.JoinPair, "ZZZZZZ"));
            await attacker.Connection.StopAsync();
        }

        // Aunque ahora acierte el código real, desde esa IP queda bloqueado un rato.
        var lucky = await relay.ConnectAsync("Atacante5");
        var error = await Assert.ThrowsAsync<HubException>(() => lucky.Invoke<object>(Protocol.Methods.JoinPair, code));
        Assert.Contains("Demasiados", error.Message);
    }

    [Fact]
    public async Task Too_many_connections_from_one_ip_are_refused()
    {
        var clients = new List<TestClient>();
        for (var i = 0; i < 8; i++) clients.Add(await relay.ConnectAsync($"C{i}"));

        var extra = await relay.ConnectAsync("Extra");
        await Assert.ThrowsAnyAsync<Exception>(() => extra.Invoke<string>(Protocol.Methods.CreatePairCode));

        // Al cerrar una, vuelve a haber lugar.
        await clients[0].Connection.StopAsync();
        await Task.Delay(200);
        var again = await relay.ConnectAsync("Otra");
        Assert.Matches("^[A-Z2-9]{6}$", await again.Invoke<string>(Protocol.Methods.CreatePairCode));
    }

    [Fact]
    public async Task Messages_are_forwarded_only_to_the_peer()
    {
        var (dressee, dresser) = await PairAsync();

        await dresser.Invoke<object>(Protocol.Methods.Send, "glamourer", "BASE64-STATE");

        Assert.Equal(("glamourer", "BASE64-STATE"), await dressee.Messages.NextAsync());
        Assert.False(dresser.Messages.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Unknown_code_is_rejected()
    {
        var dresser = await relay.ConnectAsync("Vestidor");
        var error = await Assert.ThrowsAsync<HubException>(() => dresser.Invoke<object>(Protocol.Methods.JoinPair, "ZZZZZZ"));
        Assert.Contains("código", error.Message);
    }

    [Fact]
    public async Task Code_can_only_be_used_once()
    {
        var dressee = await relay.ConnectAsync("Vestido");
        var dresser = await relay.ConnectAsync("Vestidor");
        var intruder = await relay.ConnectAsync("Intruso");

        var code = await dressee.Invoke<string>(Protocol.Methods.CreatePairCode);
        await dresser.Invoke<object>(Protocol.Methods.JoinPair, code);

        await Assert.ThrowsAsync<HubException>(() => intruder.Invoke<object>(Protocol.Methods.JoinPair, code));
    }

    [Fact]
    public async Task Sending_without_a_session_fails()
    {
        var lonely = await relay.ConnectAsync("Solo");
        await Assert.ThrowsAsync<HubException>(() => lonely.Invoke<object>(Protocol.Methods.Send, "glamourer", "x"));
    }

    [Fact]
    public async Task Peer_is_told_when_the_other_disconnects()
    {
        var (dressee, dresser) = await PairAsync();

        await dresser.Connection.StopAsync();

        Assert.Equal("disconnected", await dressee.PeerLeft.NextAsync());
        // Ya no hay sesión, así que enviar debe fallar.
        await Assert.ThrowsAsync<HubException>(() => dressee.Invoke<object>(Protocol.Methods.Send, "glamourer", "x"));
    }

    [Fact]
    public async Task Leave_ends_the_session_for_both()
    {
        var (dressee, dresser) = await PairAsync();

        await dressee.Invoke<object>(Protocol.Methods.Leave);

        Assert.Equal("left", await dresser.PeerLeft.NextAsync());
    }

    private async Task<(TestClient Dressee, TestClient Dresser)> PairAsync()
    {
        var dressee = await relay.ConnectAsync("Vestido");
        var dresser = await relay.ConnectAsync("Vestidor");
        var code = await dressee.Invoke<string>(Protocol.Methods.CreatePairCode);
        await dresser.Invoke<object>(Protocol.Methods.JoinPair, code);
        await dressee.Paired.NextAsync();
        await dresser.Paired.NextAsync();
        return (dressee, dresser);
    }

    internal static async Task<(TestClient, TestClient)> PairAsync(RelayFixture relay)
    {
        var a = await relay.ConnectAsync("Vestido");
        var b = await relay.ConnectAsync("Vestidor");
        var code = await a.Invoke<string>(Protocol.Methods.CreatePairCode);
        await b.Invoke<object>(Protocol.Methods.JoinPair, code);
        await a.Paired.NextAsync();
        await b.Paired.NextAsync();
        return (a, b);
    }
}
