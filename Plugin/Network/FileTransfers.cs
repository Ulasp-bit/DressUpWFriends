using System.Collections.Concurrent;
using System.Security.Cryptography;
using DressUpWFriends.Plugin.Mods;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Network;

// Pide y manda archivos de mods con la pareja.
// 1. Quien necesita archivos manda "need" (por el canal cifrado) con sus hashes.
// 2. Quien los tiene los ofrece en el relay y manda "file" (cifrado) con la llave de cada uno.
// Al relay se le anuncia un hash al azar: no puede saber qué archivo es.
// 3. El que pidió acepta solo lo que pidió, con el tamaño justo; lo descarga, lo descifra y
// comprueba el SHA-256 antes de guardarlo.
// Solo se mandan archivos que ya están en un paquete tuyo o en tu caché: pedir otra cosa de tu PC
// no es posible. Todo esto corre fuera del hilo del juego.
public sealed class FileTransfers : IDisposable
{
    public const int MaxPerRequest = ModPack.MaxFiles;
    // Lo máximo que se descarga en una sesión (para que nadie te llene el disco).
    public const long MaxSessionBytes = 2L * 1024 * 1024 * 1024;
    // Cuántos archivos se envían a la vez (cada uno espera varios mensajes antes de empezar a subir).
    public const int DefaultParallelUploads = 8;   // medido: 3→12 a la vez bajó 24 MB de 5.5 s a 4.8 s
    private static readonly TimeSpan AcceptTimeout = TimeSpan.FromMinutes(10);

    private readonly IBlobTransport blobs;
    private readonly Func<string, JObject, Task> sendSecure;
    private readonly FileStore store;
    private readonly Action<Exception, string> log;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim uploadSlots;

    private readonly ConcurrentDictionary<string, (long Size, string Extension)> wanted = new();
    private readonly ConcurrentDictionary<string, byte> requested = new();
    private readonly ConcurrentDictionary<string, byte> downloading = new();
    private readonly ConcurrentDictionary<string, byte> serving = new();
    private readonly ConcurrentDictionary<string, long> offers = new();                     // transferId → tamaño cifrado
    private readonly ConcurrentDictionary<string, (string Hash, byte[] Key)> keys = new();  // transferId → archivo y llave
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> accepted = new();

    private long receivedBytes;
    // Lo que ya llegó completo (sin cifrar). El límite cuenta esto más lo que falta por llegar: un
    // archivo que falla y se vuelve a pedir no se cuenta dos veces.
    private long committedBytes;

    // Ya se pidió el máximo de la sesión: no se piden más archivos.
    public bool LimitReached { get; private set; }
    private long sentBytes;

    public FileTransfers(IBlobTransport blobs, Func<string, JObject, Task> sendSecure, FileStore store, Action<Exception, string> log,
        int parallelUploads = DefaultParallelUploads)
    {
        uploadSlots = new SemaphoreSlim(parallelUploads);
        this.blobs = blobs;
        this.sendSecure = sendSecure;
        this.store = store;
        this.log = log;
        blobs.BlobOffered += OnBlobOffered;
        blobs.BlobAccepted += OnBlobAccepted;
    }

    // Llegó un archivo (para volver a montar los paquetes que lo esperaban).
    public event Action? FileArrived;

    // Cuántos archivos y bytes faltan por llegar.
    public (int Files, long Bytes) Pending => (wanted.Count, wanted.Values.Sum(w => w.Size));
    public long ReceivedBytes => Interlocked.Read(ref receivedBytes);
    public long SentBytes => Interlocked.Read(ref sentBytes);
    public int Uploading => serving.Count;

    // Pide los archivos que falten (los que ya se pidieron no se vuelven a pedir).
    public void Request(IEnumerable<(string Hash, long Size, string Extension)> files)
    {
        var fresh = new List<(string Hash, long Size)>();
        var used = Interlocked.Read(ref committedBytes) + wanted.Values.Sum(w => w.Size);
        foreach (var (hash, size, extension) in files)
        {
            if (store.Has(hash) || requested.ContainsKey(hash)) continue;
            var counted = wanted.ContainsKey(hash); // ya se esperaba (falló y se vuelve a pedir)
            if (!counted && used + size > MaxSessionBytes)
            {
                LimitReached = true;
                continue;
            }
            if (!counted) used += size;
            wanted[hash] = (size, extension);
            if (requested.TryAdd(hash, 0)) fresh.Add((hash, size));
        }
        foreach (var chunk in fresh.Chunk(MaxPerRequest))
            _ = Run(() => sendSecure("need", new JObject { ["files"] = new JArray(chunk.Select(f => f.Hash)) }), "Could not ask for files.");
    }

    // Olvida lo que se estaba esperando (ya no hace falta).
    public void ForgetWanted()
    {
        wanted.Clear();
        requested.Clear();
    }

    // La pareja pidió archivos: se mandan los que tengas.
    public void OnNeed(JObject data)
    {
        if (data["files"] is not JArray list) return;
        foreach (var token in list.Take(MaxPerRequest))
        {
            if (token.Type != JTokenType.String || token.Value<string>() is not { } hash || !ModPack.IsHash(hash)) continue;
            if (store.PathOf(hash) is not { } path || !serving.TryAdd(hash, 0)) continue;
            _ = Upload(hash, path);
        }
    }

