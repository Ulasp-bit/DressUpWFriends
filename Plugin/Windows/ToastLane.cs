using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

// Lo que muestra una notificación (recibir o enviar mods), sin dibujar nada: se ve mientras hay
// archivos en camino, dice "listo" (o "cancelado") unos segundos al terminar y se oculta. Un clic la
// esconde hasta la siguiente tanda.
public sealed class ToastLane(string title, string doneText)
{
    public const double DoneSeconds = 4;

    private readonly TransferProgress progress = new();
    private DateTime? hideAt;
    private bool dismissed;
    // Tras cancelar, lo que estaba a medias tarda un momento en parar: hasta entonces no cuenta como tanda nueva.
    private DateTime? stoppingUntil;

    public string Title { get; } = title;
    public string Text { get; private set; } = "";
    public float Progress { get; private set; }
    public bool Done { get; private set; }        // ya no hay nada en camino: terminó o se canceló
    public bool Cancelled { get; private set; }
    public bool Visible { get; private set; }

    public void Update(int files, long bytes, DateTime now)
    {
        var view = progress.Update(files, bytes);
        if (now >= stoppingUntil) stoppingUntil = null;
        if (stoppingUntil is not null)
        {
            if (!view.Active) stoppingUntil = null;
        }
        else if (view.Active)
        {
            Visible = !dismissed;
            Done = false;
            Cancelled = false;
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

    // Se cancelaron las transferencias (tú o tu pareja): lo dice unos segundos en vez de "listo".
    public void MarkCancelled(DateTime now)
    {
        if (Done || (!Visible && !dismissed)) return;
        stoppingUntil = now.AddSeconds(DoneSeconds);
        dismissed = false;
        Done = true;
        Cancelled = true;
        Text = "Cancelled.";
        if (Visible) hideAt = stoppingUntil;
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
        Done = false;
        Cancelled = false;
        stoppingUntil = null;
        hideAt = null;
        progress.Update(0, 0);
    }
}
