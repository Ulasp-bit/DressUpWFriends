using DressUpWFriends.Plugin.Dressing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class GlamourerStateReaderTests
{
    [Fact]
    public void Reads_items_and_both_dyes_per_slot()
    {
        var state = JObject.Parse("""
        {
          "Equipment": {
            "Head":    { "ItemId": 1234, "Stain": 5, "Stain2": 0, "Apply": true },
            "Body":    { "ItemId": 5678, "Stain": 36, "Stain2": 1, "Apply": true },
            "RFinger": { "ItemId": 42, "Stain": 0, "Stain2": 0, "Apply": true }
          }
        }
        """);

        var worn = GlamourerStateReader.ReadEquipment(state);

        Assert.Equal(new WornItem(1234, 5, 0), worn[EquipSlot.Head]);
        Assert.Equal(new WornItem(5678, 36, 1), worn[EquipSlot.Body]);
        Assert.Equal(new WornItem(42, 0, 0), worn[EquipSlot.RightRing]);
        Assert.Equal(3, worn.Count);
    }

    [Fact]
    public void Malformed_or_missing_data_is_skipped_without_throwing()
    {
        var state = JObject.Parse("""
        {
          "Equipment": {
            "Head": { "ItemId": "not a number" },
            "Body": "nope",
            "Legs": { "ItemId": 7, "Stain": 999, "Stain2": -3 }
          }
        }
        """);

        var worn = GlamourerStateReader.ReadEquipment(state);

        Assert.Equal([EquipSlot.Legs], worn.Keys);
        Assert.Equal(new WornItem(7, 0, 0), worn[EquipSlot.Legs]); // tintes fuera de rango → sin tinte
    }

    [Fact]
    public void Null_state_gives_empty_result()
    {
        Assert.Empty(GlamourerStateReader.ReadEquipment(null));
        Assert.Empty(GlamourerStateReader.ReadEquipment(new JObject()));
    }

    [Fact]
    public void Every_slot_maps_to_a_distinct_glamourer_key()
    {
        var keys = EquipSlots.All.Select(s => s.GlamourerJsonKey()).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.DoesNotContain("Unknown", keys);
    }
}
