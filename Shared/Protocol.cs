namespace DressUpWFriends.Shared;

// El contrato entre el plugin y el relay. Ambos usan estas constantes, así que si un nombre cambia
// aquí, el compilador obliga a actualizar los dos lados (y una prueba verifica que el hub las cumple).
// Privacidad: ningún método ni evento lleva nombres de personaje, mundo ni ubicación.
public static class Protocol
{
    // Ruta del hub de SignalR.
    public const string HubPath = "/hub";

    // Ruta HTTP de transferencias: PUT para subir, GET para descargar.
    public static string BlobPath(string transferId) => $"/blobs/{transferId}";

    // Header con el token de un solo uso de una transferencia (nunca va en la URL).
    public const string TransferTokenHeader = "X-Transfer-Token";

    // Métodos que el plugin llama en el relay.
    public static class Methods
    {
        // () → string código. Crea un código de pairing.
        public const string CreatePairCode = "CreatePairCode";
        // (string código). Usa el código de la pareja.
        public const string JoinPair = "JoinPair";
        // (string kind, string payload). Mensaje opaco para la pareja.
        public const string Send = "Send";
        // (string sha256Hex, long size) → string transferId. Ofrece un archivo.
        public const string OfferBlob = "OfferBlob";
        // (string transferId) → string downloadToken. Acepta un archivo ofrecido.
        public const string AcceptBlob = "AcceptBlob";
        // (string transferId). Rechaza un archivo ofrecido.
        public const string DeclineBlob = "DeclineBlob";
        // (). Sale de la sesión.
        public const string Leave = "Leave";

        public static readonly string[] All = [CreatePairCode, JoinPair, Send, OfferBlob, AcceptBlob, DeclineBlob, Leave];
    }

    // Eventos que el relay manda al plugin.
    public static class Events
    {
        // (). Ya hay pareja.
        public const string Paired = "Paired";
        // (string kind, string payload). Mensaje de la pareja.
        public const string Message = "Message";
        // (string transferId, string sha256Hex, long size). La pareja ofrece un archivo.
        public const string BlobOffered = "BlobOffered";
        // (string transferId, string uploadToken). La pareja aceptó tu archivo: súbelo.
        public const string BlobAccepted = "BlobAccepted";
        // (string reason). La pareja salió: ver PeerLeftReasons.
        public const string PeerLeft = "PeerLeft";
    }

    public static class PeerLeftReasons
    {
        public const string Left = "left";
        public const string Disconnected = "disconnected";
    }

    // Formato de los códigos de pairing.
    public static class PairCode
    {
        // Sin 0/O ni 1/I/L para que no se confundan al dictarlos.
        public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        public const int Length = 6;
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    }

    // Límites que el plugin también debe respetar (el relay los hace cumplir).
    public static class Limits
    {
        // Tamaño máximo de un archivo individual de mod.
        public const long MaxBlobBytes = 256L * 1024 * 1024;
        // Tamaño máximo de un mensaje del hub.
        public const long MaxMessageBytes = 1024 * 1024;
        // Largo máximo del "kind" de un mensaje.
        public const int MaxKindLength = 32;
        // Tiempo para aceptar y completar un envío de archivo.
        public static readonly TimeSpan TransferLifetime = TimeSpan.FromMinutes(10);
    }
}
