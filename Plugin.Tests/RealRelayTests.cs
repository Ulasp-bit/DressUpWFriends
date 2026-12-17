using System.Security.Cryptography;
using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

/// <summary>
/// De punta a punta: dos sesiones del plugin contra el relay real (levantado en memoria, sin red).
/// Comprueba que el plugin y el servidor hablan el mismo protocolo.
/// </summary>
public sealed class RealRelayTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> relay = new();
    private readonly List<SignalRRelayTransport> transports = [];

    private readonly List<string> folders = [];

    private PartnerSession NewSession()
    {
        var server = relay.Server;
        var transport = new SignalRRelayTransport(server.BaseAddress, options =>
        {
            options.Transports = HttpTransportType.LongPolling; // el servidor de pruebas no tiene WebSockets
            options.HttpMessageHandlerFactory = _ => server.CreateHandler();
        }, server.CreateHandler());
        transports.Add(transport);
        return new PartnerSession(transport);
    }

    private static async Task Until(Func<bool> condition)
    {
        // La condición se evalúa una sola vez por vuelta (algunas, como TryReceive, consumen algo).
        for (var i = 0; i < 200; i++)
        {
            if (condition()) return;
            await Task.Delay(25);
        }
        Assert.Fail("Timed out waiting.");
    }

    [Fact]
    public async Task Two_plugins_pair_secure_and_talk_through_the_real_relay()
    {
        var host = NewSession();
        var guest = NewSession();

        await host.HostAsync();
        Assert.Equal(SessionState.WaitingForPartner, host.State);
        await guest.JoinAsync(host.Code!.ToLowerInvariant()); // se acepta en minúsculas

        await Until(() => host.State == SessionState.Connected && guest.State == SessionState.Connected);
        Assert.Equal(host.VerificationCode, guest.VerificationCode);

        await guest.SendAsync("dress", new JObject { ["slot"] = "Legs" });
        SessionMessage? received = null;
        await Until(() => host.TryReceive(out received!));
        Assert.Equal("Legs", received!.Data["slot"]!.Value<string>());

        await host.LeaveAsync();
        await Until(() => guest.State == SessionState.Offline);
        Assert.Equal("Your partner left the session.", guest.Notice);
    }

    private string NewFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "duwf-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        folders.Add(dir);
        return dir;
    }

    [Fact]
    public async Task A_mod_file_travels_encrypted_through_the_real_relay()
    {
        var host = NewSession();
        var guest = NewSession();
        await host.HostAsync();
        await guest.JoinAsync(host.Code!);
        await Until(() => host.State == SessionState.Connected && guest.State == SessionState.Connected);

        // Un mod de verdad en la "carpeta de Penumbra" del host (más de un pedazo cifrado).
        var modRoot = NewFolder();
        Directory.CreateDirectory(Path.Combine(modRoot, "Cute Top", "files"));
        var content = RandomNumberGenerator.GetBytes(200_000);
        await File.WriteAllBytesAsync(Path.Combine(modRoot, "Cute Top", "files", "top.mdl"), content);
        await File.WriteAllTextAsync(Path.Combine(modRoot, "Cute Top", "default_mod.json"),
            """{"Files":{"chara/equipment/e0001/model/c0201e0001_top.mdl":"files\\top.mdl"}}""");

        var hostStore = new FileStore(NewFolder());
        var guestStore = new FileStore(NewFolder());
        var pack = hostStore.BuildPack(modRoot, "Cute Top", "Cute Top", new Dictionary<string, IReadOnlyList<string>>());
        Assert.Single(pack.Files);

        var errors = new List<string>();
        using var hostFiles = new FileTransfers(host.Transport as IBlobTransport ?? throw new InvalidOperationException(), host.SendAsync, hostStore, (e, m) => errors.Add($"{m} {e}"));
        using var guestFiles = new FileTransfers(guest.Transport as IBlobTransport ?? throw new InvalidOperationException(), guest.SendAsync, guestStore, (e, m) => errors.Add($"{m} {e}"));

        // El paquete viaja como dato (validado), y el invitado pide lo que le falta.
        var received = ModPack.FromJson(pack.ToJson())!;
        guestFiles.Request(guestStore.Missing(received));

        await Until(() =>
        {
            foreach (var (session, files) in new[] { (host, hostFiles), (guest, guestFiles) })
                while (session.TryReceive(out var m))
                {
                    if (m.Type == "need") files.OnNeed(m.Data);
                    else if (m.Type == "file") files.OnFile(m.Data);
                }
            return guestStore.Redirections(received) is not null || errors.Count > 0;
        });

        Assert.True(errors.Count == 0, string.Join("\n", errors));
        var path = guestStore.Redirections(received)!["chara/equipment/e0001/model/c0201e0001_top.mdl"];
        Assert.Equal(content, await File.ReadAllBytesAsync(path));
        Assert.Equal(".mdl", Path.GetExtension(path));
    }

    [Fact]
    public async Task Files_that_were_not_asked_for_are_not_accepted()
    {
        var host = NewSession();
        var guest = NewSession();
        await host.HostAsync();
        await guest.JoinAsync(host.Code!);
        await Until(() => host.State == SessionState.Connected && guest.State == SessionState.Connected);

        var modRoot = NewFolder();
        Directory.CreateDirectory(Path.Combine(modRoot, "M"));
        await File.WriteAllBytesAsync(Path.Combine(modRoot, "M", "a.tex"), [1, 2, 3]);
        await File.WriteAllTextAsync(Path.Combine(modRoot, "M", "default_mod.json"), """{"Files":{"chara/a.tex":"a.tex"}}""");
        var hostStore = new FileStore(NewFolder());
        var guestStore = new FileStore(NewFolder());
        var pack = hostStore.BuildPack(modRoot, "M", "M", new Dictionary<string, IReadOnlyList<string>>());

        using var hostFiles = new FileTransfers((IBlobTransport)host.Transport, host.SendAsync, hostStore, (_, _) => { });
        using var guestFiles = new FileTransfers((IBlobTransport)guest.Transport, guest.SendAsync, guestStore, (_, _) => { });

        // El host lo manda sin que el invitado lo haya pedido.
        hostFiles.OnNeed(new JObject { ["files"] = new JArray(pack.Files.Values.First().Hash) });
        for (var i = 0; i < 40; i++)
        {
            while (guest.TryReceive(out var m)) if (m.Type == "file") guestFiles.OnFile(m.Data);
            await Task.Delay(25);
        }
        Assert.Null(guestStore.Redirections(pack));
        Assert.Equal(0, guestFiles.ReceivedBytes);
    }

    [Fact]
    public async Task A_wrong_code_shows_the_relay_message()
    {
        var guest = NewSession();
        await guest.JoinAsync("ZZZZZZ");
        Assert.Equal(SessionState.Offline, guest.State);
        Assert.Equal("That code does not exist or has expired.", guest.Notice);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var t in transports) await t.DisposeAsync();
        await relay.DisposeAsync();
        foreach (var dir in folders)
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }
}
