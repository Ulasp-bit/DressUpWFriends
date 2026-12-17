using System.Security.Cryptography;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Tests;

public class BlobCryptoTests
{
    private static async Task<byte[]> Encrypt(byte[] plain, byte[] key)
    {
        using var output = new MemoryStream();
        await BlobCrypto.EncryptAsync(new MemoryStream(plain), plain.Length, output, key);
        return output.ToArray();
    }

    private static async Task<(byte[] Plain, string Hash)> Decrypt(byte[] cipher, byte[] key)
    {
        using var output = new MemoryStream();
        var hash = await BlobCrypto.DecryptAsync(new MemoryStream(cipher), cipher.Length, output, key);
        return (output.ToArray(), hash);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(BlobCrypto.ChunkSize)]
    [InlineData(BlobCrypto.ChunkSize + 1)]
    [InlineData(3 * BlobCrypto.ChunkSize + 777)]
    public async Task Round_trip_keeps_the_bytes_and_reports_the_hash(int size)
    {
        var plain = RandomNumberGenerator.GetBytes(size);
        var key = BlobCrypto.NewKey();
        var cipher = await Encrypt(plain, key);

        Assert.Equal(BlobCrypto.CipherSize(size), cipher.Length);
        var (back, hash) = await Decrypt(cipher, key);
        Assert.Equal(plain, back);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(plain)), hash);
    }

    [Fact]
    public async Task A_changed_byte_is_rejected()
    {
        var key = BlobCrypto.NewKey();
        var cipher = await Encrypt(RandomNumberGenerator.GetBytes(100_000), key);
        cipher[70_000] ^= 1;
        await Assert.ThrowsAnyAsync<CryptographicException>(() => Decrypt(cipher, key));
    }

    [Fact]
    public async Task The_wrong_key_is_rejected()
    {
        var cipher = await Encrypt(RandomNumberGenerator.GetBytes(1000), BlobCrypto.NewKey());
        await Assert.ThrowsAnyAsync<CryptographicException>(() => Decrypt(cipher, BlobCrypto.NewKey()));
    }

    [Fact]
    public async Task A_file_cut_at_a_chunk_boundary_is_rejected()
    {
        var key = BlobCrypto.NewKey();
        var cipher = await Encrypt(RandomNumberGenerator.GetBytes(2 * BlobCrypto.ChunkSize), key);
        // Solo el primer pedazo: no está marcado como el último, así que no vale.
        var cut = cipher[..(BlobCrypto.ChunkSize + BlobCrypto.TagSize)];
        await Assert.ThrowsAnyAsync<CryptographicException>(() => Decrypt(cut, key));
    }

    [Fact]
    public async Task Swapped_chunks_are_rejected()
    {
        var key = BlobCrypto.NewKey();
        var cipher = await Encrypt(RandomNumberGenerator.GetBytes(3 * BlobCrypto.ChunkSize), key);
        const int c = BlobCrypto.ChunkSize + BlobCrypto.TagSize;
        var swapped = cipher[c..(2 * c)].Concat(cipher[..c]).Concat(cipher[(2 * c)..]).ToArray();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => Decrypt(swapped, key));
    }
}
