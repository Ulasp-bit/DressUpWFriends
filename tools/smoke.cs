#:package Microsoft.AspNetCore.SignalR.Client@10.*
// Los scripts de un archivo vienen en modo AOT; SignalR necesita JSON por reflexión.
#:project ../Shared/DressUpWFriends.Shared.csproj
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true
// Prueba de humo contra el relay real (WebSockets a través de Caddy).
// Uso:  dotnet run tools/smoke.cs -- https://dressup.ulaslab.duckdns.org
using System.Diagnostics;
using DressUpWFriends.Shared;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

var baseUrl = (args.Length > 0 ? args[0] : "https://dressup.ulaslab.duckdns.org").TrimEnd('/');
using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

Console.WriteLine($"health: {await http.GetStringAsync("/health")}");

HubConnection Connect() => new HubConnectionBuilder()
    .WithUrl(baseUrl + Protocol.HubPath, o => o.Transports = HttpTransportType.WebSockets)
    .Build();

await using var dressee = Connect();
await using var dresser = Connect();

var paired = new TaskCompletionSource<bool>();
var message = new TaskCompletionSource<string>();
var offer = new TaskCompletionSource<(string Id, string Hash, long Size)>();
var accepted = new TaskCompletionSource<string>();
dressee.On(Protocol.Events.Paired, () => paired.TrySetResult(true));
dressee.On<string, string>(Protocol.Events.Message, (k, p) => message.TrySetResult($"{k}:{p}"));
dressee.On<string, string, long>(Protocol.Events.BlobOffered, (i, h, s) => offer.TrySetResult((i, h, s)));
dresser.On<string, string>(Protocol.Events.BlobAccepted, (_, t) => accepted.TrySetResult(t));

await dressee.StartAsync();
await dresser.StartAsync();
Console.WriteLine($"transport ok (ws), ids: {dressee.ConnectionId?[..6]} / {dresser.ConnectionId?[..6]}");

var code = await dressee.InvokeAsync<string>(Protocol.Methods.CreatePairCode);
await dresser.InvokeAsync(Protocol.Methods.JoinPair, code);
Console.WriteLine($"pairing con código {code}: emparejados = {await paired.Task.WaitAsync(TimeSpan.FromSeconds(10))}");

await dresser.InvokeAsync(Protocol.Methods.Send, "glamourer", "hola");
Console.WriteLine($"mensaje: {await message.Task.WaitAsync(TimeSpan.FromSeconds(10))}");

var data = RandomNumberGenerator.GetBytes(5 * 1024 * 1024);
var hash = Convert.ToHexString(SHA256.HashData(data));
var id = await dresser.InvokeAsync<string>(Protocol.Methods.OfferBlob, hash, (long)data.Length);
await offer.Task.WaitAsync(TimeSpan.FromSeconds(10));
var downloadToken = await dressee.InvokeAsync<string>(Protocol.Methods.AcceptBlob, id);
var uploadToken = await accepted.Task.WaitAsync(TimeSpan.FromSeconds(10));

var sw = Stopwatch.StartNew();
var download = Task.Run(async () =>
{
    using var req = new HttpRequestMessage(HttpMethod.Get, Protocol.BlobPath(id));
    req.Headers.Add(Protocol.TransferTokenHeader, downloadToken);
    using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
    res.EnsureSuccessStatusCode();
    return await res.Content.ReadAsByteArrayAsync();
});
using (var put = new HttpRequestMessage(HttpMethod.Put, Protocol.BlobPath(id)) { Content = new ByteArrayContent(data) })
{
    put.Headers.Add(Protocol.TransferTokenHeader, uploadToken);
    var res = await http.SendAsync(put);
    Console.WriteLine($"subida: {(int)res.StatusCode}");
}
var received = await download.WaitAsync(TimeSpan.FromSeconds(60));
var ok = Convert.ToHexString(SHA256.HashData(received)) == hash;
Console.WriteLine($"archivo 5 MB: {(ok ? "SHA-256 OK" : "SHA-256 DISTINTO")} en {sw.ElapsedMilliseconds} ms");
return ok ? 0 : 1;
