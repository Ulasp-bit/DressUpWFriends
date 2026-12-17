using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Tests;

// La caché se limpia por fecha (lo que no se usa en 30 días). Marcar un archivo como "usado" escribe en
// el disco: tiene que pasar una vez por sesión, no cada vez que se revisa un paquete (desgasta los SSD).
public class FileStoreTouchTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "duwf-touch-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    private (FileStore Store, string Hash, string Path) Cached(byte[] content)
    {
        var dir = System.IO.Path.Combine(root, "cache");
        Directory.CreateDirectory(dir);
        var hash = BlobCrypto.Sha256Hex(new MemoryStream(content));
        var path = System.IO.Path.Combine(dir, hash + ".tex");
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        var store = new FileStore(dir);
        return (store, hash, path);
    }

    private static ModPack Pack(params (string GamePath, string Hash)[] files) => new("M", "M",
        files.ToDictionary(f => f.GamePath, f => new FileRef(f.Hash, 1)), new Dictionary<string, string>());

    [Fact]
    public void A_cached_file_is_marked_as_used_only_once_per_session()
    {
        var (store, hash, path) = Cached([1, 2, 3]);
        var pack = Pack(("chara/a.tex", hash));

        File.SetLastWriteTimeUtc(path, Old);
        Assert.NotNull(store.Redirections(pack));
        Assert.NotEqual(Old, File.GetLastWriteTimeUtc(path));

        File.SetLastWriteTimeUtc(path, Old);
        for (var i = 0; i < 5; i++) Assert.NotNull(store.Redirections(pack));
        Assert.Equal(Old, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void A_cache_over_its_size_limit_drops_the_oldest_files_first()
    {
        var dir = System.IO.Path.Combine(root, "big");
        Directory.CreateDirectory(dir);
        var paths = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var content = new byte[100];
            content[0] = (byte)i;
            var path = System.IO.Path.Combine(dir, BlobCrypto.Sha256Hex(new MemoryStream(content)) + ".tex");
            File.WriteAllBytes(path, content);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-4 + i)); // el 0 es el más viejo
            paths.Add(path);
        }

        _ = new FileStore(dir, maxCacheBytes: 250);

        Assert.False(File.Exists(paths[0]));
        Assert.False(File.Exists(paths[1]));
        Assert.True(File.Exists(paths[2]));
        Assert.True(File.Exists(paths[3]));
    }

    [Fact]
    public void An_incomplete_pack_does_not_touch_the_files_it_has()
    {
        var (store, hash, path) = Cached([4, 5, 6]);
        File.SetLastWriteTimeUtc(path, Old);
        var pack = Pack(("chara/a.tex", hash), ("chara/b.tex", new string('B', 64)));

        Assert.Null(store.Redirections(pack));
        Assert.Equal(Old, File.GetLastWriteTimeUtc(path));
    }
}
