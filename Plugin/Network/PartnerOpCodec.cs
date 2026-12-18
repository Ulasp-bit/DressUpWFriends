using System.Globalization;
using System.Numerics;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Mods;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Network;

// Una orden de la pareja, ya validada.
public abstract record PartnerOp;

// Poner una prenda con tintes, o (DyeOnly) solo cambiar los tintes de la que ya lleva.
public sealed record DressOp(EquipSlot Slot, ulong ItemId, byte Dye1, byte Dye2, bool DyeOnly) : PartnerOp;

// Prenda con un mod de Penumbra (o, con OptionsOnly, solo cambiar las opciones del mod).
// Con Bundle, el mod viene entero para instalarlo (la lista de sus archivos viaja aparte).
// Con Preview, también los archivos de solo las opciones elegidas: llegan primero y la prenda se ve
// (como mod temporal) mientras baja el resto del mod.
public sealed record ModOp(EquipSlot Slot, string Directory, string Name, ulong ItemId, byte Dye1, byte Dye2,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Options, bool OptionsOnly, BundleRef? Bundle = null, ModPack? Preview = null) : PartnerOp;

public sealed record AdvancedDyesOp(IReadOnlyDictionary<MaterialRow, RowValues> Rows, bool Legacy) : PartnerOp;

public sealed record ResetDyesOp(IReadOnlyList<MaterialRow> Rows) : PartnerOp;

// Perfil de C+ completo para ponerse (ya armado por la pareja), o null para quitarlo.
public sealed record BodyOp(string? ProfileJson) : PartnerOp;

public sealed record RevertOp : PartnerOp;

// Volver una sola pieza a como estaba antes de la sesión.
public sealed record RevertSlotOp(EquipSlot Slot) : PartnerOp;

// En un choque entre dos mods puestos, que este se vea.
public sealed record PreferModOp(string Directory, string Name) : PartnerOp;

// Convierte órdenes a JSON (en el plugin de quien viste) y de vuelta (en el de quien es vestido).
// Lo que llega viene de otra persona: se valida todo y cualquier cosa rara hace que la orden se descarte.
public static class PartnerOpCodec
{
    public const int MaxTextChars = 260;
    public const int MaxProfileChars = 256 * 1024;
    public const int MaxRows = MaterialRow.MaterialsPerItem * MaterialRow.RowsPerMaterial;
    private const int MaxOptions = 256;
    private const float MaxColor = 100f; // Glamourer admite HDR, pero no valores absurdos

    public static string OpName(PartnerOp op) => op switch
    {
        DressOp { DyeOnly: true } => PartnerOps.Dye,
        DressOp => PartnerOps.Dress,
        ModOp { OptionsOnly: true } => PartnerOps.ModOptions,
        ModOp => PartnerOps.DressWithMod,
        AdvancedDyesOp => PartnerOps.SetAdvancedDyes,
        ResetDyesOp => PartnerOps.ResetAdvancedDyes,
        BodyOp { ProfileJson: null } => PartnerOps.ResetBody,
        BodyOp => PartnerOps.SetBody,
        RevertOp => PartnerOps.RevertAll,
        RevertSlotOp => PartnerOps.RevertSlot,
        PreferModOp => PartnerOps.PreferMod,
        _ => throw new ArgumentOutOfRangeException(nameof(op)),
    };

    // Mismas opciones elegidas (el orden de los grupos no importa; null = ninguna).
    public static bool SameOptions(IReadOnlyDictionary<string, IReadOnlyList<string>>? a, IReadOnlyDictionary<string, IReadOnlyList<string>>? b)
    {
        a ??= new Dictionary<string, IReadOnlyList<string>>();
        b ??= new Dictionary<string, IReadOnlyList<string>>();
        return a.Count == b.Count && a.All(g => b.TryGetValue(g.Key, out var other) && g.Value.SequenceEqual(other));
    }

