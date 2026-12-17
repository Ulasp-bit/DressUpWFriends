using DressUpWFriends.Plugin.Dressing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class LookDesignTests
{
    private static JObject State() => JObject.Parse("""
        {
          "FileVersion": 1,
          "Equipment": { "Body": { "ItemId": 42, "Stain": 3, "Apply": true, "ApplyStain": true } },
          "Customize": { "ModelId": 0, "Race": { "Value": 1, "Apply": true }, "Height": { "Value": 50, "Apply": true } },
          "Parameters": { "SkinDiffuse": { "Red": 1, "Green": 1, "Blue": 1, "Apply": true } },
          "Materials": { "0000": { "Revert": false, "Enabled": true } }
        }
        """);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Options =
        new Dictionary<string, IReadOnlyList<string>> { ["Color"] = ["Red"], ["Extras"] = ["Bow", "Gloves"] };

    [Fact]
    public void Keeps_the_outfit_and_marks_it_as_a_design()
    {
        var design = LookDesign.Build(State(), "My look", []);

        Assert.Equal(2, (int)design["FileVersion"]!);
        Assert.Equal("My look", (string?)design["Name"]);
        Assert.True(Guid.TryParse((string?)design["Identifier"], out var id) && id != Guid.Empty);
        // Los tres campos que Glamourer exige para aceptar el diseño.
        Assert.Equal(JTokenType.Date, design["CreationDate"]!.Type);
        Assert.Equal(42, (int)design["Equipment"]!["Body"]!["ItemId"]!);
        Assert.True((bool)design["Equipment"]!["Body"]!["Apply"]!);
        Assert.NotNull(design["Materials"]!["0000"]);
    }

    [Fact]
    public void Face_and_body_are_not_applied()
    {
        var design = LookDesign.Build(State(), "x", []);

        Assert.False((bool)design["Customize"]!["Race"]!["Apply"]!);
        Assert.False((bool)design["Customize"]!["Height"]!["Apply"]!);
        Assert.False((bool)design["Parameters"]!["SkinDiffuse"]!["Apply"]!);
    }

    [Fact]
    public void Mods_are_saved_with_their_options()
    {
        var design = LookDesign.Build(State(), "x", [("Dress Dir", "Dress", Options, 1_000_002)]);

        var mod = (JObject)((JArray)design["Mods"]!).Single();
        Assert.Equal("Dress", (string?)mod["Name"]);
        Assert.Equal("Dress Dir", (string?)mod["Directory"]);
        Assert.True((bool)mod["Enabled"]!);
        Assert.Equal(1_000_002, (int)mod["Priority"]!);
        Assert.Equal(["Red"], mod["Settings"]!["Color"]!.Values<string>());
        Assert.Equal(["Bow", "Gloves"], mod["Settings"]!["Extras"]!.Values<string>());
    }

    [Fact]
    public void Does_not_change_the_state_it_was_given()
    {
        var state = State();
        LookDesign.Build(state, "x", [("d", "n", Options, 1)]);

        Assert.True((bool)state["Customize"]!["Race"]!["Apply"]!);
        Assert.Null(state["Mods"]);
    }

    // Body (0101...) con dos filas; Legs (0103...) con una. Body lleva ahora la prenda 42 (State()).
    private static JObject StateWithDyes()
    {
        var state = State();
        state["Equipment"]!["Legs"] = new JObject { ["ItemId"] = 77, ["Apply"] = true };
        state["Materials"] = new JObject
        {
            ["0101021E"] = new JObject { ["Enabled"] = true },
            ["0101031E"] = new JObject { ["Enabled"] = true },
            ["0103041E"] = new JObject { ["Enabled"] = true },
        };
        return state;
    }

    private static string[] Rows(JObject design) => ((JObject)design["Materials"]!).Properties().Select(p => p.Name).ToArray();

    [Fact]
    public void Advanced_dyes_of_an_item_you_no_longer_wear_are_not_saved()
    {
        // Antes de la sesión: Body era la prenda 10 (con sus tintes avanzados); tu pareja te puso la 42.
        var history = new LookDesign.DyeHistory(new Dictionary<EquipSlot, ulong> { [EquipSlot.Body] = 10, [EquipSlot.Legs] = 77 }, new Dictionary<MaterialRow, ulong>());
        var design = LookDesign.Build(StateWithDyes(), "x", [], history);

        Assert.Equal(["0103041E"], Rows(design)); // los de Legs siguen: es la misma prenda
    }

    [Fact]
    public void Advanced_dyes_put_on_the_current_item_are_saved()
    {
        var row = MaterialRow.FromKey(0x0101021E)!.Value;
        var history = new LookDesign.DyeHistory(new Dictionary<EquipSlot, ulong> { [EquipSlot.Body] = 10, [EquipSlot.Legs] = 77 },
            new Dictionary<MaterialRow, ulong> { [row] = 42 });

        Assert.Equal(["0101021E", "0103041E"], Rows(LookDesign.Build(StateWithDyes(), "x", [], history)));
    }

    [Fact]
    public void Advanced_dyes_put_on_an_item_you_changed_afterwards_are_not_saved()
    {
        var row = MaterialRow.FromKey(0x0101021E)!.Value;
        var history = new LookDesign.DyeHistory(new Dictionary<EquipSlot, ulong> { [EquipSlot.Body] = 42, [EquipSlot.Legs] = 77 },
            new Dictionary<MaterialRow, ulong> { [row] = 5 }); // se tiñó la prenda 5 y luego te pusieron la 42

        Assert.Equal(["0101031E", "0103041E"], Rows(LookDesign.Build(StateWithDyes(), "x", [], history)));
    }

    [Fact]
    public void Without_changes_in_the_session_all_advanced_dyes_stay()
    {
        var history = new LookDesign.DyeHistory(null, new Dictionary<MaterialRow, ulong>());
        Assert.Equal(3, Rows(LookDesign.Build(StateWithDyes(), "x", [], history)).Length);
    }
}