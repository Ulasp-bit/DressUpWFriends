using DressUpWFriends.Shared;
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;

namespace DressUpWFriends.Relay.Tests;

public class BlobTransferTests : IAsyncLifetime
{
    private const string TokenHeader = Protocol.TransferTokenHeader;
    private readonly RelayFixture relay = new();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await relay.DisposeAsync();

    [Fact]
    public async Task File_is_piped_from_sender_to_receiver_byte_for_byte()
    {
        var (dressee, dresser) = await PairingTests.PairAsync(relay);
        var data = RandomNumberGenerator.GetBytes(3 * 1024 * 1024 + 17); // ~3 MB, tamaño "raro" a propósito
        var hash = Convert.ToHexString(SHA256.HashData(data));

        // 1. El vestidor ofrece un archivo (por hash y tamaño).
        var transferId = await dresser.Invoke<string>(Protocol.Methods.OfferBlob, hash, (long)data.Length);
        var offer = await dressee.BlobOffers.NextAsync();
        Assert.Equal((transferId, hash, (long)data.Length), offer);

        // 2. El vestido lo acepta y recibe su token de descarga; el vestidor recibe el de subida.
        var downloadToken = await dressee.Invoke<string>(Protocol.Methods.AcceptBlob, transferId);
        var (acceptedId, uploadToken) = await dresser.BlobAccepts.NextAsync();
        Assert.Equal(transferId, acceptedId);
        Assert.NotEqual(uploadToken, downloadToken);

        // 3. Subida y descarga ocurren a la vez; el relay conecta los dos lados.
        var download = Task.Run(async () =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Protocol.BlobPath(transferId));
            request.Headers.Add(TokenHeader, downloadToken);
            using var response = await relay.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync();
        });

        using var upload = new HttpRequestMessage(HttpMethod.Put, Protocol.BlobPath(transferId)) { Content = new ByteArrayContent(data) };
        upload.Headers.Add(TokenHeader, uploadToken);
        var uploadResponse = await relay.Http.SendAsync(upload);
        Assert.Equal(HttpStatusCode.NoContent, uploadResponse.StatusCode);

        var received = await download.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(received)));
    }

    [Fact]
    public async Task Wrong_token_is_rejected()
    {
        var (dressee, dresser) = await PairingTests.PairAsync(relay);
        var transferId = await dresser.Invoke<string>(Protocol.Methods.OfferBlob, new string('A', 64), 10L);
        await dressee.BlobOffers.NextAsync();
        await dressee.Invoke<string>(Protocol.Methods.AcceptBlob, transferId);

        using var request = new HttpRequestMessage(HttpMethod.Get, Protocol.BlobPath(transferId));
        request.Headers.Add(TokenHeader, "not-the-token");
        var response = await relay.Http.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Upload_larger_than_offered_size_is_rejected()
    {
        var (dressee, dresser) = await PairingTests.PairAsync(relay);
        var transferId = await dresser.Invoke<string>(Protocol.Methods.OfferBlob, new string('A', 64), 10L);
        await dressee.BlobOffers.NextAsync();
        var downloadToken = await dressee.Invoke<string>(Protocol.Methods.AcceptBlob, transferId);
        var (_, uploadToken) = await dresser.BlobAccepts.NextAsync();

        var download = Task.Run(async () =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Protocol.BlobPath(transferId));
            request.Headers.Add(TokenHeader, downloadToken);
            try
            {
                using var response = await relay.Http.SendAsync(request);
                return response.IsSuccessStatusCode ? (await response.Content.ReadAsByteArrayAsync()).Length : -1;
            }
            catch (HttpRequestException) { return -1; }
            catch (IOException) { return -1; }
            catch (OperationCanceledException) { return -1; } // así reporta el corte el servidor de pruebas
        });

        using var upload = new HttpRequestMessage(HttpMethod.Put, Protocol.BlobPath(transferId)) { Content = new ByteArrayContent(new byte[100]) };
        upload.Headers.Add(TokenHeader, uploadToken);
        var uploadResponse = await relay.Http.SendAsync(upload);
        Assert.Equal(HttpStatusCode.BadRequest, uploadResponse.StatusCode);
        // El receptor no debe recibir un archivo "completo" con datos de más.
        Assert.NotEqual(100, await download.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Offer_over_the_size_limit_is_refused()
    {
        var (_, dresser) = await PairingTests.PairAsync(relay);
        await Assert.ThrowsAsync<HubException>(() =>
            dresser.Invoke<string>(Protocol.Methods.OfferBlob, new string('A', 64), 1L << 40)); // 1 TB
    }

    [Fact]
    public async Task Only_the_peer_can_accept_an_offer()
    {
        var (_, dresser) = await PairingTests.PairAsync(relay);
        var transferId = await dresser.Invoke<string>(Protocol.Methods.OfferBlob, new string('A', 64), 10L);
        // El mismo que ofrece no puede aceptarse a sí mismo.
        await Assert.ThrowsAsync<HubException>(() => dresser.Invoke<string>(Protocol.Methods.AcceptBlob, transferId));
    }
}
