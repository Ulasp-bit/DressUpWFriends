using System.Security.Cryptography;
using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

/// <summary>
/// Contra el relay de verdad, por internet. Solo corre si se define la variable de entorno
/// DUWF_LIVE_RELAY=1 (así las pruebas normales nunca se conectan a un servidor real).
/// </summary>
public class LiveRelayTests
{
    [Fact]
    public async Task Two_plugins_pair_through_the_live_relay()
    {
        if (Environment.GetEnvironmentVariable("DUWF_LIVE_RELAY") != "1") return;

        var relay = new Uri(Configuration.DefaultRelay);
        await using var hostTransport = new SignalRRelayTransport(relay);
        await using var guestTransport = new SignalRRelayTransport(relay);
        var host = new PartnerSession(hostTransport);
        var guest = new PartnerSession(guestTransport);

        await host.HostAsync();
        Assert.Equal(SessionState.WaitingForPartner, host.State);
        await guest.JoinAsync(host.Code!);
        for (var i = 0; i < 200 && !(host.State == SessionState.Connected && guest.State == SessionState.Connected); i++) await Task.Delay(25);
        Assert.Equal(SessionState.Connected, guest.State);
        Assert.Equal(host.VerificationCode, guest.VerificationCode);

        await host.SendAsync("ping", new JObject { ["n"] = 1 });
        SessionMessage? got = null;
        for (var i = 0; i < 200 && got is null; i++)
        {
            if (guest.TryReceive(out var m)) got = m;
            else await Task.Delay(25);
        }
        Assert.Equal("ping", got?.Type);

        // Un archivo de 1 MB cifrado, por el relay real (pasa por Caddy).
        var root = Path.Combine(Path.GetTempPath(), "duwf-live-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "mods", "M"));
            var content = RandomNumberGenerator.GetBytes(1024 * 1024);
            await File.WriteAllBytesAsync(Path.Combine(root, "mods", "M", "a.tex"), content);
            await File.WriteAllTextAsync(Path.Combine(root, "mods", "M", "default_mod.json"), """{"Files":{"chara/a.tex":"a.tex"}}""");
            var hostStore = new FileStore(Path.Combine(root, "host"));
            var guestStore = new FileStore(Path.Combine(root, "guest"));
            var pack = hostStore.BuildPack(Path.Combine(root, "mods"), "M", "M", new Dictionary<string, IReadOnlyList<string>>());
            var errors = new List<string>();
            using var hostFiles = new FileTransfers(hostTransport, host.SendAsync, hostStore, (e, m) => errors.Add($"{m} {e}"));
            using var guestFiles = new FileTransfers(guestTransport, guest.SendAsync, guestStore, (e, m) => errors.Add($"{m} {e}"));
            guestFiles.Request(guestStore.Missing(pack));
            for (var i = 0; i < 600 && guestStore.Redirections(pack) is null && errors.Count == 0; i++)
            {
                foreach (var (s, f) in new[] { (host, hostFiles), (guest, guestFiles) })
                    while (s.TryReceive(out var m))
                    {
                        if (m.Type == "need") f.OnNeed(m.Data);
                        else if (m.Type == "file") f.OnFile(m.Data);
                    }
                await Task.Delay(50);
            }
            Assert.Empty(errors);
            Assert.Equal(content, await File.ReadAllBytesAsync(guestStore.Redirections(pack)!["chara/a.tex"]));
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }

        await host.LeaveAsync();
        await host.Transport.DisconnectAsync();
        await guest.Transport.DisconnectAsync();
    }
}
