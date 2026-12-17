using System.Numerics;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>Un tinte del juego. Id 0 = sin tinte.</summary>
/// <param name="Rgb">Color como 0xRRGGBB (así viene en la hoja Stain del juego).</param>
/// <param name="Shade">Grupo de color del juego (rojos, azules...), para ordenarlos como en el juego.</param>
public sealed record Dye(byte Id, string Name, uint Rgb, byte Shade, byte SubOrder)
{
    public static readonly Dye None = new(0, "No dye", 0, 0, 0);

    public Vector4 Color => new(((Rgb >> 16) & 0xFF) / 255f, ((Rgb >> 8) & 0xFF) / 255f, (Rgb & 0xFF) / 255f, 1f);
}

public sealed class DyeCatalog
{
    private readonly Dictionary<byte, Dye> byId;

    public DyeCatalog(IEnumerable<Dye> dyes)
    {
        All = dyes.Where(d => d.Id != 0)
                  .OrderBy(d => d.Shade).ThenBy(d => d.SubOrder).ThenBy(d => d.Id)
                  .Prepend(Dye.None)
                  .ToList();
        byId = All.ToDictionary(d => d.Id);
    }

    /// <summary>Todos los tintes, con "sin tinte" primero y el resto ordenado como en el juego.</summary>
    public IReadOnlyList<Dye> All { get; }

    /// <summary>Un tinte por id; si no existe (datos raros) se trata como "sin tinte".</summary>
    public Dye Get(byte id) => byId.GetValueOrDefault(id, Dye.None);

    public IReadOnlyList<Dye> Search(string? query) =>
        string.IsNullOrWhiteSpace(query)
            ? All
            : All.Where(d => d.Name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
}
