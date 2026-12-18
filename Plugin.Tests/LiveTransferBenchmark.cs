using System.Diagnostics;
using System.Security.Cryptography;
using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;
using Xunit.Abstractions;

namespace DressUpWFriends.Plugin.Tests;

// Mide cuánto tarda un "mod típico" por el relay real. Solo corre con DUWF_LIVE_BENCH=1
// (usa la red y el servidor de verdad). DUWF_BENCH_PARALLEL elige cuántos archivos van a la vez.
public class LiveTransferBenchmark(ITestOutputHelper output)
{
    [Fact]
    public async Task Typical_mod_through_the_live_relay()
    {
        if (Environment.GetEnvironmentVariable("DUWF_LIVE_BENCH") != "1") return;
        var parallel = int.TryParse(Environment.GetEnvironmentVariable("DUWF_BENCH_PARALLEL"), out var p) ? p : FileTransfers.DefaultParallelUploads;

        var relay = new Uri(Configuration.DefaultRelay);
        await using var hostTransport = new SignalRRelayTransport(relay);
        await using var guestTransport = new SignalRRelayTransport(relay);
        var host = new PartnerSession(hostTransport);
        var guest = new PartnerSession(guestTransport);
        await host.HostAsync();
        await guest.JoinAsync(host.Code!);
        for (var i = 0; i < 200 && !(host.State == SessionState.Connected && guest.State == SessionState.Connected); i++) await Task.Delay(25);
        Assert.Equal(SessionState.Connected, guest.State);

        // Mod típico: 120 archivos chicos (mtrl/mdl, 20-120 KB) y 8 texturas grandes (1-3 MB).
        var root = Path.Combine(Path.GetTempPath(), "duwf-bench-" + Guid.NewGuid().ToString("N"));
        try
        {
            var modDir = Path.Combine(root, "mods", "M");
            Directory.CreateDirectory(modDir);
            var map = new List<string>();
            long total = 0;
            // DUWF_BENCH_FILES y DUWF_BENCH_MB: archivos grandes, como las texturas de un mod de ropa.
            var count = int.TryParse(Environment.GetEnvironmentVariable("DUWF_BENCH_FILES"), out var c) ? c : 128;
            var bigMb = int.TryParse(Environment.GetEnvironmentVariable("DUWF_BENCH_MB"), out var b) ? b : 0;
            for (var i = 0; i < count; i++)
            {
                var size = bigMb > 0 ? RandomNumberGenerator.GetInt32(bigMb / 2 * 1024, bigMb * 1024) * 1024
                    : i < 120 ? RandomNumberGenerator.GetInt32(20, 120) * 1024 : RandomNumberGenerator.GetInt32(1024, 3072) * 1024;
                total += size;
                await File.WriteAllBytesAsync(Path.Combine(modDir, $"f{i}.tex"), RandomNumberGenerator.GetBytes(size));
                map.Add($"\"chara/f{i}.tex\":\"f{i}.tex\"");
            }
            await File.WriteAllTextAsync(Path.Combine(modDir, "default_mod.json"), "{\"Files\":{" + string.Join(",", map) + "}}");

            var hostStore = new FileStore(Path.Combine(root, "host"));
            var guestStore = new FileStore(Path.Combine(root, "guest"));
            var pack = hostStore.BuildPack(Path.Combine(root, "mods"), "M", "M", new Dictionary<string, IReadOnlyList<string>>());
            var errors = new List<string>();
            using var hostFiles = new FileTransfers(hostTransport, host.SendAsync, hostStore, (e, m) => errors.Add($"{m} {e.Message}"), parallel);
            using var guestFiles = new FileTransfers(guestTransport, guest.SendAsync, guestStore, (e, m) => errors.Add($"{m} {e.Message}"), parallel);

            var watch = Stopwatch.StartNew();
            guestFiles.Request(guestStore.Missing(pack));
            while (guestStore.Redirections(pack) is null && errors.Count == 0 && watch.Elapsed < TimeSpan.FromMinutes(15))
            {
                foreach (var (s, f) in new[] { (host, hostFiles), (guest, guestFiles) })
                    while (s.TryReceive(out var m))
                    {
                        if (m.Type == "need") f.OnNeed(m.Data);
                        else if (m.Type == "file") f.OnFile(m.Data);
                    }
                await Task.Delay(10);
            }
            watch.Stop();
            Assert.Empty(errors);
            Assert.NotNull(guestStore.Redirections(pack));
            var mb = total / (1024.0 * 1024);
            output.WriteLine($"parallel={parallel}: {pack.Files.Count} files, {mb:0.0} MB in {watch.Elapsed.TotalSeconds:0.0} s ({mb / watch.Elapsed.TotalSeconds:0.00} MB/s)");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
            await host.LeaveAsync();
            await host.Transport.DisconnectAsync();
            await guest.Transport.DisconnectAsync();
        }
    }
}
