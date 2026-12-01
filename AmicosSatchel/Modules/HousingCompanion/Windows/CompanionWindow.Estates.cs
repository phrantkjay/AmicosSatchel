using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules.HousingCompanion.Data;
using AmicosSatchel.Modules.HousingCompanion.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Modules.HousingCompanion.Windows;

// Estates: the houses, apartments and chambers you own, and how long since you visited.
public sealed partial class CompanionWindow {
    private static readonly string[] KindNames = ["Private estate", "Free Company estate", "Shared estate", "Private chambers", "Apartment"];

    private Guid? editingEstate;

    private void DrawEstates() {
        var now = DateTime.UtcNow;
        Hint("Estates fill in by themselves when you log in on each character. Going inside one counts as a visit, " +
             $"and you're warned before the {Settings.DemolitionDays} days without a visit are up. " +
             "The in-game Timers window (Ctrl+U) has the official count.");

        if (ImGui.Button("Add an estate by hand")) {
            var player = Services.ObjectTable.LocalPlayer;
            var worldId = player?.HomeWorld.RowId ?? 0;
            var estate = new Estate {
                Character = Watcher.Me,
                World = Places.WorldName(worldId),
                District = Places.Districts[0].Name,
                Ward = 1,
                Plot = 1,
            };
            Data.Estates.Add(estate);
            editingEstate = estate.Id;
            Changed();
        }

        var current = Data.Estates.Where(e => !e.NoLongerOwned).OrderBy(e => e.Character).ThenBy(e => e.Kind).ToList();
        var past = Data.Estates.Where(e => e.NoLongerOwned).ToList();

        if (current.Count == 0) {
            ImGui.TextDisabled("No estates yet. Log in on a character that owns one, or add it by hand.");
        } else {
            DrawEstateTable("##Estates", current, now);
        }

        if (past.Count > 0 && ImGui.CollapsingHeader($"No longer yours ({past.Count})")) {
            DrawEstateTable("##PastEstates", past, now);
        }

        if (editingEstate is { } id && Data.Estates.FirstOrDefault(e => e.Id == id) is { } editing) {
            Heading("Edit estate");
            DrawEstateEditor(editing, now);
        }
    }

