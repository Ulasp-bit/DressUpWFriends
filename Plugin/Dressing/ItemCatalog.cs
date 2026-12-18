namespace DressUpWFriends.Plugin.Dressing;

// Una prenda vestible, ya extraída de los datos del juego.
// Slots: Espacios donde se puede poner (un anillo vale para ambas manos).
// DyeCount: Cuántos tintes acepta (0, 1 o 2).
// Category: su categoría en el juego (ItemUICategory, p. ej. "Gladiator's Arm" o "Shield"); en las armas
// dice de qué tipo son, y el glamour solo deja cambiar un arma por otra del mismo tipo.
public sealed record CatalogItem(uint Id, string Name, IReadOnlySet<EquipSlot> Slots, byte DyeCount, ushort Icon, ushort Category = 0);

// Búsqueda de prendas. Es lógica pura (no toca Dalamud), así que se prueba con tests normales.
// Se construye una vez al cargar el plugin; buscar es solo filtrar una lista en memoria.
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

    // En las armas, la categoría del arma que lleva el personaje: solo se pueden probar las de ese tipo
    // (las de otras clases no se ven). 0 = sin filtro (otros espacios, o no se sabe qué arma lleva).
    public static ushort SameTypeAs(EquipSlot slot, CatalogItem? worn) =>
        slot is EquipSlot.MainHand or EquipSlot.OffHand && worn is { Category: > 0 } ? worn.Category : (ushort)0;

    public CatalogItem? Get(uint id) => byId.GetValueOrDefault(id);

    // Busca por nombre exacto (sin importar mayúsculas). Si hay varias con el mismo nombre, la de menor ID.
    public CatalogItem? FindByName(string name) => byName.GetValueOrDefault(name.Trim());

    // Prendas para un espacio cuyo nombre contiene todas las palabras de query
    // (sin importar mayúsculas ni orden). Con la búsqueda vacía devuelve las primeras por orden alfabético.
    // category: solo las de esa categoría (0 = todas); ver SameTypeAs.
    public IReadOnlyList<CatalogItem> Search(EquipSlot slot, string? query, int limit = 200, ushort category = 0)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return bySlot[slot]
            .Where(item => category == 0 || item.Category == category)
            .Where(item => words.All(w => item.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToList();
    }
}
