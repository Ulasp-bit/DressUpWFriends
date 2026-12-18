namespace DressUpWFriends.Plugin.Dressing;

// Una prenda vestible, ya extraída de los datos del juego.
// Slots: Espacios donde se puede poner (un anillo vale para ambas manos).
// DyeCount: Cuántos tintes acepta (0, 1 o 2).
// Category: su categoría en el juego (ItemUICategory, p. ej. "Gladiator's Arm" o "Shield"); en las armas
// dice de qué tipo son, y el glamour solo deja cambiar un arma por otra del mismo tipo.
// ClassJobs: qué clases la pueden usar (ClassJobCategory, p. ej. "CRP"); sirve para saber qué va en la
// mano secundaria cuando está vacía.
public sealed record CatalogItem(uint Id, string Name, IReadOnlySet<EquipSlot> Slots, byte DyeCount, ushort Icon, ushort Category = 0, ushort ClassJobs = 0);

// Qué armas mostrar: las de una categoría y/o de unas clases (0 = sin ese filtro).
public readonly record struct WeaponFilter(ushort Category, ushort ClassJobs)
{
    public static WeaponFilter Any => default;
    // Ninguna prenda tiene esta categoría: lista vacía.
    public static WeaponFilter Nothing => new(ushort.MaxValue, 0);

    public bool IsNothing => this == Nothing;

    public bool Matches(CatalogItem item) =>
        (Category == 0 || item.Category == Category) && (ClassJobs == 0 || item.ClassJobs == ClassJobs);
}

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

    // Qué armas se pueden probar en main hand / off hand (en los demás espacios, todo):
    // - las del mismo tipo que el arma que lleva el personaje (el glamour solo deja cambiar por otra igual);
    // - con la mano secundaria vacía (las herramientas secundarias de crafter y gatherer no se ven, así que
    //   Glamourer la da como vacía), las de off hand de la misma clase que el arma principal; con un arma a
    //   dos manos no hay ninguna.
    // Sin saber qué arma lleva, sin filtro.
    public static WeaponFilter WeaponFilterFor(EquipSlot slot, CatalogItem? worn, CatalogItem? mainHand)
    {
        if (slot is not (EquipSlot.MainHand or EquipSlot.OffHand)) return WeaponFilter.Any;
        if (worn is { Category: > 0 }) return new WeaponFilter(worn.Category, 0);
        if (slot == EquipSlot.OffHand && mainHand is not null)
            return mainHand.ClassJobs > 0 ? new WeaponFilter(0, mainHand.ClassJobs) : WeaponFilter.Nothing;
        return WeaponFilter.Any;
    }

    public CatalogItem? Get(uint id) => byId.GetValueOrDefault(id);

    // Busca por nombre exacto (sin importar mayúsculas). Si hay varias con el mismo nombre, la de menor ID.
    public CatalogItem? FindByName(string name) => byName.GetValueOrDefault(name.Trim());

    // Prendas para un espacio cuyo nombre contiene todas las palabras de query
    // (sin importar mayúsculas ni orden). Con la búsqueda vacía devuelve las primeras por orden alfabético.
    // filter: en las armas, solo las que se pueden probar (ver WeaponFilterFor).
    public IReadOnlyList<CatalogItem> Search(EquipSlot slot, string? query, int limit = 200, WeaponFilter filter = default)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return bySlot[slot]
            .Where(filter.Matches)
            .Where(item => words.All(w => item.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToList();
    }
}
