using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules.HousingCompanion.Data;
using AmicosSatchel.Modules.HousingCompanion.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Modules.HousingCompanion.Windows;

// Lottery: the phase clock and the plots you entered.
public sealed partial class CompanionWindow {
    private static readonly string[] EntryFilters = ["Needs something", "All"];
    private static readonly string[] StatusNames = ["Entered", "Won", "Claimed", "Didn't win", "Refund collected", "Withdrawn"];
    private static readonly string[] SizeNames = ["Small", "Medium", "Large"];
    private static readonly string[] ForNames = ["Personal", "Free Company"];

    private int entryFilter;
    private Guid? editingEntry;
    private bool showCorrection;
    private DateTime correctionEnd;

    // The entry waiting for you to open a placard, and the placard that last filled one in.
    private Guid? placardFor;
    private DateTime placardSince;
    private Guid? placardFilled;
    private PlacardReading? filledFrom;

    private void DrawLottery() {
        var now = DateTime.UtcNow;
        TakePlacard();
        DrawLotteryClock(now);

        Heading("Your entries");
        if (ImGui.Button("Add entry")) AddEntry(now);
        if (ImGui.IsItemHovered()) {
            ImGui.SetTooltip(watcher.Placards.Available
                ? "Then click the plot's placard in game: where it is, its size, who can buy it, the price, entries and the results time fill in."
                : "Stand on the plot first to fill in where it is.");
        }

        ImGui.SameLine();
        var waiting = Data.Entries.Any(e => e.Status == EntryStatus.Entered && e.WorldId != 0);
        using (ImRaii.Disabled(!waiting || paissa.Busy)) {
            if (ImGui.Button(paissa.Busy ? "Checking..." : "Check PaissaDB")) {
                if (watcher.RefreshFromPaissa() == 0) Services.ChatGui.Print($"{Watcher.Tag} PaissaDB was asked a moment ago; try again in a few minutes.");
            }
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            ImGui.SetTooltip(waiting
                ? "Get the entry count, size and price of the plots you entered from PaissaDB (the database behind PaissaHouse)."
                : "Add an entry with its world to look it up on PaissaDB.");
        }
        ImGui.SameLine();
        if (paissa.LastError is { } error) ImGui.TextColored(theme.Error, error);
        else if (paissa.LastAnsweredUtc is { } answered) ImGui.TextDisabled($"PaissaDB checked {Agenda.Ago(answered, now)}");

        ImGui.SameLine();
        ImGui.SetNextItemWidth(150 * Scale);
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), ImGui.GetContentRegionMax().X - 150 * Scale));
        ImGui.Combo("##EntryFilter", ref entryFilter, EntryFilters, EntryFilters.Length);

        var list = Data.Entries
            .Where(e => entryFilter == 1 || Agenda.Open(e))
            .OrderByDescending(e => Agenda.CycleOf(e, Settings.LotteryCorrectionMinutes).StartUtc)
            .ThenBy(e => e.District).ThenBy(e => e.Ward).ThenBy(e => e.Plot)
            .ToList();

        if (list.Count == 0) {
            ImGui.TextDisabled(entryFilter == 0 ? "No entries need anything from you." : "No entries yet.");
            Hint("Found a plot with PaissaHouse or on your travels? Enter at its placard, then add it here: you'll be told " +
                 "when results are out and reminded to claim it or collect your refund.");
        } else {
            DrawEntryTable(list, now);
        }

        if (editingEntry is { } id && Data.Entries.FirstOrDefault(e => e.Id == id) is { } editing) {
            Heading("Edit entry");
            DrawEntryEditor(editing, now);
        }
    }

    private void DrawLotteryClock(DateTime now) {
        var correction = Settings.LotteryCorrectionMinutes;
        var cycle = Lottery.CycleAt(now, correction);
        var phase = cycle.PhaseAt(now);

        Heading("Lottery clock");
        using (var table = ImRaii.Table("##Clock", 2, ImGuiTableFlags.SizingStretchProp)) {
            if (table) {
                ImGui.TableSetupColumn("##What", ImGuiTableColumnFlags.WidthFixed, 170 * Scale);
                ImGui.TableSetupColumn("##When", ImGuiTableColumnFlags.WidthStretch);

                ClockRow("Now", $"{Lottery.PhaseName(phase)}, until {Agenda.Local(cycle.PhaseEndAt(now))} ({Agenda.Until(cycle.PhaseEndAt(now), now)})", true);
                if (phase == LotteryPhase.Entry) {
                    ClockRow("Results out", Agenda.Local(cycle.EntryEndUtc), false);
                    ClockRow("Last day to claim", Agenda.Local(cycle.ResultsEndUtc), false);
                } else {
                    ClockRow("Last day to claim", Agenda.Local(cycle.ResultsEndUtc), false);
                }
                var next = cycle.Next;
                ClockRow("Next entry period", $"{Agenda.Local(next.StartUtc)} to {Agenda.Local(next.EntryEndUtc)}", false);
                ClockRow("The one after", $"{Agenda.Local(next.Next.StartUtc)} to {Agenda.Local(next.Next.EntryEndUtc)}", false);
            }
        }

        // A placard you opened, or PaissaDB, sees the game's real schedule; offer its time if ours disagrees.
        var (source, gameEnd) = watcher.PlacardEntryEndUtc is { } placardEnd && placardEnd > now
            ? ("The placard", placardEnd)
            : ("PaissaDB", watcher.PaissaEntryEndUtc ?? default);
        if (phase == LotteryPhase.Entry && gameEnd > now && Math.Abs((gameEnd - cycle.EntryEndUtc).TotalMinutes) > 30) {
            ImGui.TextColored(theme.Error, $"{source} says this entry period ends {Agenda.Local(gameEnd)}.");
            ImGui.SameLine();
            if (ImGui.SmallButton($"Use that time")) SetCorrection(Lottery.CorrectionFor(now, gameEnd, correction));
        }

        if (ImGui.SmallButton(showCorrection ? "Hide" : "The game shows a different time?")) {
            showCorrection = !showCorrection;
            correctionEnd = cycle.PhaseEndAt(now);
        }
        if (correction != 0) {
            ImGui.SameLine();
            ImGui.TextDisabled($"Moved by {Agenda.Span(TimeSpan.FromMinutes(Math.Abs(correction)))} {(correction > 0 ? "later" : "earlier")}");
            ImGui.SameLine();
            if (ImGui.SmallButton("Undo")) SetCorrection(0);
        }

        if (!showCorrection) return;
        Hint("Every world shares one schedule, which normally changes at the daily reset. If maintenance has shifted it, " +
             "open the Timers window in game (Ctrl+U) and enter when the current phase ends:");
        DateTimeField("CorrectionEnd", ref correctionEnd);
        ImGui.SameLine();
        if (ImGui.Button("Apply")) {
            SetCorrection(Lottery.CorrectionFor(now, correctionEnd, correction));
            showCorrection = false;
        }
    }

    private void ClockRow(string what, string when, bool strong) {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextDisabled(what);
        ImGui.TableNextColumn();
        if (strong) ImGui.TextColored(theme.AccentText, when);
        else ImGui.TextUnformatted(when);
    }

    private void SetCorrection(int minutes) {
        // Entries keep the cycle they were made in, so moving the schedule moves them with it.
        var shift = TimeSpan.FromMinutes(minutes - Settings.LotteryCorrectionMinutes);
        foreach (var e in Data.Entries.Where(e => e.CycleStartUtc != default)) e.CycleStartUtc = Agenda.Utc(e.CycleStartUtc) + shift;
        Settings.LotteryCorrectionMinutes = minutes;
        configuration.Save();
        Changed();
    }

    private void AddEntry(DateTime now) {
        var player = Services.ObjectTable.LocalPlayer;
        var worldId = player?.CurrentWorld.RowId ?? 0;
        var entry = new LotteryEntry {
            Character = Watcher.Me,
            WorldId = worldId,
            World = Places.WorldName(worldId),
            EnteredUtc = now,
            CycleStartUtc = Lottery.CycleAt(now, Settings.LotteryCorrectionMinutes).StartUtc,
        };

        if (HousingReader.ReadSpot() is { } spot) FillFromSpot(entry, spot);
        else {
            entry.DistrictId = Places.Districts[0].Id;
            entry.District = Places.Districts[0].Name;
        }

        Data.Entries.Add(entry);
        editingEntry = entry.Id;
        entryFilter = 0;
        WaitForPlacard(entry, now);
        Changed();
    }

    /// <summary>
    /// Fills the entry from the next placard you open. A placard opened in the last couple of minutes
    /// counts too, so opening it before pressing the button works, unless you've since walked to another plot.
    /// </summary>
    private void WaitForPlacard(LotteryEntry entry, DateTime now) {
        placardFilled = null;
        filledFrom = null;
        if (!watcher.Placards.Available) return;

        placardFor = entry.Id;
        placardSince = now.AddMinutes(-2);
        if (watcher.LastPlacard is { } last && HousingReader.ReadSpot() is { } spot &&
            (last.DistrictId != spot.DistrictId || last.Ward != spot.Ward || (spot.Plot > 0 && last.Plot != spot.Plot))) {
            placardSince = now;
        }
        TakePlacard();
    }

    private void TakePlacard() {
        if (placardFor is not { } id) return;
        if (Data.Entries.FirstOrDefault(e => e.Id == id) is not { } entry) {
            placardFor = null;
            return;
        }
        if (watcher.LastPlacard is not { } r || r.SeenUtc < placardSince) return;

        watcher.Fill(entry, r);
        placardFor = null;
        placardFilled = id;
        filledFrom = r;
        editingEntry = id;
        Changed();
    }

    private static void FillFromSpot(LotteryEntry entry, HousingSpot spot) {
        entry.WorldId = spot.WorldId;
        entry.World = Places.WorldName(spot.WorldId);
        entry.DistrictId = spot.DistrictId;
        entry.District = Places.DistrictName(spot.DistrictId);
        entry.Ward = spot.Ward;
        if (spot.Plot > 0) entry.Plot = spot.Plot;
    }

    private void DrawEntryTable(List<LotteryEntry> list, DateTime now) {
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY;
        var height = editingEntry is null ? -1 : Math.Min(list.Count + 1.5f, 7) * ImGui.GetFrameHeightWithSpacing();
        using var table = ImRaii.Table("##Entries", 5, flags, new Vector2(-1, height));
        if (!table) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Plot", ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn("Entered by", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Entries", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
        ImGui.TableSetupColumn("Where it stands", ImGuiTableColumnFlags.WidthStretch, 2.4f);
        ImGui.TableSetupColumn("Result", ImGuiTableColumnFlags.WidthFixed, 130 * Scale);
        ImGui.TableHeadersRow();

        foreach (var e in list) {
            using var id = ImRaii.PushId(e.Id.ToString());
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            var (state, urgency) = Agenda.EntryState(e, now, Settings.LotteryCorrectionMinutes);
            using (ImRaii.PushColor(ImGuiCol.Text, theme.Muted, urgency == Urgency.Done)) {
                if (ImGui.Selectable(Places.Describe(e), editingEntry == e.Id, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap)) {
                    var next = editingEntry == e.Id ? (Guid?)null : e.Id;
                    StopEditingEntry();
                    editingEntry = next;
                }
            }
            if (ImGui.IsItemHovered()) {
                using var tooltip = ImRaii.Tooltip();
                ImGui.TextUnformatted($"{Places.SizeName(e.Size)} plot, {(e.For == EntryFor.Personal ? "personal" : "Free Company")}");
                if (e.Price > 0) ImGui.TextUnformatted($"{e.Price:N0} gil deposit");
                ImGui.TextDisabled($"Entered {Agenda.Local(e.EnteredUtc)}");
                if (e.Notes.Length > 0) {
                    using var wrap = ImRaii.TextWrapPos(360 * Scale);
                    ImGui.TextUnformatted(e.Notes);
                }
            }

            ImGui.TableNextColumn();
            if (e.Character.Length > 0) ImGui.TextUnformatted(e.Character);
            else ImGui.TextDisabled("?");

            ImGui.TableNextColumn();
            if (e.Entrants is { } entrants) {
                ImGui.TextUnformatted(entrants.ToString());
                if (ImGui.IsItemHovered()) {
                    ImGui.SetTooltip((entrants > 0 ? $"A 1 in {entrants} chance. " : "") +
                                     (e.EntrantsFromPlacardUtc is { } read ? $"From the placard, read {Agenda.Ago(read, now)}."
                                      : e.EntrantsFromPaissaUtc is { } at ? $"From PaissaDB, seen {Agenda.Ago(at, now)}."
                                      : "As you noted it."));
                }
            } else {
                ImGui.TextDisabled("?");
            }

            ImGui.TableNextColumn();
            StateText(state, urgency);

            ImGui.TableNextColumn();
            var status = (int)e.Status;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.Combo("##Status", ref status, StatusNames, StatusNames.Length)) {
                e.Status = (EntryStatus)status;
                Changed();
            }
        }
    }

    private void DrawEntryEditor(LotteryEntry e, DateTime now) {
        using var id = ImRaii.PushId($"Edit{e.Id}");
        var changed = false;
        var wide = Math.Min(ImGui.GetContentRegionAvail().X, 460 * Scale);

        DrawPlacardStatus(e, now);

        var world = e.World;
        var worldId = e.WorldId;
        if (WorldField("World", ref worldId, ref world, 170 * Scale)) {
            e.WorldId = worldId;
            e.World = world;
            changed = true;
        }
        ImGui.SameLine();
        var district = e.District;
        var districtId = e.DistrictId;
        if (DistrictField("District", ref districtId, ref district, 160 * Scale)) {
            e.DistrictId = districtId;
            e.District = district;
            changed = true;
        }
        ImGui.SameLine();
        ImGui.TextDisabled("Ward");
        ImGui.SameLine();
        var ward = e.Ward;
        if (NumberField("Ward", ref ward, 1, 30, 90 * Scale)) {
            e.Ward = ward;
            changed = true;
        }
        ImGui.SameLine();
        ImGui.TextDisabled("Plot");
        ImGui.SameLine();
        var plot = e.Plot;
        if (NumberField("Plot", ref plot, 1, 60, 90 * Scale)) {
            e.Plot = plot;
            changed = true;
        }

        var spot = HousingReader.ReadSpot();
        using (ImRaii.Disabled(spot is null)) {
            if (ImGui.SmallButton("Use where I'm standing") && spot is { } here) {
                FillFromSpot(e, here);
                WaitForPlacard(e, now);
                changed = true;
            }
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            ImGui.SetTooltip(spot is null ? "Go to the plot's ward to use this."
                : watcher.Placards.Available ? "Fills in the ward and plot, then click the plot's placard to fill in the rest."
                : "Check the plot number matches the placard.");
        }

        var size = (int)e.Size;
        ImGui.SetNextItemWidth(110 * Scale);
        if (ImGui.Combo("##Size", ref size, SizeNames, SizeNames.Length)) {
            e.Size = (PlotSize)size;
            changed = true;
        }
        ImGui.SameLine();
        var entryFor = (int)e.For;
        ImGui.SetNextItemWidth(130 * Scale);
        if (ImGui.Combo("##For", ref entryFor, ForNames, ForNames.Length)) {
            e.For = (EntryFor)entryFor;
            changed = true;
        }
        ImGui.SameLine();
        var price = (int)Math.Min(e.Price, int.MaxValue);
        ImGui.SetNextItemWidth(140 * Scale);
        if (ImGui.InputInt("gil##Price", ref price, 0)) {
            e.Price = Math.Max(0, price);
            changed = true;
        }

        var hasCount = e.Entrants is not null;
        if (ImGui.Checkbox("Entries on the placard", ref hasCount)) {
            e.Entrants = hasCount ? 1 : null;
            e.EntrantsFromPaissaUtc = null;
            e.EntrantsFromPlacardUtc = null;
            changed = true;
        }
        if (e.Entrants is { } count) {
            ImGui.SameLine();
            if (NumberField("Entrants", ref count, 0, 9999, 100 * Scale)) {
                e.Entrants = count;
                e.EntrantsFromPaissaUtc = null;
                e.EntrantsFromPlacardUtc = null;
                changed = true;
            }
        }

        var character = e.Character;
        ImGui.SetNextItemWidth(wide);
        if (ImGui.InputTextWithHint("##Character", "Character who entered (Name@World)", ref character, 64)) {
            e.Character = character;
            changed = true;
        }

        ImGui.TextDisabled("Entered");
        ImGui.SameLine();
        var entered = e.EnteredUtc;
        if (DateTimeField("Entered", ref entered)) {
            e.EnteredUtc = entered;
            e.CycleStartUtc = Lottery.CycleAt(entered, Settings.LotteryCorrectionMinutes).StartUtc;
            changed = true;
        }
        var cycle = Agenda.CycleOf(e, Settings.LotteryCorrectionMinutes);
        ImGui.SameLine();
        ImGui.TextDisabled("Drawing (results out)");
        ImGui.SameLine();
        ImGui.TextUnformatted(Agenda.Local(cycle.EntryEndUtc));
        ImGui.SameLine();
        ImGui.TextDisabled($"· claim a win by {Agenda.Local(cycle.ResultsEndUtc)}");

        ImGui.TextDisabled("Notes (optional)");
        var notes = e.Notes;
        if (ImGui.InputTextMultiline("##Notes", ref notes, 2000, new Vector2(wide, 60 * Scale))) {
            e.Notes = notes;
            changed = true;
        }

        if (changed) Changed();

        if (ImGui.SmallButton("Done editing")) StopEditingEntry();
        ImGui.SameLine();
        if (DeleteButton()) {
            Data.Entries.Remove(e);
            StopEditingEntry();
            Changed();
        }
    }

    private void StopEditingEntry() {
        editingEntry = null;
        placardFor = null;
        placardFilled = null;
        filledFrom = null;
    }

    /// <summary>Above the editor: waiting for the placard, what it filled in, or why it can't be read.</summary>
    private void DrawPlacardStatus(LotteryEntry e, DateTime now) {
        using var wrap = ImRaii.TextWrapPos(0);

        if (placardFor == e.Id) {
            ImGui.TextColored(theme.AccentText, "Now click the plot's placard in game.");
            ImGui.TextDisabled("Its size, who can buy it, the price, the number of entries and the drawing time fill in on their own.");
            if (ImGui.SmallButton("Fill it in myself instead")) placardFor = null;
            ImGui.Spacing();
            return;
        }

        if (placardFilled == e.Id && filledFrom is { } r) {
            GoodText($"Filled in from the placard of {Places.DistrictName(r.DistrictId)}, Ward {r.Ward}, Plot {r.Plot}.");
            if (!r.Lottery) {
                ImGui.TextColored(theme.Error, "This plot is sold first come, first served, not by lottery.");
            } else if (r.Phase == PlacardPhase.Results) {
                ImGui.TextColored(theme.Error, "The placard says entries have closed: it's the results period.");
            } else if (r.Phase == PlacardPhase.Unavailable) {
                ImGui.TextColored(theme.Error, "The placard says this plot isn't available right now.");
            }
            ImGui.TextDisabled("Add a note if you like, then press Done editing.");
            ImGui.Spacing();
            return;
        }

        if (!watcher.Placards.Available && watcher.Placards.Error is { } error) {
            ImGui.TextDisabled($"{error} Fill it in yourself, or use Check PaissaDB.");
            ImGui.Spacing();
        }
    }
}
