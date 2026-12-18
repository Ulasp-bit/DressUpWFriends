using DressUpWFriends.Plugin.Mods;

namespace DressUpWFriends.Plugin.Tests;

// Tu pareja te manda un mod que tú ya tienes (quizá con otro nombre de carpeta o con tallas extra que
// agregaste): si lo que se ve con las opciones elegidas es idéntico, se usa el tuyo y no se descarga nada.
public class LocalModMatchTests : IDisposable
{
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

    private static Dictionary<string, IReadOnlyList<string>> Size(string option) => new() { ["Size"] = [option] };

    // Un mod con un grupo "Size"; cada talla es un modelo distinto.
    private static void MakeMod(string root, string folder, params (string Option, byte[] Model)[] sizes)
    {
        var dir = Path.Combine(root, folder);
        Directory.CreateDirectory(Path.Combine(dir, "files"));
        File.WriteAllText(Path.Combine(dir, "meta.json"), """{"FileVersion":3,"Name":"Kitty Vibe Outfit"}""");
        var options = string.Join(",", sizes.Select(s =>
            $$$"""{"Name":"{{{s.Option}}}","Files":{"chara/equipment/e0001/model/c0201e0001_top.mdl":"files\\{{{s.Option.ToLowerInvariant()}}}.mdl"}}"""));
        File.WriteAllText(Path.Combine(dir, "group_001_size.json"), $$"""{"Name":"Size","Type":"Single","Options":[{{options}}]}""");
        foreach (var (option, model) in sizes)
            File.WriteAllBytes(Path.Combine(dir, "files", option.ToLowerInvariant() + ".mdl"), model);
    }

    // Lo que hace el receptor: recibe la lista del mod y solo sus archivos de configuración (.json).
    private static (FileStore Receiver, ModBundle Bundle) ReceiveSettings(string partnerRoot, string folder, string cache)
    {
        var sender = new FileStore(Path.Combine(cache, "sender"));
        var (bundle, _) = sender.BuildBundle(partnerRoot, folder, "Kitty Vibe Outfit");
        var receiver = new FileStore(Path.Combine(cache, "receiver"));
        var settings = receiver.MissingSettings(bundle);
        Assert.All(settings, s => Assert.Equal(".json", s.Extension));
        foreach (var (hash, _, extension) in settings)
        {
            var part = receiver.NewPartFile();
            File.Copy(sender.PathOf(hash)!, part);
            receiver.Commit(part, hash, extension);
        }
        return (receiver, bundle);
    }

    [Fact]
    public void Your_copy_with_extra_sizes_is_used_when_the_chosen_size_is_identical()
    {
        var partnerRoot = NewFolder();
        MakeMod(partnerRoot, "Kitty Vibe Outfit", ("Small", [1, 1]), ("Big", [2, 2]));
        var myRoot = NewFolder();
        MakeMod(myRoot, "Kitty Vibe Outfit ♥", ("Small", [1, 1]), ("Big", [2, 2]), ("Huge", [3, 3]));
        var (receiver, bundle) = ReceiveSettings(partnerRoot, "Kitty Vibe Outfit", NewFolder());

        Assert.Equal("Kitty Vibe Outfit ♥", receiver.FindSameLocal(myRoot, bundle, Size("Big"), ["Kitty Vibe Outfit ♥"]));
    }

    [Fact]
    public void A_different_version_of_the_chosen_size_is_downloaded()
    {
        var partnerRoot = NewFolder();
        MakeMod(partnerRoot, "Kitty Vibe Outfit", ("Small", [1, 1]), ("Big", [2, 2]));
        var myRoot = NewFolder();
        MakeMod(myRoot, "Kitty Vibe Outfit", ("Small", [1, 1]), ("Big", [9, 9]));
        var (receiver, bundle) = ReceiveSettings(partnerRoot, "Kitty Vibe Outfit", NewFolder());

        Assert.Null(receiver.FindSameLocal(myRoot, bundle, Size("Big"), ["Kitty Vibe Outfit"]));
        // La talla que sí es igual se puede usar de la tuya.
        Assert.Equal("Kitty Vibe Outfit", receiver.FindSameLocal(myRoot, bundle, Size("Small"), ["Kitty Vibe Outfit"]));
    }

    [Fact]
    public void A_size_you_dont_have_is_downloaded()
    {
        var partnerRoot = NewFolder();
        MakeMod(partnerRoot, "Kitty Vibe Outfit", ("Small", [1, 1]), ("Huge", [3, 3]));
        var myRoot = NewFolder();
        MakeMod(myRoot, "Kitty Vibe Outfit", ("Small", [1, 1]));
        var (receiver, bundle) = ReceiveSettings(partnerRoot, "Kitty Vibe Outfit", NewFolder());

        Assert.Null(receiver.FindSameLocal(myRoot, bundle, Size("Huge"), ["Kitty Vibe Outfit"]));
    }

    [Fact]
    public void Without_the_partners_settings_nothing_is_reused()
    {
        var partnerRoot = NewFolder();
        MakeMod(partnerRoot, "Kitty Vibe Outfit", ("Small", [1, 1]));
        var myRoot = NewFolder();
        MakeMod(myRoot, "Kitty Vibe Outfit", ("Small", [1, 1]));
        var sender = new FileStore(NewFolder());
        var (bundle, _) = sender.BuildBundle(partnerRoot, "Kitty Vibe Outfit", "Kitty Vibe Outfit");

        Assert.Null(new FileStore(NewFolder()).FindSameLocal(myRoot, bundle, Size("Small"), ["Kitty Vibe Outfit"]));
    }
}
