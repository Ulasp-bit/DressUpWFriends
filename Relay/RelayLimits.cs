using DressUpWFriends.Shared;

namespace DressUpWFriends.Relay;

/// <summary>
/// Límites del relay. Los que el plugin también necesita conocer viven en <see cref="Protocol.Limits"/>;
/// aquí solo se agregan los que son internos del servidor (protección contra abuso), pensados para
/// que un cliente con errores o malintencionado no pueda saturar un servidor pequeño.
/// </summary>
public static class RelayLimits
{
    public const long MaxBlobBytes = Protocol.Limits.MaxBlobBytes;
    public const long MaxHubMessageBytes = Protocol.Limits.MaxMessageBytes;
    public const int MaxKindLength = Protocol.Limits.MaxKindLength;
    public static readonly TimeSpan PairCodeLifetime = Protocol.PairCode.Lifetime;
    public static readonly TimeSpan TransferLifetime = Protocol.Limits.TransferLifetime;

    /// <summary>Cuánto espera un lado del "tubo" a que llegue el otro lado.</summary>
    public static readonly TimeSpan PipeRendezvousTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Intentos fallidos de código por IP dentro de la ventana, antes de bloquearla un rato.</summary>
    public const int MaxFailedJoins = 5;

    /// <summary>Ventana en la que se cuentan los intentos fallidos (contra adivinar códigos).</summary>
    public static readonly TimeSpan FailedJoinWindow = TimeSpan.FromMinutes(10);

    /// <summary>Conexiones simultáneas por IP (un jugador normal usa 1; margen para casas compartidas).</summary>
    public const int MaxConnectionsPerClient = 8;

    /// <summary>Transferencias activas por emisor a la vez.</summary>
    public const int MaxActiveTransfersPerSender = 64;
}
