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
    private void DrawStatus()
    {
        ImGui.TextUnformatted("Required plugins");
        ImGui.Separator();

        if (ImGui.BeginTable("##ipc", 3, ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Plugin");
            ImGui.TableSetupColumn("API");
            ImGui.TableSetupColumn("Status");
            ImGui.TableHeadersRow();
            foreach (var status in statuses)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(status.Plugin);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(status.Version);
                ImGui.TableNextColumn();
                ImGui.TextColored(status.Available ? Green : Red, status.Available ? "OK" : status.Problem ?? "Unavailable");
            }
            ImGui.EndTable();
        }

        ImGui.Spacing();
        if (ImGui.Button("Check again")) statuses = checkAll();
    }
}