    public static JObject Encode(PartnerOp op)
    {
        var json = new JObject { ["op"] = OpName(op) };
        switch (op)
        {
            case DressOp d:
                AddItem(json, d.Slot, d.ItemId, d.Dye1, d.Dye2);
                break;
            case ModOp m:
                AddItem(json, m.Slot, m.ItemId, m.Dye1, m.Dye2);
                json["dir"] = m.Directory;
                json["name"] = m.Name;
                if (m.Options is not null)
                    json["options"] = new JObject(m.Options.Select(g => new JProperty(g.Key, new JArray(g.Value))));
                if (m.Bundle is not null) json["bundle"] = m.Bundle.ToJson();
                if (m.Preview is not null) json["preview"] = m.Preview.ToJson();
                break;
            case AdvancedDyesOp a:
                json["legacy"] = a.Legacy;
                json["rows"] = new JArray(a.Rows.Select(r => new JObject
                {
                    ["key"] = r.Key.KeyHex,
                    ["d"] = Vec(r.Value.Diffuse), ["s"] = Vec(r.Value.Specular), ["e"] = Vec(r.Value.Emissive),
                    ["rg"] = float.IsNaN(r.Value.Roughness) ? null : r.Value.Roughness,
                    ["mt"] = float.IsNaN(r.Value.Metalness) ? null : r.Value.Metalness,
                }));
                break;
            case ResetDyesOp r:
                json["rows"] = new JArray(r.Rows.Select(x => x.KeyHex));
                break;
            case PreferModOp p:
                json["dir"] = p.Directory;
                json["name"] = p.Name;
                break;
            case RevertSlotOp r:
                json["slot"] = r.Slot.ToString();
                break;
            case BodyOp b when b.ProfileJson is not null:
                json["profile"] = b.ProfileJson;
                break;
        }
        return json;
    }

