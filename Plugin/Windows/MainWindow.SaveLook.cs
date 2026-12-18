using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Network;
using DressUpWFriends.Plugin.Interop;
using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Mods;
using Glamourer.Api.Enums;

namespace DressUpWFriends.Plugin.Windows;

public sealed partial class MainWindow
{
    private void AskToSave(SaveMode mode)
    {
        saveMode = mode;
        saveName = LookSaver.DefaultName();
        saveMods = true;
        saveError = null;
        openSave = true;
    }

    // El cuadro de "Save look" (y su versión al salir de la sesión o cuando tu pareja se va).
    private void DrawSaveLook()
    {
        if (link.OfferSave && !ImGui.IsPopupOpen("Save look###saveLook")) AskToSave(SaveMode.PartnerLeft);
        if (openSave)
        {
            ImGui.OpenPopup("Save look###saveLook");
            openSave = false;
        }
        ImGui.SetNextWindowSize(new Vector2(420, 0), ImGuiCond.Appearing);
        if (!ImGui.BeginPopupModal("Save look###saveLook", ImGuiWindowFlags.AlwaysAutoResize)) return;
        // El aviso de "tu pareja se fue" ya no aplica (p. ej. empezó otra sesión): no tocar los mods de la nueva.
        if (saveMode == SaveMode.PartnerLeft && !link.OfferSave)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        if (saveMode == SaveMode.Leaving) ImGui.TextWrapped("Save your look before leaving? The mods your partner sent are removed when the session ends.");
        if (saveMode == SaveMode.PartnerLeft) ImGui.TextWrapped("Your partner left. Save your look before their mods are removed?");
        ImGui.SetNextItemWidth(320);
        Theme.Input("Name", null, ref saveName, 100);
        ImGui.Checkbox("Include mods and their options", ref saveMods);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("The mods your partner sent that are in this look stay in your Penumbra.");
        if (localDresser.CurrentBodyJson is { } bodyJson)
        {
            ImGui.Separator();
            ImGui.TextWrapped("Customize+ doesn't let plugins save profiles. To keep your body, copy it and use Import in the Templates tab of Customize+.");
            if (ImGui.Button("Copy body for Customize+"))
            {
                ImGui.SetClipboardText(BodyProfile.ToTemplateClipboard(bodyJson, saveName));
                Report(new ActionResult("Body copied. In Customize+, go to Templates and press Import.", false));
            }
            ImGui.Separator();
        }

        var save = saveMode == SaveMode.Leaving ? "Save and leave" : "Save";
        if (ImGui.Button(save))
        {
            if (localPlayerIndex() is { } me)
            {
                var result = saver.Save(me, saveName, saveMods);
                Report(result);
                saveError = result.IsError ? result.Message : null;
                if (!result.IsError)
                {
                    FinishSave(saved: true);
                    ImGui.CloseCurrentPopup();
                }
            }
            else saveError = "Log in to a character first.";
        }
        // El error se muestra aquí: detrás del cuadro no se ve.
        if (saveError is not null) ImGui.TextColored(Red, saveError);
        ImGui.SameLine();
        if (saveMode != SaveMode.Normal && ImGui.Button(saveMode == SaveMode.Leaving ? "Leave without saving" : "Don't save"))
        {
            FinishSave(saved: false);
            ImGui.CloseCurrentPopup();
        }
        if (saveMode != SaveMode.PartnerLeft)
        {
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    // Después de guardar (o no): si era al salir, se sale; los mods sin guardar se borran. Sin guardar,
    // siempre vuelves a tu look; guardando, decide el ajuste.
    private void FinishSave(bool saved)
    {
        if (saveMode == SaveMode.Leaving) link.Leave(declinedSave: !saved);
        if (saveMode == SaveMode.PartnerLeft) link.FinishPartnerLeft(saved);
    }

    // ---------------------------------------------------------------- Choques entre mods
}
