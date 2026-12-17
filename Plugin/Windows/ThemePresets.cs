using System.Numerics;

namespace DressUpWFriends.Plugin.Windows;

/// <summary>Los colores de un tema. Verde/amarillo/rojo de estado son los mismos salvo en temas claros (más oscuros para leerse).</summary>
public sealed record ThemePalette(
    string Name,
    Vector4 Background,
    Vector4 ChildBg,
    Vector4 Panel,
    Vector4 PanelHover,
    Vector4 PanelActive,
    Vector4 Border,
    Vector4 Header,
    Vector4 HeaderHover,
    Vector4 Accent,
    Vector4 AccentHover,
    Vector4 AccentActive,
    Vector4 AccentLight,
    Vector4 Text,
    Vector4 TextSoft,
    Vector4 OnAccent)
{
    public Vector4 Good { get; init; } = new(0x63 / 255f, 0xC5 / 255f, 0x99 / 255f, 1f);
    public Vector4 Warn { get; init; } = new(0xE0 / 255f, 0xAF / 255f, 0x68 / 255f, 1f);
    public Vector4 Bad { get; init; } = new(0xF7 / 255f, 0x76 / 255f, 0x8E / 255f, 1f);
}

/// <summary>
/// Temas para elegir en los ajustes: casi todos oscuros, y Pastel Pink claro (fondo blanco). Cada uno con su acento.
/// Sin nada de ImGui aquí, para poder probarlos.
/// </summary>
public static class ThemePresets
{
    private static Vector4 C(uint rgb) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);

    private static ThemePalette P(string name, uint bg, uint child, uint panel, uint hover, uint active, uint border,
        uint header, uint headerHover, uint accent, uint accentHover, uint accentActive, uint light, uint text, uint soft, uint onAccent) =>
        new(name, C(bg), C(child), C(panel), C(hover), C(active), C(border), C(header), C(headerHover),
            C(accent), C(accentHover), C(accentActive), C(light), C(text), C(soft), C(onAccent));

    /// <summary>El de la terminal del usuario ("Morado Cyberpunk").</summary>
    public static readonly ThemePalette Default = P("Morado Cyberpunk",
        0x0D0511, 0x140A1B, 0x1A0F24, 0x2A1A3D, 0x5A189A, 0x3B2A52, 0x2E1650, 0x3D1D6B,
        0x9D4EDD, 0xB06BE6, 0x7B2FBF, 0xC77DFF, 0xE0AAFF, 0x9A86B3, 0x150F22);

    public static readonly IReadOnlyList<ThemePalette> All =
    [
        Default,
        // Claro: fondo blanco rosado, texto oscuro; los títulos ("acento claro") van en rosa fuerte para leerse.
        P("Pastel Pink",
            0xFFF6F9, 0xFFFFFF, 0xFBE4ED, 0xF7D3E1, 0xF2B8CE, 0xECC5D5, 0xFADDE8, 0xF5CCDC,
            0xEC77A8, 0xF190B9, 0xD95C92, 0xC4467B, 0x4A2A38, 0x977283, 0xFFFFFF) with
        {
            Good = C(0x2E9466), Warn = C(0xA86A12), Bad = C(0xD13B57),
        },
        P("Lavender Dream",
            0x15131D, 0x110F18, 0x221F2E, 0x302B42, 0x5B4B8A, 0x403957, 0x2F2847, 0x3B3259,
            0xB9A3FF, 0xCBB9FF, 0x9E85F0, 0xD9CCFF, 0xEDE8FF, 0xA49DBA, 0x1A1530),
        P("Crimson",
            0x120708, 0x0E0506, 0x221012, 0x33171A, 0x7A1C24, 0x4A2226, 0x3A1418, 0x4D1A20,
            0xE0404F, 0xEC5E6B, 0xB82E3B, 0xFF8A94, 0xF6D9DB, 0xA88A8D, 0x1A0507),
        P("Forest",
            0x08110C, 0x060D09, 0x102017, 0x173022, 0x1E6B42, 0x24402F, 0x143A26, 0x1A4A31,
            0x4CC38A, 0x6AD3A0, 0x35A06D, 0x9BE8C0, 0xDDF5E8, 0x8CAA9A, 0x06140C),
        P("Ocean",
            0x070C16, 0x050A12, 0x0F1828, 0x16233A, 0x1F4C8A, 0x22324D, 0x132A4A, 0x18355D,
            0x5AA9F0, 0x7ABCF4, 0x3E8DD6, 0x9FD0FF, 0xDCEBFB, 0x8A9BB3, 0x06101E),
        P("Sunset",
            0x140B06, 0x100804, 0x24140B, 0x341D10, 0x8A4A1A, 0x4A2C18, 0x40220F, 0x522C14,
            0xF29A4A, 0xF6B06E, 0xD67D2E, 0xFFC48F, 0xFBE7D6, 0xB39A86, 0x1E0F05),
        P("Mint Ice",
            0x08131A, 0x060F15, 0x0F212B, 0x16303D, 0x1C6470, 0x234452, 0x153843, 0x1A4654,
            0x6FE3D4, 0x8EEBDF, 0x4CC7B7, 0xB4F5EC, 0xE0FAF6, 0x8FB1B3, 0x062026),
        P("Monochrome",
            0x121212, 0x0E0E0E, 0x1E1E1E, 0x2A2A2A, 0x4A4A4A, 0x333333, 0x2A2A2A, 0x363636,
            0xD0D0D0, 0xE5E5E5, 0xB0B0B0, 0xF0F0F0, 0xEAEAEA, 0x9A9A9A, 0x111111),
    ];

    /// <summary>El tema con ese nombre (sin importar mayúsculas); si no existe, el de por defecto.</summary>
    public static ThemePalette Get(string? name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Default;
}
