using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

/// <summary>Textos y cálculos de la ventana que no dependen del juego (así se pueden probar).</summary>
public static class UiText
{
    /// <summary>El mensaje se ve completo 4 s y se desvanece hasta los 6 s.</summary>
    private const double FullSeconds = 4, GoneSeconds = 6;

    /// <summary>¿Están todos los plugins que hacen falta? y el texto para el chip de la cabecera.</summary>
    public static (bool AllOk, string Summary) StatusSummary(IReadOnlyList<IpcStatus> statuses)
    {
        var missing = statuses.Where(s => !s.Available).Select(s => s.Plugin).ToList();
        return missing.Count == 0
            ? (true, "All required plugins are ready.")
            : (false, $"Missing: {string.Join(", ", missing)}");
    }

    /// <summary>Opacidad del último mensaje: 1 al principio, 0 cuando ya se fue. Sin "shown" aún no se ha visto: 1.</summary>
    public static float MessageAlpha(DateTime? shown, DateTime now)
    {
        if (shown is not { } start) return 1f;
        var seconds = (now - start).TotalSeconds;
        if (seconds <= FullSeconds) return 1f;
        if (seconds >= GoneSeconds) return 0f;
        return (float)(1 - (seconds - FullSeconds) / (GoneSeconds - FullSeconds));
    }

    /// <summary>Lo que te deja cambiar tu pareja, en palabras ("gear, dyes" o "nothing").</summary>
    public static string Allows(Permissions p)
    {
        var list = new[] { ("gear", p.Gear), ("dyes", p.Dyes), ("mods", p.Mods), ("body", p.Body) }
            .Where(x => x.Item2).Select(x => x.Item1).ToList();
        return list.Count == 0 ? "nothing" : string.Join(", ", list);
    }
}
