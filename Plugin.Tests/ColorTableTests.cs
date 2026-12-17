using System.Numerics;
using DressUpWFriends.Plugin.Dressing;

namespace DressUpWFriends.Plugin.Tests;

public class ColorTableTests
{
    /// <summary>Textura de Dawntrail: 32 filas de 32 valores (8 píxeles × 4 canales).</summary>
    private static Half[] DawntrailTable()
    {
        var data = new Half[32 * 32];
        // Fila 1B (índice 1): el juego guarda los colores al cuadrado.
        var r = 1 * 32;
        data[r + 0] = (Half)0.25f; data[r + 1] = (Half)1f; data[r + 2] = (Half)0f;      // diffuse
        data[r + 4] = (Half)0.0625f; data[r + 5] = (Half)0.0625f; data[r + 6] = (Half)0.0625f; // specular
        data[r + 8] = (Half)0f; data[r + 9] = (Half)0f; data[r + 10] = (Half)0.25f;     // emissive
        data[r + 16] = (Half)0.5f;  // roughness
        data[r + 18] = (Half)1f;    // metalness
        return data;
    }

    [Fact]
    public void Parses_dawntrail_tables_and_undoes_the_squaring()
    {
        var table = ColorTable.Parse(DawntrailTable(), width: 8, height: 32)!;

        Assert.False(table.IsLegacy);
        Assert.Equal(32, table.Rows.Count);
        var row = table.Rows[1];
        Assert.Equal(new Vector3(0.5f, 1f, 0f), row.Diffuse);
        Assert.Equal(new Vector3(0.25f), row.Specular);
        Assert.Equal(new Vector3(0f, 0f, 0.5f), row.Emissive);
        Assert.Equal(0.5f, row.Roughness);
        Assert.Equal(1f, row.Metalness);
    }

    [Fact]
    public void Parses_legacy_tables_without_roughness_or_metalness()
    {
        var data = new Half[16 * 16];
        data[3 * 16 + 0] = (Half)1f;
        var table = ColorTable.Parse(data, width: 4, height: 16)!;

        Assert.True(table.IsLegacy);
        Assert.Equal(16, table.Rows.Count);
        Assert.Equal(1f, table.Rows[3].Diffuse.X);
        Assert.True(float.IsNaN(table.Rows[3].Roughness));
        Assert.True(float.IsNaN(table.Rows[3].Metalness));
    }

    [Theory]
    [InlineData(8, 16)]
    [InlineData(2, 32)]
    public void Rejects_unknown_sizes(int width, int height) =>
        Assert.Null(ColorTable.Parse(new Half[width * height * 4], width, height));

    [Fact]
    public void Rejects_short_data() => Assert.Null(ColorTable.Parse(new Half[10], 8, 32));

    [Fact]
    public void WithRowColors_paints_only_that_row_on_a_copy()
    {
        var original = DawntrailTable();
        var painted = ColorTable.WithRowColors(original, width: 8, row: 1, diffuse: new Vector3(1, 0, 0), emissive: new Vector3(0, 0.5f, 0));

        Assert.NotSame(original, painted);
        Assert.Equal((Half)0.25f, original[32 + 0]); // la original no se toca
        Assert.Equal((Half)1f, painted[32 + 0]);
        Assert.Equal((Half)0f, painted[32 + 1]);
        Assert.Equal((Half)0.5f, painted[32 + 9]);   // emissive G
        Assert.Equal((Half)0.0625f, painted[32 + 4]); // specular intacto
        Assert.Equal((Half)0.5f, painted[32 + 16]);   // roughness intacto
        Assert.Equal(original[0..32], painted[0..32]);  // otras filas intactas
        Assert.Equal(original[64..], painted[64..]);
    }

    [Fact]
    public void WithRow_writes_squared_colors_and_numbers_and_round_trips()
    {
        var values = new RowValues(new Vector3(0.5f, 1f, 0f), new Vector3(0.25f), new Vector3(0f, 0f, 0.5f), Roughness: 0.75f, Metalness: 0.5f);
        var painted = ColorTable.WithRow(new Half[32 * 32], width: 8, row: 3, values, legacy: false);

        Assert.Equal((Half)0.25f, painted[3 * 32 + 0]); // 0.5² — el juego guarda los colores al cuadrado
        Assert.Equal((Half)0.75f, painted[3 * 32 + 16]);
        Assert.Equal((Half)0.5f, painted[3 * 32 + 18]);
        Assert.Equal(values, ColorTable.Parse(painted, 8, 32)!.Rows[3]);
    }

    [Fact]
    public void WithRow_keeps_numbers_that_are_not_set_and_skips_them_in_legacy()
    {
        var original = DawntrailTable();
        var painted = ColorTable.WithRow(original, 8, row: 1, new RowValues(Vector3.One, Vector3.One, Vector3.One), legacy: false);
        Assert.Equal((Half)0.5f, painted[32 + 16]); // NaN = no tocar
        Assert.Equal((Half)1f, painted[32 + 18]);

        var legacy = ColorTable.WithRow(new Half[16 * 16], 4, row: 0, new RowValues(Vector3.One, Vector3.One, Vector3.One, 0.3f, 0.3f), legacy: true);
        Assert.Equal(16 * 16, legacy.Length);
        Assert.Equal((Half)1f, legacy[0]);
        Assert.Equal((Half)0f, legacy[16]); // sería la fila siguiente: no se toca
    }

    [Fact]
    public void WithRowColors_ignores_rows_out_of_range()
    {
        var original = DawntrailTable();
        Assert.Equal(original, ColorTable.WithRowColors(original, 8, row: 40, Vector3.One, Vector3.One));
    }
}
