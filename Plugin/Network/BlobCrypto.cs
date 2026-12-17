using System.Buffers.Binary;
using System.Security.Cryptography;

namespace DressUpWFriends.Plugin.Network;

/// <summary>
/// Cifrado de archivos para el relay. Cada archivo usa una llave nueva y aleatoria (que viaja dentro
/// del canal cifrado, nunca por el relay) y se parte en pedazos de 64 KB cifrados con AES-GCM.
/// El número de pedazo y si es el último van como datos autenticados: no se pueden reordenar,
/// quitar ni cortar sin que se note. Al final, además, se comprueba el SHA-256 del archivo.
/// </summary>
public static class BlobCrypto
{
    public const int ChunkSize = 64 * 1024;
    public const int TagSize = 16;
    public const int KeySize = 32;
    private const int CipherChunk = ChunkSize + TagSize;

    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeySize);

    /// <summary>Tamaño cifrado de un archivo de <paramref name="plainSize"/> bytes.</summary>
    public static long CipherSize(long plainSize)
    {
        var chunks = Math.Max(1, (plainSize + ChunkSize - 1) / ChunkSize);
        return plainSize + chunks * TagSize;
    }

    /// <summary>Cifra <paramref name="source"/> (de tamaño conocido) y lo escribe en <paramref name="destination"/>.</summary>
    public static async Task EncryptAsync(Stream source, long plainSize, Stream destination, byte[] key, CancellationToken ct = default)
    {
        using var aes = new AesGcm(key, TagSize);
        var plain = new byte[ChunkSize];
        var cipher = new byte[CipherChunk];
        var chunks = Math.Max(1, (plainSize + ChunkSize - 1) / ChunkSize);
        for (long i = 0; i < chunks; i++)
        {
            var length = (int)Math.Min(ChunkSize, plainSize - i * ChunkSize);
            await source.ReadExactlyAsync(plain.AsMemory(0, length), ct);
            Seal(aes, i, i == chunks - 1, plain.AsSpan(0, length), cipher.AsSpan(0, length + TagSize));
            await destination.WriteAsync(cipher.AsMemory(0, length + TagSize), ct);
        }
    }

    /// <summary>
    /// Descifra exactamente <paramref name="cipherSize"/> bytes a <paramref name="destination"/> y devuelve el
    /// SHA-256 (hex en mayúsculas) de lo descifrado. Lanza CryptographicException si algo fue alterado.
    /// </summary>
    public static async Task<string> DecryptAsync(Stream source, long cipherSize, Stream destination, byte[] key, CancellationToken ct = default)
    {
        if (cipherSize < TagSize) throw new CryptographicException("The file is too short.");
        var chunks = (cipherSize + CipherChunk - 1) / CipherChunk;
        var lastLength = cipherSize - (chunks - 1) * CipherChunk;
        if (lastLength < TagSize) throw new CryptographicException("The file has a broken size.");

        using var aes = new AesGcm(key, TagSize);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var cipher = new byte[CipherChunk];
        var plain = new byte[ChunkSize];
        for (long i = 0; i < chunks; i++)
        {
            var length = (int)(i == chunks - 1 ? lastLength : CipherChunk);
            await source.ReadExactlyAsync(cipher.AsMemory(0, length), ct);
            var plainLength = length - TagSize;
            Open(aes, i, i == chunks - 1, cipher.AsSpan(0, length), plain.AsSpan(0, plainLength));
            sha.AppendData(plain, 0, plainLength);
            await destination.WriteAsync(plain.AsMemory(0, plainLength), ct);
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private static void Seal(AesGcm aes, long index, bool last, ReadOnlySpan<byte> plain, Span<byte> output)
    {
        Span<byte> nonce = stackalloc byte[12];
        Span<byte> aad = stackalloc byte[9];
        Header(index, last, nonce, aad);
        aes.Encrypt(nonce, plain, output[..plain.Length], output.Slice(plain.Length, TagSize), aad);
    }

    private static void Open(AesGcm aes, long index, bool last, ReadOnlySpan<byte> input, Span<byte> plain)
    {
        Span<byte> nonce = stackalloc byte[12];
        Span<byte> aad = stackalloc byte[9];
        Header(index, last, nonce, aad);
        aes.Decrypt(nonce, input[..plain.Length], input.Slice(plain.Length, TagSize), plain, aad);
    }

    // La llave es nueva para cada archivo, así que un contador como nonce nunca se repite.
    private static void Header(long index, bool last, Span<byte> nonce, Span<byte> aad)
    {
        nonce.Clear();
        BinaryPrimitives.WriteInt64BigEndian(nonce[4..], index);
        BinaryPrimitives.WriteInt64BigEndian(aad, index);
        aad[8] = last ? (byte)1 : (byte)0;
    }

    public static string Sha256Hex(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));
}
