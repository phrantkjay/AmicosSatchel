using System;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules.HousingCompanion.Data;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Modules.HousingCompanion.Windows;

// Overview: what's coming up across every tab, and a line or two on each part.
public sealed partial class CompanionWindow {
    private void DrawOverview() {
        var now = DateTime.UtcNow;
        DrawDemolitionBanner(now);

        using var table = ImRaii.Table("##Overview", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX);
        if (!table) return;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        OverviewComingUp(now);

        ImGui.TableNextColumn();
        OverviewEntries(now);
        OverviewEstates(now);
        OverviewChecklists();
    }

    private void OverviewComingUp(DateTime now) {
        Heading("Coming up");
        var items = Agenda.Upcoming(Data, Settings, now, TimeSpan.FromDays(14)).Take(12).ToList();
        if (items.Count == 0) {
            ImGui.TextDisabled("Nothing in the next two weeks.");
            Hint("Add lottery entries, garden beds and dates of your own, and they'll show here.");
            return;
        }

        // Each item wraps to the column, with its time on the line below, so nothing runs off the edge.
        using var wrap = ImRaii.TextWrapPos(0);
        foreach (var item in items) {
            using var id = ImRaii.PushId($"{item.Tab}{item.Text}{item.WhenUtc.Ticks}");
            ImGui.BeginGroup();
            StateText(item.Text, item.Urgency);
            using (ImRaii.PushIndent()) {
                ImGui.TextDisabled(item.WhenUtc <= now ? "now" : $"{Agenda.Local(item.WhenUtc)} · {Agenda.Until(item.WhenUtc, now)}");
            }
            ImGui.EndGroup();
            if (ImGui.IsItemClicked()) Open(item.Tab);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Open the {item.Tab} tab");
            ImGui.Spacing();
        }
    }

    private void OverviewEntries(DateTime now) {
        Heading("Lottery entries");
        var open = Data.Entries.Where(Agenda.Open).ToList();
        if (open.Count == 0) {
            ImGui.TextDisabled("None waiting.");
            return;
        }

        foreach (var e in open.Take(5)) {
            var (state, urgency) = Agenda.EntryState(e, now, Settings.LotteryCorrectionMinutes);
            ImGui.TextUnformatted(Places.Describe(e));
            if (e.Entrants is { } entrants) {
                ImGui.SameLine();
                ImGui.TextDisabled($"{entrants} {(entrants == 1 ? "entry" : "entries")}");
            }
            ImGui.SameLine();
            StateText(state, urgency);
        }
        if (open.Count > 5) ImGui.TextDisabled($"and {open.Count - 5} more");
    }

    private void OverviewEstates(DateTime now) {
        Heading("Estates");
        var estates = Data.Estates.Where(e => !e.NoLongerOwned).ToList();
        if (estates.Count == 0) {
            ImGui.TextDisabled("None found yet: log in on a character that owns one.");
            return;
        }

        if (estates.Any(e => e.TrackDemolition)) {
            Hint($"An estate is auto-demolished after {Settings.DemolitionDays} days without a visit. Going inside resets its timer.");
        }

        foreach (var e in estates) {
            using var id = ImRaii.PushId(e.Id.ToString());
            ImGui.TextUnformatted(Places.Describe(e));
            if (ImGui.IsItemClicked()) Open("Estates");
            ImGui.SameLine();
            if (e.TrackDemolition) {
                DrawDemolitionStatus(e, now);
            } else {
                ImGui.TextDisabled(Places.KindName(e.Kind));
            }
        }
    }

    /// <summary>
    /// A colored banner over the Overview, shown only while an estate is at risk of auto-demolition:
    /// past the warning point in settings, or within three days of the deadline.
    /// </summary>
    private void DrawDemolitionBanner(DateTime now) {
        var atRisk = Data.Estates
            .Select(e => (Estate: e, Demolish: Agenda.DemolitionUtc(e, Settings)))
            .Where(x => x.Demolish is { } d && (d - now <= TimeSpan.FromDays(3)
                || (Settings.DemolitionWarnDays > 0 && now >= d.AddDays(Settings.DemolitionWarnDays - Settings.DemolitionDays))))
            .OrderBy(x => x.Demolish)
            .ToList();
        if (atRisk.Count == 0) return;

        var urgent = atRisk.Any(x => x.Demolish!.Value - now <= TimeSpan.FromDays(3));
        var color = urgent ? theme.Error : theme.AccentText;
        var lines = atRisk.Count + 1;
        var height = lines * ImGui.GetTextLineHeightWithSpacing() + ImGui.GetStyle().WindowPadding.Y * 2;

        using (ImRaii.PushColor(ImGuiCol.ChildBg, color with { W = 0.12f }))
        using (ImRaii.PushColor(ImGuiCol.Border, color with { W = 0.8f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildBorderSize, 1f))
        using (var banner = ImRaii.Child("##DemolitionBanner", new Vector2(-1, height), true, ImGuiWindowFlags.NoScrollbar)) {
            if (banner) {
                ImGui.TextColored(color, atRisk.Count == 1 ? "(!) An estate is at risk of auto-demolition" : $"(!) {atRisk.Count} estates are at risk of auto-demolition");
                foreach (var (e, demolish) in atRisk) {
                    using var id = ImRaii.PushId(e.Id.ToString());
                    var left = demolish!.Value - now;
                    var days = (int)Math.Floor(left.TotalDays);
                    var when = left <= TimeSpan.Zero ? "overdue" : days >= 1 ? $"{days} {(days == 1 ? "day" : "days")} left" : $"{Agenda.Span(left)} left";
                    ImGui.Bullet();
                    ImGui.SameLine();
                    ImGui.TextUnformatted($"{Places.Describe(e)} ({e.Character}): {when}. Go inside to reset the timer.");
                    if (ImGui.IsItemClicked()) Open("Estates");
                    if (ImGui.IsItemHovered()) DemolitionTooltip(e, demolish, now);
                }
            }
        }
        ImGui.Spacing();
    }

    private void OverviewChecklists() {
        var started = Data.Checklists.Where(c => c.Items.Count > 0 && c.Items.Any(i => !i.Done)).ToList();
        if (started.Count == 0) return;

        Heading("Checklists");
        foreach (var list in started.Take(4)) {
            var done = list.Items.Count(i => i.Done);
            ImGui.TextUnformatted(list.Title);
            ImGui.SameLine();
            ImGui.TextDisabled($"{done} of {list.Items.Count}");
            if (list.Items.FirstOrDefault(i => !i.Done) is { } next) {
                using var indent = ImRaii.PushIndent();
                using var wrap = ImRaii.TextWrapPos(0);
                ImGui.TextDisabled($"Next: {next.Text}");
            }
        }
    }
}