    // La pareja mandó la llave de un archivo que ofreció.
    public void OnFile(JObject data)
    {
        var id = data["id"]?.Type == JTokenType.String ? data["id"]!.Value<string>() : null;
        var hash = data["h"]?.Type == JTokenType.String ? data["h"]!.Value<string>() : null;
        var key = data["k"]?.Type == JTokenType.String ? TryBase64(data["k"]!.Value<string>()!) : null;
        if (id is not { Length: > 0 and <= 128 } || !ModPack.IsHash(hash) || key is not { Length: BlobCrypto.KeySize }) return;
        keys[id] = (hash!, key);
        TryStartDownload(id);
    }

    private void OnBlobOffered(string transferId, string _, long size)
    {
        offers[transferId] = size;
        TryStartDownload(transferId);
    }

    private void OnBlobAccepted(string transferId, string uploadToken)
    {
        if (accepted.TryGetValue(transferId, out var waiting)) waiting.TrySetResult(uploadToken);
    }

    // Cuando ya se tiene la oferta del relay y la llave de la pareja: aceptar o rechazar.
    private void TryStartDownload(string transferId)
    {
        if (!offers.TryGetValue(transferId, out var size) || !keys.TryGetValue(transferId, out var file)) return;
        offers.TryRemove(transferId, out _);
        keys.TryRemove(transferId, out _);

        var ok = wanted.TryGetValue(file.Hash, out var want)
                 && size == BlobCrypto.CipherSize(want.Size)
                 && downloading.TryAdd(file.Hash, 0);
        if (!ok)
        {
            _ = Run(() => blobs.DeclineBlobAsync(transferId), "Could not decline a file.");
            return;
        }
        _ = Download(transferId, file.Hash, file.Key, size, want.Size, want.Extension);
    }

    private async Task Download(string transferId, string hash, byte[] key, long size, long plainSize, string extension)
    {
        var part = store.NewPartFile();
        var success = false;
        try
        {
            var token = await blobs.AcceptBlobAsync(transferId);
            string got = "";
            await blobs.DownloadAsync(transferId, token, async body =>
            {
                await using var output = File.Create(part);
                got = await BlobCrypto.DecryptAsync(new CountingStream(body, n => Interlocked.Add(ref receivedBytes, n)), size, output, key, stop.Token);
            }, stop.Token);

            if (got != hash) throw new CryptographicException("The file did not match its hash.");
            store.Commit(part, hash, extension);
            Interlocked.Add(ref committedBytes, plainSize);
            wanted.TryRemove(hash, out _);
            success = true;
            FileArrived?.Invoke();
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            log(e, "A file from your partner could not be downloaded.");
        }
        catch (Exception) { /* se terminó la sesión */ }
        finally
        {
            downloading.TryRemove(hash, out _);
            if (!success)
            {
                requested.TryRemove(hash, out _); // se puede volver a pedir
                try { File.Delete(part); } catch (Exception) { }
            }
        }
    }

    private async Task Upload(string hash, string path)
    {
        var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? transferId = null;
        await uploadSlots.WaitAsync(stop.Token).ConfigureAwait(false);
        try
        {
            var plainSize = new FileInfo(path).Length;
            var cipherSize = BlobCrypto.CipherSize(plainSize);
            var key = BlobCrypto.NewKey();

            // Al relay solo le llega un hash al azar y el tamaño.
            transferId = await blobs.OfferBlobAsync(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), cipherSize);
            accepted[transferId] = waiting;
            await sendSecure("file", new JObject { ["id"] = transferId, ["h"] = hash, ["k"] = Convert.ToBase64String(key) });

            var token = await waiting.Task.WaitAsync(AcceptTimeout, stop.Token);
            await blobs.UploadAsync(transferId, token, cipherSize, async request =>
            {
                await using var source = File.OpenRead(path);
                await BlobCrypto.EncryptAsync(source, plainSize, new CountingStream(request, n => Interlocked.Add(ref sentBytes, n)), key, stop.Token);
            }, stop.Token);
        }
        catch (Exception e) when (!stop.IsCancellationRequested && e is not TimeoutException)
        {
            log(e, "A file could not be sent to your partner.");
        }
        catch (Exception) { /* rechazado, vencido o sesión terminada */ }
        finally
        {
            if (transferId is not null) accepted.TryRemove(transferId, out _);
            serving.TryRemove(hash, out _);
            uploadSlots.Release();
        }
    }

    private async Task Run(Func<Task> action, string message)
    {
        try { await action(); }
        catch (Exception e) when (!stop.IsCancellationRequested) { log(e, message); }
        catch (Exception) { }
    }

    private static byte[]? TryBase64(string text)
    {
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return null; }
    }

    public void Dispose()
    {
        blobs.BlobOffered -= OnBlobOffered;
        blobs.BlobAccepted -= OnBlobAccepted;
        stop.Cancel();
        foreach (var waiting in accepted.Values) waiting.TrySetCanceled();
    }

    // Cuenta los bytes que pasan (para mostrar el progreso).
    private sealed class CountingStream(Stream inner, Action<int> counted) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
        public override int Read(byte[] buffer, int offset, int count) { var n = inner.Read(buffer, offset, count); counted(n); return n; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) { var n = await inner.ReadAsync(buffer, ct); counted(n); return n; }
        public override void Write(byte[] buffer, int offset, int count) { inner.Write(buffer, offset, count); counted(count); }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { await inner.WriteAsync(buffer, ct); counted(buffer.Length); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
