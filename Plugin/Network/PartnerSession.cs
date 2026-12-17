using System.Collections.Concurrent;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Network;

/// <summary>Lo que el plugin necesita del relay. El real usa SignalR; las pruebas usan uno en memoria.</summary>
public interface IRelayTransport
{
    Task ConnectAsync();
    Task DisconnectAsync();
    Task<string> CreatePairCodeAsync();
    Task JoinPairAsync(string code);
    Task SendAsync(string kind, string payload);
    Task LeaveAsync();

    event Action? Paired;
    event Action<string, string>? Message;
    event Action<string>? PeerLeft;
    event Action<Exception?>? Closed;
}

public enum SessionState { Offline, Connecting, WaitingForPartner, Securing, Connected }

/// <summary>Un mensaje (ya descifrado) de la pareja: tipo y datos.</summary>
public sealed record SessionMessage(string Type, JObject Data);

/// <summary>
/// La sesión con la pareja: crear o usar un código, intercambiar llaves y mandar/recibir mensajes
/// cifrados. Por el relay solo pasan dos tipos: "hello" (la llave pública) y "e2e" (todo lo demás,
/// cifrado). Cualquier mensaje alterado o falso termina la sesión.
///
/// Los eventos del relay llegan en otros hilos; los mensajes se guardan en una cola y el plugin los
/// procesa en el hilo del juego con <see cref="TryReceive"/>.
/// </summary>
public sealed class PartnerSession(IRelayTransport transport) : IDisposable
{
    private const string HelloKind = "hello";
    private const string SecureKind = "e2e";
    private const int ProtocolVersion = 1;

    private readonly Lock gate = new();
    private readonly ConcurrentQueue<SessionMessage> inbox = new();
    private SecureChannel? channel;
    private bool subscribed;

    public IRelayTransport Transport => transport;
    public SessionState State { get; private set; } = SessionState.Offline;

    /// <summary>El código para dárselo a la pareja, mientras se espera.</summary>
    public string? Code { get; private set; }

    /// <summary>Lo que los dos comparan para estar seguros de que nadie está en medio.</summary>
    public string? VerificationCode { get; private set; }

    /// <summary>El último aviso para el jugador (en inglés), por ejemplo por qué se cortó.</summary>
    public string? Notice { get; private set; }

    /// <summary>Etiqueta de identidad de esta sesión (ver <see cref="SecureChannel.IdentityTag"/>).</summary>
    public string? IdentityTag(string name, ushort worldId)
    {
        lock (gate) return channel is { IsEstablished: true } ? channel.IdentityTag(name, worldId) : null;
    }

    public async Task HostAsync()
    {
        if (!await Begin()) return;
        try
        {
            var code = await transport.CreatePairCodeAsync();
            lock (gate)
            {
                Code = code;
                State = SessionState.WaitingForPartner;
            }
        }
        catch (Exception e) { await Fail(Clean(e.Message)); }
    }

    public async Task JoinAsync(string code)
    {
        if (!await Begin()) return;
        try { await transport.JoinPairAsync(code.Trim().ToUpperInvariant()); }
        catch (Exception e) { await Fail(Clean(e.Message)); }
    }

    public async Task LeaveAsync()
    {
        try { await transport.LeaveAsync(); }
        catch (Exception) { /* sin conexión: ya no hay sesión */ }
        Reset(SessionState.Offline, null);
    }

    /// <summary>
    /// Manda un mensaje cifrado a la pareja. Se envían uno tras otro en el orden en que se cifraron
    /// (aunque se llame desde varios hilos): si llegaran desordenados, la pareja los tomaría por repetidos.
    /// </summary>
    public Task SendAsync(string type, JObject data)
    {
        lock (gate)
        {
            if (State != SessionState.Connected || channel is null) throw new InvalidOperationException("Not connected to a partner.");
            var payload = channel.Encrypt(new JObject { ["t"] = type, ["d"] = data }.ToString(Formatting.None));
            sendChain = SendAfter(sendChain, payload);
            return sendChain;
        }
    }

    private Task sendChain = Task.CompletedTask;

    private async Task SendAfter(Task previous, string payload)
    {
        try { await previous.ConfigureAwait(false); }
        catch (Exception) { /* el anterior falló; este igual se intenta */ }
        await transport.SendAsync(SecureKind, payload).ConfigureAwait(false);
    }

