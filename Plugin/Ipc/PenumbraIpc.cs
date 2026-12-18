using DressUpWFriends.Plugin.Mods;
using System.Reflection;
using Dalamud.Plugin;
using Newtonsoft.Json.Linq;
using DressUpWFriends.Plugin.Dressing;
using Penumbra.Api.Enums;
using Penumbra.Api.IpcSubscribers;

namespace DressUpWFriends.Plugin.Ipc;

// Acceso a Penumbra mediante su librería oficial (Penumbra.Api).
public sealed class PenumbraIpc(IDalamudPluginInterface pi)
{
    public const string Name = "Penumbra";

    // Llave de nuestros ajustes temporales: así solo nosotros (o quien tenga la llave) podemos
    // cambiarlos o quitarlos, y al quitar "todos los nuestros" no tocamos los de otros plugins.
    private const int Key = 0x44555746; // "DUWF"

    private const string Source = "DressUpWFriends";

    // Prioridad alta para que el mod elegido gane si choca con otro que ya tengas activo.
    private const int Priority = 1_000_000;

    private const int ItemType = (int)ChangedItemType.Item;
    private const int UnknownType = (int)ChangedItemType.Unknown;

    private readonly ApiVersion apiVersion = new(pi);
    private readonly GetModList getModList = new(pi);
    private readonly GetChangedItemAdapterList getChangedItems = new(pi);
    private readonly GetCollectionForObject getCollectionForObject = new(pi);
    private readonly GetCurrentModSettings getCurrentModSettings = new(pi);
    private readonly GetAllModSettings getAllModSettings = new(pi);
    private readonly GetAvailableModSettings getAvailableModSettings = new(pi);
    private readonly SetTemporaryModSettingsPlayer setTemporaryModSettings = new(pi);
    private readonly RemoveAllTemporaryModSettings removeAllTemporaryModSettings = new(pi);
    private readonly RemoveTemporaryModSettingsPlayer removeTemporaryModSettings = new(pi);
    private readonly RedrawObject redrawObject = new(pi);
    private readonly GetModDirectory getModDirectory = new(pi);
    private readonly AddTemporaryMod addTemporaryMod = new(pi);
    private readonly AddMod addMod = new(pi);
    private readonly SetModPath setModPath = new(pi);
    private readonly DeleteMod deleteMod = new(pi);
    private readonly RemoveTemporaryMod removeTemporaryMod = new(pi);

    // Carpeta donde Penumbra guarda los mods.
    public string ModRoot() => getModDirectory.Invoke();

    // Le dice a Penumbra que hay un mod nuevo en esa carpeta (dentro de su carpeta de mods).
    public PenumbraApiEc AddInstalledMod(string modDirectory) => addMod.Invoke(modDirectory);

    // Borra un mod de Penumbra (su carpeta incluida). Solo para los que instaló el plugin.
    public PenumbraApiEc DeleteInstalledMod(string modDirectory) => deleteMod.Invoke(modDirectory, string.Empty);

    // Lo pone en una carpeta de la lista de mods de Penumbra (solo para ordenar).
    public PenumbraApiEc SortInto(string modDirectory, string sortPath) => setModPath.Invoke(modDirectory, sortPath);


    // La colección asignada solo a ese personaje, o null. La compartida (Default, etc.) no sirve para
    // montarle algo a otro jugador: lo verían todos los que la usan. Y si otro plugin (Mare) le puso una
    // colección temporal, Penumbra no la devuelve aquí: ahí el que lo muestra es ese plugin.
    public Guid? OwnCollectionOf(int objectIndex)
    {
        var (valid, individual, collection) = getCollectionForObject.Invoke(objectIndex);
        return valid && individual ? collection.Id : null;
    }

    // La colección que usa el personaje (en tu pantalla), o null.
    public Guid? CollectionOf(int objectIndex)
    {
        var (valid, _, collection) = getCollectionForObject.Invoke(objectIndex);
        return valid ? collection.Id : null;
    }

