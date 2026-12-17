using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

// Lo que muestra una notificación (recibir o enviar mods), sin dibujar nada: se ve mientras hay
// archivos en camino, dice "listo" unos segundos al terminar y se oculta. Un clic la esconde hasta la
// siguiente tanda.
public sealed class ToastLane(string title, string doneText)
{
    public const double DoneSeconds = 4;

    private readonly TransferProgress progress = new();
    private DateTime? hideAt;
    private bool dismissed;

    public string Title { get; } = title;
    public string Text { get; private set; } = "";
    public float Progress { get; private set; }
    public bool Done { get; private set; }
    public bool Visible { get; private set; }

    public void Update(int files, long bytes, DateTime now)
    {
        var view = progress.Update(files, bytes);
        if (view.Active)
        {
            Visible = !dismissed;
            Done = false;
            hideAt = null;
            Text = TransferProgress.Describe(view.Files, view.Bytes);
            Progress = view.Progress;
        }
        else if (view.Finished)
        {
            if (Visible)
            {
                Done = true;
                Progress = 1f;
                Text = doneText;
                hideAt = now.AddSeconds(DoneSeconds);
            }
            dismissed = false;
        }
        if (hideAt is { } at && now >= at)
        {
            Visible = false;
            hideAt = null;
        }
    }

    // Clic del usuario: se esconde (si la tanda sigue, hasta la próxima).
    public void Dismiss()
    {
        dismissed = !Done;
        Visible = false;
        hideAt = null;
    }

    // Sin sesión o con el ajuste apagado: fuera, sin "listo".
    public void Cancel()
    {
        Visible = false;
        dismissed = false;
        hideAt = null;
        progress.Update(0, 0);
    }
}
