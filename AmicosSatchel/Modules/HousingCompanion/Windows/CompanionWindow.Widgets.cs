using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules.HousingCompanion.Data;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Modules.HousingCompanion.Windows;

// Date, time, world and district pickers shared by the tabs.
public sealed partial class CompanionWindow {
    private static readonly string[] Hours = Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToArray();
    private static readonly string[] Minutes = Enumerable.Range(0, 12).Select(m => (m * 5).ToString("00")).ToArray();

    private DateTime pickerMonth = DateTime.Today;
    private string worldFilter = "";

    /// <summary>Date and time picker, shown and edited in the player's time zone, stored in UTC.</summary>
    private bool DateTimeField(string id, ref DateTime utc, bool withTime = true) {
        var local = Agenda.Utc(utc).ToLocalTime();
        var changed = false;

        if (ImGui.Button($"{local:ddd d MMM yyyy}##{id}Date")) {
            pickerMonth = new DateTime(local.Year, local.Month, 1);
            ImGui.OpenPopup($"##{id}Calendar");
        }

        using (var popup = ImRaii.Popup($"##{id}Calendar")) {
            if (popup.Success && MonthGrid(id, local.Date, out var picked)) {
                local = picked + local.TimeOfDay;
                changed = true;
                ImGui.CloseCurrentPopup();
            }
        }

        if (withTime) {
            ImGui.SameLine();
            var hour = local.Hour;
            ImGui.SetNextItemWidth(58 * Scale);
            if (ImGui.Combo($"##{id}Hour", ref hour, Hours, Hours.Length)) {
                local = local.Date + new TimeSpan(hour, local.Minute, 0);
                changed = true;
            }

            ImGui.SameLine(0, 2 * Scale);
            ImGui.TextUnformatted(":");
            ImGui.SameLine(0, 2 * Scale);
            var minute = Math.Clamp(local.Minute / 5, 0, Minutes.Length - 1);
            ImGui.SetNextItemWidth(58 * Scale);
            if (ImGui.Combo($"##{id}Minute", ref minute, Minutes, Minutes.Length)) {
                local = local.Date + new TimeSpan(local.Hour, minute * 5, 0);
                changed = true;
            }
        }

        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Your own time");
        if (changed) utc = DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
        return changed;
    }

    /// <summary>A month of days to click. Returns true when a day was clicked.</summary>
    private bool MonthGrid(string id, DateTime selected, out DateTime picked) {
        picked = default;
        var clicked = false;
        var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var cell = new Vector2(34, 22) * Scale;

        if (ImGui.ArrowButton($"##{id}Prev", ImGuiDir.Left)) pickerMonth = pickerMonth.AddMonths(-1);
        ImGui.SameLine();
        if (ImGui.ArrowButton($"##{id}Next", ImGuiDir.Right)) pickerMonth = pickerMonth.AddMonths(1);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(theme.Heading, pickerMonth.ToString("MMMM yyyy"));

        using var table = ImRaii.Table($"##{id}Grid", 7, ImGuiTableFlags.SizingFixedSame | ImGuiTableFlags.NoHostExtendX);
        if (!table) return false;

        for (var i = 0; i < 7; i++) {
            ImGui.TableSetupColumn(((DayOfWeek)(((int)firstDay + i) % 7)).ToString()[..2], ImGuiTableColumnFlags.WidthFixed, cell.X);
        }
        ImGui.TableHeadersRow();

        var start = pickerMonth.AddDays(-(((int)pickerMonth.DayOfWeek - (int)firstDay + 7) % 7));
        var today = DateTime.Today;
        for (var week = 0; week < 6; week++) {
            ImGui.TableNextRow();
            for (var d = 0; d < 7; d++) {
                ImGui.TableNextColumn();
                var day = start.AddDays(week * 7 + d);
                var inMonth = day.Month == pickerMonth.Month;
                var color = !inMonth ? theme.Muted with { W = 0.45f } : day == today ? theme.AccentText : theme.Text;
                using (ImRaii.PushColor(ImGuiCol.Text, color)) {
                    if (!ImGui.Selectable($"{day.Day}##{id}{day:yyyyMMdd}", selected == day, ImGuiSelectableFlags.None, cell)) continue;
                }
                picked = day;
                clicked = true;
            }
        }

        return clicked;
    }

    /// <summary>Picks a world from the game's list, with a search box.</summary>
    private bool WorldField(string id, ref uint worldId, ref string worldName, float width) {
        var preview = worldName.Length > 0 ? worldName : "Pick a world";
        ImGui.SetNextItemWidth(width);
        using var combo = ImRaii.Combo($"##{id}", preview, ImGuiComboFlags.HeightLarge);
        if (!combo) return false;

        if (ImGui.IsWindowAppearing()) {
            worldFilter = "";
            ImGui.SetKeyboardFocusHere();
        }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##Filter", "Search worlds or data centers", ref worldFilter, 32);

        string? lastGroup = null;
        foreach (var (wid, name, dc) in Places.Worlds) {
            if (worldFilter.Length > 0 && !name.Contains(worldFilter, StringComparison.OrdinalIgnoreCase) &&
                !dc.Contains(worldFilter, StringComparison.OrdinalIgnoreCase)) continue;
            if (dc != lastGroup) {
                ImGui.TextDisabled(dc);
                lastGroup = dc;
            }
            if (!ImGui.Selectable($"{name}##{id}{wid}", wid == worldId)) continue;
            worldId = wid;
            worldName = name;
            return true;
        }

        return false;
    }

    /// <summary>Picks one of the five residential districts.</summary>
    private static bool DistrictField(string id, ref uint districtId, ref string districtName, float width) {
        var districts = Places.Districts;
        var index = -1;
        for (var i = 0; i < districts.Count; i++) {
            if (districts[i].Id == districtId) index = i;
        }

        var names = districts.Select(d => d.Name).ToArray();
        ImGui.SetNextItemWidth(width);
        if (!ImGui.Combo($"##{id}", ref index, names, names.Length)) return false;
        districtId = districts[index].Id;
        districtName = districts[index].Name;
        return true;
    }

    /// <summary>Number field kept between <paramref name="min"/> and <paramref name="max"/>.</summary>
    private static bool NumberField(string id, ref int value, int min, int max, float width) {
        var v = value;
        ImGui.SetNextItemWidth(width);
        if (!ImGui.InputInt($"##{id}", ref v, 1)) return false;
        value = Math.Clamp(v, min, max);
        return true;
    }
}
