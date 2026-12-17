using System.Globalization;
using System.Numerics;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>
/// Una fila de color de un material de una prenda: lo que Glamourer llama "advanced dye".
/// Cada prenda tiene hasta 10 materiales y cada material 32 filas (16 pares, 1A..16B).
/// </summary>
public readonly record struct MaterialRow(EquipSlot Slot, byte Material, byte Row)
{
    public const int MaterialsPerItem = 10;
    public const int RowsPerMaterial = 32;

    // Tipos de objeto de Glamourer (MaterialValueIndex.DrawObjectType).
    private const uint Human = 1, MainHand = 2, OffHand = 3;

    /// <summary>La llave con la que Glamourer identifica la fila: tipo, espacio, material y fila, un byte cada uno.</summary>
    public uint Key
    {
        get
        {
            var (type, slotIndex) = Slot switch
            {
                EquipSlot.MainHand => (MainHand, 0u),
                EquipSlot.OffHand => (OffHand, 0u),
                _ => (Human, HumanSlotIndex(Slot)),
            };
            return type << 24 | slotIndex << 16 | (uint)Material << 8 | Row;
        }
    }

    public string KeyHex => Key.ToString("X8", CultureInfo.InvariantCulture);

    public static string RowName(byte row) => $"{row / 2 + 1}{(row % 2 == 0 ? 'A' : 'B')}";

    public static MaterialRow? FromKey(uint key)
    {
        var type = key >> 24;
        var slotIndex = (key >> 16) & 0xFF;
        var material = (byte)(key >> 8);
        var row = (byte)key;
        if (material >= MaterialsPerItem || row >= RowsPerMaterial) return null;
        EquipSlot? slot = type switch
        {
            MainHand when slotIndex == 0 => EquipSlot.MainHand,
            OffHand when slotIndex == 0 => EquipSlot.OffHand,
            Human when slotIndex < HumanSlots.Length => HumanSlots[slotIndex],
            _ => null,
        };
        return slot is { } found ? new MaterialRow(found, material, row) : null;
    }

    /// <summary>Orden del juego para el cuerpo (el mismo que usa Glamourer).</summary>
    private static readonly EquipSlot[] HumanSlots =
    [
        EquipSlot.Head, EquipSlot.Body, EquipSlot.Hands, EquipSlot.Legs, EquipSlot.Feet,
        EquipSlot.Ears, EquipSlot.Neck, EquipSlot.Wrists, EquipSlot.RightRing, EquipSlot.LeftRing,
    ];

    private static uint HumanSlotIndex(EquipSlot slot) => (uint)Array.IndexOf(HumanSlots, slot);
}

/// <summary>
/// Valores de una fila, como los muestra Glamourer (colores 0..1 por canal). Roughness y Metalness son
/// opcionales: NaN significa "dejar el del juego" (y en materiales antiguos no existen).
/// </summary>
public readonly record struct RowValues(Vector3 Diffuse, Vector3 Specular, Vector3 Emissive,
    float Roughness = float.NaN, float Metalness = float.NaN)
{
    /// <summary>Punto de partida cuando no sabemos cómo es la fila: blanco y sin brillo propio.</summary>
    public static RowValues Neutral { get; } = new(Vector3.One, Vector3.One, Vector3.Zero);
}

/// <summary>Traduce tintes avanzados al JSON de estado de Glamourer (sección "Materials") y viceversa.</summary>
public static class AdvancedDyeJson
{
    private const int GlamourerFileVersion = 1;

    /// <summary>Un "diseño" que solo trae materiales: aplicarlo no toca ropa ni apariencia.</summary>
    public static JObject Apply(IReadOnlyDictionary<MaterialRow, RowValues> rows, bool legacy = false)
    {
        var materials = new JObject();
        foreach (var (row, c) in rows)
        {
            var entry = new JObject
            {
                ["Revert"] = false,
                ["Mode"] = legacy ? "Legacy" : "Dawntrail",
                ["DiffuseR"] = c.Diffuse.X, ["DiffuseG"] = c.Diffuse.Y, ["DiffuseB"] = c.Diffuse.Z,
                ["SpecularR"] = c.Specular.X, ["SpecularG"] = c.Specular.Y, ["SpecularB"] = c.Specular.Z,
                ["EmissiveR"] = c.Emissive.X, ["EmissiveG"] = c.Emissive.Y, ["EmissiveB"] = c.Emissive.Z,
                ["Enabled"] = true,
            };
            if (!float.IsNaN(c.Roughness)) entry["Roughness"] = c.Roughness;
            if (!float.IsNaN(c.Metalness)) entry["Metalness"] = c.Metalness;
            materials[row.KeyHex] = entry;
        }
        return Wrap(materials);
    }

    /// <summary>Devuelve esas filas al valor del juego (o del mod), quitando nuestro tinte.</summary>
    public static JObject Revert(IEnumerable<MaterialRow> rows)
    {
        var materials = new JObject();
        foreach (var row in rows)
            materials[row.KeyHex] = new JObject { ["Revert"] = true, ["Enabled"] = true };
        return Wrap(materials);
    }

    /// <summary>
    /// Mete nuestros materiales dentro de una copia del estado actual de Glamourer. Así Glamourer recibe
    /// un diseño completo (si le falta equipo o apariencia, se queja en el log en cada aplicación); como
    /// lo aplicamos sin las banderas de equipo ni apariencia, eso no se toca.
    /// </summary>
    public static JObject OnTopOf(JObject materialsDesign, JObject? currentState)
    {
        if (currentState is null) return materialsDesign;
        var merged = (JObject)currentState.DeepClone();
        merged["FileVersion"] = GlamourerFileVersion;
        merged["Materials"] = materialsDesign["Materials"]?.DeepClone() ?? new JObject();
        return merged;
    }

    /// <summary>Las filas con tinte avanzado activo en un estado de Glamourer.</summary>
    public static Dictionary<MaterialRow, RowValues> Read(JObject? state)
    {
        var result = new Dictionary<MaterialRow, RowValues>();
        if (state?["Materials"] is not JObject materials) return result;

        foreach (var (keyText, value) in materials)
        {
            if (value is not JObject entry
                || !uint.TryParse(keyText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var key)
                || MaterialRow.FromKey(key) is not { } row
                || entry["Enabled"]?.Type != JTokenType.Boolean || !entry["Enabled"]!.Value<bool>()
                || entry["Revert"]?.Type == JTokenType.Boolean && entry["Revert"]!.Value<bool>())
                continue;

            result[row] = new RowValues(
                Vec(entry, "Diffuse", Vector3.One),
                Vec(entry, "Specular", Vector3.One),
                Vec(entry, "Emissive", Vector3.Zero),
                Num(entry, "Roughness", float.NaN),
                Num(entry, "Metalness", float.NaN));
        }
        return result;
    }

    private static JObject Wrap(JObject materials) => new()
    {
        ["FileVersion"] = GlamourerFileVersion,
        ["Materials"] = materials,
    };

    private static Vector3 Vec(JObject e, string name, Vector3 fallback) =>
        new(Num(e, name + "R", fallback.X), Num(e, name + "G", fallback.Y), Num(e, name + "B", fallback.Z));

    private static float Num(JObject e, string key, float fallback) =>
        e[key]?.Type is JTokenType.Float or JTokenType.Integer ? e[key]!.Value<float>() : fallback;
}
