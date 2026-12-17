namespace DressUpWFriends.Plugin.Dressing;

/// <summary>Una prenda vestible, ya extraída de los datos del juego.</summary>
/// <param name="Slots">Espacios donde se puede poner (un anillo vale para ambas manos).</param>
/// <param name="DyeCount">Cuántos tintes acepta (0, 1 o 2).</param>
public sealed record CatalogItem(uint Id, string Name, IReadOnlySet<EquipSlot> Slots, byte DyeCount, ushort Icon);

/// <summary>
/// Búsqueda de prendas. Es lógica pura (no toca Dalamud), así que se prueba con tests normales.
/// Se construye una vez al cargar el plugin; buscar es solo filtrar una lista en memoria.
/// </summary>
public sealed class ItemCatalog
{
    private readonly Dictionary<uint, CatalogItem> byId;
    private readonly Dictionary<EquipSlot, CatalogItem[]> bySlot;
    private readonly Dictionary<string, CatalogItem> byName;

    public ItemCatalog(IEnumerable<CatalogItem> items)
    {
        var list = items.ToList();
        byId = list.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        byName = list.GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                     .ToDictionary(g => g.Key, g => g.MinBy(i => i.Id)!, StringComparer.OrdinalIgnoreCase);
        bySlot = EquipSlots.All.ToDictionary(
            slot => slot,
            slot => list.Where(i => i.Slots.Contains(slot))
                        .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(i => i.Id)
                        .ToArray());
    }

    public int Count => byId.Count;

    public CatalogItem? Get(uint id) => byId.GetValueOrDefault(id);

    /// <summary>Busca por nombre exacto (sin importar mayúsculas). Si hay varias con el mismo nombre, la de menor ID.</summary>
    public CatalogItem? FindByName(string name) => byName.GetValueOrDefault(name.Trim());

    /// <summary>
    /// Prendas para un espacio cuyo nombre contiene todas las palabras de <paramref name="query"/>
    /// (sin importar mayúsculas ni orden). Con la búsqueda vacía devuelve las primeras por orden alfabético.
    /// </summary>
    public IReadOnlyList<CatalogItem> Search(EquipSlot slot, string? query, int limit = 200)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return bySlot[slot]
            .Where(item => words.All(w => item.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToList();
    }
}
