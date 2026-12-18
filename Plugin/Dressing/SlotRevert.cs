namespace DressUpWFriends.Plugin.Dressing;

// Revertir una sola pieza: si se puso con un mod, ese mod se deja de usar solo si ninguna otra pieza lo usa.
public static class SlotRevert
{
    public static string? ModToDrop(IReadOnlyDictionary<EquipSlot, string> modBySlot, EquipSlot slot) =>
        modBySlot.TryGetValue(slot, out var mod) && !modBySlot.Any(m => m.Key != slot && m.Value == mod) ? mod : null;
}