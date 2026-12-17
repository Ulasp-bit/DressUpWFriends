using System.Numerics;
using DressUpWFriends.Plugin.Dressing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class AdvancedDyeTests
{
    [Theory]
    // Llave de Glamourer: tipo << 24 | espacio << 16 | material << 8 | fila. Tipo 1 = cuerpo, 2 = arma, 3 = escudo.
    [InlineData(EquipSlot.Head, 0, 0, "01000000")]
    [InlineData(EquipSlot.Body, 2, 5, "01010205")]
    [InlineData(EquipSlot.Legs, 0, 31, "0103001F")]
    [InlineData(EquipSlot.LeftRing, 9, 1, "01090901")]
    [InlineData(EquipSlot.MainHand, 1, 3, "02000103")]
    [InlineData(EquipSlot.OffHand, 0, 0, "03000000")]
    public void Keys_match_glamourer_format(EquipSlot slot, byte material, byte row, string expected)
    {
        Assert.Equal(expected, new MaterialRow(slot, material, row).KeyHex);
    }

    [Theory]
    [InlineData(0, "1A")]
    [InlineData(1, "1B")]
    [InlineData(2, "2A")]
    [InlineData(31, "16B")]
    public void Row_names_use_glamourer_pairs(byte row, string expected) =>
        Assert.Equal(expected, MaterialRow.RowName(row));

    [Fact]
    public void Apply_json_contains_only_materials_with_colors()
    {
        var row = new MaterialRow(EquipSlot.Body, 1, 4);
        var json = AdvancedDyeJson.Apply(new Dictionary<MaterialRow, RowValues>
        {
            [row] = new(new Vector3(1f, 0.5f, 0f), new Vector3(0.2f), Vector3.Zero),
        });

        Assert.Equal(1, json["FileVersion"]!.Value<int>());
        Assert.Null(json["Equipment"]);
        var entry = (JObject)json["Materials"]![row.KeyHex]!;
        Assert.True(entry["Enabled"]!.Value<bool>());
        Assert.False(entry["Revert"]!.Value<bool>());
        Assert.Equal(1f, entry["DiffuseR"]!.Value<float>());
        Assert.Equal(0.5f, entry["DiffuseG"]!.Value<float>());
        Assert.Equal(0.2f, entry["SpecularB"]!.Value<float>());
        Assert.Equal(0f, entry["EmissiveR"]!.Value<float>());
        // Sin valores numéricos: Glamourer conserva los originales de la fila.
        Assert.Null(entry["Gloss"]);
        Assert.Null(entry["Roughness"]);
    }

    [Fact]
    public void Revert_json_marks_rows_to_go_back_to_the_game_value()
    {
        var a = new MaterialRow(EquipSlot.Body, 0, 0);
        var b = new MaterialRow(EquipSlot.Feet, 1, 2);
        var materials = (JObject)AdvancedDyeJson.Revert([a, b])["Materials"]!;

        Assert.Equal(2, materials.Count);
        foreach (var key in new[] { a.KeyHex, b.KeyHex })
        {
            Assert.True(materials[key]!["Revert"]!.Value<bool>());
            Assert.True(materials[key]!["Enabled"]!.Value<bool>()); // si no, Glamourer lo ignora
        }
    }

    [Fact]
    public void Reads_rows_back_from_a_glamourer_state()
    {
        var state = JObject.Parse("""
        {
          "Materials": {
            "01010205": { "Enabled": true, "Revert": false, "DiffuseR": 0.1, "DiffuseG": 0.2, "DiffuseB": 0.3,
                          "SpecularR": 1, "SpecularG": 1, "SpecularB": 1, "EmissiveR": 0, "EmissiveG": 0, "EmissiveB": 0.5 },
            "02000103": { "Enabled": false, "DiffuseR": 1 },
            "01010206": { "Enabled": true, "Revert": true },
            "nonsense": { "Enabled": true },
            "FF000000": { "Enabled": true }
          }
        }
        """);

        var rows = AdvancedDyeJson.Read(state);

        var only = Assert.Single(rows);
        Assert.Equal(new MaterialRow(EquipSlot.Body, 2, 5), only.Key);
        Assert.Equal(new Vector3(0.1f, 0.2f, 0.3f), only.Value.Diffuse);
        Assert.Equal(0.5f, only.Value.Emissive.Z);
    }

    [Fact]
    public void Reading_a_state_without_materials_gives_nothing()
    {
        Assert.Empty(AdvancedDyeJson.Read(null));
        Assert.Empty(AdvancedDyeJson.Read(new JObject()));
    }
}

