using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.SignalR;

namespace DressUpWFriends.Relay;

/// <summary>
/// Un envío de archivo entre dos jugadores. El relay no guarda el archivo: solo coordina
/// el momento en que la subida (PUT) y la descarga (GET) están conectadas a la vez.
/// </summary>
public sealed class Transfer
{
    public required string Id { get; init; }
    public required string SenderConnectionId { get; init; }
    public required string ReceiverConnectionId { get; init; }
    public required string Hash { get; init; }
    public required long Size { get; init; }
    public required DateTimeOffset Expires { get; init; }

    public string? UploadToken { get; set; }
    public string? DownloadToken { get; set; }
    public bool UploadClaimed { get; set; }
    public bool DownloadClaimed { get; set; }

    /// <summary>Se completa cuando el receptor ya está conectado: entrega el stream donde escribir.</summary>
    public TaskCompletionSource<Stream> ReceiverReady { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>true = el archivo llegó completo; false = se canceló o falló.</summary>
    public TaskCompletionSource<bool> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Fail()
    {
        ReceiverReady.TrySetCanceled();
        Done.TrySetResult(false);
    }
}

public sealed class TransferRegistry(TimeProvider time)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, Transfer> transfers = new();

    public Transfer Offer(string senderConnectionId, string receiverConnectionId, string hash, long size)
    {
        hash = (hash ?? "").Trim().ToUpperInvariant();
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new HubException("The hash must be a SHA-256 in hex (64 characters).");
        if (size <= 0 || size > RelayLimits.MaxBlobBytes)
            throw new HubException($"Files must be between 1 byte and {RelayLimits.MaxBlobBytes / (1024 * 1024)} MB.");

        lock (gate)
        {
            PurgeExpired();
            if (transfers.Values.Count(t => t.SenderConnectionId == senderConnectionId) >= RelayLimits.MaxActiveTransfersPerSender)
                throw new HubException("Too many active transfers. Wait for the previous ones to finish.");

            var transfer = new Transfer
            {
                Id = Guid.NewGuid().ToString("N"),
                SenderConnectionId = senderConnectionId,
                ReceiverConnectionId = receiverConnectionId,
                Hash = hash,
                Size = size,
                Expires = time.GetUtcNow() + RelayLimits.TransferLifetime,
            };
            transfers[transfer.Id] = transfer;
            return transfer;
        }
    }

    /// <summary>El receptor acepta: se generan los dos tokens de un solo uso (subida y descarga).</summary>
    public Transfer Accept(string transferId, string connectionId)
    {
        lock (gate)
        {
            if (!transfers.TryGetValue(transferId ?? "", out var transfer) || transfer.ReceiverConnectionId != connectionId)
                throw new HubException("That transfer does not exist or is not for you.");
            if (transfer.DownloadToken is not null)
                throw new HubException("That transfer was already accepted.");

            transfer.UploadToken = NewToken();
            transfer.DownloadToken = NewToken();
            return transfer;
        }
    }

    public void Decline(string transferId, string connectionId)
    {
        lock (gate)
        {
            if (transfers.TryGetValue(transferId ?? "", out var t) && t.ReceiverConnectionId == connectionId)
            {
                transfers.Remove(t.Id);
                t.Fail();
            }
        }
    }

    public Transfer? ClaimUpload(string transferId, string? token) => Claim(transferId, token, upload: true);
    public Transfer? ClaimDownload(string transferId, string? token) => Claim(transferId, token, upload: false);

    /// <summary>Quita el envío del registro (ya terminó, bien o mal).</summary>
    public void Complete(Transfer transfer, bool success)
    {
        lock (gate) transfers.Remove(transfer.Id);
        if (success) transfer.Done.TrySetResult(true);
        else transfer.Fail();
    }

    /// <summary>Cuando alguien se desconecta o sale de la sesión, cancela todo lo suyo.</summary>
    public void CancelFor(string connectionId)
    {
        List<Transfer> cancelled;
        lock (gate)
        {
            cancelled = transfers.Values
                .Where(t => t.SenderConnectionId == connectionId || t.ReceiverConnectionId == connectionId)
                .ToList();
            foreach (var t in cancelled) transfers.Remove(t.Id);
        }
        foreach (var t in cancelled) t.Fail();
    }

    private Transfer? Claim(string transferId, string? token, bool upload)
    {
        lock (gate)
        {
            if (!transfers.TryGetValue(transferId, out var transfer) || transfer.Expires <= time.GetUtcNow())
                return null;

            var expected = upload ? transfer.UploadToken : transfer.DownloadToken;
            var claimed = upload ? transfer.UploadClaimed : transfer.DownloadClaimed;
            if (expected is null || claimed || !TokensMatch(expected, token)) return null;

            if (upload) transfer.UploadClaimed = true;
            else transfer.DownloadClaimed = true;
            return transfer;
        }
    }

    private void PurgeExpired()
    {
        var now = time.GetUtcNow();
        foreach (var t in transfers.Values.Where(t => t.Expires <= now).ToList())
        {
            transfers.Remove(t.Id);
            t.Fail();
        }
    }

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    // Comparación en tiempo constante: no revela cuántos caracteres coinciden.
    private static bool TokensMatch(string expected, string? actual) =>
        actual is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(actual));
}
