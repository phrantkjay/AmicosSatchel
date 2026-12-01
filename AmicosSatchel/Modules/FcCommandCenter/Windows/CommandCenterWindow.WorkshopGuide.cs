using System;
using System.Collections.Generic;
using System.Linq;
using AmicosSatchel.Modules.FcCommandCenter.Data;
using AmicosSatchel.Modules.FcCommandCenter.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;

namespace AmicosSatchel.Modules.FcCommandCenter.Windows;

// Workshop guide: step-by-step from no workshop to a vessel on its voyages, ticked off from what the
// game shows (FC rank, estate, workshop visits, vessels, parts and items in the chest or your bags).
public sealed partial class CommandCenterWindow {
    /// <summary>FC rank that lets an FC buy land, Ceruleum Tanks and Flight or Dive Credits.</summary>
    private const int WorkshopFcRank = 6;

    /// <summary>Credits for registering the 1st to 4th vessel of a kind.</summary>
    private static readonly int[] CreditsForVessel = [1, 3, 5, 7];

    /// <summary>Sectors whose survey unlocks the 2nd, 3rd and 4th vessel (Sea of Clouds sectors and submersible sectors).</summary>
    private static readonly (VesselKind Kind, int Sector)[] ExtraVesselSectors = [
        (VesselKind.Airship, 7), (VesselKind.Airship, 13), (VesselKind.Airship, 17),
        (VesselKind.Submersible, 10), (VesselKind.Submersible, 15), (VesselKind.Submersible, 20),
    ];

    private bool guideStepOpened;

    private void DrawWorkshopGuide() {
        var vessels = Board.Voyages?.Vessels ?? [];
        var steps = GuideSteps(vessels);
        var done = steps.Count(s => s.Done);

        var flags = vessels.Count == 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
        if (!ImGui.CollapsingHeader($"Getting started: {done} of {steps.Count} steps done###WorkshopGuide", flags)) return;

        Hint("New to the company workshop? These steps take the FC from no workshop to a vessel bringing back loot. " +
             "Each one ticks itself off from what the game shows: the FC's rank, its house, visits to the workshop, " +
             "and what's in the FC chest (as last read) and your own bags.");

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Start with");
        var kind = Board.GuideVessel;
        foreach (var option in Enum.GetValues<VesselKind>()) {
            ImGui.SameLine();
            if (ImGui.RadioButton(KindName(option, capital: true) + "##GuideKind", kind == option)) {
                Board.GuideVessel = option;
                store.MarkChanged();
            }
        }
        ImGui.SameLine();
        ImGui.TextDisabled(kind == VesselKind.Airship
            ? "(the first airship parts need no blueprint)"
            : "(needs a blueprint first, but submersibles have more to explore)");

        guideStepOpened = false;
        var number = 0;
        foreach (var step in steps) DrawStep(++number, step);
        ImGui.Spacing();
    }

    private sealed record GuideStep(string Key, string Title, bool AutoDone, bool Done, Action Body, bool Tickable = true);

