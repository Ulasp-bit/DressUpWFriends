using DressUpWFriends.Shared;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;

namespace DressUpWFriends.Plugin.Network;

/// <summary>
/// La conexión real con el relay (SignalR sobre HTTPS). Solo traduce: los nombres de métodos y
/// eventos salen de <see cref="Protocol"/>, el contrato compartido con el servidor.
/// </summary>
/// <summary>Envío de archivos por el relay: se ofrecen por el hub y el contenido va por HTTP (PUT/GET).</summary>
public interface IBlobTransport
{
    /// <summary>(transferId, hash anunciado, tamaño) — la pareja ofrece un archivo.</summary>
    event Action<string, string, long>? BlobOffered;
    /// <summary>(transferId, token de subida) — la pareja aceptó tu archivo.</summary>
    event Action<string, string>? BlobAccepted;

    Task<string> OfferBlobAsync(string hash, long size);
    Task<string> AcceptBlobAsync(string transferId);
    Task DeclineBlobAsync(string transferId);
    /// <summary>Sube <paramref name="size"/> bytes; <paramref name="write"/> los escribe en el stream de la petición.</summary>
    Task UploadAsync(string transferId, string token, long size, Func<Stream, Task> write, CancellationToken ct);
    /// <summary>Descarga; <paramref name="read"/> recibe el stream de la respuesta.</summary>
    Task DownloadAsync(string transferId, string token, Func<Stream, Task> read, CancellationToken ct);
}

public sealed class SignalRRelayTransport : IRelayTransport, IBlobTransport, IAsyncDisposable
{
    private readonly HubConnection connection;
    private readonly Uri relay;
    private readonly HttpClient http;
    private bool closingOnPurpose;

    public SignalRRelayTransport(Uri relay, Action<HttpConnectionOptions>? configure = null, HttpMessageHandler? httpHandler = null)
    {
        this.relay = relay;
        http = httpHandler is null ? new HttpClient() : new HttpClient(httpHandler, disposeHandler: false);
        http.Timeout = Timeout.InfiniteTimeSpan; // los archivos grandes tardan; se corta con el CancellationToken

        connection = new HubConnectionBuilder()
            .WithUrl(new Uri(relay, Protocol.HubPath), options => configure?.Invoke(options))
            .Build();

        connection.On(Protocol.Events.Paired, () => Paired?.Invoke());
        connection.On<string, string>(Protocol.Events.Message, (kind, payload) => Message?.Invoke(kind, payload));
        connection.On<string>(Protocol.Events.PeerLeft, reason => PeerLeft?.Invoke(reason));
        connection.On<string, string, long>(Protocol.Events.BlobOffered, (id, hash, size) => BlobOffered?.Invoke(id, hash, size));
        connection.On<string, string>(Protocol.Events.BlobAccepted, (id, token) => BlobAccepted?.Invoke(id, token));
        connection.Closed += error =>
        {
            if (!closingOnPurpose) Closed?.Invoke(error);
            closingOnPurpose = false;
            return Task.CompletedTask;
        };
    }

    public event Action? Paired;
    public event Action<string, string>? Message;
    public event Action<string>? PeerLeft;
    public event Action<Exception?>? Closed;
    public event Action<string, string, long>? BlobOffered;
    public event Action<string, string>? BlobAccepted;

    /// Carga y compila las piezas de SignalR sin conectarse a nada (se llama al cargar el plugin, en segundo plano),
    /// para que "Create a code" no congele la pantalla la primera vez.
    public static void WarmUp()
    {
        var connection = new HubConnectionBuilder().WithUrl(new Uri("https://localhost/")).Build();
        _ = connection.DisposeAsync();
    }

    public Task ConnectAsync() =>
        connection.State == HubConnectionState.Disconnected ? connection.StartAsync() : Task.CompletedTask;

    public Task DisconnectAsync()
    {
        closingOnPurpose = true;
        return connection.StopAsync();
    }

    public Task<string> CreatePairCodeAsync() => connection.InvokeAsync<string>(Protocol.Methods.CreatePairCode);
    public Task JoinPairAsync(string code) => connection.InvokeAsync(Protocol.Methods.JoinPair, code);
    public Task SendAsync(string kind, string payload) => connection.InvokeAsync(Protocol.Methods.Send, kind, payload);
    public Task LeaveAsync() => connection.InvokeAsync(Protocol.Methods.Leave);

    public Task<string> OfferBlobAsync(string hash, long size) => connection.InvokeAsync<string>(Protocol.Methods.OfferBlob, hash, size);
    public Task<string> AcceptBlobAsync(string transferId) => connection.InvokeAsync<string>(Protocol.Methods.AcceptBlob, transferId);
    public Task DeclineBlobAsync(string transferId) => connection.InvokeAsync(Protocol.Methods.DeclineBlob, transferId);

    public async Task UploadAsync(string transferId, string token, long size, Func<Stream, Task> write, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, BlobUri(transferId)) { Content = new PushContent(write, size) };
        request.Headers.Add(Protocol.TransferTokenHeader, token);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task DownloadAsync(string transferId, string token, Func<Stream, Task> read, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BlobUri(transferId));
        request.Headers.Add(Protocol.TransferTokenHeader, token);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        await read(body);

        // Esperar a que el relay cierre la descarga antes de colgar: si colgamos apenas llega el último
        // byte, al relay le puede fallar su último "flush" y le dice al que envía que falló.
        // Lo que pase aquí no importa: el archivo ya se leyó entero y se comprueba con su SHA-256.
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(10));
            var rest = new byte[1024];
            var extra = 0;
            int n;
            while ((n = await body.ReadAsync(rest, wait.Token)) > 0 && (extra += n) < 64 * 1024) { }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or HttpRequestException) { }
    }

    private Uri BlobUri(string transferId) => new(relay, Protocol.BlobPath(Uri.EscapeDataString(transferId)));

    /// <summary>Contenido HTTP que se escribe mientras se envía (no se guarda entero en memoria).</summary>
    private sealed class PushContent(Func<Stream, Task> write, long size) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => write(stream);

        protected override bool TryComputeLength(out long length)
        {
            length = size;
            return true;
        }
    }

    public async ValueTask DisposeAsync()
    {
        closingOnPurpose = true;
        await connection.DisposeAsync();
        http.Dispose();
    }
}