    // La orden validada, o null si no se conoce o trae algo inválido.
    public static PartnerOp? Decode(JObject json)
    {
        try
        {
            return Str(json["op"]) switch
            {
                PartnerOps.Dress => DecodeDress(json, dyeOnly: false),
                PartnerOps.Dye => DecodeDress(json, dyeOnly: true),
                PartnerOps.DressWithMod => DecodeMod(json, optionsOnly: false),
                PartnerOps.ModOptions => DecodeMod(json, optionsOnly: true),
                PartnerOps.SetAdvancedDyes => DecodeDyes(json),
                PartnerOps.ResetAdvancedDyes => DecodeReset(json),
                PartnerOps.SetBody => Str(json["profile"], MaxProfileChars) is { Length: > 0 } p ? new BodyOp(p) : null,
                PartnerOps.ResetBody => new BodyOp(null),
                PartnerOps.RevertAll => new RevertOp(),
                PartnerOps.RevertSlot => Str(json["slot"]) is { } s && Enum.TryParse<EquipSlot>(s, out var slot) && Enum.IsDefined(slot)
                    && !int.TryParse(s, out _) ? new RevertSlotOp(slot) : null,
                PartnerOps.PreferMod => Str(json["dir"]) is { Length: > 0 } dir && Str(json["name"]) is { } name ? new PreferModOp(dir, name) : null,
                _ => null,
            };
        }
        catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException or ArgumentException)
        {
            return null;
        }
    }

    private static DressOp? DecodeDress(JObject json, bool dyeOnly) =>
        ReadItem(json) is { } i ? new DressOp(i.Slot, i.Item, i.Dye1, i.Dye2, dyeOnly) : null;

    private static ModOp? DecodeMod(JObject json, bool optionsOnly)
    {
        if (ReadItem(json) is not { } i || Str(json["dir"]) is not { Length: > 0 } dir || Str(json["name"]) is not { } name) return null;

        Dictionary<string, IReadOnlyList<string>>? options = null;
        if (json["options"] is JObject groups)
        {
            if (groups.Count > MaxOptions) return null;
            options = [];
            foreach (var (group, value) in groups)
            {
                if (group.Length > MaxTextChars || value is not JArray list || list.Count > MaxOptions) return null;
                var picked = list.Select(o => Str(o)).ToList();
                if (picked.Any(o => o is null)) return null;
                options[group] = picked!;
            }
        }
        else if (json["options"] is not null && json["options"]!.Type != JTokenType.Null) return null;

        BundleRef? bundle = null;
        if (json["bundle"] is { Type: not JTokenType.Null } bundleJson && (bundle = BundleRef.FromJson(bundleJson)) is null) return null;
        ModPack? preview = null;
        if (json["preview"] is { Type: not JTokenType.Null } previewJson
            && ((preview = ModPack.FromJson(previewJson)) is null || preview.Directory != dir)) return null;
        return new ModOp(i.Slot, dir, name, i.Item, i.Dye1, i.Dye2, options, optionsOnly, bundle, preview);
    }

    private static AdvancedDyesOp? DecodeDyes(JObject json)
    {
        if (json["legacy"]?.Type != JTokenType.Boolean || json["rows"] is not JArray list || list.Count > MaxRows) return null;
        var rows = new Dictionary<MaterialRow, RowValues>();
        foreach (var entry in list)
        {
            if (entry is not JObject r || Key(r["key"]) is not { } row) return null;
            if (Color(r["d"]) is not { } d || Color(r["s"]) is not { } s || Color(r["e"]) is not { } e) return null;
            if (Number(r["rg"]) is not { } rg || Number(r["mt"]) is not { } mt) return null;
            rows[row] = new RowValues(d, s, e, rg, mt);
        }
        return new AdvancedDyesOp(rows, json["legacy"]!.Value<bool>());
    }

    private static ResetDyesOp? DecodeReset(JObject json)
    {
        if (json["rows"] is not JArray list || list.Count > MaxRows) return null;
        var rows = list.Select(Key).ToList();
        return rows.Any(r => r is null) ? null : new ResetDyesOp(rows.Select(r => r!.Value).ToList());
    }

    private static void AddItem(JObject json, EquipSlot slot, ulong item, byte dye1, byte dye2)
    {
        json["slot"] = slot.ToString();
        json["item"] = item;
        json["dye1"] = dye1;
        json["dye2"] = dye2;
    }

    private static (EquipSlot Slot, ulong Item, byte Dye1, byte Dye2)? ReadItem(JObject json)
    {
        if (Str(json["slot"]) is not { } slotName || !Enum.TryParse<EquipSlot>(slotName, out var slot) || !Enum.IsDefined(slot)) return null;
        if (json["item"]?.Type != JTokenType.Integer || json["dye1"]?.Type != JTokenType.Integer || json["dye2"]?.Type != JTokenType.Integer) return null;
        return (slot, json["item"]!.Value<ulong>(), json["dye1"]!.Value<byte>(), json["dye2"]!.Value<byte>());
    }

    private static MaterialRow? Key(JToken? token) =>
        Str(token, 8) is { Length: 8 } hex && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var key)
            ? MaterialRow.FromKey(key)
            : null;

    private static Vector3? Color(JToken? token)
    {
        if (token is not JArray { Count: 3 } a || a.Any(v => v.Type is not (JTokenType.Float or JTokenType.Integer))) return null;
        var v = new Vector3(a[0].Value<float>(), a[1].Value<float>(), a[2].Value<float>());
        return float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)
            && Math.Abs(v.X) <= MaxColor && Math.Abs(v.Y) <= MaxColor && Math.Abs(v.Z) <= MaxColor
            ? v
            : null;
    }

    // Roughness/metalness: un número entre 0 y 1, o nada (NaN = no cambiar).
    private static float? Number(JToken? token)
    {
        if (token is null || token.Type == JTokenType.Null) return float.NaN;
        if (token.Type is not (JTokenType.Float or JTokenType.Integer)) return null;
        var v = token.Value<float>();
        return float.IsFinite(v) && v is >= 0f and <= 1f ? v : null;
    }

    private static string? Str(JToken? token, int max = MaxTextChars) =>
        token?.Type == JTokenType.String && token.Value<string>() is { } s && s.Length <= max ? s : null;

    private static JArray Vec(Vector3 v) => new(v.X, v.Y, v.Z);
}
