using DressUpWFriends.Shared;
using DressUpWFriends.Relay;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// Singletons: una sola instancia compartida por todas las conexiones.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SessionRegistry>();
builder.Services.AddSingleton<TransferRegistry>();
builder.Services.AddSingleton<ConnectionLimiter>();

builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = RelayLimits.MaxHubMessageBytes;
    options.EnableDetailedErrors = false; // no filtrar detalles internos; los HubException sí llegan
});

// Caddy está delante: la IP real llega en X-Forwarded-For. Por defecto solo se confía en ese
// header cuando la conexión viene de localhost (Caddy), así que desde fuera no se puede falsificar.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);

// Kestrel rechaza cuerpos HTTP más grandes que el archivo máximo permitido.
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Limits.MaxRequestBodySize = RelayLimits.MaxBlobBytes;
    kestrel.AddServerHeader = false; // no anunciar qué servidor web usamos
});

var app = builder.Build();

app.UseForwardedHeaders();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapHub<RelayHub>(Protocol.HubPath);
app.MapBlobEndpoints();

app.Run();

// Necesario para que el proyecto de pruebas pueda levantar este servidor en memoria.
public partial class Program;
