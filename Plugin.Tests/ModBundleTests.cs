using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class ModBundleTests : IDisposable
{
    private const string HashA = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private readonly List<string> folders = [];

    private string NewFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "duwf-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        folders.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var f in folders)
            try { Directory.Delete(f, true); } catch (IOException) { }
    }

    private static JObject Bundle(params (string Path, string Hash)[] files) => new ModBundle("Cute Top", "Cute Top",
        files.ToDictionary(f => f.Path, f => new FileRef(f.Hash, 10))).ToJson();

    [Theory]
    [InlineData("meta.json", true)]
    [InlineData("files/chara/top.mdl", true)]
    [InlineData("Options/Big ♥/top.tex", true)]
    [InlineData("../evil.tex", false)]
    [InlineData("files/../../evil.tex", false)]
    [InlineData("C:/Windows/evil.tex", false)]
    [InlineData("/abs.tex", false)]
    [InlineData("files\\top.tex", false)]
    [InlineData("tool.exe", false)]
    [InlineData("script.js", false)]
    [InlineData("old.json.bak", false)]
    [InlineData("CON.tex", false)]
    [InlineData("trailing /top.tex", false)]
    [InlineData("dot./top.tex", false)]
    public void Only_safe_mod_files_are_accepted(string path, bool ok) => Assert.Equal(ok, ModBundle.IsSafeFile(path));

    [Theory]
    [InlineData("Cute Top", true)]
    [InlineData("[sily] ★ Sugar Cookie!", true)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("", false)]
    [InlineData("NUL", false)]
    public void Only_safe_folder_names_are_accepted(string dir, bool ok) => Assert.Equal(ok, ModBundle.IsSafeDirectory(dir));

    [Fact]
    public void A_list_survives_the_trip()
    {
        var back = ModBundle.FromJson(Bundle(("meta.json", HashA), ("files/top.mdl", HashA)))!;
        Assert.Equal(2, back.Files.Count);
        Assert.Equal(10, back.TotalBytes); // mismo contenido: cuenta una vez
    }

    [Fact]
    public void A_list_with_a_bad_path_is_rejected()
    {
        var json = Bundle(("meta.json", HashA));
        ((JObject)json["files"]!)["../../x.tex"] = new JArray(HashA, 1);
        Assert.Null(ModBundle.FromJson(json));
    }

    [Fact]
    public void Paths_that_clash_on_windows_are_rejected()
    {
        var json = Bundle(("meta.json", HashA));
        ((JObject)json["files"]!)["META.json"] = new JArray(HashA, 1);
        Assert.Null(ModBundle.FromJson(json));
    }

    [Fact]
    public void A_mod_order_carries_the_list_reference()
    {
        var op = new ModOp(Dressing.EquipSlot.Body, "Cute Top", "Cute Top", 42, 1, 2, null, false, new BundleRef(HashA, 500));
        var back = (ModOp)PartnerOpCodec.Decode(PartnerOpCodec.Encode(op))!;
        Assert.Equal(new BundleRef(HashA, 500), back.Bundle);

        var json = PartnerOpCodec.Encode(op);
        json["bundle"]!["size"] = BundleRef.MaxSize + 1;
        Assert.Null(PartnerOpCodec.Decode(json));
    }

    private (string Root, string ModDir) MakeMod()
    {
        var root = NewFolder();
        var mod = Path.Combine(root, "Cute Top");
        Directory.CreateDirectory(Path.Combine(mod, "files"));
        File.WriteAllText(Path.Combine(mod, "meta.json"), """{"FileVersion":4,"Name":"Cute Top"}""");
        File.WriteAllBytes(Path.Combine(mod, "files", "top.mdl"), [1, 2, 3, 4]);
        File.WriteAllText(Path.Combine(mod, "default_mod.json.bak"), "{}");
        File.WriteAllBytes(Path.Combine(mod, "helper.exe"), [0x4D, 0x5A]);
        return (root, "Cute Top");
    }

    [Fact]
    public void Building_a_list_skips_backups_and_programs()
    {
        var (root, dir) = MakeMod();
        var store = new FileStore(NewFolder());
        var (bundle, reference) = store.BuildBundle(root, dir, "Cute Top");
        Assert.Equal(["files/top.mdl", "meta.json"], bundle.Files.Keys.Order());
        // La lista misma queda lista para mandarse, y al leerla se valida igual.
        Assert.Equal(bundle.Files.Count, store.ReadBundle(reference)!.Files.Count);
    }

    /// <summary>Lo que hace tu pareja: recibe los archivos (aquí, copiándolos a su caché) e instala.</summary>
    private static (FileStore Store, ModBundle Bundle) Receive(FileStore sender, ModBundle bundle, string cache)
    {
        var receiver = new FileStore(cache);
        foreach (var (hash, _, extension) in receiver.Missing(bundle))
        {
            var part = receiver.NewPartFile();
            File.Copy(sender.PathOf(hash)!, part);
            receiver.Commit(part, hash, extension);
        }
        Assert.Empty(receiver.Missing(bundle));
        return (receiver, bundle);
    }

    [Fact]
    public void Installing_creates_the_mod_folder_and_finds_it_again()
    {
        var (root, dir) = MakeMod();
        var sender = new FileStore(NewFolder());
        var (bundle, _) = sender.BuildBundle(root, dir, "Cute Top");
        var (receiver, _) = Receive(sender, bundle, NewFolder());

        var partnerRoot = NewFolder();
        Assert.Null(receiver.FindInstalled(partnerRoot, bundle));
        Assert.Equal(("Cute Top", true), receiver.Install(partnerRoot, bundle));
        Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(Path.Combine(partnerRoot, "Cute Top", "files", "top.mdl")));
        Assert.False(File.Exists(Path.Combine(partnerRoot, "Cute Top", "helper.exe")));
        Assert.False(Directory.Exists(Path.Combine(partnerRoot, "Cute Top.part")));

        // La segunda vez ya está: no se crea otra copia (y no es "nueva", así que nunca se borraría).
        Assert.Equal("Cute Top", receiver.FindInstalled(partnerRoot, bundle));
        Assert.Equal(("Cute Top", false), receiver.Install(partnerRoot, bundle));
    }

    [Fact]
    public void Installing_through_a_named_download_folder_leaves_nothing_behind()
    {
        var (root, dir) = MakeMod();
        var sender = new FileStore(NewFolder());
        var (bundle, reference) = sender.BuildBundle(root, dir, "Cute Top");
        var (receiver, _) = Receive(sender, bundle, NewFolder());
        var partnerRoot = NewFolder();
        var temp = FileStore.DownloadFolderName(reference);

        // Una copia cortada de antes (juego cerrado a medias) no estorba.
        Directory.CreateDirectory(Path.Combine(partnerRoot, temp, "old"));
        Assert.True(ModBundle.IsSafeDirectory(temp));
        Assert.Equal(("Cute Top", true), receiver.Install(partnerRoot, bundle, temp));
        Assert.True(File.Exists(Path.Combine(partnerRoot, "Cute Top", "files", "top.mdl")));
        Assert.False(Directory.Exists(Path.Combine(partnerRoot, temp)));
        Assert.False(Directory.Exists(Path.Combine(partnerRoot, "Cute Top", "old")));
    }

    [Fact]
    public void A_different_mod_with_the_same_folder_is_never_overwritten()
    {
        var (root, dir) = MakeMod();
        var sender = new FileStore(NewFolder());
        var (bundle, _) = sender.BuildBundle(root, dir, "Cute Top");
        var (receiver, _) = Receive(sender, bundle, NewFolder());

        var partnerRoot = NewFolder();
        Directory.CreateDirectory(Path.Combine(partnerRoot, "Cute Top"));
        File.WriteAllText(Path.Combine(partnerRoot, "Cute Top", "meta.json"), "mine");

        Assert.Equal(("Cute Top (from partner)", true), receiver.Install(partnerRoot, bundle));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(partnerRoot, "Cute Top", "meta.json")));
    }
}
