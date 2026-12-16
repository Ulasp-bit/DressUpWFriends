namespace DressUpWFriends.Relay;

/// <summary>
/// Cuenta conexiones abiertas por cliente (IP) para que nadie pueda abrir cientos y saturar la VM.
/// Solo guarda un contador en memoria; al cerrar la última conexión, la IP se borra.
/// </summary>
public sealed class ConnectionLimiter
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, int> open = new();

    public bool TryAcquire(string clientKey)
    {
        lock (gate)
        {
            var count = open.GetValueOrDefault(clientKey);
            if (count >= RelayLimits.MaxConnectionsPerClient) return false;
            open[clientKey] = count + 1;
            return true;
        }
    }

    public void Release(string clientKey)
    {
        lock (gate)
        {
            if (!open.TryGetValue(clientKey, out var count)) return;
            if (count <= 1) open.Remove(clientKey);
            else open[clientKey] = count - 1;
        }
    }
}
