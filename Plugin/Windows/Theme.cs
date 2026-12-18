using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace DressUpWFriends.Plugin.Windows;

// Paleta "Morado Cyberpunk" (la de la terminal del usuario) y piezas de estilo de la ventana (solo dentro de ella: el resto de Dalamud no cambia).
// Referencias del usuario: Synastry (sobrio), Slappy & Grabby (secciones con franja), Character
// Select+ (un botón principal llamativo), GatherBuddy (chips redondeados).
public static class Theme
{
    // El tema elegido en los ajustes (por defecto, "Morado Cyberpunk" de la terminal del usuario).
    public static ThemePalette Current { get; set; } = ThemePresets.Default;

    // Los nombres de siempre (Violet, Lilac...) apuntan al color de acento del tema actual.
    public static Vector4 Background => Current.Background;
    public static Vector4 Panel => Current.Panel;
    public static Vector4 PanelHover => Current.PanelHover;
    public static Vector4 PanelActive => Current.PanelActive;
    public static Vector4 Border => Current.Border;
    public static Vector4 Violet => Current.Accent;
    public static Vector4 VioletHover => Current.AccentHover;
    public static Vector4 VioletActive => Current.AccentActive;
    public static Vector4 Lilac => Current.AccentLight;
    public static Vector4 Text => Current.Text;
    public static Vector4 TextSoft => Current.TextSoft;
    public static Vector4 OnAccent => Current.OnAccent;
    // Colores de estado: los mismos en todos los temas oscuros; los claros usan versiones más oscuras.
    public static Vector4 Good => Current.Good;
    public static Vector4 Warn => Current.Warn;
    public static Vector4 Bad => Current.Bad;

    public static Vector4 Hex(uint rgb, float alpha = 1f) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

    public static Vector4 WithAlpha(Vector4 color, float alpha) => color with { W = color.W * alpha };

