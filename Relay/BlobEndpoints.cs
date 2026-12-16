using DressUpWFriends.Shared;

namespace DressUpWFriends.Relay;

/// <summary>
/// El "tubo" de archivos. El receptor hace GET y se queda esperando; el emisor hace PUT, y lo que
/// sube se copia directo a la respuesta del receptor. Nada se escribe en disco y en memoria solo
/// hay un buffer pequeño a la vez, así que un archivo de 200 MB no ocupa 200 MB de RAM.
/// </summary>
public static class BlobEndpoints
{
    public const string TokenHeader = Protocol.TransferTokenHeader;
    private const int BufferSize = 81920;

    public static void MapBlobEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(Protocol.BlobPath("{id}"), Download);
        app.MapPut(Protocol.BlobPath("{id}"), Upload);
    }

    private static async Task<IResult> Download(string id, HttpContext http, TransferRegistry transfers)
    {
        var transfer = transfers.ClaimDownload(id, http.Request.Headers[TokenHeader]);
        if (transfer is null) return Results.NotFound();

        http.Response.Headers.CacheControl = "no-store";
        http.Response.ContentType = "application/octet-stream";
        http.Response.ContentLength = transfer.Size;

        // Avisamos al emisor "ya hay alguien escuchando, escribe aquí".
        transfer.ReceiverReady.TrySetResult(http.Response.Body);

        bool success;
        try
        {
            success = await transfer.Done.Task.WaitAsync(RelayLimits.TransferLifetime, http.RequestAborted);
        }
        catch (Exception) // timeout o el receptor cerró la conexión
        {
            transfers.Complete(transfer, success: false);
            success = false;
        }

        // Si falló a medias, cortamos la conexión: así el receptor sabe que el archivo está incompleto
        // (y de todas formas el plugin verifica el SHA-256 antes de usarlo).
        if (!success) http.Abort();
        return Results.Empty;
    }

    private static async Task<IResult> Upload(string id, HttpContext http, TransferRegistry transfers)
    {
        var transfer = transfers.ClaimUpload(id, http.Request.Headers[TokenHeader]);
        if (transfer is null) return Results.NotFound();

        if (http.Request.ContentLength is { } declared && declared != transfer.Size)
        {
            transfers.Complete(transfer, success: false);
            return Results.BadRequest("El tamaño no coincide con el ofrecido.");
        }

        Stream receiver;
        try
        {
            receiver = await transfer.ReceiverReady.Task.WaitAsync(RelayLimits.PipeRendezvousTimeout, http.RequestAborted);
        }
        catch (Exception)
        {
            transfers.Complete(transfer, success: false);
            return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
        }

        try
        {
            var copied = await CopyExactlyAsync(http.Request.Body, receiver, transfer.Size, http.RequestAborted);
            if (!copied)
            {
                transfers.Complete(transfer, success: false);
                return Results.BadRequest("El tamaño no coincide con el ofrecido.");
            }
            await receiver.FlushAsync(http.RequestAborted);
        }
        catch (Exception)
        {
            transfers.Complete(transfer, success: false);
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        }

        transfers.Complete(transfer, success: true);
        return Results.NoContent();
    }

    /// <summary>Copia exactamente <paramref name="size"/> bytes. Si llegan más o menos, devuelve false.</summary>
    private static async Task<bool> CopyExactlyAsync(Stream source, Stream destination, long size, CancellationToken ct)
    {
        var buffer = new byte[BufferSize];
        long total = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, ct);
            if (read == 0) return total == size;
            if (total + read > size) return false; // más datos de los ofrecidos
            await destination.WriteAsync(buffer.AsMemory(0, read), ct);
            total += read;
        }
    }
}
