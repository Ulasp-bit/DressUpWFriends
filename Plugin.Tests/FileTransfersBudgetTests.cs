using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

// El límite de descarga por sesión cuenta lo que de verdad llega o está por llegar: un archivo que falla
// y se vuelve a pedir no lo gasta dos veces. Y nunca se descarga si el disco quedaría casi lleno.
public class FileTransfersBudgetTests : IDisposable
{
    private const string Hash = "ABABABABABABABABABABABABABABABABABABABABABABABABABABABABABABABAB";
    private const string Other = "CDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCDCD";
    private const long GB = 1024L * 1024 * 1024;
    private readonly string cache = Path.Combine(Path.GetTempPath(), "duwf-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(cache, true); } catch (IOException) { }
    }

    // Un relay donde toda descarga se corta.
    private sealed class BrokenDownloads : IBlobTransport
    {
        public event Action<string, string, long>? BlobOffered;
        public event Action<string, string>? BlobAccepted { add { } remove { } }
        public void Offer(string id, long size) => BlobOffered?.Invoke(id, "x", size);
        public Task<string> OfferBlobAsync(string hash, long size) => Task.FromResult("id");
        public Task<string> AcceptBlobAsync(string transferId) => Task.FromResult("token");
        public Task DeclineBlobAsync(string transferId) => Task.CompletedTask;
        public Task UploadAsync(string transferId, string token, long size, Func<Stream, Task> write, CancellationToken ct) => Task.CompletedTask;
        public Task DownloadAsync(string transferId, string token, Func<Stream, Task> read, CancellationToken ct) =>
            throw new IOException("An existing connection was forcibly closed by the remote host.");
    }

    private FileTransfers Make(IBlobTransport relay, long limit, long freeDisk = long.MaxValue) =>
        new(relay, (_, _) => Task.CompletedTask, new FileStore(cache), (_, _) => { }, maxSessionBytes: () => limit, freeBytes: () => freeDisk);

    [Fact]
    public void A_failed_download_does_not_use_up_the_session_limit()
    {
        var relay = new BrokenDownloads();
        using var transfers = Make(relay, 2 * GB);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.True(transfers.Request([(Hash, GB * 3 / 2, ".tex")]));
            Assert.Equal(DownloadBlock.None, transfers.Blocked);
            // Tu pareja lo ofrece y la descarga se corta: se puede volver a pedir.
            var id = $"t{attempt}";
            relay.Offer(id, BlobCrypto.CipherSize(GB * 3 / 2));
            transfers.OnFile(new JObject { ["id"] = id, ["h"] = Hash, ["k"] = Convert.ToBase64String(new byte[BlobCrypto.KeySize]) });
        }
    }

    [Fact]
    public void Files_over_the_chosen_limit_are_not_downloaded()
    {
        using var transfers = Make(new BrokenDownloads(), 2 * GB);
        Assert.True(transfers.Request([(Hash, GB * 3 / 2, ".tex")]));
        Assert.False(transfers.Request([(Other, GB, ".tex")]));
        Assert.Equal(DownloadBlock.SessionLimit, transfers.Blocked);
    }

    [Fact]
    public void A_bigger_limit_lets_more_through()
    {
        using var transfers = Make(new BrokenDownloads(), 10 * GB);
        Assert.True(transfers.Request([(Hash, GB * 3 / 2, ".tex"), (Other, GB, ".tex")]));
    }

    [Fact]
    public void Nothing_is_downloaded_if_the_disk_would_be_left_almost_full()
    {
        // 6 GB libres: bajar 1 GB (más su copia en Penumbra) dejaría menos de 5 GB.
        using var transfers = Make(new BrokenDownloads(), 50 * GB, freeDisk: 6 * GB);
        Assert.False(transfers.Request([(Hash, GB, ".tex")]));
        Assert.Equal(DownloadBlock.DiskSpace, transfers.Blocked);
        Assert.True(transfers.Request([(Other, 100L * 1024 * 1024, ".tex")])); // uno pequeño sí cabe
    }
}
