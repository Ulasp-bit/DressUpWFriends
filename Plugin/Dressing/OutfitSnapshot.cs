namespace DressUpWFriends.Plugin.Dressing;

public enum RestoreResult
{
    Restored,
    NothingToRestore,
    Failed,
}

/// <summary>
/// Recuerda cómo estaba el personaje ANTES del primer cambio, para que "Revert all" vuelva
/// exactamente ahí (con su diseño de Glamourer, mods, etc.) en vez de dejarlo como sin Glamourer.
///
/// No sabe nada de Glamourer: recibe funciones para capturar y aplicar el estado, así se prueba solo.
/// </summary>
public sealed class OutfitSnapshot
{
    private string? original;

    /// <summary>¿Hay cambios nuestros que se puedan revertir?</summary>
    public bool HasChanges => original is not null;

    /// <summary>El estado de antes del primer cambio (lo que da Glamourer), o null si no hay cambios.</summary>
    public string? Original => original;

    /// <summary>
    /// Llamar justo antes de cada cambio. Solo captura la primera vez. Devuelve false si no se pudo
    /// capturar: en ese caso no hay que hacer el cambio, porque luego no se podría revertir.
    /// </summary>
    public bool BeforeChange(Func<string?> capture)
    {
        if (original is not null) return true;
        original = capture();
        return original is not null;
    }

    /// <summary>Vuelve al estado guardado. Si falla, lo conserva para reintentar.</summary>
    public RestoreResult Restore(Func<string, bool> apply)
    {
        if (original is null) return RestoreResult.NothingToRestore;
        if (!apply(original)) return RestoreResult.Failed;
        original = null;
        return RestoreResult.Restored;
    }

    /// <summary>Descarta la foto (por ejemplo, si el jugador decide quedarse con el look).</summary>
    public void Forget() => original = null;
}
