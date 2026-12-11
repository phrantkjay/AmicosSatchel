using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Windows;

// The other ways to lay out the features: a compact list, a grid of tiles and a sidebar.
// Cards, the default, is DrawModuleCard in SatchelWindow.cs.
public sealed partial class SatchelWindow {
    private static readonly (SatchelView View, FontAwesomeIcon Icon, string Name)[] Views = [
        (SatchelView.Cards, FontAwesomeIcon.ThList, "Cards"),
        (SatchelView.Compact, FontAwesomeIcon.List, "Compact list"),
        (SatchelView.Tiles, FontAwesomeIcon.Th, "Tiles"),
        (SatchelView.Sidebar, FontAwesomeIcon.Columns, "Sidebar"),
    ];

    private readonly HashSet<string> openSettings = []; // compact rows whose settings are showing
    private string? selectedTile;                       // tile whose details show under the grid
    private string? selectedSide;                       // feature shown on the sidebar's right

    private static float ViewButtonsWidth(float scale) =>
        Views.Length * ImGui.GetFrameHeight() + (Views.Length - 1) * 2 * scale;

    /// <summary>The four view buttons beside the search box; the current view is lit.</summary>
    private void DrawViewButtons(float scale) {
        var size = new Vector2(ImGui.GetFrameHeight());
        for (var i = 0; i < Views.Length; i++) {
            var (view, icon, name) = Views[i];
            if (i > 0) ImGui.SameLine(0, 2 * scale);

            var current = configuration.View == view;
            using var colors = ImRaii.PushColor(ImGuiCol.Button, SatchelTheme.Mix(theme.Card, theme.Accent, 0.45f), current)
                .Push(ImGuiCol.Border, theme.InputBorder);
            var clicked = ImGui.Button($"##View{name}", size);
            DrawCenteredIcon(icon, ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            if (clicked && !current) {
                configuration.View = view;
                configuration.Save();
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(name);
        }
    }

    /// <summary>
    /// Draws an icon in the middle of a box by its visible shape. ImGui centres a button's label by the
    /// glyph's advance width, which for Font Awesome includes uneven side bearings, so icons sit off-centre.
    /// </summary>
    private static unsafe void DrawCenteredIcon(FontAwesomeIcon icon, Vector2 min, Vector2 max) {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        var imFont = ImGui.GetFont();
        var glyph = imFont.FindGlyph(icon.ToIconChar());
        var scale = ImGui.GetFontSize() / imFont.FontSize;
        var topLeft = new Vector2(glyph->X0, glyph->Y0) * scale;
        var shape = new Vector2(glyph->X1 - glyph->X0, glyph->Y1 - glyph->Y0) * scale;
        var position = (min + max) / 2 - shape / 2 - topLeft;
        position = new Vector2(MathF.Round(position.X), MathF.Round(position.Y));
        ImGui.GetWindowDrawList().AddText(position, ImGui.GetColorU32(ImGuiCol.Text), icon.ToIconString());
    }

    /// <summary>A module's picture, or null if it has none.</summary>
    private IDalamudTextureWrap? ModuleImage(Module module) =>
        module.ImageFile is { } file ? Services.Textures.GetFromFile(Path.Combine(imagesFolder, "modules", file)).GetWrapOrEmpty() : null;

    // ---- Compact list ----

    private void DrawCompact(List<Module> shown, float scale) {
        var drawList = ImGui.GetWindowDrawList();
        var rowHeight = 30 * scale;
        var imageSize = 22 * scale;
        var textHeight = ImGui.GetTextLineHeight();

        for (var i = 0; i < shown.Count; i++) {
            var module = shown[i];
            var enabled = modules.IsEnabled(module);
            var running = modules.IsRunning(module);
            var settingsOpen = running && module.HasSettings && openSettings.Contains(module.Id);
            var start = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;

            ImGui.PushID(module.Id);
            drawList.ChannelsSplit(2);
            drawList.ChannelsSetCurrent(1);

            // Switch, picture and name from the left.
            var x = start.X + 8 * scale;
            ImGui.SetCursorScreenPos(new Vector2(x, start.Y + (rowHeight - 18 * scale) / 2));
            if (DrawSwitch("##Enabled", enabled, scale)) modules.SetEnabled(module, !enabled);
            x += 34 * scale + 10 * scale;

            if (ModuleImage(module) is { } wrap) {
                ImGui.SetCursorScreenPos(new Vector2(x, start.Y + (rowHeight - imageSize) / 2));
                ImGui.Image(wrap.Handle, new Vector2(imageSize), Vector2.Zero, Vector2.One, enabled ? Vector4.One : new Vector4(1, 1, 1, 0.45f));
                x += imageSize + 8 * scale;
            }

            ImGui.SetCursorScreenPos(new Vector2(x, start.Y + (rowHeight - textHeight) / 2));
            ImGui.TextColored(enabled ? theme.Text : theme.Muted, module.Name);
            if (ImGui.IsItemHovered()) DescriptionTooltip(module, scale);

            if (modules.ErrorFor(module) is { } error) {
                ImGui.SameLine(0, 6 * scale);
                ImGui.TextColored(theme.Error, "(!)");
                if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Couldn't start: {error} See /xllog for details.");
            }

            // Gear and category from the right.
            var right = start.X + width - 6 * scale;
            // The gear shows the settings under the row, or opens the module's own settings window.
            if (module.HasSettings || module.HasSettingsWindow) {
                var gear = rowHeight - 6 * scale;
                right -= gear;
                ImGui.SetCursorScreenPos(new Vector2(right, start.Y + 3 * scale));
                using (ImRaii.Disabled(!running))
                using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero, !settingsOpen))
                using (ImRaii.PushColor(ImGuiCol.Text, theme.AccentText))
                using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, Vector2.Zero))
                using (ImRaii.PushFont(UiBuilder.IconFont)) {
                    if (ImGui.Button($"{FontAwesomeIcon.Cog.ToIconString()}##Settings", new Vector2(gear))) {
                        if (module.HasSettingsWindow) module.OpenSettingsWindow();
                        else if (!openSettings.Remove(module.Id)) openSettings.Add(module.Id);
                    }
                }
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(!running ? "Turn it on to change its settings"
                        : module.HasSettingsWindow ? $"{module.Name} settings"
                        : settingsOpen ? "Hide settings" : "Settings");
                right -= 8 * scale;
            }

