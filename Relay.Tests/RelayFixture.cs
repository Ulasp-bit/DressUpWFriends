using DressUpWFriends.Shared;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;

namespace DressUpWFriends.Relay.Tests;

/// <summary>
/// Levanta el relay en memoria (sin abrir puertos reales) y crea clientes SignalR
/// que se comportan como el plugin.
/// </summary>
public sealed class RelayFixture : IAsyncDisposable
{
    public WebApplicationFactory<Program> Factory { get; } = new();

    public HttpClient Http => Factory.CreateClient();

    public async Task<TestClient> ConnectAsync(string name)
    {
        var server = Factory.Server;
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, Protocol.HubPath), options =>
            {
                // El servidor de pruebas no tiene WebSockets reales: usamos long polling.
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
            })
            .Build();

        var client = new TestClient(name, connection);
        await connection.StartAsync();
        return client;
    }

    public ValueTask DisposeAsync() => Factory.DisposeAsync();
}

/// <summary>Un cliente de prueba que guarda cada evento que el servidor le manda.</summary>
public sealed class TestClient
{
    public string Name { get; }
    public HubConnection Connection { get; }

    public Channel<bool> Paired { get; } = Channel.CreateUnbounded<bool>();
    public Channel<(string Kind, string Payload)> Messages { get; } = Channel.CreateUnbounded<(string, string)>();
    public Channel<(string TransferId, string Hash, long Size)> BlobOffers { get; } = Channel.CreateUnbounded<(string, string, long)>();
    public Channel<(string TransferId, string UploadToken)> BlobAccepts { get; } = Channel.CreateUnbounded<(string, string)>();
    public Channel<string> PeerLeft { get; } = Channel.CreateUnbounded<string>();

    public TestClient(string name, HubConnection connection)
    {
        Name = name;
        Connection = connection;
        connection.On(Protocol.Events.Paired, () => Paired.Writer.TryWrite(true));
        connection.On<string, string>(Protocol.Events.Message, (kind, payload) => Messages.Writer.TryWrite((kind, payload)));
        connection.On<string, string, long>(Protocol.Events.BlobOffered, (id, hash, size) => BlobOffers.Writer.TryWrite((id, hash, size)));
        connection.On<string, string>(Protocol.Events.BlobAccepted, (id, token) => BlobAccepts.Writer.TryWrite((id, token)));
        connection.On<string>(Protocol.Events.PeerLeft, reason => PeerLeft.Writer.TryWrite(reason));
    }

    public Task<T> Invoke<T>(string method, params object?[] args) =>
        Connection.InvokeCoreAsync<T>(method, args);
}

public static class ChannelExtensions
{
    /// <summary>Espera el siguiente evento, o falla la prueba si no llega en 5 segundos.</summary>
    public static async Task<T> NextAsync<T>(this Channel<T> channel)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        return await channel.Reader.ReadAsync(timeout.Token);
    }
}
