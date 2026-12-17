using Glamourer.Api.Enums;

namespace DressUpWFriends.Plugin.Dressing;

// Los 12 espacios de equipo que se pueden vestir.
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

// Cómo se llama cada espacio en cada sistema: el texto que ve el jugador, el enum de Glamourer
// y la clave que usa Glamourer en su JSON de estado. Tenerlo en un solo lugar evita que un
// espacio se mapee distinto en dos sitios.
public static class EquipSlots
{
    public static readonly EquipSlot[] All = Enum.GetValues<EquipSlot>();

    // Orden en que se muestran en la ventana (como en el menú de personaje del juego).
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

    // La "prenda" vacía de Glamourer para ese espacio (uint.MaxValue - 128 - índice del espacio en su
    // enum; los dos anillos comparten el del derecho). Las armas no pueden quedar vacías: null.
    public static ulong? NothingId(this EquipSlot slot) => slot switch
    {
        EquipSlot.Head => uint.MaxValue - 128u - 3,
        EquipSlot.Body => uint.MaxValue - 128u - 4,
        EquipSlot.Hands => uint.MaxValue - 128u - 5,
        EquipSlot.Legs => uint.MaxValue - 128u - 7,
        EquipSlot.Feet => uint.MaxValue - 128u - 8,
        EquipSlot.Ears => uint.MaxValue - 128u - 9,
        EquipSlot.Neck => uint.MaxValue - 128u - 10,
        EquipSlot.Wrists => uint.MaxValue - 128u - 11,
        EquipSlot.RightRing or EquipSlot.LeftRing => uint.MaxValue - 128u - 12,
        _ => null,
    };

    public static bool IsNothing(this EquipSlot slot, ulong itemId) => slot.NothingId() == itemId;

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

    // Clave del espacio dentro de "Equipment" en el JSON de estado de Glamourer.
    public static string GlamourerJsonKey(this EquipSlot slot) => slot.ToGlamourer().ToString();

    // Las armas no se pueden vestir con cualquier objeto: dependen del trabajo del personaje.
    public static bool IsWeapon(this EquipSlot slot) => slot is EquipSlot.MainHand or EquipSlot.OffHand;
}
