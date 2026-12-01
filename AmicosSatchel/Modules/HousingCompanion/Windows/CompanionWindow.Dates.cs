using System;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules.HousingCompanion.Data;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Modules.HousingCompanion.Windows;

// Dates: housing deadlines and events of your own, with chat reminders.
public sealed partial class CompanionWindow {
    private static readonly string[] RepeatNames = ["Once", "Every day", "Every week", "Every few days", "Every month"];

    private Guid? editingDate;
    private bool showDoneDates;

    private void DrawDates() {
        var now = DateTime.UtcNow;
        Hint("Dates of your own: a move, a house party, paying back a friend for a plot, a relocation you're planning. " +
             "Lottery, demolition and garden dates are worked out for you and shown on the Overview.");

        if (ImGui.Button("Add a date")) {
            var local = DateTime.Today.AddDays(1).AddHours(20);
            var d = new Deadline { Title = "New date", DueUtc = local.ToUniversalTime() };
            Data.Deadlines.Add(d);
            editingDate = d.Id;
            Changed();
        }
        ImGui.SameLine();
        ImGui.Checkbox("Show done", ref showDoneDates);

        var list = Data.Deadlines.Where(d => showDoneDates || !d.Done).OrderBy(d => d.Done).ThenBy(d => d.DueUtc).ToList();
        if (list.Count == 0) {
            ImGui.TextDisabled("No dates.");
        } else {
            var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp;
            using var table = ImRaii.Table("##Dates", 4, flags);
            if (table) {
                ImGui.TableSetupColumn("What", ImGuiTableColumnFlags.WidthStretch, 2.5f);
                ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthStretch, 2f);
                ImGui.TableSetupColumn("Repeats", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("##Done", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
                ImGui.TableHeadersRow();

                foreach (var d in list) {
                    using var id = ImRaii.PushId(d.Id.ToString());
                    ImGui.TableNextRow();

                    ImGui.TableNextColumn();
                    using (ImRaii.PushColor(ImGuiCol.Text, theme.Muted, d.Done)) {
                        if (ImGui.Selectable(d.Title.Length > 0 ? d.Title : "(untitled)", editingDate == d.Id,
                                ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap)) {
                            editingDate = editingDate == d.Id ? null : d.Id;
                        }
                    }
                    if (d.Notes.Length > 0 && ImGui.IsItemHovered()) {
                        using var tooltip = ImRaii.Tooltip();
                        using var wrap = ImRaii.TextWrapPos(360 * Scale);
                        ImGui.TextUnformatted(d.Notes);
                    }

                    ImGui.TableNextColumn();
                    var due = Agenda.Utc(d.DueUtc);
                    var text = $"{Agenda.Local(due)} · {(due <= now ? "due" : Agenda.Until(due, now))}";
                    StateText(text, d.Done ? Urgency.Done : due <= now ? Urgency.Urgent : due - now < TimeSpan.FromDays(1) ? Urgency.Notice : Urgency.Calm);

                    ImGui.TableNextColumn();
                    ImGui.TextDisabled(d.Repeat == Repeat.EveryNDays ? $"Every {d.RepeatDays} days" : RepeatNames[(int)d.Repeat]);

                    ImGui.TableNextColumn();
                    if (!d.Done && ImGui.SmallButton(d.Repeat == Repeat.None ? "Done" : "Done, next")) {
                        if (d.Repeat == Repeat.None) d.Done = true;
                        else d.DueUtc = Agenda.NextRepeat(d, now > due ? now : due);
                        Changed();
                    } else if (d.Done && ImGui.SmallButton("Undo")) {
                        d.Done = false;
                        Changed();
                    }
                    if (ImGui.IsItemHovered() && !d.Done && d.Repeat != Repeat.None) ImGui.SetTooltip("Moves it to its next date.");
                }
            }
        }

        if (editingDate is { } editId && Data.Deadlines.FirstOrDefault(d => d.Id == editId) is { } editing) {
            Heading("Edit date");
            DrawDateEditor(editing);
        }
    }

    private void DrawDateEditor(Deadline d) {
        using var id = ImRaii.PushId($"EditDate{d.Id}");
        var changed = false;
        var wide = Math.Min(ImGui.GetContentRegionAvail().X, 460 * Scale);

        var title = d.Title;
        ImGui.SetNextItemWidth(wide);
        if (ImGui.InputTextWithHint("##Title", "What's happening", ref title, 120)) {
            d.Title = title;
            changed = true;
        }

        var due = d.DueUtc;
        if (DateTimeField("Due", ref due)) {
            d.DueUtc = due;
            changed = true;
        }

        var repeat = (int)d.Repeat;
        ImGui.SetNextItemWidth(150 * Scale);
        if (ImGui.Combo("##Repeat", ref repeat, RepeatNames, RepeatNames.Length)) {
            d.Repeat = (Repeat)repeat;
            changed = true;
        }
        if (d.Repeat == Repeat.EveryNDays) {
            ImGui.SameLine();
            var days = d.RepeatDays;
            if (NumberField("RepeatDays", ref days, 1, 365, 100 * Scale)) {
                d.RepeatDays = days;
                changed = true;
            }
            ImGui.SameLine();
            ImGui.TextDisabled("days");
        }

        var remind = d.RemindMinutes;
        ImGui.SetNextItemWidth(120 * Scale);
        if (ImGui.InputInt("minutes before to remind me in chat (0 = no reminder)", ref remind, 15)) {
            d.RemindMinutes = Math.Clamp(remind, 0, 14 * 24 * 60);
            changed = true;
        }

        var notes = d.Notes;
        if (ImGui.InputTextMultiline("##Notes", ref notes, 2000, new Vector2(wide, 60 * Scale))) {
            d.Notes = notes;
            changed = true;
        }

        if (changed) Changed();

        if (ImGui.SmallButton("Done editing")) editingDate = null;
        ImGui.SameLine();
        if (DeleteButton()) {
            Data.Deadlines.Remove(d);
            editingDate = null;
            Changed();
        }
    }
}