    private List<GuideStep> GuideSteps(List<Vessel> vessels) {
        var status = Board.Workshop;
        var kind = Board.GuideVessel;
        var mine = vessels.Where(v => v.Kind == kind).ToList();
        var fcRank = watcher.Fc?.Rank is > 0 and var live ? live : status.FcRank;
        var hasEstate = status.EstateSeenUtc is not null || status.WorkshopSeenUtc is not null || vessels.Count > 0;
        var hasWorkshop = status.WorkshopSeenUtc is not null || vessels.Count > 0;
        var sailed = mine.Any(v => v.ReturnUtc is not null || v.Rank > 1) || Board.Loot.Any(l => l.Kind == kind);
        var starter = catalog.VesselTiers(kind).FirstOrDefault() ?? [];
        var partsReady = starter.Count > 0 && starter.All(r => Have(r.ResultItemId) > 0);

        var steps = new List<GuideStep> {
            Step("fc-rank", $"Reach FC rank {WorkshopFcRank}", fcRank >= WorkshopFcRank || hasEstate, () => GuideFcRank(fcRank)),
            Step("estate", "Get an FC house", hasEstate, GuideEstate),
            Step("workshop", "Build the company workshop", hasWorkshop, GuideWorkshop),
        };
        if (kind == VesselKind.Submersible && starter.FirstOrDefault()?.BlueprintId is { } blueprint) {
            var started = mine.Count > 0 || partsReady || starter.Any(r => TrackedProject(r) is { PhasesDone: > 0 });
            steps.Add(Step("blueprint-sub", "Make the first submersible blueprint", started, () => GuideBlueprint(blueprint)));
        }
        steps.Add(Step($"parts-{kind}", $"Build the four {KindName(kind)} parts", mine.Count > 0 || partsReady, () => GuideParts(kind, starter)));
        steps.Add(Step($"register-{kind}", $"Register the {KindName(kind)}", mine.Count > 0, () => GuideRegister(kind, vessels)));
        steps.Add(Step($"voyage-{kind}", "Send it on its first voyage", sailed, () => GuideVoyage(kind)));
        steps.Add(new GuideStep("routes", "Routes for your rank", false, false, () => GuideRoutes(vessels), Tickable: false));
        steps.Add(new GuideStep("repairs", "Repairs", false, false, () => GuideRepairs(vessels), Tickable: false));
        steps.Add(new GuideStep("upgrades", "Upgrades", false, false, () => GuideUpgrades(vessels), Tickable: false));
        return steps;

        GuideStep Step(string key, string title, bool auto, Action body) => new(key, title, auto, auto || Board.GuideTicked.Contains(key), body);
    }

