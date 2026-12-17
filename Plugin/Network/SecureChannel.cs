using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DressUpWFriends.Plugin.Network;

/// <summary>
/// Cifrado de extremo a extremo entre los dos plugins. El relay solo ve texto cifrado.
///
/// Cómo funciona:
/// 1. Cada sesión crea un par de llaves nuevo (ECDH P-256) y manda su llave pública por el relay.
/// 2. Con la llave del otro, los dos calculan el mismo secreto (sin que viaje por la red).
/// 3. De ese secreto salen (HKDF-SHA256): una llave AES-256-GCM para cada dirección, una llave para
///    las "etiquetas de identidad" y el código de verificación.
/// 4. Los jugadores comparan el código de verificación. Si el relay hubiera puesto sus propias llaves
///    en medio, los códigos no coincidirían.
///
/// Cada mensaje lleva un contador: un mensaje repetido, viejo, alterado o devuelto se rechaza.
/// </summary>
public sealed class SecureChannel : IDisposable
{
    private const int KeySize = 32;
    private const int TagSize = 16;
    private const int CounterSize = 8;
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private static readonly byte[] Info = Encoding.UTF8.GetBytes("DressUpWFriends e2e v1");

    private readonly ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] publicKey;
    private AesGcm? sender;
    private AesGcm? receiver;
    private byte[]? identityKey;
    private ulong sent;
    private ulong lastReceived;

    public SecureChannel() => publicKey = ecdh.ExportSubjectPublicKeyInfo();

    /// <summary>Nuestra llave pública (base64), para mandarla al otro.</summary>
    public string PublicKey => Convert.ToBase64String(publicKey);

    /// <summary>Código para comparar entre los dos jugadores (por ejemplo "K7P-2QX"), o null antes del intercambio.</summary>
    public string? VerificationCode { get; private set; }

    public bool IsEstablished => sender is not null;

    /// <summary>Recibe la llave pública del otro y prepara las llaves. Lanza CryptographicException si no sirve.</summary>
    public void Establish(string peerPublicKey)
    {
        if (IsEstablished) throw new InvalidOperationException("The channel is already established.");

        byte[] peerBytes;
        try { peerBytes = Convert.FromBase64String(peerPublicKey); }
        catch (FormatException e) { throw new CryptographicException("Invalid peer key.", e); }
        if (peerBytes.Length == 0 || peerBytes.AsSpan().SequenceEqual(publicKey))
            throw new CryptographicException("Invalid peer key.");

        using var peer = ECDiffieHellman.Create();
        peer.ImportSubjectPublicKeyInfo(peerBytes, out _);
        if (peer.KeySize != 256) throw new CryptographicException("Unexpected key type.");
        var shared = ecdh.DeriveRawSecretAgreement(peer.PublicKey);

        // Las dos llaves públicas, siempre en el mismo orden, para que los dos lleguen al mismo resultado.
        var weAreFirst = publicKey.AsSpan().SequenceCompareTo(peerBytes) < 0;
        var transcript = SHA256.HashData(weAreFirst ? [.. publicKey, .. peerBytes] : [.. peerBytes, .. publicKey]);

        var keys = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, KeySize * 3 + 8, transcript, Info);
        CryptographicOperations.ZeroMemory(shared);

        var firstToSecond = keys.AsSpan(0, KeySize);
        var secondToFirst = keys.AsSpan(KeySize, KeySize);
        sender = new AesGcm(weAreFirst ? firstToSecond : secondToFirst, TagSize);
        receiver = new AesGcm(weAreFirst ? secondToFirst : firstToSecond, TagSize);
        identityKey = keys.AsSpan(KeySize * 2, KeySize).ToArray();
        VerificationCode = Code(keys.AsSpan(KeySize * 3, 8));
        CryptographicOperations.ZeroMemory(keys);
    }

    /// <summary>Cifra un mensaje. Resultado en base64: contador (8) + texto cifrado + etiqueta (16).</summary>
    public string Encrypt(string plaintext)
    {
        if (sender is null) throw new InvalidOperationException("The channel is not established yet.");
        var data = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[CounterSize + data.Length + TagSize];
        var counter = ++sent;
        BinaryPrimitives.WriteUInt64BigEndian(output, counter);
        sender.Encrypt(Nonce(counter), data, output.AsSpan(CounterSize, data.Length), output.AsSpan(CounterSize + data.Length), output.AsSpan(0, CounterSize));
        return Convert.ToBase64String(output);
    }

    /// <summary>Descifra un mensaje del otro. Lanza CryptographicException si es falso, alterado o repetido.</summary>
    public string Decrypt(string payload)
    {
        if (receiver is null) throw new InvalidOperationException("The channel is not established yet.");
        byte[] input;
        try { input = Convert.FromBase64String(payload); }
        catch (FormatException e) { throw new CryptographicException("Invalid message.", e); }
        if (input.Length < CounterSize + TagSize) throw new CryptographicException("Invalid message.");

        var counter = BinaryPrimitives.ReadUInt64BigEndian(input);
        if (counter <= lastReceived) throw new CryptographicException("Repeated or old message.");

        var length = input.Length - CounterSize - TagSize;
        var data = new byte[length];
        receiver.Decrypt(Nonce(counter), input.AsSpan(CounterSize, length), input.AsSpan(CounterSize + length), data, input.AsSpan(0, CounterSize));
        lastReceived = counter;
        return Encoding.UTF8.GetString(data);
    }

    /// <summary>
    /// Etiqueta de un personaje (nombre + mundo) que solo tiene sentido dentro de esta sesión. Sirve para
    /// encontrar a la pareja entre los jugadores cercanos sin mandar nunca su nombre por la red.
    /// </summary>
    public string IdentityTag(string name, ushort worldId)
    {
        if (identityKey is null) throw new InvalidOperationException("The channel is not established yet.");
        return Convert.ToBase64String(HMACSHA256.HashData(identityKey, Encoding.UTF8.GetBytes($"{name}\n{worldId}")));
    }

    private static byte[] Nonce(ulong counter)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), counter);
        return nonce;
    }

    private static string Code(ReadOnlySpan<byte> bytes)
    {
        var value = BinaryPrimitives.ReadUInt64BigEndian(bytes);
        var chars = new char[7];
        for (var i = 0; i < 7; i++)
        {
            if (i == 3) { chars[i] = '-'; continue; }
            chars[i] = Alphabet[(int)(value % (ulong)Alphabet.Length)];
            value /= (ulong)Alphabet.Length;
        }
        return new string(chars);
    }

    public void Dispose()
    {
        sender?.Dispose();
        receiver?.Dispose();
        if (identityKey is not null) CryptographicOperations.ZeroMemory(identityKey);
        ecdh.Dispose();
    }
}
