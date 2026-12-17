using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>Lo que lleva puesto un espacio: la prenda y sus dos tintes.</summary>
public readonly record struct WornItem(ulong ItemId, byte Dye1, byte Dye2);

/// <summary>Lee el equipo desde el JSON de estado de Glamourer (lo que devuelve GetState).</summary>
public static class GlamourerStateReader
{
    /// <summary>
    /// Forma del JSON: { "Equipment": { "Head": { "ItemId": 123, "Stain": 5, "Stain2": 0, ... }, ... } }.
    /// Los espacios que falten o vengan mal formados simplemente no aparecen en el resultado.
    /// </summary>
    public static Dictionary<EquipSlot, WornItem> ReadEquipment(JObject? state)
    {
        var result = new Dictionary<EquipSlot, WornItem>();
        if (state?["Equipment"] is not JObject equipment) return result;

        foreach (var slot in EquipSlots.All)
        {
            if (equipment[slot.GlamourerJsonKey()] is not JObject entry) continue;
            if (entry["ItemId"]?.Type is not (JTokenType.Integer)) continue;
            result[slot] = new WornItem(
                entry.Value<ulong>("ItemId"),
                ReadDye(entry["Stain"]),
                ReadDye(entry["Stain2"]));
        }
        return result;
    }

    private static byte ReadDye(JToken? token) =>
        token?.Type == JTokenType.Integer && token.Value<long>() is >= 0 and <= byte.MaxValue ? (byte)token.Value<long>() : (byte)0;
}