    private void DrawStep(int number, GuideStep step) {
        using var id = ImRaii.PushId(step.Key);

        var icon = step.Done ? FontAwesomeIcon.CheckCircle : step.Tickable ? FontAwesomeIcon.Circle : FontAwesomeIcon.InfoCircle;
        var color = step.Done ? ImGuiColors.HealerGreen : step.Tickable ? theme.Muted : theme.AccentText;
        using (Services.PluginInterface.UiBuilder.IconFontFixedWidthHandle.Push()) {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(color, icon.ToIconString());
        }
        ImGui.SameLine();

        // The first step still to do starts open; the rest start closed.
        if (step.Tickable && !step.Done && !guideStepOpened) {
            ImGui.SetNextItemOpen(true, ImGuiCond.Once);
            guideStepOpened = true;
        }
        var title = step.Tickable ? $"{number}. {step.Title}" : step.Title;
        if (!ImGui.TreeNode($"{title}###Step")) return;

        step.Body();

        if (step.Tickable && !step.AutoDone) {
            var ticked = Board.GuideTicked.Contains(step.Key);
            if (ImGui.SmallButton(ticked ? "Not done after all" : "Already done")) {
                if (ticked) Board.GuideTicked.Remove(step.Key);
                else Board.GuideTicked.Add(step.Key);
                store.MarkChanged();
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Tick this off yourself if the game hasn't shown it to the command center yet.");
        }
        ImGui.TreePop();
    }

    private void GuideFcRank(int fcRank) {
        Hint($"FC rank {WorkshopFcRank} lets the FC buy land, and buy Ceruleum Tanks (vessel fuel) and Flight and Dive Credits " +
             "(needed to register vessels) with company credits.");
        if (fcRank > 0) ImGui.TextUnformatted($"Your FC is rank {fcRank}.");
        else ImGui.TextDisabled("The FC's rank shows once the game has loaded your Free Company.");
        Hint("The Free Company window shows the FC's rank and how close it is to the next one.");
    }

    private void GuideEstate() {
        Hint("The workshop is built inside an FC house, and any size of house will do. Buy a plot for the Free Company from its " +
             "placard in a residential district (the Housing Companion's lottery tab keeps track of plots you enter).");
        Hint("If your FC already has a house and this hasn't ticked itself, open the Free Company window once.");
    }

    private void GuideWorkshop() {
        Hint("The FC leader, or a member whose rank is allowed to build a workshop, buys it at the entrance to the private chambers " +
             "inside the FC house. Inside you'll find:");
        using (ImRaii.PushIndent()) {
            ImGui.BulletText("Fabrication station: builds vessel parts as company crafting projects");
            ImGui.BulletText("Schematic board: makes the blueprints that better parts need");
            ImGui.BulletText("Voyage control panel: registers vessels, sends them out, repairs them");
            ImGui.BulletText("Mammet Voyager #004A: sells Ceruleum Tanks for company credits");
        }
        Hint("Step inside once and this ticks itself off.");
    }

    private void GuideBlueprint(uint blueprintId) {
        if (catalog.Blueprint(blueprintId) is not { } blueprint) return;
        Hint($"Submersible parts need the \"{blueprint.Name}\" blueprint. Make it at the schematic board in the workshop by handing in:");
        DrawHaveNeed(blueprint.Items.Select(i => (i.ItemId, i.Count)));
    }

    private void GuideParts(VesselKind kind, IReadOnlyList<ProjectRecipe> starter) {
        if (starter.Count == 0) {
            ImGui.TextDisabled("The game's part list couldn't be read.");
            return;
        }

        var phases = starter[0].Phases.Count;
        Hint($"Each part is a company crafting project at the fabrication station, handed in over {phases} phases. " +
             "Anyone in the FC can hand in materials, and the next phase opens when one fills up. " +
             "Work on one project at a time. Track a part to share its materials list and note who's bringing what.");

        foreach (var recipe in starter) {
            using var id = ImRaii.PushId((int)recipe.Id);
            var have = Have(recipe.ResultItemId);
            var project = TrackedProject(recipe);

            GameIcon(recipe.ResultIcon, ImGui.GetFrameHeight());
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(recipe.Name);
            ImGui.SameLine();

            if (have > 0) {
                GoodText("Built");
                continue;
            }

            var materials = recipe.AllMaterials().ToList();
            var chestRead = Board.Chest.Pages.Count > 0;
            var short_ = materials.Sum(m => Math.Max(0, m.Total - InChest(m.ItemId)));
            if (project is { } p) ImGui.TextDisabled(p.Completed ? "Finished, waiting to be collected" : $"Phase {Math.Min(p.PhasesDone + 1, phases)} of {phases}");
            else if (!chestRead) ImGui.TextDisabled("Open the FC chest in game to check materials");
            else if (short_ == 0) GoodText("The chest has everything");
            else ImGui.TextDisabled($"The chest is short {short_:N0} items");

            if (Officer && project is null) {
                ImGui.SameLine();
                if (ImGui.SmallButton("Track")) TrackRecipe(recipe);
            }

            if (ImGui.TreeNode("Materials, all phases")) {
                DrawMaterials(project, $"Guide{recipe.Id}", materials.Select(m => (m.ItemId, m.Total, "")));
                ImGui.TreePop();
            }
        }
    }

    private void GuideRegister(VesselKind kind, List<Vessel> vessels) {
        var credit = kind == VesselKind.Airship ? WorkshopItems.FlightCredit : WorkshopItems.DiveCredit;
        var count = vessels.Count(v => v.Kind == kind);
        var needed = CreditsForVessel[Math.Min(count, CreditsForVessel.Length - 1)];

        Hint($"Take the four parts and {(needed == 1 ? "a" : needed.ToString())} {catalog.ItemName(credit)}{(needed == 1 ? "" : "s")} to the " +
             $"voyage control panel, choose to register a new {KindName(kind)}, and name it. A Resident Caretaker in any residential " +
             $"district sells credits for 10,000 company credits each, from FC rank {WorkshopFcRank}. Later {KindName(kind)}s take " +
             "3, 5 and 7 credits.");
        DrawHaveNeed([(credit, needed)]);
        Hint("This ticks itself off when someone opens the voyage control panel after registering.");
    }

    private void GuideVoyage(VesselKind kind) {
        var first = catalog.Sectors(kind).Where(s => s.Rank <= 1).ToList();
        var tanks = first.Count == 0 ? 1 : first.Min(s => s.Tanks);

        Hint($"At the voyage control panel, pick where to send it. Each destination costs Ceruleum Tanks (the first ones take {tanks} each). " +
             $"Mammet Voyager #004A in the workshop sells them for 100 company credits each, from FC rank {WorkshopFcRank}.");
        if (kind == VesselKind.Submersible) Hint("A submersible can visit up to five sectors in one voyage, as far as its range allows.");
        DrawHaveNeed([(WorkshopItems.CeruleumTank, tanks)]);
        if (first.Count > 0) ImGui.TextDisabled($"Open at rank 1: {string.Join(", ", first.Select(s => s.Name))}");
        Hint("When it's back, collect the loot at the panel. Opening the panel also fills in the voyage list and loot log here.");
    }

    private void GuideRoutes(List<Vessel> vessels) {
        Hint("Vessels rank up from voyages. Each new rank opens more destinations, but a destination still has to be found by " +
             "exploring the ones near it first. Surveying certain places also unlocks room for another vessel.");

        if (vessels.Count == 0) {
            ImGui.TextDisabled("Your vessels' routes show here once someone opens the voyage control panel.");
            return;
        }

        foreach (var v in vessels.OrderBy(v => v.Kind).ThenBy(v => v.Slot)) {
            using var id = ImRaii.PushId($"{v.Kind}{v.Slot}");
            if (!ImGui.TreeNode($"{v.Name} ({KindName(v.Kind)}, rank {v.Rank} of {Catalog.MaxRank(v.Kind)})###Routes")) continue;
            DrawRoutes(v);
            ImGui.TreePop();
        }

        foreach (var kind in Enum.GetValues<VesselKind>()) {
            var count = vessels.Count(v => v.Kind == kind);
            var unlocks = ExtraVesselSectors.Where(x => x.Kind == kind).Select(x => x.Sector).ToList();
            if (count == 0 || count > unlocks.Count) continue;
            var sector = catalog.Sectors(kind).FirstOrDefault(s => s.Id == unlocks[count - 1]);
            if (sector is null) continue;
            ImGui.TextDisabled($"Room for {KindName(kind)} number {count + 1}: survey {sector.Name} (rank {sector.Rank}), " +
                               $"then register it with {CreditsForVessel[count]} credits.");
        }
    }

    private void DrawRoutes(Vessel v) {
        var status = Board.Workshop;
        var all = catalog.Sectors(v.Kind);
        var open = all.Where(s => s.Rank <= v.Rank).ToList();
        var next = all.Where(s => s.Rank > v.Rank).Take(3).ToList();
        var known = v.Kind == VesselKind.Submersible && status.SectorsReadUtc is not null;

        using (var table = ImRaii.Table("##Sectors", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp)) {
            if (table) {
                ImGui.TableSetupColumn("Destination", ImGuiTableColumnFlags.WidthStretch, 2);
                ImGui.TableSetupColumn("Rank", ImGuiTableColumnFlags.WidthFixed, 45 * Scale);
                ImGui.TableSetupColumn("Tanks", ImGuiTableColumnFlags.WidthFixed, 45 * Scale);
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableHeadersRow();

                foreach (var s in open.Concat(next)) {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(s.Area.Length > 0 ? $"{s.Name} · {s.Area}" : s.Name);
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(s.Rank.ToString());
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(s.Tanks.ToString());
                    ImGui.TableNextColumn();
                    if (s.Rank > v.Rank) ImGui.TextDisabled($"at rank {s.Rank}");
                    else if (!known) ImGui.TextDisabled(v.Kind == VesselKind.Airship ? "open by rank" : "");
                    else if (status.ExploredSectors.Contains(s.Id)) GoodText("surveyed");
                    else if (status.UnlockedSectors.Contains(s.Id)) ImGui.TextUnformatted("found");
                    else ImGui.TextDisabled("not found yet");
                }
            }
        }

        if (v.Kind == VesselKind.Airship) Hint("The game doesn't show which Sea of Clouds sectors have been found, only which your rank allows.");
        else if (!known) Hint("Open the voyage control panel to see which sectors have been found.");
    }

    private void GuideRepairs(List<Vessel> vessels) {
        Hint("Parts lose condition on every voyage. When a part reaches 0%, it needs repairing (or replacing) before the vessel " +
             "goes out again. Repair at the voyage control panel with Magitek Repair Materials, which any crafter can make from a " +
             "level 50 recipe. The panel shows each part's condition; the command center can't read it.");

        var withParts = vessels.Where(v => v.PartIds.Count > 0).ToList();
        if (withParts.Count == 0) {
            ImGui.TextDisabled(vessels.Count == 0 ? "Repair costs for your vessels show here once one is registered." : "Open the voyage control panel to read your vessels' parts.");
            return;
        }

        var total = 0;
        foreach (var v in withParts) {
            var cost = v.PartIds.Sum(p => catalog.Part(v.Kind, p)?.RepairMaterials ?? 0);
            total += cost;
            ImGui.TextUnformatted($"{v.Name}: {cost} for a repair of all four parts");
        }
        DrawHaveNeed([(WorkshopItems.MagitekRepairMaterials, total)], "Enough to repair everything once");
    }

    private void GuideUpgrades(List<Vessel> vessels) {
        Hint("Better classes of parts open as a vessel ranks up. Each class needs its own blueprint from the schematic board, " +
             "then each part is built at the fabrication station like the first ones. Parts of different classes can be mixed, " +
             "and the voyage control panel shows what each one does to the vessel's stats.");

        var withParts = vessels.Where(v => v.PartIds.Count > 0).ToList();
        if (withParts.Count == 0) {
            ImGui.TextDisabled("Upgrade options for your vessels show here once someone opens the voyage control panel.");
            return;
        }

        foreach (var v in withParts) {
            using var id = ImRaii.PushId($"{v.Kind}{v.Slot}");
            var tiers = catalog.VesselTiers(v.Kind);
            var lowest = v.PartIds.Select(p => catalog.Part(v.Kind, p)?.Tier ?? 0).DefaultIfEmpty(0).Min();
            var next = lowest + 1;

            ImGui.TextColored(theme.Heading, v.Name);
            ImGui.SameLine();
            if (next >= tiers.Count) {
                GoodText("has parts of the best class");
                continue;
            }

            var rank = catalog.TierRank(v.Kind, next);
            var className = tiers[next].Count > 0 ? tiers[next][0].Name : "";
            if (v.Rank >= rank) ImGui.TextUnformatted($"can take {className} and the matching parts now (rank {v.Rank})");
            else ImGui.TextDisabled($"next: {className} and the matching parts at rank {rank} (now {v.Rank})");

            if (tiers[next].FirstOrDefault()?.BlueprintId is { } blueprintId && catalog.Blueprint(blueprintId) is { } blueprint &&
                ImGui.TreeNode($"Blueprint: {blueprint.Name}###Blueprint")) {
                DrawHaveNeed(blueprint.Items.Select(i => (i.ItemId, i.Count)));
                ImGui.TreePop();
            }
        }
    }

    /// <summary>A short list of items with how many the chest and your bags hold.</summary>
    private void DrawHaveNeed(IEnumerable<(uint ItemId, int Needed)> items, string? caption = null) {
        if (caption is not null) ImGui.TextDisabled(caption);
        foreach (var (itemId, needed) in items) {
            using var id = ImRaii.PushId((int)itemId);
            var chest = InChest(itemId);
            var bags = GameReader.OnHand(itemId);

            GameIcon(catalog.Item(itemId)?.Icon ?? 0);
            ImGui.SameLine();
            var line = $"{catalog.ItemName(itemId)}: {chest + bags:N0} of {needed:N0}";
            if (chest + bags >= needed) GoodText(line);
            else ImGui.TextUnformatted(line);
            if (ImGui.IsItemHovered()) {
                var chestText = Board.Chest.Pages.Count > 0 ? $"{chest:N0} in the FC chest when last read" : "the FC chest hasn't been read";
                ImGui.SetTooltip($"{bags:N0} with you, {chestText}");
            }
        }
    }

    /// <summary>How many of an item the FC chest (as last read) and your bags hold together.</summary>
    private int Have(uint itemId) => itemId == 0 ? 0 : InChest(itemId) + GameReader.OnHand(itemId);

    private WorkshopProject? TrackedProject(ProjectRecipe recipe) =>
        Board.Projects.Where(p => !p.Deleted && p.SequenceId == recipe.Id).OrderBy(p => p.Completed).FirstOrDefault();

    private WorkshopProject TrackRecipe(ProjectRecipe recipe) {
        var p = new WorkshopProject { Name = recipe.Name, SequenceId = recipe.Id, Assignee = Watcher.PlayerName };
        Board.Projects.Add(p);
        Changed(p);
        openProject = p.Id;
        return p;
    }

    private static string KindName(VesselKind kind, bool capital = false) => (kind, capital) switch {
        (VesselKind.Airship, false) => "airship",
        (VesselKind.Airship, true) => "Airship",
        (_, false) => "submersible",
        _ => "Submersible",
    };
}
