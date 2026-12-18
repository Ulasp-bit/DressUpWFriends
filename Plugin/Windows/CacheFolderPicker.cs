using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using DressUpWFriends.Plugin.Mods;

namespace DressUpWFriends.Plugin.Windows;

// Campo para elegir la carpeta de los archivos de mods, como el de la carpeta de Penumbra: ruta, botón para
// buscarla y "Apply" a la derecha. Mientras no haya una carpeta válida aplicada, el campo parpadea con el
// color de error del tema. El plugin no crea la carpeta: la crea el jugador.
public sealed class CacheFolderPicker(CacheSettings cache)
{
    private readonly FileDialogManager dialog = new();
    private string? edit;
    private string? error;

    public void Draw(string id)
    {
        var scale = ImGuiHelpers.GlobalScale;
        edit ??= cache.Folder;
        var locked = cache.Locked;
        var applied = cache.IsReady && string.Equals(edit.Trim(), cache.Folder, StringComparison.OrdinalIgnoreCase);
        var attention = !cache.IsReady || error is not null;

        var apply = "Apply";
        var applyWidth = ImGui.CalcTextSize(apply).X + ImGui.GetStyle().FramePadding.X * 2;
        // El botón de icono mide el icono más su relleno (la carpeta es más ancha que alta).
        ImGui.PushFont(UiBuilder.IconFont);
        var iconWidth = ImGui.CalcTextSize(FontAwesomeIcon.FolderOpen.ToIconString()).X + ImGui.GetStyle().FramePadding.X * 2;
        ImGui.PopFont();
        var spacing = ImGui.GetStyle().ItemSpacing.X;

        ImGui.BeginDisabled(locked);
        {
            // Parpadeo suave: el borde y el fondo del campo van y vienen con el color de error del tema.
            var pushed = 0;
            if (attention)
            {
                var pulse = 0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 5f);
                ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 2 * scale);
                ImGui.PushStyleColor(ImGuiCol.Border, Theme.WithAlpha(Theme.Bad, 0.35f + 0.65f * pulse));
                ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Lerp(Theme.Panel, Theme.WithAlpha(Theme.Bad, 1f), 0.25f * pulse));
                pushed = 2;
            }
            ImGui.SetNextItemWidth(Math.Max(100 * scale, ImGui.GetContentRegionAvail().X - iconWidth - applyWidth - spacing * 2));
            if (ImGui.InputTextWithHint($"##cacheFolder{id}", @"For example D:\DressUp cache", ref edit, 260)) error = null;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Create an empty folder on a drive with enough free space, then choose it here.\nDon't use your Penumbra mod folder or a folder inside it.");
            if (pushed > 0)
            {
                ImGui.PopStyleColor(pushed);
                ImGui.PopStyleVar();
            }

            ImGui.SameLine();
            if (ImGuiComponents.IconButton($"##cacheBrowse{id}", FontAwesomeIcon.FolderOpen))
                dialog.OpenFolderDialog("Choose the plugin cache folder", (ok, path) =>
                {
                    if (!ok) return;
                    edit = path;
                    error = null;
                }, string.IsNullOrWhiteSpace(edit) ? null : edit, true);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Find the folder.");

            ImGui.SameLine();
            ImGui.BeginDisabled(applied);
            {
                var buttonPushed = 0;
                if (!applied)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, Theme.Violet);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.VioletHover);
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.VioletActive);
                    ImGui.PushStyleColor(ImGuiCol.Text, Theme.OnAccent);
                    buttonPushed = 4;
                }
                if (ImGui.Button($"{apply}##cacheApply{id}"))
                {
                    error = cache.Apply(edit);
                    if (error is null) edit = cache.Folder; // la ruta ya limpia
                }
                if (buttonPushed > 0) ImGui.PopStyleColor(buttonPushed);
            }
            ImGui.EndDisabled();
        }
        ImGui.EndDisabled();
        if (locked && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Leave the session to change it.");

        if (error is not null) ImGui.TextColored(Theme.Bad, error);
        else if (cache.IsReady && applied) ImGui.TextColored(Theme.Good, "The plugin cache is in this folder.");
        else if (cache.IsReady) ImGui.TextColored(Theme.TextSoft, "Press Apply to use this folder as the plugin cache.");

        dialog.Draw();
    }
}