    private void DrawEstateTable(string id, List<Estate> list, DateTime now) {
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp;
        using var table = ImRaii.Table(id, 4, flags);
        if (!table) return;

        ImGui.TableSetupColumn("Estate", ImGuiTableColumnFlags.WidthStretch, 2.6f);
        ImGui.TableSetupColumn("Owner", ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableSetupColumn("Last visit", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("Demolition timer", ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableHeadersRow();

        foreach (var e in list) {
            using var rowId = ImRaii.PushId(e.Id.ToString());
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            if (ImGui.Selectable(Places.Describe(e), editingEstate == e.Id, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap)) {
                editingEstate = editingEstate == e.Id ? null : e.Id;
            }
            if (ImGui.IsItemHovered()) {
                using var tooltip = ImRaii.Tooltip();
                ImGui.TextUnformatted(Places.KindName(e.Kind));
                ImGui.TextDisabled(Places.Where(e));
                ImGui.TextDisabled(e.FoundInGame ? $"Found in game{(e.ConfirmedUtc is { } c ? $", last confirmed {Agenda.Ago(c, now)}" : "")}" : "Added by hand");
                if (e.Notes.Length > 0) {
                    using var wrap = ImRaii.TextWrapPos(360 * Scale);
                    ImGui.TextUnformatted(e.Notes);
                }
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(e.Kind == EstateKind.FreeCompany ? $"FC ({e.Character})" : e.Character);

            ImGui.TableNextColumn();
            if (e.LastEnteredUtc is { } last) ImGui.TextUnformatted(Agenda.Ago(last, now));
            else ImGui.TextDisabled("Not yet seen");

            ImGui.TableNextColumn();
            if (e.NoLongerOwned) {
                ImGui.TextDisabled("-");
            } else if (!e.TrackDemolition) {
                ImGui.TextDisabled("Not tracked");
            } else {
                DrawDemolitionStatus(e, now, shortText: true);
            }
        }
    }

    /// <summary>
    /// The auto-demolition countdown for one estate, labeled so it reads on its own, with a tooltip explaining the rule.
    /// </summary>
    private void DrawDemolitionStatus(Estate e, DateTime now, bool shortText = false) {
        if (Agenda.DemolitionUtc(e, Settings) is not { } demolish) {
            ImGui.TextDisabled(shortText ? "Go inside to start the timer" : "Auto-demolition timer: go inside once to start it");
            if (ImGui.IsItemHovered()) DemolitionTooltip(e, null, now);
            return;
        }

        var left = demolish - now;
        var days = (int)Math.Floor(left.TotalDays);
        var span = days >= 1 ? $"{days} {(days == 1 ? "day" : "days")}" : Agenda.Span(left);
        var text = left <= TimeSpan.Zero ? "At risk of demolition: go inside now"
            : shortText ? $"{span} left"
            : $"Auto-demolition in {span}";
        var urgent = left <= TimeSpan.FromDays(3);
        var notice = Settings.DemolitionWarnDays > 0 && now >= demolish.AddDays(Settings.DemolitionWarnDays - Settings.DemolitionDays);
        StateText(text, urgent ? Urgency.Urgent : notice ? Urgency.Notice : Urgency.Calm);
        if (ImGui.IsItemHovered()) DemolitionTooltip(e, demolish, now);
    }

    private void DemolitionTooltip(Estate e, DateTime? demolish, DateTime now) {
        using var tooltip = ImRaii.Tooltip();
        using var wrap = ImRaii.TextWrapPos(360 * Scale);
        ImGui.TextUnformatted("Auto-demolition timer");
        ImGui.TextDisabled($"If no one goes inside for {Settings.DemolitionDays} days, the game can demolish the house and you lose the plot. Going inside resets the timer.");
        if (e.Kind == EstateKind.FreeCompany) {
            ImGui.TextDisabled("For a Free Company estate any member's visit resets it in game, but only visits on this PC are counted here.");
        }
        if (e.LastEnteredUtc is { } last) ImGui.TextUnformatted($"Last visit: {Agenda.Ago(last, now)}");
        if (demolish is { } d) ImGui.TextUnformatted(d <= now ? "Go inside as soon as you can." : $"Go inside before {Agenda.Local(d)}.");
    }

    private void DrawEstateEditor(Estate e, DateTime now) {
        using var id = ImRaii.PushId($"EditEstate{e.Id}");
        var changed = false;
        var wide = Math.Min(ImGui.GetContentRegionAvail().X, 460 * Scale);

        var nickname = e.Nickname;
        ImGui.SetNextItemWidth(wide);
        if (ImGui.InputTextWithHint("##Nickname", $"Name it (optional), such as \"Beach house\"", ref nickname, 64)) {
            e.Nickname = nickname;
            changed = true;
        }

        if (e.FoundInGame) {
            ImGui.TextDisabled($"{Places.KindName(e.Kind)} · {Places.Where(e)}");
        } else {
            changed |= DrawManualEstateFields(e);
        }

        var track = e.TrackDemolition;
        if (ImGui.Checkbox("Warn me before the demolition timer runs out", ref track)) {
            e.TrackDemolition = track;
            changed = true;
        }
        if (e.Kind == EstateKind.FreeCompany) Hint("Only this PC's visits are counted here; other members may have visited too.");
        else if (e.Kind == EstateKind.Shared) Hint("A shared estate stays standing on its owner's visits, not yours.");

        ImGui.TextDisabled("Last visit");
        ImGui.SameLine();
        if (e.LastEnteredUtc is { } last) {
            var visited = last;
            if (DateTimeField("Visited", ref visited)) {
                e.LastEnteredUtc = visited;
                changed = true;
            }
        } else {
            ImGui.TextDisabled("none yet");
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("I was there just now")) {
            e.LastEnteredUtc = now;
            changed = true;
        }

        var notes = e.Notes;
        if (ImGui.InputTextMultiline("##Notes", ref notes, 2000, new Vector2(wide, 60 * Scale))) {
            e.Notes = notes;
            changed = true;
        }

        if (changed) Changed();

        if (ImGui.SmallButton("Done editing")) editingEstate = null;
        ImGui.SameLine();
        if (ImGui.SmallButton(e.NoLongerOwned ? "It's mine again" : "I don't own this any more")) {
            e.NoLongerOwned = !e.NoLongerOwned;
            Changed();
        }
        ImGui.SameLine();
        if (DeleteButton()) {
            Data.Estates.Remove(e);
            foreach (var bed in Data.Beds.Where(b => b.EstateId == e.Id)) bed.EstateId = null;
            editingEstate = null;
            Changed();
        }
    }

    private bool DrawManualEstateFields(Estate e) {
        var changed = false;

        var kind = (int)e.Kind;
        ImGui.SetNextItemWidth(170 * Scale);
        if (ImGui.Combo("##Kind", ref kind, KindNames, KindNames.Length)) {
            e.Kind = (EstateKind)kind;
            changed = true;
        }
        ImGui.SameLine();
        var character = e.Character;
        ImGui.SetNextItemWidth(220 * Scale);
        if (ImGui.InputTextWithHint("##Owner", "Owner (Name@World)", ref character, 64)) {
            e.Character = character;
            changed = true;
        }

        var worldId = 0u;
        var world = e.World;
        if (WorldField("EstateWorld", ref worldId, ref world, 170 * Scale)) {
            e.World = world;
            changed = true;
        }
        ImGui.SameLine();
        var districtId = Places.DistrictIdFor(e.District);
        var district = e.District;
        if (DistrictField("EstateDistrict", ref districtId, ref district, 160 * Scale)) {
            e.District = district;
            changed = true;
        }

        ImGui.TextDisabled("Ward");
        ImGui.SameLine();
        var ward = e.Ward;
        if (NumberField("EstateWard", ref ward, 1, 30, 90 * Scale)) {
            e.Ward = ward;
            changed = true;
        }

        if (e.Kind != EstateKind.Apartment) {
            ImGui.SameLine();
            ImGui.TextDisabled("Plot");
            ImGui.SameLine();
            var plot = e.Plot;
            if (NumberField("EstatePlot", ref plot, 1, 60, 90 * Scale)) {
                e.Plot = plot;
                changed = true;
            }
        }

        if (e.Kind is EstateKind.Apartment or EstateKind.Chambers) {
            ImGui.SameLine();
            ImGui.TextDisabled("Room");
            ImGui.SameLine();
            var room = e.Room;
            if (NumberField("EstateRoom", ref room, 0, 999, 90 * Scale)) {
                e.Room = room;
                changed = true;
            }
        }

        if (e.Kind == EstateKind.Apartment) {
            ImGui.SameLine();
            var sub = e.Subdivision;
            if (ImGui.Checkbox("Subdivision", ref sub)) {
                e.Subdivision = sub;
                changed = true;
            }
        }

        return changed;
    }
}