            if (module.Category is { } category) {
                var chipWidth = ImGui.CalcTextSize(category).X + 18 * scale;
                var chipHeight = textHeight + 2 * scale;
                ImGui.SetCursorScreenPos(new Vector2(right - chipWidth, start.Y + (rowHeight - chipHeight) / 2));
                SatchelStyle.Chip(category, theme.ChipBg, theme.ChipText);
            }

            ImGui.SetCursorScreenPos(start);
            ImGui.Dummy(new Vector2(width, rowHeight));

            // Settings open under the row, indented to line up with the name.
            if (settingsOpen) {
                var indent = 52 * scale;
                ImGui.SetCursorScreenPos(new Vector2(start.X + indent, ImGui.GetCursorScreenPos().Y));
                ImGui.BeginGroup();
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - indent - 12 * scale);
                module.DrawSettings();
                ImGui.PopTextWrapPos();
                ImGui.EndGroup();
                ImGui.Dummy(new Vector2(width, 4 * scale));
            }

            var end = new Vector2(start.X + width, ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y);
            drawList.ChannelsSetCurrent(0);
            var rounding = theme.ControlRounding * scale;
            if (settingsOpen) {
                drawList.AddRectFilled(start, end, ImGui.GetColorU32(theme.Card), rounding);
                drawList.AddRect(start, end, ImGui.GetColorU32(theme.CardBorder), rounding);
            } else if (i % 2 == 0) {
                drawList.AddRectFilled(start, end, ImGui.GetColorU32(theme.Card with { W = theme.Card.W * 0.7f }), rounding);
            }
            drawList.ChannelsMerge();
            ImGui.PopID();
        }
    }

    private void DescriptionTooltip(Module module, float scale) {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(320 * scale);
        ImGui.TextUnformatted(module.Description);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    // ---- Tiles ----

    private void DrawTiles(List<Module> shown, float scale) {
        var gap = 8 * scale;
        var available = ImGui.GetContentRegionAvail().X;
        var columns = Math.Clamp((int)((available + gap) / (140 * scale + gap)), 2, 6);
        var width = (available - gap * (columns - 1)) / columns;
        var height = (10 + 56 + 6) * scale + ImGui.GetTextLineHeight() * 2 + (6 + 18 + 10) * scale;

        for (var i = 0; i < shown.Count; i++) {
            if (i % columns != 0) ImGui.SameLine(0, gap);
            DrawTile(shown[i], width, height, scale);
        }

        // The clicked tile's description and settings, as a card under the grid.
        if (shown.FirstOrDefault(m => m.Id == selectedTile) is { } selected) {
            ImGui.Dummy(new Vector2(0, 2 * scale));
            DrawModuleCard(selected, scale);
        } else if (shown.Count > 0) {
            ImGui.TextDisabled("Click a feature to see what it does and its settings.");
        }
    }

    private void DrawTile(Module module, float width, float height, float scale) {
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var enabled = modules.IsEnabled(module);
        var selected = selectedTile == module.Id;
        var rounding = theme.ControlRounding * scale;
        var switchArea = (18 + 10 + 6) * scale;

        ImGui.PushID(module.Id);

        // The top of the tile (picture and name) picks it; the switch below works on its own.
        ImGui.SetCursorScreenPos(start);
        if (ImGui.InvisibleButton("##Pick", new Vector2(width, height - switchArea)))
            selectedTile = selected ? null : module.Id;
        var hovered = ImGui.IsItemHovered();
        if (hovered) DescriptionTooltip(module, scale);

        var background = hovered ? SatchelTheme.Mix(theme.Card, theme.Text, 0.06f) : theme.Card;
        drawList.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(background), rounding);
        drawList.AddRect(start, start + new Vector2(width, height), ImGui.GetColorU32(selected ? theme.Accent : theme.CardBorder), rounding, ImDrawFlags.None, selected ? 2 * scale : 1);

        var imageSize = 56 * scale;
        if (ModuleImage(module) is { } wrap) {
            var imageStart = start + new Vector2((width - imageSize) / 2, 10 * scale);
            drawList.AddImage(wrap.Handle, imageStart, imageStart + new Vector2(imageSize), Vector2.Zero, Vector2.One,
                ImGui.GetColorU32(enabled ? Vector4.One : new Vector4(1, 1, 1, 0.45f)));
        }

        // Name centred under the picture, on two lines if it doesn't fit on one.
        var textColor = ImGui.GetColorU32(enabled ? theme.Text : theme.Muted);
        var y = start.Y + (10 + 56 + 6) * scale;
        foreach (var line in SplitName(module.Name, width - 12 * scale)) {
            var size = ImGui.CalcTextSize(line);
            drawList.AddText(new Vector2(start.X + (width - size.X) / 2, y), textColor, line);
            y += ImGui.GetTextLineHeight();
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X + (width - 34 * scale) / 2, start.Y + height - (18 + 10) * scale));
        if (DrawSwitch("##Enabled", enabled, scale)) modules.SetEnabled(module, !enabled);

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
        ImGui.PopID();
    }

    /// <summary>The name as one line if it fits, otherwise split at the last space that lets the first line fit.</summary>
    private static IEnumerable<string> SplitName(string name, float width) {
        if (ImGui.CalcTextSize(name).X <= width) return [name];
        for (var space = name.LastIndexOf(' '); space > 0; space = name.LastIndexOf(' ', space - 1)) {
            if (ImGui.CalcTextSize(name[..space]).X <= width) return [name[..space], name[(space + 1)..]];
        }
        return [name];
    }

    // ---- Sidebar ----

    private void DrawSidebar(List<Module> shown, float scale) {
        if (shown.Count == 0) {
            ImGui.TextDisabled("No features match your search.");
            return;
        }

        var current = shown.FirstOrDefault(m => m.Id == selectedSide) ?? shown[0];
        selectedSide = current.Id;

        using var border = ImRaii.PushColor(ImGuiCol.Border, theme.CardBorder);

        if (ImGui.BeginChild("##SidebarList", new Vector2(175 * scale, -1), true)) {
            var drawList = ImGui.GetWindowDrawList();
            var rowHeight = 26 * scale;
            var imageSize = 20 * scale;
            foreach (var module in shown) {
                ImGui.PushID(module.Id);
                var start = ImGui.GetCursorScreenPos();
                var width = ImGui.GetContentRegionAvail().X;
                var enabled = modules.IsEnabled(module);

                if (ImGui.Selectable("##Pick", module == current, ImGuiSelectableFlags.None, new Vector2(0, rowHeight)))
                    selectedSide = module.Id;
                if (ImGui.IsItemHovered()) DescriptionTooltip(module, scale);

                var x = start.X + 4 * scale;
                if (ModuleImage(module) is { } wrap) {
                    var imageStart = new Vector2(x, start.Y + (rowHeight - imageSize) / 2);
                    drawList.AddImage(wrap.Handle, imageStart, imageStart + new Vector2(imageSize), Vector2.Zero, Vector2.One,
                        ImGui.GetColorU32(enabled ? Vector4.One : new Vector4(1, 1, 1, 0.45f)));
                    x += imageSize + 7 * scale;
                }

                // Name, clipped before the on/off dot.
                var dotRadius = 3.5f * scale;
                var dotX = start.X + width - 6 * scale - dotRadius;
                var textY = start.Y + (rowHeight - ImGui.GetTextLineHeight()) / 2;
                drawList.PushClipRect(new Vector2(x, start.Y), new Vector2(dotX - 2 * dotRadius, start.Y + rowHeight), true);
                drawList.AddText(new Vector2(x, textY), ImGui.GetColorU32(enabled ? theme.Text : theme.Muted), module.Name);
                drawList.PopClipRect();
                drawList.AddCircleFilled(new Vector2(dotX, start.Y + rowHeight / 2), dotRadius,
                    ImGui.GetColorU32(enabled ? theme.Accent : theme.KnobOff));
                ImGui.PopID();
            }
        }
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##SidebarDetail", new Vector2(-1, -1), true)) {
            using var content = ImRaii.PushId(current.Id);
            DrawSidebarDetail(current, scale);
        }
        ImGui.EndChild();
    }

    private void DrawSidebarDetail(Module module, float scale) {
        var enabled = modules.IsEnabled(module);

        if (ModuleImage(module) is { } wrap) {
            ImGui.Image(wrap.Handle, new Vector2(72 * scale), Vector2.Zero, Vector2.One, enabled ? Vector4.One : new Vector4(1, 1, 1, 0.45f));
            ImGui.SameLine(0, 12 * scale);
        }

        ImGui.BeginGroup();
        ImGui.TextColored(theme.Heading, module.Name);
        if (module.Category is { } category) DrawChip(category, scale);
        if (DrawSwitch("##Enabled", enabled, scale)) modules.SetEnabled(module, !enabled);
        ImGui.SameLine(0, 8 * scale);
        ImGui.TextColored(enabled ? theme.Text : theme.Muted, enabled ? "On" : "Off");
        ImGui.EndGroup();

        ImGui.PushTextWrapPos(0);
        ImGui.TextDisabled(module.Description);
        if (modules.ErrorFor(module) is { } error)
            ImGui.TextColored(theme.Error, $"Couldn't start: {error} See /xllog for details.");
        ImGui.PopTextWrapPos();

        if (module.HasActions) {
            if (modules.IsRunning(module)) module.DrawActions();
            else ImGui.TextDisabled("Turn it on to use it.");
        }

        if (!module.HasSettings) return;
        ImGui.Separator();
        ImGui.TextColored(theme.AccentText, "Settings");
        if (modules.IsRunning(module)) {
            ImGui.PushTextWrapPos(0);
            module.DrawSettings();
            ImGui.PopTextWrapPos();
        } else {
            ImGui.TextDisabled("Turn it on to change its settings.");
        }
    }
}
