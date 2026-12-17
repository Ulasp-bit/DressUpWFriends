using DressUpWFriends.Plugin.Network;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

/// <summary>Un relay falso en memoria: hace lo mismo que el real (códigos, parejas y reenvío), sin red.</summary>
internal sealed class FakeRelay
{
    private readonly Dictionary<string, FakeTransport> codes = [];
    public List<(string Kind, string Payload)> Seen { get; } = []; // todo lo que pasa por el relay

    public FakeTransport Connect() => new(this);

    internal sealed class FakeTransport(FakeRelay relay) : IRelayTransport
    {
        public FakeTransport? Partner;
        public bool Connected;
        public event Action? Paired;
        public event Action<string, string>? Message;
        public event Action<string>? PeerLeft;
        public event Action<Exception?>? Closed;

        public Task ConnectAsync() { Connected = true; return Task.CompletedTask; }
        public Task DisconnectAsync() { Connected = false; return Task.CompletedTask; }

        public Task<string> CreatePairCodeAsync()
        {
            var code = $"CODE{relay.codes.Count}";
            relay.codes[code] = this;
            return Task.FromResult(code);
        }

        public Task JoinPairAsync(string code)
        {
            if (!relay.codes.Remove(code, out var host)) throw new InvalidOperationException("That code does not exist or has expired.");
            Partner = host;
            host.Partner = this;
            host.Paired?.Invoke();
            Paired?.Invoke();
            return Task.CompletedTask;
        }

        public Task SendAsync(string kind, string payload)
        {
            relay.Seen.Add((kind, payload));
            Partner?.Message?.Invoke(kind, payload);
            return Task.CompletedTask;
        }

        public Task LeaveAsync()
        {
            var partner = Partner;
            Partner = null;
            if (partner is not null)
            {
                partner.Partner = null;
                partner.PeerLeft?.Invoke("left");
            }
            return Task.CompletedTask;
        }

        public void Drop() => Closed?.Invoke(null);
    }
}

public class PartnerSessionTests
{
    private static async Task<(PartnerSession Host, PartnerSession Guest, FakeRelay Relay)> Connected()
    {
        var relay = new FakeRelay();
        var host = new PartnerSession(relay.Connect());
        var guest = new PartnerSession(relay.Connect());
        await host.HostAsync();
        await guest.JoinAsync(host.Code!);
        return (host, guest, relay);
    }

    [Fact]
    public async Task Hosting_gives_a_code_and_waits()
    {
        var host = new PartnerSession(new FakeRelay().Connect());
        await host.HostAsync();
        Assert.Equal(SessionState.WaitingForPartner, host.State);
        Assert.NotNull(host.Code);
    }

    [Fact]
    public async Task Joining_connects_both_with_the_same_verification_code()
    {
        var (host, guest, _) = await Connected();
        Assert.Equal(SessionState.Connected, host.State);
        Assert.Equal(SessionState.Connected, guest.State);
        Assert.NotNull(host.VerificationCode);
        Assert.Equal(host.VerificationCode, guest.VerificationCode);
        Assert.Null(host.Code); // el código ya se usó
    }

    [Fact]
    public async Task Messages_arrive_decrypted_and_the_relay_only_sees_ciphertext()
    {
        var (host, guest, relay) = await Connected();
        await host.SendAsync("dress", new JObject { ["slot"] = "Body", ["note"] = "Secret Name" });

        Assert.True(guest.TryReceive(out var message));
        Assert.Equal("dress", message.Type);
        Assert.Equal("Body", message.Data["slot"]!.Value<string>());
        Assert.False(guest.TryReceive(out _));
        Assert.DoesNotContain(relay.Seen, m => m.Payload.Contains("Secret") || m.Payload.Contains("dress"));
        Assert.All(relay.Seen, m => Assert.Contains(m.Kind, new[] { "hello", "e2e" }));
    }

    [Fact]
    public async Task Leaving_tells_the_partner()
    {
        var (host, guest, _) = await Connected();
        await guest.LeaveAsync();
        Assert.Equal(SessionState.Offline, guest.State);
        Assert.Equal(SessionState.Offline, host.State);
        Assert.Equal("Your partner left the session.", host.Notice);
    }

    [Fact]
    public async Task A_tampered_message_ends_the_session()
    {
        var (host, guest, relay) = await Connected();
        await host.SendAsync("dress", new JObject());
        var tampered = relay.Seen[^1].Payload.ToCharArray();
        tampered[20] = tampered[20] == 'A' ? 'B' : 'A';
        await ((IRelayTransport)GetTransport(host)).SendAsync("e2e", new string(tampered));

        Assert.Equal(SessionState.Offline, guest.State);
        Assert.Contains("secure", guest.Notice);
    }

    [Fact]
    public async Task Sending_needs_a_connected_partner()
    {
        var session = new PartnerSession(new FakeRelay().Connect());
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendAsync("dress", new JObject()));
    }

    [Fact]
    public async Task Losing_the_relay_goes_offline()
    {
        var relay = new FakeRelay();
        var transport = relay.Connect();
        var session = new PartnerSession(transport);
        await session.HostAsync();
        transport.Drop();
        Assert.Equal(SessionState.Offline, session.State);
        Assert.NotNull(session.Notice);
    }

    [Fact]
    public async Task A_bad_code_reports_the_error()
    {
        var session = new PartnerSession(new FakeRelay().Connect());
        await session.JoinAsync("NOPE");
        Assert.Equal(SessionState.Offline, session.State);
        Assert.Contains("expired", session.Notice);
    }

    private static FakeRelay.FakeTransport GetTransport(PartnerSession session) => (FakeRelay.FakeTransport)session.Transport;
}
