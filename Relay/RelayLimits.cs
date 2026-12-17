using DressUpWFriends.Shared;

namespace DressUpWFriends.Relay;

// Límites del relay. Los que el plugin también necesita conocer viven en Protocol.Limits;
// aquí solo se agregan los que son internos del servidor (protección contra abuso), pensados para
// que un cliente con errores o malintencionado no pueda saturar un servidor pequeño.
public static class RelayLimits
{
    public const long MaxBlobBytes = Protocol.Limits.MaxBlobBytes;
    public const long MaxHubMessageBytes = Protocol.Limits.MaxMessageBytes;
    public const int MaxKindLength = Protocol.Limits.MaxKindLength;
    public static readonly TimeSpan PairCodeLifetime = Protocol.PairCode.Lifetime;
    public static readonly TimeSpan TransferLifetime = Protocol.Limits.TransferLifetime;

    // Cuánto espera un lado del "tubo" a que llegue el otro lado.
    public static readonly TimeSpan PipeRendezvousTimeout = TimeSpan.FromSeconds(60);

    // Intentos fallidos de código por IP dentro de la ventana, antes de bloquearla un rato.
    public const int MaxFailedJoins = 5;

    // Ventana en la que se cuentan los intentos fallidos (contra adivinar códigos).
    public static readonly TimeSpan FailedJoinWindow = TimeSpan.FromMinutes(10);

    // Conexiones simultáneas por IP (un jugador normal usa 1; margen para casas compartidas).
    public const int MaxConnectionsPerClient = 8;

    // Transferencias activas por emisor a la vez.
    public const int MaxActiveTransfersPerSender = 64;
}
