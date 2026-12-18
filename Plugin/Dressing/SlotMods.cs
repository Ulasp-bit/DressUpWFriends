using Glamourer.Api.Enums;

namespace DressUpWFriends.Plugin.Dressing;

// Qué mod se puso con cada pieza (y con qué prenda). Sirve para dejar de usar el mod si esa pieza se
// revierte, y para que "Save look" no guarde mods que ya reemplazaste (otro mod o una prenda normal en
// esa pieza). Los mods que nunca se pusieron con una pieza (piel, cuerpo...) no cuentan como reemplazados.
public sealed class SlotMods
{
    private readonly Dictionary<EquipSlot, (string Mod, ulong ItemId)> bySlot = [];
    private readonly HashSet<string> placed = [];

    public void Put(EquipSlot slot, string mod, ulong itemId)
    {
        bySlot[slot] = (mod, itemId);
        placed.Add(mod);
    }

    // Se puso una prenda en esa pieza sin mod: si es otra prenda, el mod de antes ya no va ahí
    // (si es la misma, era solo un cambio de tinte).
    public void Dressed(EquipSlot slot, ulong itemId)
    {
        if (bySlot.TryGetValue(slot, out var current) && current.ItemId != itemId) bySlot.Remove(slot);
    }

    public void Remove(EquipSlot slot) => bySlot.Remove(slot);

    // Ya no se usa ese mod (se quitó del todo).
    public void Drop(string mod)
    {
        foreach (var slot in bySlot.Where(s => s.Value.Mod == mod).Select(s => s.Key).ToList()) bySlot.Remove(slot);
        placed.Remove(mod);
    }

    public void Clear()
    {
        bySlot.Clear();
        placed.Clear();
    }

    // Se puso con alguna pieza y ya ninguna lo usa.
    public bool IsReplaced(string mod) => placed.Contains(mod) && bySlot.Values.All(s => s.Mod != mod);

    // El mod de esa pieza, si ninguna otra pieza lo usa (para dejar de usarlo al revertirla).
    public string? ModToDrop(EquipSlot slot) =>
        SlotRevert.ModToDrop(bySlot.ToDictionary(s => s.Key, s => s.Value.Mod), slot);
}