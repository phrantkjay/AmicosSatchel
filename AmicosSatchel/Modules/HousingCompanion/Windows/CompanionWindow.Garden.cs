using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules.HousingCompanion.Data;
using AmicosSatchel.Modules.HousingCompanion.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Interface.Utility.Raii;
using Lumina.Excel.Sheets;

namespace AmicosSatchel.Modules.HousingCompanion.Windows;

// Garden: patches and flowerpots, what's planted, and when to tend and harvest.
public sealed partial class CompanionWindow {
    private List<string>? seedNames;
    private Guid? renamingBed;
    private (Guid Bed, int Slot)? planting;
    private string plantSeed = "";
    private float plantDays = 5;

    private void DrawGarden() {
        var now = DateTime.UtcNow;
        Hint($"Note what you plant and when you tend it. You're reminded before {Settings.TendHours} hours pass without tending, " +
             "and when a crop is ready. Growth times differ by seed: enter each one once and it's remembered.");

        if (ImGui.Button("Add a garden patch")) AddBed("Garden patch", 8);
        ImGui.SameLine();
        if (ImGui.Button("Add a flowerpot")) AddBed("Flowerpot", 1);

        if (Data.Beds.Count == 0) {
            ImGui.TextDisabled("No garden beds yet.");
            return;
        }

        foreach (var bed in Data.Beds.ToList()) DrawBed(bed, now);
    }

    private void AddBed(string name, int slots) {
        var bed = new GardenBed {
            Name = $"{name} {Data.Beds.Count + 1}",
            EstateId = watcher.Inside?.Id,
            Slots = Enumerable.Range(0, slots).Select(_ => new GardenSlot()).ToList(),
        };
        Data.Beds.Add(bed);
        renamingBed = bed.Id;
        Changed();
    }

    private void DrawBed(GardenBed bed, DateTime now) {
        using var id = ImRaii.PushId(bed.Id.ToString());
        Heading(Agenda.BedName(bed));

        var estate = bed.EstateId is { } estateId ? Data.Estates.FirstOrDefault(e => e.Id == estateId) : null;
        if (estate is not null) {
            ImGui.SameLine();
            ImGui.TextDisabled($"at {Places.Describe(estate)}");
        }

        // Status line and bed-wide buttons.
        var planted = bed.Slots.Count(s => s.Planted);
        if (Agenda.NextTendUtc(bed, Settings) is { } due) {
            if (due <= now) ImGui.TextColored(theme.Error, $"Tending overdue by {Agenda.Span(now - due)}");
            else StateText($"Tend {Agenda.Until(due, now)} ({Agenda.Local(due, withDate: false)})",
                due - now <= TimeSpan.FromMinutes(Math.Max(60, Settings.TendReminderMinutes)) ? Urgency.Notice : Urgency.Calm);
        } else {
            ImGui.TextDisabled("Nothing planted");
        }
        var ripe = Agenda.Ripe(bed, now);
        if (ripe > 0) {
            ImGui.SameLine();
            GoodText($"· {ripe} ready to harvest");
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(planted == 0)) {
            if (ImGui.SmallButton("Tended all just now")) {
                foreach (var slot in bed.Slots.Where(s => s.Planted)) slot.LastTendedUtc = now;
                Changed();
            }
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(renamingBed == bed.Id ? "Done" : "Edit")) renamingBed = renamingBed == bed.Id ? null : bed.Id;

        if (renamingBed == bed.Id) DrawBedEditor(bed);

        DrawSlots(bed, now);
    }

