using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

/// <summary>Textos y cálculos de la ventana que no dependen del juego (así se pueden probar).</summary>
public static class UiText
{
    /// <summary>Por defecto el mensaje dura 6 s: completo 4 s y se desvanece en los 2 últimos.</summary>
    public const double DefaultMessageSeconds = 6;
    private const double FadeSeconds = 2;

    /// <summary>¿Están todos los plugins que hacen falta? y el texto para el chip de la cabecera.</summary>
    public static (bool AllOk, string Summary) StatusSummary(IReadOnlyList<IpcStatus> statuses)
    {
        var missing = statuses.Where(s => !s.Available).Select(s => s.Plugin).ToList();
        return missing.Count == 0
            ? (true, "All required plugins are ready.")
            : (false, $"Missing: {string.Join(", ", missing)}");
    }

    /// <summary>Opacidad del último mensaje: 1 al principio, 0 cuando ya se fue. Sin "shown" aún no se ha visto: 1.</summary>
    public static float MessageAlpha(DateTime? shown, DateTime now, double seconds = DefaultMessageSeconds)
    {
        if (shown is not { } start) return 1f;
        var full = Math.Max(1, seconds - FadeSeconds);     // al menos 1 s completo
        var gone = Math.Max(full, seconds);
        var elapsed = (now - start).TotalSeconds;
        if (elapsed <= full) return 1f;
        if (elapsed >= gone) return 0f;
        return (float)(1 - (elapsed - full) / (gone - full));
    }

    /// <summary>Lo que te deja cambiar tu pareja, en palabras ("gear, dyes" o "nothing").</summary>
    public static string Allows(Permissions p)
    {
        var list = new[] { ("gear", p.Gear), ("dyes", p.Dyes), ("mods", p.Mods), ("body", p.Body) }
            .Where(x => x.Item2).Select(x => x.Item1).ToList();
        return list.Count == 0 ? "nothing" : string.Join(", ", list);
    }
}
