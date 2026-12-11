using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AmicosSatchel.Windows;

// The satchel's own settings (the gear beside Theme): its look, its layout and how it minimises.
public sealed partial class SatchelWindow {
    private static readonly (SatchelMinimizeStyle Style, string Name, string Description)[] MinimizeStyles = [
        (SatchelMinimizeStyle.Pill, "Pill", "Springs into a rounded pill with the icon, the name and how many features are on."),
        (SatchelMinimizeStyle.Bubble, "Bubble", "Shrinks into a small round bubble with just the icon and a soft glow."),
        (SatchelMinimizeStyle.Fold, "Fold into pill", "Folds up into its title bar, then rounds off into the pill."),
        (SatchelMinimizeStyle.Corner, "Pill to corner", "Becomes the pill and glides to the top-right corner of the screen."),
        (SatchelMinimizeStyle.Classic, "Classic", "ImGui's own collapse: the window snaps to its title bar (the arrow at its left)."),
    ];

    /// <summary>Contents of the "Amico's Satchel settings" window.</summary>
    public void DrawSatchelSettings() {
        var scale = ImGuiHelpers.GlobalScale;
        var width = 220 * scale;

        ImGui.TextColored(theme.Heading, "Look");
        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo("Theme", SatchelTheme.NameOf(configuration.Theme))) {
            foreach (var option in SatchelTheme.All) {
                if (ImGui.Selectable(SatchelTheme.NameOf(option), option == configuration.Theme)) {
                    configuration.Theme = option;
                    configuration.Save();
                }
            }
            ImGui.EndCombo();
        }

        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo("Layout", Array.Find(Views, v => v.View == configuration.View).Name)) {
            foreach (var (view, _, name) in Views) {
                if (ImGui.Selectable(name, view == configuration.View)) {
                    configuration.View = view;
                    configuration.Save();
                }
            }
            ImGui.EndCombo();
        }
        ImGui.TextDisabled("You can also switch layouts with the buttons beside the search box.");

        ImGui.Spacing();
        ImGui.TextColored(theme.Heading, "Minimising");
        var current = Array.Find(MinimizeStyles, s => s.Style == configuration.MinimizeStyle);
        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo("When minimised", current.Name)) {
            foreach (var (style, name, description) in MinimizeStyles) {
                if (ImGui.Selectable(name, style == configuration.MinimizeStyle)) {
                    configuration.MinimizeStyle = style;
                    configuration.Save();
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(description);
            }
            ImGui.EndCombo();
        }
        ImGui.TextDisabled(current.Description);

        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(configuration.MinimizeStyle == SatchelMinimizeStyle.Classic)) {
            var animate = configuration.AnimateWindow;
            if (ImGui.Checkbox("Play animations", ref animate)) {
                configuration.AnimateWindow = animate;
                configuration.Save();
            }
        }
        ImGui.TextDisabled("Off: the window switches to the pill or bubble straight away. Minimise with the button in the satchel's " +
                           "title bar; click the pill or bubble to open it again, or drag it to move it.");

        if (configuration.MinimizedPosition is not null) {
            ImGui.TextDisabled("The minimised satchel stays where you last dragged it.");
            if (ImGui.Button("Reset its position")) {
                configuration.MinimizedPosition = null;
                configuration.Save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Next time, it minimises where the window is (or to the corner, for Pill to corner).");
        }

        if (configuration.MinimizeStyle != SatchelMinimizeStyle.Classic && phase == Phase.Open && IsOpen) {
            if (ImGui.Button("Try it: minimise the satchel")) Minimize();
        }
    }
}
