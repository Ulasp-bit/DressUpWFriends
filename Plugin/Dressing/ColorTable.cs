using System.Numerics;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>
/// La tabla de colores de un material, tal como el juego la tiene en la tarjeta gráfica:
/// una textura pequeña de números "Half" (16 bits). Cada fila de la textura es una fila de color.
///
/// Dawntrail: 32 filas × 32 valores (8 píxeles × 4 canales). Materiales antiguos ("legacy"): 16 × 16.
/// En ambos, diffuse = [0..2], specular = [4..6] y emissive = [8..10]; Dawntrail añade roughness [16]
/// y metalness [18]. El juego guarda los colores al cuadrado; Glamourer (y nosotros) muestra la raíz.
/// </summary>
public sealed class ColorTable
{
    private ColorTable(bool isLegacy, IReadOnlyList<RowValues> rows)
    {
        IsLegacy = isLegacy;
        Rows = rows;
    }

    public bool IsLegacy { get; }
    public IReadOnlyList<RowValues> Rows { get; }

    /// <param name="data">Los valores de la textura, fila tras fila, sin relleno.</param>
    /// <param name="width">Ancho en píxeles (cada píxel son 4 valores).</param>
    public static ColorTable? Parse(ReadOnlySpan<Half> data, int width, int height)
    {
        var legacy = (width, height) switch
        {
            (8, 32) => false,
            (4, 16) => true,
            _ => (bool?)null,
        };
        if (legacy is null || data.Length < width * 4 * height) return null;

        var stride = width * 4;
        var rows = new RowValues[height];
        for (var i = 0; i < height; i++)
        {
            var r = data.Slice(i * stride, stride);
            rows[i] = new RowValues(
                Root(r, 0), Root(r, 4), Root(r, 8),
                legacy.Value ? float.NaN : (float)r[16],
                legacy.Value ? float.NaN : (float)r[18]);
        }
        return new ColorTable(legacy.Value, rows);
    }

    /// <summary>
    /// Copia de la textura cruda con el diffuse y el emissive de una fila cambiados (valores tal cual van
    /// a la GPU, sin elevar al cuadrado). Lo usa la mirilla para pintar la fila sin tocar Glamourer.
    /// </summary>
    public static Half[] WithRowColors(Half[] data, int width, int row, Vector3 diffuse, Vector3 emissive)
    {
        var copy = (Half[])data.Clone();
        var stride = width * 4;
        var at = row * stride;
        if (row < 0 || at + stride > copy.Length) return copy;

        copy[at + 0] = (Half)diffuse.X; copy[at + 1] = (Half)diffuse.Y; copy[at + 2] = (Half)diffuse.Z;
        copy[at + 8] = (Half)emissive.X; copy[at + 9] = (Half)emissive.Y; copy[at + 10] = (Half)emissive.Z;
        return copy;
    }

    /// <summary>
    /// Copia de la textura cruda con una fila completa reemplazada por estos valores (los colores se
    /// elevan al cuadrado, como los guarda el juego). Roughness/metalness en NaN, o en material antiguo,
    /// no se tocan. Sirve para ver al momento el color que se está arrastrando, sin pasar por Glamourer.
    /// </summary>
    public static Half[] WithRow(Half[] data, int width, int row, RowValues values, bool legacy)
    {
        var copy = (Half[])data.Clone();
        var stride = width * 4;
        var at = row * stride;
        if (row < 0 || at + stride > copy.Length) return copy;

        WriteSquared(copy, at + 0, values.Diffuse);
        WriteSquared(copy, at + 4, values.Specular);
        WriteSquared(copy, at + 8, values.Emissive);
        if (!legacy && stride > 18)
        {
            if (!float.IsNaN(values.Roughness)) copy[at + 16] = (Half)values.Roughness;
            if (!float.IsNaN(values.Metalness)) copy[at + 18] = (Half)values.Metalness;
        }
        return copy;
    }

    private static void WriteSquared(Half[] data, int at, Vector3 color)
    {
        data[at] = (Half)Square(color.X);
        data[at + 1] = (Half)Square(color.Y);
        data[at + 2] = (Half)Square(color.Z);
    }

    private static float Square(float v) => v < 0 ? -v * v : v * v;

    private static Vector3 Root(ReadOnlySpan<Half> r, int at) => new(Root((float)r[at]), Root((float)r[at + 1]), Root((float)r[at + 2]));

    // Igual que Glamourer: los negativos conservan el signo.
    private static float Root(float v) => v < 0 ? -MathF.Sqrt(-v) : MathF.Sqrt(v);
}