    // Un campo de texto con borde fino del color de borde del tema: el fondo del campo casi no contrasta con
    // los paneles (y en las ventanas emergentes es el mismo color), el borde sí. hint null = sin texto guía.
    public static bool Input(string id, string? hint, ref string text, int maxLength,
        ImGuiInputTextFlags flags = ImGuiInputTextFlags.None, Vector4? border = null, float thickness = 1f)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, thickness * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale);
        ImGui.PushStyleColor(ImGuiCol.Border, border ?? Border);
        try
        {
            return hint is null
                ? ImGui.InputText(id, ref text, maxLength, flags)
                : ImGui.InputTextWithHint(id, hint, ref text, maxLength, flags);
        }
        finally
        {
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
        }
    }

    // Los colores de ImGui que cambia el tema (se arman con el tema actual).
    private static (ImGuiCol Col, Vector4 Color)[] Colors() =>
    [
        (ImGuiCol.WindowBg, Background), (ImGuiCol.ChildBg, Current.ChildBg), (ImGuiCol.PopupBg, Background),
        (ImGuiCol.Border, Border), (ImGuiCol.Separator, Border),
        (ImGuiCol.Text, Text), (ImGuiCol.TextDisabled, TextSoft),
        (ImGuiCol.TitleBg, Background), (ImGuiCol.TitleBgActive, Panel), (ImGuiCol.TitleBgCollapsed, Background),
        (ImGuiCol.FrameBg, Panel), (ImGuiCol.FrameBgHovered, PanelHover), (ImGuiCol.FrameBgActive, PanelActive),
        (ImGuiCol.Button, Panel), (ImGuiCol.ButtonHovered, PanelHover), (ImGuiCol.ButtonActive, PanelActive),
        (ImGuiCol.Header, Current.Header), (ImGuiCol.HeaderHovered, Current.HeaderHover), (ImGuiCol.HeaderActive, PanelActive),
        (ImGuiCol.Tab, Panel), (ImGuiCol.TabHovered, PanelHover), (ImGuiCol.TabActive, PanelActive),
        (ImGuiCol.CheckMark, Violet), (ImGuiCol.SliderGrab, Violet), (ImGuiCol.SliderGrabActive, VioletHover),
        (ImGuiCol.ScrollbarGrab, Border), (ImGuiCol.ScrollbarGrabHovered, PanelActive), (ImGuiCol.ScrollbarBg, Background),
        (ImGuiCol.PlotHistogram, Violet), (ImGuiCol.TextSelectedBg, WithAlpha(Violet, 0.35f)),
        (ImGuiCol.ResizeGrip, Border), (ImGuiCol.ResizeGripHovered, Violet), (ImGuiCol.ResizeGripActive, VioletActive),
        (ImGuiCol.ModalWindowDimBg, Hex(0x000000, 0.55f)),
    ];
    private static readonly (ImGuiStyleVar Var, float Value)[] Roundings =
    [
        (ImGuiStyleVar.WindowRounding, 8), (ImGuiStyleVar.ChildRounding, 6), (ImGuiStyleVar.PopupRounding, 6),
        (ImGuiStyleVar.FrameRounding, 4), (ImGuiStyleVar.GrabRounding, 4), (ImGuiStyleVar.TabRounding, 4),
        (ImGuiStyleVar.ScrollbarRounding, 6),
    ];

    // Pone la paleta (antes de abrir la ventana). Devuelve cuántos colores/estilos quitar después.
    public static (int Colors, int Vars) Push()
    {
        var colors = Colors();
        foreach (var (col, color) in colors) ImGui.PushStyleColor(col, color);
        foreach (var (var, value) in Roundings) ImGui.PushStyleVar(var, value);
        // Margen alrededor de la ventana (tiene que ponerse antes de abrirla para que cuente).
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(16, 8));
        return (colors.Length, Roundings.Length + 1);
    }

    public static void Pop((int Colors, int Vars) pushed)
    {
        ImGui.PopStyleVar(pushed.Vars);
        ImGui.PopStyleColor(pushed.Colors);
    }

    // Título de sección plegable: franja violeta a la izquierda y título en mayúsculas.
    public static bool Section(string title, string id)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Lilac);
        var open = ImGui.CollapsingHeader($"{title.ToUpperInvariant()}###{id}", ImGuiTreeNodeFlags.DefaultOpen);
        ImGui.PopStyleColor();
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddRectFilled(min, new Vector2(min.X + 3, max.Y), ImGui.GetColorU32(Violet));
        return open;
    }

    // Encabezado fijo (no se pliega) con la misma franja: para lo que debe estar siempre a mano.
    public static void Heading(string title)
    {
        ImGui.Spacing();
        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(6, 0));
        ImGui.SameLine();
        ImGui.TextColored(Lilac, title.ToUpperInvariant());
        var max = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddRectFilled(start, new Vector2(start.X + 3, max.Y), ImGui.GetColorU32(Violet));
        ImGui.Separator();
    }

    // Etiqueta en mayúsculas y color suave (encabezados pequeños, como en Character Select+).
    public static void Label(string text) => ImGui.TextColored(TextSoft, text.ToUpperInvariant());

    // Chip redondeado con un punto de color (estado). Devuelve true si se hizo clic.
    public static bool Chip(string text, Vector4 dot, string id)
    {
        var height = ImGui.GetFrameHeight();
        var radius = height * 0.18f;
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, height / 2);
        ImGui.PushStyleColor(ImGuiCol.Button, Panel);
        ImGui.PushStyleColor(ImGuiCol.Border, Border);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        var clicked = ImGui.Button($"     {text}###{id}");
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
        var min = ImGui.GetItemRectMin();
        ImGui.GetWindowDrawList().AddCircleFilled(new Vector2(min.X + height * 0.55f, min.Y + height / 2), radius, ImGui.GetColorU32(dot));
        return clicked;
    }

    // El botón principal (violeta sólido). Solo uno por pantalla.
    public static bool PrimaryButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Violet);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, VioletHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, VioletActive);
        ImGui.PushStyleColor(ImGuiCol.Text, OnAccent);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    // Interruptor de dos lados en forma de píldora; el lado elegido va en violeta.
    // Ancho del interruptor de dos mitades (para centrarlo antes de dibujarlo).
    public static float SegmentedWidth(string firstLabel, string secondLabel) =>
        2 * (Math.Max(ImGui.CalcTextSize(firstLabel).X, ImGui.CalcTextSize(secondLabel).X) + 28 * ImGuiHelpers.GlobalScale);

    // Interruptor de dos mitades en una sola pastilla redonda, con una línea en medio; la mitad elegida
    // va en violeta. Se dibuja a mano para que las dos mitades queden exactamente a la misma altura.
    public static void Segmented(string id, ref bool second, string firstLabel, string secondLabel, float height = 0)
    {
        if (height <= 0) height = ImGui.GetFrameHeight();
        var half = SegmentedWidth(firstLabel, secondLabel) / 2;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var radius = height / 2;
        var end = start + new Vector2(half * 2, height);
        draw.AddRectFilled(start, end, ImGui.GetColorU32(Panel), radius);

        ImGui.PushID(id);
        for (var i = 0; i < 2; i++)
        {
            var isSecond = i == 1;
            var min = start + new Vector2(half * i, 0);
            var max = min + new Vector2(half, height);
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton($"##half{i}", new Vector2(half, height))) second = isSecond;
            var on = isSecond == second;
            var hovered = ImGui.IsItemHovered();
            var corners = isSecond ? ImDrawFlags.RoundCornersRight : ImDrawFlags.RoundCornersLeft;
            if (on || hovered) draw.AddRectFilled(min, max, ImGui.GetColorU32(on ? (hovered ? VioletHover : Violet) : PanelHover), radius, corners);
            var label = isSecond ? secondLabel : firstLabel;
            var text = ImGui.CalcTextSize(label);
            draw.AddText(min + (new Vector2(half, height) - text) / 2, ImGui.GetColorU32(on ? OnAccent : TextSoft), label);
        }
        ImGui.PopID();
        draw.AddLine(start + new Vector2(half, 4 * ImGuiHelpers.GlobalScale), start + new Vector2(half, height - 4 * ImGuiHelpers.GlobalScale),
            ImGui.GetColorU32(Border), 1);
        draw.AddRect(start, end, ImGui.GetColorU32(Border), radius);
        // Un solo elemento para el resto de la ventana (SameLine, tooltip).
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(end - start);
    }

    public static void Pill(string id, ref bool second, string firstLabel, string secondLabel)
    {
        var height = ImGui.GetFrameHeight();
        ImGui.PushID(id);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, ImGui.GetStyle().ItemSpacing.Y));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, height / 2);
        for (var i = 0; i < 2; i++)
        {
            var isSecond = i == 1;
            var on = isSecond == second;
            ImGui.PushStyleColor(ImGuiCol.Button, on ? Violet : Panel);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, on ? VioletHover : PanelHover);
            ImGui.PushStyleColor(ImGuiCol.Text, on ? OnAccent : TextSoft);
            if (ImGui.Button(isSecond ? secondLabel : firstLabel)) second = isSecond;
            ImGui.PopStyleColor(3);
            if (!isSecond) ImGui.SameLine();
        }
        ImGui.PopStyleVar(2);
        ImGui.PopID();
    }
}