public class AdvancedDyeNumbersTests
{
    [Fact]
    public void Roughness_and_metalness_are_written_only_when_set()
    {
        var row = new MaterialRow(EquipSlot.Body, 0, 0);
        var withNumbers = new RowValues(System.Numerics.Vector3.One, System.Numerics.Vector3.One, System.Numerics.Vector3.Zero, 0.2f, 1f);
        var entry = (Newtonsoft.Json.Linq.JObject)AdvancedDyeJson.Apply(new Dictionary<MaterialRow, RowValues> { [row] = withNumbers })["Materials"]![row.KeyHex]!;
        Assert.Equal(0.2f, entry["Roughness"]!.Value<float>());
        Assert.Equal(1f, entry["Metalness"]!.Value<float>());
    }

    [Fact]
    public void Legacy_rows_are_marked_as_legacy()
    {
        var row = new MaterialRow(EquipSlot.Body, 0, 0);
        var json = AdvancedDyeJson.Apply(new Dictionary<MaterialRow, RowValues> { [row] = RowValues.Neutral }, legacy: true);
        Assert.Equal("Legacy", json["Materials"]![row.KeyHex]!["Mode"]!.Value<string>());
    }

    [Fact]
    public void Reads_roughness_and_metalness_back()
    {
        var state = Newtonsoft.Json.Linq.JObject.Parse("""
        { "Materials": { "01010000": { "Enabled": true, "Roughness": 0.3, "Metalness": 0.9 } } }
        """);
        var v = Assert.Single(AdvancedDyeJson.Read(state)).Value;
        Assert.Equal(0.3f, v.Roughness, 3);
        Assert.Equal(0.9f, v.Metalness, 3);
    }
}

public class AdvancedDyeTemplateTests
{
    [Fact]
    public void Materials_are_sent_inside_the_current_state_so_glamourer_gets_a_complete_design()
    {
        var state = Newtonsoft.Json.Linq.JObject.Parse("""
        { "FileVersion": 1, "Equipment": { "Body": { "ItemId": 5 } }, "Customize": { "Race": { "Value": 1 } },
          "Materials": { "01000000": { "Enabled": true, "DiffuseR": 1 } } }
        """);
        var row = new MaterialRow(EquipSlot.Feet, 0, 3);
        var design = AdvancedDyeJson.Apply(new Dictionary<MaterialRow, RowValues> { [row] = RowValues.Neutral });

        var merged = AdvancedDyeJson.OnTopOf(design, state);

        Assert.NotNull(merged["Equipment"]);
        Assert.NotNull(merged["Customize"]);
        var materials = (Newtonsoft.Json.Linq.JObject)merged["Materials"]!;
        Assert.Single(materials);                 // solo nuestras filas, no las que ya tenía el estado
        Assert.NotNull(materials[row.KeyHex]);
        Assert.NotNull(state["Materials"]!["01000000"]); // el estado original no se modifica
    }

    [Fact]
    public void Without_a_state_the_design_is_sent_as_is()
    {
        var design = AdvancedDyeJson.Revert([new MaterialRow(EquipSlot.Body, 0, 0)]);
        Assert.Same(design, AdvancedDyeJson.OnTopOf(design, null));
    }
}
