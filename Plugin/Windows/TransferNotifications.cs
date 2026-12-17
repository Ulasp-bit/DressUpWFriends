using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin.Services;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

/// <summary>
/// Notificaciones de Dalamud (en la esquina de la pantalla) con barra de progreso mientras llegan o se envían
/// mods de la pareja. Se ven aunque la ventana del plugin esté cerrada. Se pueden apagar en los ajustes.
/// </summary>
public sealed class TransferNotifications : IDisposable
{
    private readonly INotificationManager manager;
    private readonly Lane receiving = new("Receiving mods from your partner", "Mods received.");
    private readonly Lane sending = new("Sending mods to your partner", "Mods sent.");

    public TransferNotifications(INotificationManager manager) => this.manager = manager;

    /// <summary>Se llama cada frame con lo que falta. Sin sesión o con el ajuste apagado, no se muestra nada.</summary>
    public void Update(bool show, int receiveFiles, long receiveBytes, int sendFiles)
    {
        if (!show)
        {
            receiving.Cancel();
            sending.Cancel();
            return;
        }
        receiving.Update(manager, receiveFiles, receiveBytes);
        sending.Update(manager, sendFiles, 0);
    }

    public void Dispose()
    {
        receiving.Cancel();
        sending.Cancel();
    }

    /// <summary>Una notificación (recibir o enviar) y su progreso.</summary>
    private sealed class Lane(string title, string doneText)
    {
        private readonly TransferProgress progress = new();
        private IActiveNotification? active;

        public void Update(INotificationManager manager, int files, long bytes)
        {
            var view = progress.Update(files, bytes);
            if (view.Active)
            {
                var text = TransferProgress.Describe(view.Files, view.Bytes);
                if (active is null || active.DismissReason is not null)
                {
                    active = manager.AddNotification(new Notification
                    {
                        Title = title,
                        Content = text,
                        Type = NotificationType.Info,
                        Progress = view.Progress,
                        InitialDuration = TimeSpan.MaxValue,   // queda hasta que termine
                        UserDismissable = true,
                    });
                }
                else
                {
                    active.Content = text;
                    active.Progress = view.Progress;
                }
            }
            else if (view.Finished && active is { DismissReason: null } done)
            {
                // Terminó: barra llena, "listo" y se va sola a los pocos segundos.
                done.Progress = 1f;
                done.Content = doneText;
                done.Type = NotificationType.Success;
                done.HardExpiry = DateTime.Now.AddSeconds(4);
                active = null;
            }
        }

        /// <summary>Sin sesión: se quita sin decir "listo" (no terminó, se cortó).</summary>
        public void Cancel()
        {
            active?.DismissNow();
            active = null;
            progress.Update(0, 0);
        }
    }
}
