namespace DressUpWFriends.Plugin.Windows;

// Para las flechas en un combobox cerrado: el elemento anterior (-1) o siguiente (+1) al actual.
// En los extremos no da la vuelta (null = no cambiar). Si el actual no está en la lista, bajar
// empieza por el primero y subir por el último.
public static class ListStep
{
    public static T? Next<T>(IReadOnlyList<T> list, Func<T, bool> isCurrent, int direction) where T : class
    {
        if (direction == 0 || list.Count == 0) return null;
        var at = -1;
        for (var i = 0; i < list.Count; i++)
            if (isCurrent(list[i])) { at = i; break; }
        if (at < 0) return direction > 0 ? list[0] : list[^1];
        var next = at + Math.Sign(direction);
        return next >= 0 && next < list.Count ? list[next] : null;
    }
}
