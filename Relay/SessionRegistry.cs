using DressUpWFriends.Shared;
using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;

namespace DressUpWFriends.Relay;

/// <summary>
/// Guarda los códigos de pairing pendientes y las parejas activas (sesiones 1:1).
///
/// Privacidad: aquí solo hay ConnectionIds aleatorios. No se guardan nombres de personajes,
/// mundos, ni nada que identifique a un jugador. Todo vive en memoria y desaparece al
/// desconectarse (o al reiniciar el relay).
/// </summary>
public sealed class SessionRegistry(TimeProvider time)
{
    // Sin 0/O ni 1/I/L para que el código no se confunda al dictarlo.
    private const string Alphabet = Protocol.PairCode.Alphabet;
    private const int CodeLength = Protocol.PairCode.Length;

    private sealed record PendingCode(string HostConnectionId, DateTimeOffset Expires);

    private readonly Lock gate = new();
    private readonly Dictionary<string, PendingCode> codes = new();
    private readonly Dictionary<string, string> partners = new();               // connectionId -> connectionId de su pareja
    private readonly Dictionary<string, Queue<DateTimeOffset>> failedJoins = new(); // clientKey -> fallos recientes

    public string CreateCode(string connectionId)
    {
        lock (gate)
        {
            if (partners.ContainsKey(connectionId))
                throw new HubException("You are already in a session. Leave it before creating a new code.");

            RemoveCodesOf(connectionId);
            PurgeExpiredCodes();

            string code;
            do code = RandomCode(); while (codes.ContainsKey(code));

            codes[code] = new PendingCode(connectionId, time.GetUtcNow() + RelayLimits.PairCodeLifetime);
            return code;
        }
    }

    /// <summary>
    /// Usa un código. Devuelve el ConnectionId del anfitrión (quien creó el código).
    /// <paramref name="clientKey"/> identifica al cliente (su IP) solo para limitar intentos fallidos;
    /// vive en memoria unos minutos y nunca se escribe en logs.
    /// </summary>
    public string Join(string code, string connectionId, string clientKey)
    {
        code = (code ?? "").Trim().ToUpperInvariant();
        lock (gate)
        {
            var now = time.GetUtcNow();
            var failures = RecentFailures(clientKey, now);
            if (failures.Count >= RelayLimits.MaxFailedJoins)
                throw new HubException("Too many failed attempts. Please wait a few minutes.");
            if (partners.ContainsKey(connectionId))
                throw new HubException("You are already in a session.");

            PurgeExpiredCodes();
            if (!codes.TryGetValue(code, out var pending) || pending.HostConnectionId == connectionId)
            {
                failures.Enqueue(now);
                throw new HubException("That code does not exist or has expired.");
            }

            codes.Remove(code); // un solo uso
            RemoveCodesOf(connectionId);
            partners[pending.HostConnectionId] = connectionId;
            partners[connectionId] = pending.HostConnectionId;
            return pending.HostConnectionId;
        }
    }

    public string? PartnerOf(string connectionId)
    {
        lock (gate) return partners.GetValueOrDefault(connectionId);
    }

    /// <summary>Termina la sesión de esta conexión (y limpia sus códigos). Devuelve a la pareja, si había.</summary>
    public string? End(string connectionId)
    {
        lock (gate)
        {
            RemoveCodesOf(connectionId);
            if (!partners.Remove(connectionId, out var partner)) return null;
            partners.Remove(partner);
            return partner;
        }
    }

    private Queue<DateTimeOffset> RecentFailures(string clientKey, DateTimeOffset now)
    {
        if (!failedJoins.TryGetValue(clientKey, out var queue))
            failedJoins[clientKey] = queue = new Queue<DateTimeOffset>();
        while (queue.Count > 0 && queue.Peek() <= now - RelayLimits.FailedJoinWindow) queue.Dequeue();

        // Limpieza: no acumular IPs viejas en memoria.
        foreach (var key in failedJoins.Where(kv => kv.Value.Count == 0 && kv.Key != clientKey).Select(kv => kv.Key).ToList())
            failedJoins.Remove(key);
        return queue;
    }

    private void RemoveCodesOf(string connectionId)
    {
        foreach (var key in codes.Where(kv => kv.Value.HostConnectionId == connectionId).Select(kv => kv.Key).ToList())
            codes.Remove(key);
    }

    private void PurgeExpiredCodes()
    {
        var now = time.GetUtcNow();
        foreach (var key in codes.Where(kv => kv.Value.Expires <= now).Select(kv => kv.Key).ToList())
            codes.Remove(key);
    }

    private static string RandomCode() =>
        string.Create(CodeLength, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        });
}