    private void DrawBedEditor(GardenBed bed) {
        var name = bed.Name;
        ImGui.SetNextItemWidth(220 * Scale);
        if (ImGui.InputTextWithHint("##BedName", "Name, such as \"Front yard\"", ref name, 64)) {
            bed.Name = name;
            Changed();
        }

        ImGui.SameLine();
        var owned = Data.Estates.Where(e => !e.NoLongerOwned).ToList();
        var current = bed.EstateId is { } id ? owned.FirstOrDefault(e => e.Id == id) : null;
        ImGui.SetNextItemWidth(220 * Scale);
        using (var combo = ImRaii.Combo("##BedEstate", current is null ? "Which estate?" : Places.Describe(current))) {
            if (combo) {
                if (ImGui.Selectable("None", current is null)) {
                    bed.EstateId = null;
                    Changed();
                }
                foreach (var e in owned) {
                    if (!ImGui.Selectable($"{Places.Describe(e)}##{e.Id}", current == e)) continue;
                    bed.EstateId = e.Id;
                    Changed();
                }
            }
        }

        ImGui.SameLine();
        ImGui.TextDisabled("Beds");
        ImGui.SameLine();
        var count = bed.Slots.Count;
        if (NumberField("SlotCount", ref count, 1, 8, 90 * Scale)) {
            while (bed.Slots.Count < count) bed.Slots.Add(new GardenSlot());
            while (bed.Slots.Count > count && !bed.Slots[^1].Planted) bed.Slots.RemoveAt(bed.Slots.Count - 1);
            Changed();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Garden patches have up to 8 beds; flowerpots have 1. Harvest a bed before removing it.");

        ImGui.SameLine();
        if (DeleteButton("Delete patch")) {
            Data.Beds.Remove(bed);
            renamingBed = null;
            Changed();
        }
    }

    private void DrawSlots(GardenBed bed, DateTime now) {
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table("##Slots", 5, flags);
        if (!table) return;

        ImGui.TableSetupColumn("Bed", ImGuiTableColumnFlags.WidthFixed, 34 * Scale);
        ImGui.TableSetupColumn("Crop", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Ready", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Last tended", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("##Actions", ImGuiTableColumnFlags.WidthFixed, 190 * Scale);
        ImGui.TableHeadersRow();

        for (var i = 0; i < bed.Slots.Count; i++) {
            var slot = bed.Slots[i];
            using var id = ImRaii.PushId(i);
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextDisabled($"{i + 1}");

            ImGui.TableNextColumn();
            if (!slot.Planted) {
                ImGui.TextDisabled("Empty");
            } else {
                ImGui.TextUnformatted(slot.Seed.Length > 0 ? slot.Seed : "Something");
                if (ImGui.IsItemHovered() && slot.PlantedUtc is { } plantedAt) {
                    ImGui.SetTooltip($"Planted {Agenda.Local(plantedAt)}" +
                                     (slot.FertilizedUtc is { } fed ? $"\nFertilized {Agenda.Ago(fed, now)}" : ""));
                }
            }

            ImGui.TableNextColumn();
            if (slot.RipeUtc is { } ripe) {
                if (Agenda.Utc(ripe) <= now) GoodText("Ready now");
                else ImGui.TextUnformatted(Agenda.Until(ripe, now));
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(Agenda.Local(ripe));
            } else if (slot.Planted) {
                ImGui.TextDisabled("Growth time?");
            }

            ImGui.TableNextColumn();
            if (slot.Planted && slot.CaredForUtc is { } cared) {
                var due = Agenda.Utc(cared).AddHours(Settings.TendHours);
                StateText(Agenda.Ago(cared, now), due <= now ? Urgency.Urgent : Urgency.Calm);
            }

            ImGui.TableNextColumn();
            if (!slot.Planted) {
                if (ImGui.SmallButton("Plant")) {
                    planting = (bed.Id, i);
                    plantSeed = "";
                    plantDays = 5;
                    ImGui.OpenPopup("##Plant");
                }
            } else {
                if (ImGui.SmallButton("Tended")) {
                    slot.LastTendedUtc = now;
                    Changed();
                }
                ImGui.SameLine();
                if (ImGui.SmallButton("Fertilized")) {
                    slot.FertilizedUtc = now;
                    Changed();
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Fertilizer can go on once an hour.");
                ImGui.SameLine();
                if (ImGui.SmallButton("Harvested")) {
                    slot.Clear();
                    Changed();
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Empties the bed. Also use this if the crop withered.");
            }

            if (planting == (bed.Id, i)) DrawPlantPopup(slot, now);
        }
    }

    private void DrawPlantPopup(GardenSlot slot, DateTime now) {
        using var popup = ImRaii.Popup("##Plant");
        if (!popup) return;

        ImGui.TextColored(theme.Heading, "Plant a seed");
        ImGui.SetNextItemWidth(240 * Scale);
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        if (ImGui.InputTextWithHint("##Seed", "Seed, such as Mandrake Seeds", ref plantSeed, 64) &&
            Data.SeedGrowthDays.TryGetValue(plantSeed.Trim(), out var known)) {
            plantDays = known;
        }

        // Suggestions from the game's own seed list.
        var search = plantSeed.Trim();
        if (search.Length >= 2) {
            foreach (var name in SeedNames().Where(n => n.Contains(search, StringComparison.OrdinalIgnoreCase) && n != search).Take(6)) {
                if (!ImGui.Selectable(name)) continue;
                plantSeed = name;
                if (Data.SeedGrowthDays.TryGetValue(name, out var days)) plantDays = days;
            }
        }

        ImGui.SetNextItemWidth(140 * Scale);
        ImGui.InputFloat("days to grow", ref plantDays, 0.5f, 1f, "%.1f");
        plantDays = Math.Clamp(plantDays, 0.5f, 30f);
        if (!Data.SeedGrowthDays.ContainsKey(search)) Hint("Check the seed's growth time in a gardening guide; it's remembered from now on.");

        if (ImGui.Button("Plant now")) {
            var seed = plantSeed.Trim();
            slot.Seed = seed;
            slot.PlantedUtc = now;
            slot.GrowthDays = plantDays;
            slot.LastTendedUtc = null;
            slot.FertilizedUtc = null;
            if (seed.Length > 0) Data.SeedGrowthDays[seed] = plantDays;
            planting = null;
            Changed();
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) {
            planting = null;
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>Seed names in the game's language, found through the English "Seeds" item category.</summary>
    private List<string> SeedNames() {
        if (seedNames is not null) return seedNames;
        try {
            var category = Services.DataManager.GetExcelSheet<ItemUICategory>(ClientLanguage.English)
                .FirstOrDefault(c => c.Name.ExtractText() == "Seeds").RowId;
            seedNames = category == 0
                ? []
                : Services.DataManager.GetExcelSheet<Item>()
                    .Where(i => i.ItemUICategory.RowId == category)
                    .Select(i => i.Name.ExtractText())
                    .Where(n => n.Length > 0)
                    .Distinct()
                    .Order()
                    .ToList();
        } catch (Exception e) {
            Services.Log.Warning(e, $"{Watcher.Tag} Couldn't list seeds.");
            seedNames = [];
        }
        return seedNames;
    }
}