    public bool TryReceive(out SessionMessage message) => inbox.TryDequeue(out message!);

    private async Task<bool> Begin()
    {
        lock (gate)
        {
            if (State != SessionState.Offline) return false;
            State = SessionState.Connecting;
            Notice = null;
        }
        Subscribe();
        try
        {
            await transport.ConnectAsync();
            return true;
        }
        catch (Exception)
        {
            Reset(SessionState.Offline, "Couldn't reach the relay. Check your connection and try again.");
            return false;
        }
    }

    private void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        transport.Paired += OnPaired;
        transport.Message += OnMessage;
        transport.PeerLeft += OnPeerLeft;
        transport.Closed += OnClosed;
    }

    private void OnPaired() => StartChannel();

    /// <summary>
    /// Crea nuestro par de llaves y manda la pública (una sola vez por sesión). Puede pasar al recibir
    /// "Paired" o, si el "hello" del otro llega antes que nuestro "Paired", al recibir ese "hello".
    /// </summary>
    private void StartChannel()
    {
        string key;
        lock (gate)
        {
            if (channel is not null) return;
            channel = new SecureChannel();
            key = channel.PublicKey;
            Code = null;
            State = SessionState.Securing;
        }
        _ = transport.SendAsync(HelloKind, new JObject { ["v"] = ProtocolVersion, ["key"] = key }.ToString(Formatting.None));
    }

    private void OnMessage(string kind, string payload)
    {
        try
        {
            switch (kind)
            {
                case HelloKind:
                    OnHello(payload);
                    break;
                case SecureKind:
                    OnSecure(payload);
                    break;
                    // Otros tipos: se ignoran (versiones futuras).
            }
        }
        catch (Exception e) when (e is CryptographicException or JsonException or InvalidOperationException)
        {
            _ = Fail("The connection with your partner wasn't secure, so it was closed.");
        }
    }

    private void OnHello(string payload)
    {
        var hello = JObject.Parse(payload);
        if (hello["v"]?.Value<int>() != ProtocolVersion)
        {
            _ = Fail("Your partner has a different version of the plugin. Both need to update.");
            return;
        }
        StartChannel();
        lock (gate)
        {
            if (channel is null || channel.IsEstablished) throw new InvalidOperationException("Unexpected key.");
            channel.Establish(hello["key"]?.Value<string>() ?? "");
            VerificationCode = channel.VerificationCode;
            State = SessionState.Connected;
        }
    }

    private void OnSecure(string payload)
    {
        string text;
        lock (gate)
        {
            if (State != SessionState.Connected || channel is null) throw new InvalidOperationException("Not ready.");
            text = channel.Decrypt(payload);
        }
        var envelope = JObject.Parse(text);
        if (envelope["t"]?.Type != JTokenType.String || envelope["d"] is not JObject data)
            throw new InvalidOperationException("Invalid message.");
        inbox.Enqueue(new SessionMessage(envelope["t"]!.Value<string>()!, data));
    }

    private void OnPeerLeft(string reason) =>
        Reset(SessionState.Offline, reason == "disconnected" ? "Your partner disconnected." : "Your partner left the session.");

    private void OnClosed(Exception? _) =>
        Reset(SessionState.Offline, "Lost the connection to the relay.");

    private async Task Fail(string notice)
    {
        try { await transport.LeaveAsync(); }
        catch (Exception) { /* ya no importa */ }
        Reset(SessionState.Offline, notice);
    }

    private void Reset(SessionState state, string? notice)
    {
        lock (gate)
        {
            State = state;
            Code = null;
            VerificationCode = null;
            if (notice is not null) Notice = notice;
            channel?.Dispose();
            channel = null;
            inbox.Clear();
        }
    }

    /// <summary>Los errores del relay vienen como "An unexpected error... HubException: mensaje". Nos quedamos con el mensaje.</summary>
    private static string Clean(string message)
    {
        var at = message.LastIndexOf("HubException: ", StringComparison.Ordinal);
        return at >= 0 ? message[(at + "HubException: ".Length)..] : message;
    }

    public void Dispose()
    {
        lock (gate) channel?.Dispose();
    }
}
