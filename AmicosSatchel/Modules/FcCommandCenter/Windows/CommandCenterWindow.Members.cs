using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules.FcCommandCenter.Data;
using AmicosSatchel.Modules.FcCommandCenter.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Modules.FcCommandCenter.Windows;

// Members: the FC roster as last read, with ranks, when each member was last online, events attended,
// open tasks, officer notes and promotion rules.
public sealed partial class CommandCenterWindow {
    private enum MemberFilter {
        Everyone,
        Inactive14,
        Inactive30,
        DueForPromotion,
        WithNotes,
    }

    private static readonly string[] MemberFilters =
        ["Everyone", "Not seen online in 14 days", "Not seen online in 30 days", "Due for promotion", "With notes"];

    /// <summary>How far back the events column counts.</summary>
    private static readonly TimeSpan AttendanceSpan = TimeSpan.FromDays(30);

    private string memberSearch = "";
    private int memberListFilter;

    private void DrawMembers() {
        var roster = Board.Roster;
        Hint("Open the Free Company window's Members tab in game to update this list. Last online is noted whenever someone using the " +
             "command center has that window open, so it's only as fresh as the last time anyone looked.");

        if (roster is null || roster.Members.Count == 0) {
            ImGui.TextDisabled("No members read yet.");
            return;
        }

        var now = DateTime.UtcNow;
        if (Officer) DrawPromotionRules(roster, now);

        ImGui.TextDisabled($"{roster.Members.Count} members, as of {Schedule.Local(roster.CapturedUtc)}");
        ImGui.SetNextItemWidth(220 * Scale);
        ImGui.InputTextWithHint("##MemberSearch", "Search members", ref memberSearch, 64);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220 * Scale);
        ImGui.Combo("##MemberFilter", ref memberListFilter, MemberFilters, MemberFilters.Length);

        var openTasks = Board.Tasks.Where(t => !t.Deleted && t.State != TaskState.Done).ToList();
        var attended = Board.Attendance.Where(a => !a.Deleted && a.Present && now - a.OccurrenceUtc < AttendanceSpan).ToList();
        var saidGoing = Board.Signups.Where(s => !s.Deleted && s.Response == SignupResponse.Going && s.OccurrenceUtc < now &&
                                                 now - s.OccurrenceUtc < AttendanceSpan).ToList();
        var search = memberSearch;
        var filter = (MemberFilter)memberListFilter;
        var ranked = roster.RankNames.Count > 0;

