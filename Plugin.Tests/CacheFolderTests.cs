using DressUpWFriends.Plugin.Mods;

namespace DressUpWFriends.Plugin.Tests;

// La carpeta de los archivos descargados la elige el jugador (el plugin no crea carpetas por su cuenta),
// y el plugin solo borra ahí sus propios archivos.
public class CacheFolderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "duwf-test-" + Guid.NewGuid().ToString("N"));

    public CacheFolderTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch (IOException) { }
    }

    [Fact]
    public void A_folder_that_exists_is_accepted()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "DressUp cache")).FullName;
        Assert.Null(CacheFolder.Validate(folder, penumbraRoot: Path.Combine(root, "Penumbra")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative\\folder")]
    public void Empty_or_relative_paths_are_rejected(string path) => Assert.NotNull(CacheFolder.Validate(path, null));

    [Fact]
    public void A_folder_that_doesnt_exist_is_not_created()
    {
        var missing = Path.Combine(root, "missing");
        Assert.NotNull(CacheFolder.Validate(missing, null));
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void A_folder_inside_penumbra_is_rejected()
    {
        var penumbra = Directory.CreateDirectory(Path.Combine(root, "Penumbra")).FullName;
        var inside = Directory.CreateDirectory(Path.Combine(penumbra, "cache")).FullName;
        Assert.NotNull(CacheFolder.Validate(inside, penumbra));
        Assert.NotNull(CacheFolder.Validate(penumbra, penumbra));
        // Un nombre que solo empieza igual no está dentro.
        var beside = Directory.CreateDirectory(Path.Combine(root, "Penumbra cache")).FullName;
        Assert.Null(CacheFolder.Validate(beside, penumbra));
    }

    [Fact]
    public void A_whole_drive_is_rejected() =>
        Assert.NotNull(CacheFolder.Validate(Path.GetPathRoot(root)!, null));

    [Theory]
    [InlineData("3FA9C1D2E3F4A5B6C7D8E9F0A1B2C3D4E5F6A7B8C9D0E1F2A3B4C5D6E7F8A9B0.tex", true)]
    [InlineData("3FA9C1D2E3F4A5B6C7D8E9F0A1B2C3D4E5F6A7B8C9D0E1F2A3B4C5D6E7F8A9B0.json", true)]
    [InlineData("0123456789abcdef0123456789abcdef.part", true)]
    [InlineData("my notes.txt", false)]
    [InlineData("photo.png", false)]
    [InlineData("3FA9.tex", false)]
    [InlineData("desktop.ini", false)]
    public void Only_the_plugins_own_files_count_as_ours(string name, bool ours) => Assert.Equal(ours, CacheFolder.IsOurs(name));

    [Fact]
    public void Clearing_leaves_everything_else_alone()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "cache")).FullName;
        var ours = Path.Combine(folder, new string('A', 64) + ".tex");
        var theirs = Path.Combine(folder, "my notes.txt");
        File.WriteAllBytes(ours, [1, 2, 3]);
        File.WriteAllText(theirs, "keep me");

        var store = new FileStore(folder);
        Assert.Equal(3, store.CacheBytes());
        store.Trim(0);

        Assert.False(File.Exists(ours));
        Assert.True(File.Exists(theirs));
        Assert.False(store.Has(new string('A', 64)));
    }

    [Fact]
    public void Old_files_that_arent_ours_survive_the_startup_cleanup()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "cache")).FullName;
        var theirs = Path.Combine(folder, "old notes.txt");
        File.WriteAllText(theirs, "keep me");
        File.SetLastWriteTimeUtc(theirs, DateTime.UtcNow.AddYears(-2));

        _ = new FileStore(folder);
        Assert.True(File.Exists(theirs));
    }

    [Fact]
    public void Trimming_removes_the_oldest_first()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "cache")).FullName;
        var old = Path.Combine(folder, new string('A', 64) + ".tex");
        var recent = Path.Combine(folder, new string('B', 64) + ".tex");
        File.WriteAllBytes(old, new byte[10]);
        File.WriteAllBytes(recent, new byte[10]);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        new FileStore(folder).Trim(15);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
    }
}
