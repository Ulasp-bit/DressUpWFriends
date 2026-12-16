namespace DressUpWFriends.Shared;

/// <summary>
/// El contrato entre el plugin y el relay. Ambos usan estas constantes, así que si un nombre cambia
/// aquí, el compilador obliga a actualizar los dos lados (y una prueba verifica que el hub las cumple).
///
/// Privacidad: ningún método ni evento lleva nombres de personaje, mundo ni ubicación.
/// </summary>
public static class Protocol
{
    /// <summary>Ruta del hub de SignalR.</summary>
    public const string HubPath = "/hub";

    /// <summary>Ruta HTTP de transferencias: PUT para subir, GET para descargar.</summary>
    public static string BlobPath(string transferId) => $"/blobs/{transferId}";

    /// <summary>Header con el token de un solo uso de una transferencia (nunca va en la URL).</summary>
    public const string TransferTokenHeader = "X-Transfer-Token";

    /// <summary>Métodos que el plugin llama en el relay.</summary>
    public static class Methods
    {
        /// <summary>() → string código. Crea un código de pairing.</summary>
        public const string CreatePairCode = "CreatePairCode";
        /// <summary>(string código). Usa el código de la pareja.</summary>
        public const string JoinPair = "JoinPair";
        /// <summary>(string kind, string payload). Mensaje opaco para la pareja.</summary>
        public const string Send = "Send";
        /// <summary>(string sha256Hex, long size) → string transferId. Ofrece un archivo.</summary>
        public const string OfferBlob = "OfferBlob";
        /// <summary>(string transferId) → string downloadToken. Acepta un archivo ofrecido.</summary>
        public const string AcceptBlob = "AcceptBlob";
        /// <summary>(string transferId). Rechaza un archivo ofrecido.</summary>
        public const string DeclineBlob = "DeclineBlob";
        /// <summary>(). Sale de la sesión.</summary>
        public const string Leave = "Leave";

        public static readonly string[] All = [CreatePairCode, JoinPair, Send, OfferBlob, AcceptBlob, DeclineBlob, Leave];
    }

    /// <summary>Eventos que el relay manda al plugin.</summary>
    public static class Events
    {
        /// <summary>(). Ya hay pareja.</summary>
        public const string Paired = "Paired";
        /// <summary>(string kind, string payload). Mensaje de la pareja.</summary>
        public const string Message = "Message";
        /// <summary>(string transferId, string sha256Hex, long size). La pareja ofrece un archivo.</summary>
        public const string BlobOffered = "BlobOffered";
        /// <summary>(string transferId, string uploadToken). La pareja aceptó tu archivo: súbelo.</summary>
        public const string BlobAccepted = "BlobAccepted";
        /// <summary>(string reason). La pareja salió: ver <see cref="PeerLeftReasons"/>.</summary>
        public const string PeerLeft = "PeerLeft";
    }

    public static class PeerLeftReasons
    {
        public const string Left = "left";
        public const string Disconnected = "disconnected";
    }

    /// <summary>Formato de los códigos de pairing.</summary>
    public static class PairCode
    {
        /// <summary>Sin 0/O ni 1/I/L para que no se confundan al dictarlos.</summary>
        public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        public const int Length = 6;
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    }

    /// <summary>Límites que el plugin también debe respetar (el relay los hace cumplir).</summary>
    public static class Limits
    {
        /// <summary>Tamaño máximo de un archivo individual de mod.</summary>
        public const long MaxBlobBytes = 256L * 1024 * 1024;
        /// <summary>Tamaño máximo de un mensaje del hub.</summary>
        public const long MaxMessageBytes = 1024 * 1024;
        /// <summary>Largo máximo del "kind" de un mensaje.</summary>
        public const int MaxKindLength = 32;
        /// <summary>Tiempo para aceptar y completar un envío de archivo.</summary>
        public static readonly TimeSpan TransferLifetime = TimeSpan.FromMinutes(10);
    }
}
