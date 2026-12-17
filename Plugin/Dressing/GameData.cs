using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>
/// Llena los catálogos con los datos del propio juego (hojas Item y Stain), que Dalamud lee con Lumina.
/// La hoja Item tiene decenas de miles de filas: por eso se carga una sola vez y en segundo plano.
/// </summary>
public static class GameData
{
    public static ItemCatalog LoadItems(IDataManager data)
    {
        var items = new List<CatalogItem>();
        foreach (var row in data.GetExcelSheet<Item>())
        {
            if (row.ModelMain == 0 || !row.EquipSlotCategory.IsValid) continue; // sin modelo: no se ve puesto
            var slots = SlotsOf(row.EquipSlotCategory.Value);
            if (slots.Count == 0) continue;
            var name = row.Name.ExtractText();
            if (string.IsNullOrWhiteSpace(name)) continue;
            items.Add(new CatalogItem(row.RowId, name, slots, row.DyeCount, row.Icon));
        }
        return new ItemCatalog(items);
    }

    public static DyeCatalog LoadDyes(IDataManager data)
    {
        var dyes = new List<Dye>();
        foreach (var row in data.GetExcelSheet<Stain>())
        {
            var name = row.Name.ExtractText();
            if (row.RowId is 0 or > byte.MaxValue || string.IsNullOrWhiteSpace(name)) continue;
            dyes.Add(new Dye((byte)row.RowId, name, row.Color, row.Shade, row.SubOrder));
        }
        return new DyeCatalog(dyes);
    }

    /// <summary>
    /// En la hoja EquipSlotCategory, un valor 1 indica el espacio que ocupa la prenda (y -1 los que
    /// bloquea, como las piernas en un traje completo). Solo nos interesa dónde se pone.
    /// </summary>
    private static HashSet<EquipSlot> SlotsOf(EquipSlotCategory c)
    {
        var slots = new HashSet<EquipSlot>();
        if (c.MainHand > 0) slots.Add(EquipSlot.MainHand);
        if (c.OffHand > 0) slots.Add(EquipSlot.OffHand);
        if (c.Head > 0) slots.Add(EquipSlot.Head);
        if (c.Body > 0) slots.Add(EquipSlot.Body);
        if (c.Gloves > 0) slots.Add(EquipSlot.Hands);
        if (c.Legs > 0) slots.Add(EquipSlot.Legs);
        if (c.Feet > 0) slots.Add(EquipSlot.Feet);
        if (c.Ears > 0) slots.Add(EquipSlot.Ears);
        if (c.Neck > 0) slots.Add(EquipSlot.Neck);
        if (c.Wrists > 0) slots.Add(EquipSlot.Wrists);
        // Los anillos sirven en cualquier mano.
        if (c.FingerL > 0 || c.FingerR > 0) { slots.Add(EquipSlot.RightRing); slots.Add(EquipSlot.LeftRing); }
        return slots;
    }
}
