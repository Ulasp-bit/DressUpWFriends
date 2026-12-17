using System.IO.Compression;
using System.Text;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>
/// Lee el texto que Glamourer usa para compartir un look (base64 de un JSON comprimido con GZip y un
/// byte de versión). Así se sabe qué lleva tu pareja sin preguntarle a Glamourer en tu PC (donde su
/// estado puede estar bloqueado por otro plugin, como Mare).
/// </summary>
public static class GlamourerShare
{
    private const int MaxJsonBytes = 1024 * 1024;

    public static JObject? Decode(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        byte[] raw;
        try { raw = Convert.FromBase64String(base64); }
        catch (FormatException) { return null; }

        // El byte de versión puede ir dentro de lo comprimido o antes; se prueban las dos formas.
        return Parse(Unzip(raw, 0)) ?? (raw.Length > 1 ? Parse(Unzip(raw, 1)) : null);
    }

    private static byte[]? Unzip(byte[] data, int offset)
    {
        try
        {
            using var input = new MemoryStream(data, offset, data.Length - offset);
            using var zip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = zip.Read(buffer)) > 0)
            {
                if (output.Length + read > MaxJsonBytes) return null; // nada de "bombas" de compresión
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            return null;
        }
    }

    private static JObject? Parse(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        var start = bytes[0] == (byte)'{' ? 0 : 1; // saltar el byte de versión si está dentro
        try { return JObject.Parse(Encoding.UTF8.GetString(bytes, start, bytes.Length - start)); }
        catch (Exception) { return null; }
    }
}
