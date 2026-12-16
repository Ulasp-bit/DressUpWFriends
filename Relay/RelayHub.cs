using DressUpWFriends.Shared;
using Microsoft.AspNetCore.SignalR;

namespace DressUpWFriends.Relay;

/// <summary>
/// Los métodos que el plugin llama por SignalR. Cada jugador conectado tiene un ConnectionId
/// aleatorio; el hub solo reenvía cosas a la pareja de quien llama, nunca a nadie más.
///
/// Privacidad: el relay no recibe nombres, mundos ni ubicación. Los plugins se presentan entre
/// ellos dentro de sus mensajes (que van cifrados de extremo a extremo), así que el relay
/// no puede saber quién juega con quién.
///
/// Eventos que el servidor manda al plugin:
///   Paired()                               — ya están emparejados
///   Message(kind, payload)                 — mensaje de la pareja (opaco para el relay)
///   BlobOffered(transferId, hash, size)    — la pareja quiere mandarte un archivo
///   BlobAccepted(transferId, uploadToken)  — tu pareja aceptó tu archivo: súbelo con ese token
///   PeerLeft(reason)                       — "left" o "disconnected"
/// </summary>
public sealed class RelayHub(SessionRegistry sessions, TransferRegistry transfers, ConnectionLimiter limiter) : Hub
{
    private const string ClientKeyItem = "clientKey";
    private const string AcquiredItem = "acquired";

    private string Me => Context.ConnectionId;

    public override async Task OnConnectedAsync()
    {
        var key = ClientKeyOf(Context);
        Context.Items[ClientKeyItem] = key;
        if (!limiter.TryAcquire(key))
        {
            Context.Abort(); // demasiadas conexiones desde la misma IP
            return;
        }
        Context.Items[AcquiredItem] = true;
        await base.OnConnectedAsync();
    }

    public string CreatePairCode() => sessions.CreateCode(Me);

    public async Task JoinPair(string code)
    {
        var host = sessions.Join(code, Me, (string)Context.Items[ClientKeyItem]!);
        await Clients.Client(host).SendAsync(Protocol.Events.Paired);
        await Clients.Caller.SendAsync(Protocol.Events.Paired);
    }

    /// <summary>Reenvía un mensaje a la pareja. El relay no lo lee ni lo guarda.</summary>
    public Task Send(string kind, string payload)
    {
        kind = (kind ?? "").Trim();
        if (kind.Length is 0 or > RelayLimits.MaxKindLength)
            throw new HubException("Tipo de mensaje inválido.");
        return Clients.Client(RequirePartner()).SendAsync(Protocol.Events.Message, kind, payload ?? "");
    }

    public async Task<string> OfferBlob(string hash, long size)
    {
        var partner = RequirePartner();
        var transfer = transfers.Offer(Me, partner, hash, size);
        await Clients.Client(partner).SendAsync(Protocol.Events.BlobOffered, transfer.Id, transfer.Hash, transfer.Size);
        return transfer.Id;
    }

    /// <summary>El receptor acepta. Recibe su token de descarga; el emisor recibe el de subida.</summary>
    public async Task<string> AcceptBlob(string transferId)
    {
        RequirePartner();
        var transfer = transfers.Accept(transferId, Me);
        await Clients.Client(transfer.SenderConnectionId).SendAsync(Protocol.Events.BlobAccepted, transfer.Id, transfer.UploadToken);
        return transfer.DownloadToken!;
    }

    public void DeclineBlob(string transferId) => transfers.Decline(transferId, Me);

    public Task Leave() => EndSession(Protocol.PeerLeftReasons.Left);

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.ContainsKey(AcquiredItem))
            limiter.Release((string)Context.Items[ClientKeyItem]!);
        await EndSession(Protocol.PeerLeftReasons.Disconnected);
        await base.OnDisconnectedAsync(exception);
    }

    private async Task EndSession(string reason)
    {
        transfers.CancelFor(Me);
        var partner = sessions.End(Me);
        if (partner is not null)
        {
            transfers.CancelFor(partner);
            await Clients.Client(partner).SendAsync(Protocol.Events.PeerLeft, reason);
        }
    }

    private string RequirePartner() =>
        sessions.PartnerOf(Me) ?? throw new HubException("No estás emparejado con nadie.");

    /// <summary>La IP real del cliente (Caddy la pasa en X-Forwarded-For). Solo se usa para límites en memoria.</summary>
    private static string ClientKeyOf(HubCallerContext context) =>
        context.GetHttpContext()?.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
