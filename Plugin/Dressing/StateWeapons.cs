using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Dressing;

// Después de cambiar de clase, la foto de "antes de tus cambios" tiene las armas de la clase anterior:
// al revertir no se pueden poner. Esta copia del estado de Glamourer deja las armas sin aplicar
// (Glamourer respeta "Apply") y todo lo demás igual.
public static class StateWeapons
{
    private static readonly string[] Flags = ["Apply", "ApplyStain", "ApplyCrest"];

    public static JObject WithoutWeapons(JObject state)
    {
        var copy = (JObject)state.DeepClone();
        if (copy["Equipment"] is not JObject equipment) return copy;
        foreach (var slot in new[] { EquipSlot.MainHand, EquipSlot.OffHand })
            if (equipment[slot.GlamourerJsonKey()] is JObject entry)
                foreach (var flag in Flags)
                    entry[flag] = false;
        return copy;
    }
}
