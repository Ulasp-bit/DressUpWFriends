using System.Globalization;

namespace DressUpWFriends.Plugin.Network;

/// <summary>Cómo va una tanda de archivos (recibiendo o enviando), para la barra de la notificación.</summary>
public readonly record struct TransferView(bool Active, bool Finished, float Progress, int Files, long Bytes);

/// <summary>
/// Convierte "quedan N archivos / M bytes" en un porcentaje hecho, respecto a lo más grande que se vio en
/// esta tanda (así, si llegan más mods a mitad, la barra baja pero nunca queda negativa). Avisa una sola
/// vez cuando la tanda termina, y la siguiente empieza de cero.
/// </summary>
public sealed class TransferProgress
{
    private int peakFiles;
    private long peakBytes;

    public TransferView Update(int files, long bytes)
    {
        if (files <= 0)
        {
            var finished = peakFiles > 0;
            peakFiles = 0;
            peakBytes = 0;
            return new TransferView(false, finished, finished ? 1f : 0f, 0, 0);
        }

        peakFiles = Math.Max(peakFiles, files);
        peakBytes = Math.Max(peakBytes, bytes);
        var progress = peakBytes > 0
            ? 1f - (float)bytes / peakBytes
            : 1f - (float)files / peakFiles;
        return new TransferView(true, false, Math.Clamp(progress, 0f, 1f), files, bytes);
    }

    /// <summary>"3 files left · 12.4 MB" (sin los MB si no se sabe el tamaño).</summary>
    public static string Describe(int files, long bytes)
    {
        var left = files == 1 ? "1 file left" : $"{files} files left";
        return bytes > 0
            ? $"{left} · {(bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture)} MB"
            : left;
    }
}
