using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

// El límite de descarga por sesión cuenta lo que de verdad llega o está por llegar: un archivo que falla
// y se vuelve a pedir no lo gasta dos veces.
public class FileTransfersBudgetTests : IDisposable
{
    private const string Hash = "ABABABABABABABABABABABABABABABABABABABABABABABABABABABABABABABAB";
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

    [Fact]
    public void A_failed_download_does_not_use_up_the_session_limit()
    {
        var relay = new BrokenDownloads();
        var size = FileTransfers.MaxSessionBytes * 3 / 4;
        using var transfers = new FileTransfers(relay, (_, _) => Task.CompletedTask, new FileStore(cache), (_, _) => { });

        for (var attempt = 0; attempt < 3; attempt++)
        {
            transfers.Request([(Hash, size, ".tex")]);
            Assert.False(transfers.LimitReached);
            // Tu pareja lo ofrece y la descarga se corta: se puede volver a pedir.
            var id = $"t{attempt}";
            relay.Offer(id, BlobCrypto.CipherSize(size));
            transfers.OnFile(new JObject { ["id"] = id, ["h"] = Hash, ["k"] = Convert.ToBase64String(new byte[BlobCrypto.KeySize]) });
        }
    }

    [Fact]
    public void Files_that_dont_fit_still_reach_the_limit()
    {
        using var transfers = new FileTransfers(new BrokenDownloads(), (_, _) => Task.CompletedTask, new FileStore(cache), (_, _) => { });
        transfers.Request([(Hash, FileTransfers.MaxSessionBytes * 3 / 4, ".tex")]);
        transfers.Request([(Hash.Replace('A', 'C'), FileTransfers.MaxSessionBytes * 3 / 4, ".tex")]);
        Assert.True(transfers.LimitReached);
    }
}