        var shown = roster.Members
            .Where(m => search.Length == 0 || m.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Where(m => filter switch {
                MemberFilter.Inactive14 => now - (m.LastOnlineUtc ?? m.FirstSeenUtc) > TimeSpan.FromDays(14),
                MemberFilter.Inactive30 => now - (m.LastOnlineUtc ?? m.FirstSeenUtc) > TimeSpan.FromDays(30),
                MemberFilter.DueForPromotion => Promotions.DueFor(Board, m, now) is not null,
                MemberFilter.WithNotes => NoteFor(m) is { Note.Length: > 0 },
                _ => true,
            })
            .OrderBy(m => ranked ? RankOrder(roster, m.Rank) : 0)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var columns = Officer ? 9 : 7;
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY;
        using var table = ImRaii.Table("##Members", columns, flags, new Vector2(-1, -1));
        if (!table) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, 1.8f);
        ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.WidthStretch, 1);
        ImGui.TableSetupColumn("Rank", ImGuiTableColumnFlags.WidthStretch, 1.3f);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 45 * Scale);
        ImGui.TableSetupColumn("Last online", ImGuiTableColumnFlags.WidthFixed, 100 * Scale);
        ImGui.TableSetupColumn("Events", ImGuiTableColumnFlags.WidthFixed, 55 * Scale);
        ImGui.TableSetupColumn("Tasks", ImGuiTableColumnFlags.WidthFixed, 45 * Scale);
        if (Officer) {
            ImGui.TableSetupColumn("Officer note", ImGuiTableColumnFlags.WidthStretch, 2.2f);
            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 70 * Scale);
        }
        ImGui.TableHeadersRow();

        foreach (var member in shown) {
            using var id = ImRaii.PushId($"{member.Name}@{member.World}");
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(member.Name);
            if (ImGui.IsItemHovered() && member.FirstSeenUtc != default) {
                ImGui.SetTooltip($"First seen in the member list {Schedule.Local(member.FirstSeenUtc)}");
            }

            ImGui.TableNextColumn();
            ImGui.TextDisabled(member.World);

            ImGui.TableNextColumn();
            DrawRankCell(member, now);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(member.Job);

            ImGui.TableNextColumn();
            if (member.LastOnlineUtc is { } online) {
                var ago = now - online;
                var text = ago < TimeSpan.FromMinutes(30) ? "now" : $"{Schedule.Span(ago)} ago";
                if (ago > TimeSpan.FromDays(30)) ErrorText(text);
                else ImGui.TextUnformatted(text);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(Schedule.Local(online));
            } else {
                ImGui.TextDisabled("not seen");
            }

            ImGui.TableNextColumn();
            var there = attended.Count(a => Watcher.Same(a.Member, member.Name));
            var going = saidGoing.Count(s => Watcher.Same(s.Member, member.Name));
            if (there > 0) ImGui.TextUnformatted(there.ToString());
            else ImGui.TextDisabled("–");
            if (ImGui.IsItemHovered()) {
                ImGui.SetTooltip($"At {there} event{(there == 1 ? "" : "s")} in the last 30 days" +
                                 (going > 0 ? $"; said they were going to {going}." : "."));
            }

            ImGui.TableNextColumn();
            var tasks = openTasks.Count(t => Watcher.Same(t.Assignee, member.Name));
            if (tasks > 0) ImGui.TextUnformatted(tasks.ToString());
            else ImGui.TextDisabled("–");

            if (!Officer) continue;

            ImGui.TableNextColumn();
            var note = NoteFor(member);
            var text2 = note?.Note ?? "";
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##Note", "Such as how they joined", ref text2, 300)) SetMemberNote(member, text2);

            ImGui.TableNextColumn();
            if (DeleteButton("Remove")) {
                roster.Members.Remove(member);
                store.MarkChanged();
            }
        }
    }

    private void DrawRankCell(Member member, DateTime now) {
        if (member.Rank.Length == 0) {
            ImGui.TextDisabled("?");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Not read yet. Open the Free Company window's Members tab in game.");
            return;
        }

        var due = Officer ? Promotions.DueFor(Board, member, now) : null;
        if (due is not null) ImGui.TextColored(theme.AccentText, $"{member.Rank} → {due.ToRank}");
        else ImGui.TextUnformatted(member.Rank);

        if (!ImGui.IsItemHovered()) return;
        var since = member.RankSinceUtc is { } at ? $"At this rank since at least {Schedule.Local(at)}." : "";
        ImGui.SetTooltip(due is null ? since : $"Due for promotion to {due.ToRank}. {since}".Trim());
    }

    /// <summary>Where a rank sits in the FC's list, highest first; unknown ranks go last.</summary>
    private static int RankOrder(RosterSnapshot roster, string rank) {
        var index = roster.RankNames.FindIndex(r => string.Equals(r, rank, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    private void DrawPromotionRules(RosterSnapshot roster, DateTime now) {
        var rules = Board.PromotionRules.Where(r => !r.Deleted).ToList();
        var due = Promotions.Due(Board, now).Count;
        var title = due > 0 ? $"Promotion rules ({due} due)###PromotionRules" : "Promotion rules###PromotionRules";
        if (!ImGui.CollapsingHeader(title)) return;

        if (roster.RankNames.Count == 0) {
            Hint("Ranks fill in once someone opens the Free Company window's Members tab in game.");
            return;
        }

        Hint("Members who meet a rule show their next rank in the Rank column, and officers hear about them when logging in. " +
             "The game doesn't say when someone joined or was promoted, so days count from when the command center first saw them.");

        string[] bases = ["at this rank", "in the FC"];
        foreach (var rule in rules) {
            using var id = ImRaii.PushId(rule.Id.ToString());
            ImGui.AlignTextToFramePadding();

            var from = rule.FromRank;
            if (RankCombo("##From", ref from, roster.RankNames)) {
                rule.FromRank = from;
                Changed(rule);
            }

            ImGui.SameLine();
            ImGui.TextUnformatted("to");
            ImGui.SameLine();
            var to = rule.ToRank;
            if (RankCombo("##To", ref to, roster.RankNames)) {
                rule.ToRank = to;
                Changed(rule);
            }

            ImGui.SameLine();
            ImGui.TextUnformatted("after");
            ImGui.SameLine();
            var days = rule.Days;
            ImGui.SetNextItemWidth(90 * Scale);
            if (ImGui.InputInt("##Days", ref days, 1)) {
                rule.Days = Math.Clamp(days, 0, 3650);
                Changed(rule);
            }

            ImGui.SameLine();
            ImGui.TextUnformatted("days");
            ImGui.SameLine();
            var basis = rule.SinceJoining ? 1 : 0;
            ImGui.SetNextItemWidth(120 * Scale);
            if (ImGui.Combo("##Basis", ref basis, bases, bases.Length)) {
                rule.SinceJoining = basis == 1;
                Changed(rule);
            }

            ImGui.SameLine();
            if (DeleteButton()) {
                rule.Deleted = true;
                Changed(rule);
            }
        }

        if (ImGui.Button("Add a rule")) {
            var names = roster.RankNames;
            var rule = new PromotionRule {
                FromRank = names.Count > 0 ? names[^1] : "",
                ToRank = names.Count > 1 ? names[^2] : "",
            };
            Board.PromotionRules.Add(rule);
            Changed(rule);
        }
        ImGui.Spacing();
    }

    private bool RankCombo(string id, ref string rank, List<string> names) {
        ImGui.SetNextItemWidth(140 * Scale);
        using var combo = ImRaii.Combo(id, rank.Length > 0 ? rank : "Pick a rank");
        if (!combo) return false;

        var changed = false;
        foreach (var name in names) {
            if (!ImGui.Selectable(name, name == rank)) continue;
            rank = name;
            changed = true;
        }
        return changed;
    }

    private MemberNote? NoteFor(Member member) {
        var id = MemberNote.IdFor(member.Name, member.World);
        return Board.MemberNotes.FirstOrDefault(n => n.Id == id);
    }

    private void SetMemberNote(Member member, string text) {
        var note = NoteFor(member);
        if (note is null) {
            if (text.Length == 0) return;
            note = new MemberNote { Id = MemberNote.IdFor(member.Name, member.World), Member = member.Name, World = member.World };
            Board.MemberNotes.Add(note);
        }

        note.Note = text;
        note.Deleted = text.Length == 0;
        Changed(note);
    }
}