    // Monta archivos como un mod temporal en una colección (ruta del juego → archivo en tu PC, o ruta
    // del juego para los swaps). No instala nada: desaparece al quitarlo o al cerrar el juego.
    public PenumbraApiEc AddFiles(string tag, Guid collection, Dictionary<string, string> redirections, IReadOnlyList<JObject> meta) =>
        addTemporaryMod.Invoke(tag, collection, redirections, ManipString(meta), Priority);

    // Metadatos en el texto que entiende Penumbra: base64 de GZip(versión 0 + JSON de la lista), la
    // misma lista que guardan los mods en sus archivos.
    public static string ManipString(IReadOnlyList<JObject> meta)
    {
        if (meta.Count == 0) return string.Empty;
        var json = System.Text.Encoding.UTF8.GetBytes(new JArray(meta).ToString(Newtonsoft.Json.Formatting.None));
        using var output = new MemoryStream();
        using (var zip = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionLevel.Optimal))
        {
            zip.WriteByte(0);
            zip.Write(json);
        }
        return Convert.ToBase64String(output.ToArray());
    }

    public PenumbraApiEc RemoveFiles(string tag, Guid collection) =>
        removeTemporaryMod.Invoke(tag, collection, Priority);

    public IpcStatus Check()
    {
        try
        {
            var (breaking, features) = apiVersion.Invoke();
            return IpcStatus.Ok(Name, $"{breaking}.{features}");
        }
        catch (Exception)
        {
            return IpcStatus.Missing(Name, "Not installed or not enabled.");
        }
    }

    // Lee de Penumbra qué mods hay y qué prendas cambia cada uno.
    public ModCatalog LoadModCatalog(ItemCatalog items)
    {
        var names = getModList.Invoke();
        var raw = getChangedItems.Invoke()
            .Select(m => new RawModItems(m.ModDirectory, m.ChangedItems.Select(ToRaw).ToList()))
            .ToList();
        return ModCatalogBuilder.Build(names, raw, items);
    }

    // Activa un mod temporalmente en la colección que usa el personaje. Sin opciones, usa las que el
    // jugador ya tenga elegidas para ese mod. Devuelve la colección, para poder quitarlo después.
    public (PenumbraApiEc Result, Guid Collection) EnableTemporarily(int objectIndex, string modDirectory,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? options = null, int priority = Priority)
    {
        var (valid, _, collection) = getCollectionForObject.Invoke(objectIndex);
        if (!valid) return (PenumbraApiEc.InvalidArgument, Guid.Empty);

        if (options is null)
        {
            var (ec, current) = CurrentOptions(collection.Id, modDirectory);
            if (ec == PenumbraApiEc.ModMissing) return (ec, Guid.Empty);
            options = current.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value);
        }

        var result = setTemporaryModSettings.Invoke(objectIndex, modDirectory, inherit: false, enabled: true,
            priority, options, Source, Key);
        return (result, collection.Id);
    }

    // Los grupos de opciones del mod y lo que el jugador tiene elegido ahora, o null si el mod ya no existe.
    public ModOptionSelection? GetOptions(int objectIndex, string modDirectory)
    {
        var available = getAvailableModSettings.Invoke(modDirectory);
        if (available is null) return null;
        var groups = available
            .Select(g => new ModOptionGroup(g.Key, g.Value.Item1, IsSingle: g.Value.Item2 == (int)GroupType.Single))
            .Where(g => g.Options.Count > 0)
            .ToList();

        var (valid, _, collection) = getCollectionForObject.Invoke(objectIndex);
        var current = valid ? CurrentOptions(collection.Id, modDirectory).Options : [];
        return new ModOptionSelection(groups, current);
    }

    // Los mods activos en la colección del personaje, con los temporales (de Glamourer y los nuestros).
    // null si no se pudo leer.
    public Dictionary<string, EnabledMod>? EnabledMods(int objectIndex)
    {
        var (valid, _, collection) = getCollectionForObject.Invoke(objectIndex);
        if (!valid) return null;
        var (ec, all) = getAllModSettings.Invoke(collection.Id, false, false, Key);
        if (ec != PenumbraApiEc.Success || all is null) return null;
        return all.Where(m => m.Value.Item1)
            .ToDictionary(m => m.Key, m => new EnabledMod(m.Value.Item2,
                m.Value.Item3.ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Value)));
    }

    // Vuelve a activar (temporalmente, como nuestro) un mod que estaba activo antes. Devuelve la colección.
    public (PenumbraApiEc Result, Guid Collection) Reenable(int objectIndex, string modDirectory, EnabledMod mod) =>
        EnableTemporarily(objectIndex, modDirectory, mod.Settings, mod.Priority);

    // Prioridad con la que activamos los mods (para mostrarla en la ventana).
    public static int TemporaryPriority => Priority;

    private (PenumbraApiEc Result, Dictionary<string, List<string>> Options) CurrentOptions(Guid collection, string modDirectory)
    {
        var (ec, current) = getCurrentModSettings.Invoke(collection, modDirectory);
        return (ec, current?.Item3 ?? []);
    }

    // Quita todos nuestros ajustes temporales de una colección (no toca los de otros plugins).
    public PenumbraApiEc RemoveOurTemporaryMods(Guid collection) =>
        removeAllTemporaryModSettings.Invoke(collection, Key);

    // Quita nuestro ajuste temporal de un solo mod (vuelve a como lo tienes en tu colección).
    public PenumbraApiEc RemoveOurTemporaryMod(int objectIndex, string modDirectory) =>
        removeTemporaryModSettings.Invoke(objectIndex, modDirectory, Key, string.Empty);

    // Todos tus mods: carpeta → nombre.
    public Dictionary<string, string> ModNames() => getModList.Invoke();

    // Vuelve a cargar el personaje para que se vean los archivos del mod.
    public void Redraw(int objectIndex) => redrawObject.Invoke(objectIndex);

    public static string Describe(PenumbraApiEc ec) => ec switch
    {
        PenumbraApiEc.Success or PenumbraApiEc.NothingChanged => "Done.",
        PenumbraApiEc.ModMissing => "That mod is no longer installed. Try \"Reload mods\".",
        PenumbraApiEc.TemporarySettingDisallowed => "Penumbra does not allow temporary settings for that mod.",
        PenumbraApiEc.TemporarySettingImpossible => "That mod's settings are locked by another plugin.",
        _ => $"Penumbra error: {ec}.",
    };

    // ------------------------------------------------------------------------------------------------
    // Penumbra nos da cada prenda como un objeto suyo (EquipItem) cuyo tipo no podemos referenciar
    // desde otro plugin. Leemos su ID por reflexión; si algo cambia en Penumbra, nos queda el nombre.

    private static readonly Dictionary<Type, Func<object, uint?>?> IdReaders = [];

    private static RawChangedItem ToRaw(KeyValuePair<string, object?> entry)
    {
        if (entry.Value is null) return new RawChangedItem(entry.Key, null, null);
        var reader = IdReaderFor(entry.Value.GetType());
        return reader is null
            ? new RawChangedItem(entry.Key, UnknownType, null)
            : new RawChangedItem(entry.Key, ItemType, reader(entry.Value));
    }

    private static Func<object, uint?>? IdReaderFor(Type type)
    {
        lock (IdReaders)
        {
            if (IdReaders.TryGetValue(type, out var cached)) return cached;
            Func<object, uint?>? reader = null;
            if (type.Name == "EquipItem")
            {
                var itemIdProp = type.GetProperty("ItemId", BindingFlags.Public | BindingFlags.Instance);
                var idProp = itemIdProp?.PropertyType.GetProperty("Id", BindingFlags.Public | BindingFlags.Instance);
                reader = obj =>
                {
                    try
                    {
                        var itemId = itemIdProp?.GetValue(obj);
                        return itemId is null ? null : Convert.ToUInt32(idProp?.GetValue(itemId));
                    }
                    catch (Exception)
                    {
                        return null; // nos queda el nombre
                    }
                };
            }
            IdReaders[type] = reader;
            return reader;
        }
    }
}
