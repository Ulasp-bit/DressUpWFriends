namespace DressUpWFriends.Plugin.Dressing;

// Un mod de Penumbra: la carpeta lo identifica, el nombre es el que ve el jugador.
public sealed record ModRef(string Directory, string Name);

// Lo que Penumbra dice que cambia un mod, ya traducido a datos simples.
// Type: Tipo según Penumbra (ChangedItemType), o null si no se sabe.
// Id: ID de la prenda, o null si no se pudo leer.
public sealed record RawChangedItem(string Name, int? Type, uint? Id);

public sealed record RawModItems(string Directory, IReadOnlyList<RawChangedItem> Items);

// Un mod y las prendas que cambia para un espacio concreto.
public sealed record ModMatch(ModRef Mod, IReadOnlyList<CatalogItem> Items);

// Los mods de Penumbra que cambian ropa vestible, agrupados por espacio.
public sealed class ModCatalog
{
    private readonly (ModRef Mod, CatalogItem[] Items)[] mods;

    internal ModCatalog(IEnumerable<(ModRef Mod, CatalogItem[] Items)> mods) =>
        this.mods = mods.OrderBy(m => m.Mod.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    public static ModCatalog Empty { get; } = new([]);

    public int Count => mods.Length;

    // Mods con prendas para el espacio. Cada palabra de la búsqueda debe aparecer en el nombre del mod
    // o en el de la prenda. category: solo prendas de esa categoría (0 = todas; ver ItemCatalog.SameTypeAs).
    public IReadOnlyList<ModMatch> Search(EquipSlot slot, string? query, ushort category = 0)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var results = new List<ModMatch>();
        foreach (var (mod, items) in mods)
        {
            var matching = items
                .Where(i => i.Slots.Contains(slot) && (category == 0 || i.Category == category))
                .Where(i => words.All(w => mod.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
                                        || i.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (matching.Count > 0) results.Add(new ModMatch(mod, matching));
        }
        return results;
    }
}

public static class ModCatalogBuilder
{
    private const int PenumbraItem = 1;        // ChangedItemType.Item
    private const int PenumbraItemOffhand = 4; // ChangedItemType.ItemOffhand

    public static ModCatalog Build(IReadOnlyDictionary<string, string> modNames, IEnumerable<RawModItems> raw, ItemCatalog items)
    {
        var mods = new List<(ModRef, CatalogItem[])>();
        foreach (var entry in raw)
        {
            var found = entry.Items
                .Select(c => Resolve(c, items))
                .OfType<CatalogItem>()
                .DistinctBy(i => i.Id)
                .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (found.Length == 0) continue;
            var name = modNames.TryGetValue(entry.Directory, out var n) && !string.IsNullOrWhiteSpace(n) ? n : entry.Directory;
            mods.Add((new ModRef(entry.Directory, name), found));
        }
        return new ModCatalog(mods);
    }

    private static CatalogItem? Resolve(RawChangedItem c, ItemCatalog items)
    {
        // Peinados, emotes, acciones...: no son ropa.
        if (c.Type is { } type && type is not (PenumbraItem or PenumbraItemOffhand)) return null;
        if (c.Id is > 0 and var id && items.Get(id) is { } byId) return byId;
        return items.FindByName(c.Name);
    }
}
