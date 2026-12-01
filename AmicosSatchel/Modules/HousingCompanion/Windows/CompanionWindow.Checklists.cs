using System;
using System.Linq;
using AmicosSatchel.Modules.HousingCompanion.Data;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Modules.HousingCompanion.Windows;

// Checklists: start from a ready-made one or write your own.
public sealed partial class CompanionWindow {
    private Guid? editingChecklist;
    private string newItem = "";

    private void DrawChecklists() {
        using (var combo = ImRaii.Combo("##Template", "Add a checklist...", ImGuiComboFlags.HeightLarge)) {
            if (combo) {
                if (ImGui.Selectable("Blank checklist")) AddChecklist(ChecklistTemplates.Create("New checklist", []), edit: true);
                ImGui.Separator();
                foreach (var (title, items) in ChecklistTemplates.All) {
                    if (ImGui.Selectable(title)) AddChecklist(ChecklistTemplates.Create(title, items), edit: false);
                }
            }
        }

        if (Data.Checklists.Count == 0) {
            Hint("Pick a ready-made checklist above, such as what to do before entering the lottery or after winning, " +
                 "or start a blank one. Each is your own copy to change.");
            return;
        }

        foreach (var list in Data.Checklists.ToList()) DrawChecklist(list);
    }

    private void AddChecklist(Checklist list, bool edit) {
        Data.Checklists.Add(list);
        editingChecklist = edit ? list.Id : null;
        Changed();
    }

    private void DrawChecklist(Checklist list) {
        using var id = ImRaii.PushId(list.Id.ToString());
        var done = list.Items.Count(i => i.Done);
        var editing = editingChecklist == list.Id;

        Heading(list.Title.Length > 0 ? list.Title : "Checklist");
        ImGui.SameLine();
        ImGui.TextDisabled($"{done} of {list.Items.Count}");
        ImGui.SameLine();
        if (ImGui.SmallButton(editing ? "Done" : "Edit")) {
            editingChecklist = editing ? null : list.Id;
            newItem = "";
        }

        if (list.Items.Count > 0) {
            ImGui.ProgressBar(done / (float)list.Items.Count, new System.Numerics.Vector2(-1, 4 * Scale), "");
        }

        if (editing) {
            var title = list.Title;
            ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, 360 * Scale));
            if (ImGui.InputTextWithHint("##Title", "Checklist name", ref title, 80)) {
                list.Title = title;
                Changed();
            }
        }

        for (var i = 0; i < list.Items.Count; i++) {
            var item = list.Items[i];
            using var itemId = ImRaii.PushId(i);

            var check = item.Done;
            if (ImGui.Checkbox("##Done", ref check)) {
                item.Done = check;
                Changed();
            }
            ImGui.SameLine();

            if (!editing) {
                using (ImRaii.PushColor(ImGuiCol.Text, theme.Muted, item.Done)) {
                    using var wrap = ImRaii.TextWrapPos(0);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(item.Text);
                }
                continue;
            }

            var text = item.Text;
            ImGui.SetNextItemWidth(Math.Max(120 * Scale, ImGui.GetContentRegionAvail().X - 150 * Scale));
            if (ImGui.InputText("##Text", ref text, 200)) {
                item.Text = text;
                Changed();
            }
            ImGui.SameLine();
            using (ImRaii.Disabled(i == 0)) {
                if (ImGui.ArrowButton("##Up", ImGuiDir.Up)) {
                    (list.Items[i - 1], list.Items[i]) = (list.Items[i], list.Items[i - 1]);
                    Changed();
                }
            }
            ImGui.SameLine();
            using (ImRaii.Disabled(i == list.Items.Count - 1)) {
                if (ImGui.ArrowButton("##Down", ImGuiDir.Down)) {
                    (list.Items[i + 1], list.Items[i]) = (list.Items[i], list.Items[i + 1]);
                    Changed();
                }
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Remove")) {
                list.Items.RemoveAt(i);
                Changed();
                break;
            }
        }

        if (!editing) {
            if (done > 0 && ImGui.SmallButton("Untick all")) {
                foreach (var item in list.Items) item.Done = false;
                Changed();
            }
            return;
        }

        ImGui.SetNextItemWidth(Math.Max(120 * Scale, ImGui.GetContentRegionAvail().X - 150 * Scale));
        var add = ImGui.InputTextWithHint("##New", "Add a step", ref newItem, 200, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        if ((ImGui.SmallButton("Add") || add) && newItem.Trim().Length > 0) {
            list.Items.Add(new ChecklistItem { Text = newItem.Trim() });
            newItem = "";
            Changed();
        }

        if (DeleteButton("Delete checklist")) {
            Data.Checklists.Remove(list);
            editingChecklist = null;
            Changed();
        }
    }
}
