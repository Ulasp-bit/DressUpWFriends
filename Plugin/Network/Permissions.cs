using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Network;

// Las órdenes que la pareja puede mandar (una por cada forma de vestir).
public static class PartnerOps
{
    public const string Dress = "dress";                 // poner una prenda (con tintes)
    public const string Dye = "dye";                     // cambiar los tintes de la prenda que ya lleva
    public const string DressWithMod = "dressWithMod";   // prenda + mod de Penumbra
    public const string ModOptions = "modOptions";
    public const string PreferMod = "preferMod";         // en un choque entre mods, cuál se ve
    public const string SetAdvancedDyes = "setAdvancedDyes";
    public const string ResetAdvancedDyes = "resetAdvancedDyes";
    public const string SetBody = "setBody";             // perfil de C+ completo (ya armado por la pareja)
    public const string ResetBody = "resetBody";
    public const string RevertAll = "revertAll";
    public const string RevertSlot = "revertSlot";       // una sola pieza a como estaba
}

// Qué le dejas cambiarte a tu pareja. Cada orden que llega se comprueba aquí: si no está permitida
// (o no se conoce), no se hace nada. Volver a como estabas siempre está permitido.
public sealed record Permissions
{
    public bool Gear { get; set; } = true;
    public bool Dyes { get; set; } = true;
    public bool Mods { get; set; } = true;
    public bool Body { get; set; } = true;

    public static Permissions All => new();
    public static Permissions None => new() { Gear = false, Dyes = false, Mods = false, Body = false };

    public bool Allows(string op) => op switch
    {
        PartnerOps.Dress => Gear,
        PartnerOps.Dye or PartnerOps.SetAdvancedDyes or PartnerOps.ResetAdvancedDyes => Dyes,
        PartnerOps.DressWithMod or PartnerOps.ModOptions or PartnerOps.PreferMod => Mods,
        PartnerOps.SetBody or PartnerOps.ResetBody => Body,
        PartnerOps.RevertAll or PartnerOps.RevertSlot => true,
        _ => false,
    };

    public JObject ToJson() => new() { ["gear"] = Gear, ["dyes"] = Dyes, ["mods"] = Mods, ["body"] = Body };

    // Lo que no venga como true/false se toma como "no".
    public static Permissions FromJson(JObject? json) => new()
    {
        Gear = Flag(json, "gear"), Dyes = Flag(json, "dyes"), Mods = Flag(json, "mods"), Body = Flag(json, "body"),
    };

    private static bool Flag(JObject? json, string name) => json?[name]?.Type == JTokenType.Boolean && json[name]!.Value<bool>();
}
