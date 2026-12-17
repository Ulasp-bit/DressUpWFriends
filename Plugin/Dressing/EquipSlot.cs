using Glamourer.Api.Enums;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>Los 12 espacios de equipo que se pueden vestir.</summary>
public enum EquipSlot
{
    MainHand,
    OffHand,
    Head,
    Body,
    Hands,
    Legs,
    Feet,
    Ears,
    Neck,
    Wrists,
    RightRing,
    LeftRing,
}

/// <summary>
/// Cómo se llama cada espacio en cada sistema: el texto que ve el jugador, el enum de Glamourer
/// y la clave que usa Glamourer en su JSON de estado. Tenerlo en un solo lugar evita que un
/// espacio se mapee distinto en dos sitios.
/// </summary>
public static class EquipSlots
{
    public static readonly EquipSlot[] All = Enum.GetValues<EquipSlot>();

    /// <summary>Orden en que se muestran en la ventana (como en el menú de personaje del juego).</summary>
    public static readonly EquipSlot[] DisplayOrder =
    [
        EquipSlot.MainHand, EquipSlot.OffHand,
        EquipSlot.Head, EquipSlot.Body, EquipSlot.Hands, EquipSlot.Legs, EquipSlot.Feet,
        EquipSlot.Ears, EquipSlot.Neck, EquipSlot.Wrists, EquipSlot.RightRing, EquipSlot.LeftRing,
    ];

    public static string DisplayName(this EquipSlot slot) => slot switch
    {
        EquipSlot.MainHand => "Main Hand",
        EquipSlot.OffHand => "Off Hand",
        EquipSlot.RightRing => "Right Ring",
        EquipSlot.LeftRing => "Left Ring",
        _ => slot.ToString(),
    };

    public static ApiEquipSlot ToGlamourer(this EquipSlot slot) => slot switch
    {
        EquipSlot.MainHand => ApiEquipSlot.MainHand,
        EquipSlot.OffHand => ApiEquipSlot.OffHand,
        EquipSlot.Head => ApiEquipSlot.Head,
        EquipSlot.Body => ApiEquipSlot.Body,
        EquipSlot.Hands => ApiEquipSlot.Hands,
        EquipSlot.Legs => ApiEquipSlot.Legs,
        EquipSlot.Feet => ApiEquipSlot.Feet,
        EquipSlot.Ears => ApiEquipSlot.Ears,
        EquipSlot.Neck => ApiEquipSlot.Neck,
        EquipSlot.Wrists => ApiEquipSlot.Wrists,
        EquipSlot.RightRing => ApiEquipSlot.RFinger,
        EquipSlot.LeftRing => ApiEquipSlot.LFinger,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };

    /// <summary>Clave del espacio dentro de "Equipment" en el JSON de estado de Glamourer.</summary>
    public static string GlamourerJsonKey(this EquipSlot slot) => slot.ToGlamourer().ToString();

    /// <summary>Las armas no se pueden vestir con cualquier objeto: dependen del trabajo del personaje.</summary>
    public static bool IsWeapon(this EquipSlot slot) => slot is EquipSlot.MainHand or EquipSlot.OffHand;
}
