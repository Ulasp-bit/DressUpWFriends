namespace DressUpWFriends.Plugin.Dressing;

/// <summary>Un grupo de opciones de un mod de Penumbra.</summary>
/// <param name="IsSingle">true = "elige uno"; false = se pueden marcar varias.</param>
public sealed record ModOptionGroup(string Name, IReadOnlyList<string> Options, bool IsSingle);

/// <summary>
/// Las opciones elegidas para un mod. Solo acepta grupos y opciones que el mod tiene de verdad,
/// así que lo que se mande a Penumbra siempre es válido.
/// </summary>
public sealed class ModOptionSelection
{
    private readonly IReadOnlyList<ModOptionGroup> groups;
    private readonly Dictionary<string, List<string>> selected = [];

    public ModOptionSelection(IReadOnlyList<ModOptionGroup> groups, IReadOnlyDictionary<string, List<string>> current)
    {
        this.groups = groups;
        foreach (var group in groups)
        {
            var chosen = current.TryGetValue(group.Name, out var list)
                ? group.Options.Where(list.Contains).ToList()  // en el orden del mod, sin desconocidas
                : [];
            if (group.IsSingle)
                chosen = chosen.Count > 0 ? [chosen[0]] : group.Options.Take(1).ToList();
            selected[group.Name] = chosen;
        }
    }

    public IReadOnlyList<ModOptionGroup> Groups => groups;

    public IReadOnlyList<string> Selected(string group) => selected.TryGetValue(group, out var list) ? list : [];

    /// <summary>Elige la opción de un grupo "elige uno".</summary>
    public void Select(string groupName, string option)
    {
        if (Find(groupName) is { IsSingle: true } g && g.Options.Contains(option))
            selected[groupName] = [option];
    }

    /// <summary>Marca o desmarca una opción de un grupo de varias.</summary>
    public void Toggle(string groupName, string option, bool on)
    {
        if (Find(groupName) is not { IsSingle: false } g || !g.Options.Contains(option)) return;
        var now = selected[groupName].ToHashSet();
        if (on) now.Add(option); else now.Remove(option);
        selected[groupName] = g.Options.Where(now.Contains).ToList();
    }

    /// <summary>En el formato que pide Penumbra para los ajustes temporales.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ToSettings() =>
        selected.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.ToList());

    private ModOptionGroup? Find(string name) => groups.FirstOrDefault(g => g.Name == name);
}
