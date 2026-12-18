using DressUpWFriends.Plugin.Dressing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

// Después de cambiar de clase, "Revert all" no debe intentar ponerte el arma de la clase anterior:
// en la foto de antes de tus cambios, las armas quedan sin aplicar y el resto igual.
public class StateWeaponsTests
{
    private static JObject State() => JObject.Parse("""
        {
          "Equipment": {
            "MainHand": { "ItemId": 100, "Stain": 1, "Stain2": 0, "Apply": true, "ApplyStain": true, "ApplyCrest": true },
            "OffHand":  { "ItemId": 200, "Stain": 0, "Stain2": 0, "Apply": true, "ApplyStain": true, "ApplyCrest": true },
            "Head":     { "ItemId": 300, "Stain": 2, "Stain2": 0, "Apply": true, "ApplyStain": true, "ApplyCrest": true }
          }
        }
        """);

    [Fact]
    public void Weapons_are_not_applied_but_gear_is()
    {
        var result = StateWeapons.WithoutWeapons(State());
        foreach (var slot in new[] { "MainHand", "OffHand" })
            foreach (var flag in new[] { "Apply", "ApplyStain", "ApplyCrest" })
                Assert.False(result["Equipment"]![slot]![flag]!.Value<bool>());
        Assert.True(result["Equipment"]!["Head"]!["Apply"]!.Value<bool>());
        Assert.True(result["Equipment"]!["Head"]!["ApplyStain"]!.Value<bool>());
    }

    [Fact]
    public void The_original_state_is_not_changed()
    {
        var state = State();
        StateWeapons.WithoutWeapons(state);
        Assert.True(state["Equipment"]!["MainHand"]!["Apply"]!.Value<bool>());
    }

    [Fact]
    public void A_state_without_equipment_is_left_alone() =>
        Assert.Equal("{}", StateWeapons.WithoutWeapons(new JObject()).ToString(Newtonsoft.Json.Formatting.None));
}
