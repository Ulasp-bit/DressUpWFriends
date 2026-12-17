using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Windows;

namespace DressUpWFriends.Plugin;

/// <summary>
/// Punto de entrada: Dalamud crea esta clase al cargar el plugin y llama a Dispose al descargarlo.
/// Los servicios con [PluginService] los rellena Dalamud automáticamente.
/// </summary>
public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/dressup";

    [PluginService] private static IDalamudPluginInterface PluginInterface { get; set; } = null!;
    [PluginService] private static ICommandManager Commands { get; set; } = null!;
    [PluginService] private static IPluginLog Log { get; set; } = null!;
    [PluginService] private static IDataManager Data { get; set; } = null!;
    [PluginService] private static IObjectTable Objects { get; set; } = null!;
    [PluginService] private static IClientState ClientState { get; set; } = null!;

    private readonly WindowSystem windows = new("DressUpWFriends");
    private readonly MainWindow mainWindow;

    private readonly PenumbraIpc penumbra;
    private readonly GlamourerIpc glamourer;
    private readonly CustomizePlusIpc customizePlus;
    private readonly Dresser dresser;

    // Se llena en segundo plano; "volatile" para que el hilo de la UI vea el valor nuevo en cuanto esté listo.
    private volatile Catalogs? catalogs;
    private volatile ModCatalog? modCatalog;
    private int loadingMods; // 1 mientras se lee la lista de mods (evita lecturas dobles)

    public Plugin()
    {
        penumbra = new PenumbraIpc(PluginInterface);
        glamourer = new GlamourerIpc(PluginInterface);
        customizePlus = new CustomizePlusIpc(PluginInterface);
        dresser = new Dresser(glamourer, penumbra, customizePlus);
        ClientState.Logout += OnLogout;

        // La hoja de objetos del juego es grande: cargarla sin congelar el juego.
        Task.Run(() =>
        {
            try
            {
                var loaded = new Catalogs(GameData.LoadItems(Data), GameData.LoadDyes(Data));
                catalogs = loaded;
                Log.Information($"Loaded {loaded.Items.Count} wearable items and {loaded.Dyes.All.Count - 1} dyes.");
                ReloadMods();
            }
            catch (Exception e)
            {
                Log.Error(e, "Could not load game data.");
            }
        });

        mainWindow = new MainWindow(CheckDependencies, glamourer, penumbra, customizePlus, dresser, () => catalogs, () => modCatalog, ReloadMods, LocalPlayerIndex,
            idx => Objects[idx]?.Address ?? 0);
        windows.AddWindow(mainWindow);

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainWindow;
        // El engranaje de /xlplugins abre la misma ventana hasta que haya una de ajustes propia.
        PluginInterface.UiBuilder.OpenConfigUi += ToggleMainWindow;
        Commands.AddHandler(Command, new CommandInfo((_, _) => ToggleMainWindow())
        {
            HelpMessage = "Open DressUpWFriends.",
        });

        Log.Information("DressUpWFriends loaded.");
    }

    /// <summary>Lee de Penumbra qué mods cambian ropa (en segundo plano: con muchos mods tarda un poco).</summary>
    private void ReloadMods()
    {
        if (catalogs is not { } loaded || Interlocked.Exchange(ref loadingMods, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                var result = penumbra.LoadModCatalog(loaded.Items);
                modCatalog = result;
                Log.Information($"Found {result.Count} Penumbra mods that change gear.");
            }
            catch (Exception e)
            {
                modCatalog ??= ModCatalog.Empty;
                Log.Warning(e, "Could not read the Penumbra mod list.");
            }
            finally
            {
                Interlocked.Exchange(ref loadingMods, 0);
            }
        });
    }

    private IReadOnlyList<IpcStatus> CheckDependencies() =>
        [penumbra.Check(), glamourer.Check(), customizePlus.Check()];

    /// <summary>Índice del personaje propio en la tabla de objetos del juego (null si no hay sesión).</summary>
    private static int? LocalPlayerIndex() => Objects.LocalPlayer?.ObjectIndex;

    private void ToggleMainWindow() => mainWindow.Toggle();

    // Al cerrar sesión: quitar los mods temporales y olvidar la foto (el siguiente personaje no debe recibirla).
    private void OnLogout(int type, int code) => dresser.Cleanup();

    public void Dispose()
    {
        mainWindow.Shutdown();
        // Sin esto, los mods activados temporalmente seguirían activos hasta reiniciar el juego.
        dresser.Cleanup();
        ClientState.Logout -= OnLogout;
        Commands.RemoveHandler(Command);
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleMainWindow;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainWindow;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        windows.RemoveAllWindows();
    }
}
