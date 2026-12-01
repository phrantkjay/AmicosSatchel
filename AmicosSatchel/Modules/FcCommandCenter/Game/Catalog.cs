using System;
using System.Collections.Generic;
using System.Linq;
using AmicosSatchel.Modules.FcCommandCenter.Data;
using Lumina.Excel.Sheets;

namespace AmicosSatchel.Modules.FcCommandCenter.Game;

public sealed record CompanyActionInfo(uint Id, string Name, string Description, uint Icon, uint Cost, int Rank);

public sealed record ItemInfo(uint Id, string Name, uint Icon);

/// <summary>One material handed in during a workshop phase.</summary>
/// <param name="PerSet">Items in one set.</param>
/// <param name="Sets">Sets the phase needs.</param>
public sealed record PhaseMaterial(uint ItemId, int PerSet, int Sets) {
    public int Total => PerSet * Sets;
}

public sealed record ProjectPhase(string PartName, int PartNumber, int PhaseNumber, IReadOnlyList<PhaseMaterial> Materials);

/// <summary>A workshop project from the CompanyCraftSequence sheet, with every phase in order.</summary>
/// <param name="Kind">The sheet's own category number: 5 for airship parts, 7 for submersible parts.</param>
/// <param name="TypeId">Row in CompanyCraftType, such as "Airship Hull".</param>
/// <param name="BlueprintId">Row in CompanyCraftDraft the schematic board must make first; null when none is needed.</param>
public sealed record ProjectRecipe(
    uint Id, string Name, string Category, uint ResultIcon, IReadOnlyList<ProjectPhase> Phases,
    uint ResultItemId, int Kind, uint TypeId, uint? BlueprintId) {
    /// <summary>Every material across every phase, added up.</summary>
    public IEnumerable<(uint ItemId, int Total)> AllMaterials() =>
        Phases.SelectMany(p => p.Materials).GroupBy(m => m.ItemId).Select(g => (g.Key, g.Sum(m => m.Total)));
}

/// <summary>A blueprint made at the schematic board, from the CompanyCraftDraft sheet.</summary>
public sealed record Blueprint(uint Id, string Name, IReadOnlyList<(uint ItemId, int Count)> Items);

/// <summary>A submersible or airship part, from the SubmarinePart or AirshipExplorationPart sheet.</summary>
/// <param name="Tier">0 for the first class of parts, 1 for the next, and so on.</param>
public sealed record VesselPart(int Id, int Class, int Rank, int RepairMaterials, int Tier);

/// <summary>A place a vessel can be sent.</summary>
/// <param name="Area">The sea a submersible sector is in; empty for airships.</param>
public sealed record Sector(int Id, string Name, string Area, int Rank, int Tanks);

/// <summary>Items the workshop runs on.</summary>
public static class WorkshopItems {
    public const uint CeruleumTank = 10155;
    public const uint MagitekRepairMaterials = 10373;
    public const uint FlightCredit = 12237;
    public const uint DiveCredit = 22317;
}

/// <summary>
/// Lookups into the game's data sheets: company actions, items and workshop projects.
/// Built the first time each one is needed, then kept.
/// </summary>
public sealed class Catalog {
    private readonly Dictionary<uint, ItemInfo?> items = [];
    private List<CompanyActionInfo>? actions;
    private Dictionary<string, uint>? actionByName;
    private List<ProjectRecipe>? recipes;
    private Dictionary<uint, ProjectRecipe>? recipeById;
    private readonly Dictionary<VesselKind, List<VesselPart>> parts = [];
    private readonly Dictionary<VesselKind, List<Sector>> sectors = [];
    private readonly Dictionary<VesselKind, List<IReadOnlyList<ProjectRecipe>>> tiers = [];

    public IReadOnlyList<CompanyActionInfo> Actions => actions ??= LoadActions();

    public CompanyActionInfo? Action(uint id) => Actions.FirstOrDefault(a => a.Id == id);

    /// <summary>
    /// The company action that grants a status. Statuses and actions share their names
    /// ("The Heat of Battle II"), which is the only link the sheets give.
    /// </summary>
    public uint? ActionIdForStatusName(string statusName) {
        actionByName ??= Actions.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        return actionByName.TryGetValue(statusName, out var id) ? id : null;
    }

    public ItemInfo? Item(uint id) {
        if (id == 0) return null;
        if (items.TryGetValue(id, out var cached)) return cached;

        var row = Services.DataManager.GetExcelSheet<Item>().GetRowOrDefault(id);
        var info = row is { } r && !r.Name.IsEmpty ? new ItemInfo(id, r.Name.ExtractText(), r.Icon) : null;
        items[id] = info;
        return info;
    }

    public string ItemName(uint id) => Item(id)?.Name ?? $"Item {id}";

    /// <summary>Every workshop project the game knows, sorted by category then name.</summary>
    public IReadOnlyList<ProjectRecipe> Recipes => recipes ??= LoadRecipes();

    public ProjectRecipe? Recipe(uint id) {
        recipeById ??= Recipes.ToDictionary(r => r.Id);
        return recipeById.GetValueOrDefault(id);
    }

    /// <summary>The CompanyCraftSequence category number for a vessel's parts.</summary>
    private static int KindNumber(VesselKind kind) => kind == VesselKind.Airship ? 5 : 7;

    /// <summary>
    /// Part projects for each class of a vessel, first class first, each with one recipe per part
    /// (hull, stern or rigging, bow or forecastle, bridge or aftcastle).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<ProjectRecipe>> VesselTiers(VesselKind kind) {
        if (tiers.TryGetValue(kind, out var cached)) return cached;

        // The sheet lists each part type's classes in order, so the nth recipe of each type is class n.
        var byType = Recipes.Where(r => r.Kind == KindNumber(kind))
            .GroupBy(r => r.TypeId)
            .OrderBy(g => g.Key)
            .Select(g => g.OrderBy(r => r.Id).ToList())
            .ToList();
        var count = byType.Count == 0 ? 0 : byType.Min(g => g.Count);
        var list = Enumerable.Range(0, count).Select(i => (IReadOnlyList<ProjectRecipe>)byType.Select(g => g[i]).ToList()).ToList();
        tiers[kind] = list;
        return list;
    }

    /// <summary>A part fitted to a vessel, by its row in the part sheet.</summary>
    public VesselPart? Part(VesselKind kind, int id) => Parts(kind).FirstOrDefault(p => p.Id == id);

    public IReadOnlyList<VesselPart> Parts(VesselKind kind) {
        if (parts.TryGetValue(kind, out var cached)) return cached;

        var rows = kind == VesselKind.Airship
            ? Services.DataManager.GetExcelSheet<AirshipExplorationPart>().Where(p => p.Rank > 0)
                .Select(p => (Id: (int)p.RowId, Class: (int)p.Class, Rank: (int)p.Rank, Repair: (int)p.RepairMaterials)).ToList()
            : Services.DataManager.GetExcelSheet<SubmarinePart>().Where(p => p.Rank > 0)
                .Select(p => (Id: (int)p.RowId, Class: (int)p.Class, Rank: (int)p.Rank, Repair: (int)p.RepairMaterials)).ToList();

        // Classes in the order they unlock: by rank, then by where they sit in the sheet.
        var order = rows.GroupBy(r => r.Class)
            .OrderBy(g => g.Min(r => r.Rank)).ThenBy(g => g.Min(r => r.Id))
            .Select((g, i) => (g.Key, i))
            .ToDictionary(x => x.Key, x => x.i);
        var list = rows.Select(r => new VesselPart(r.Id, r.Class, r.Rank, r.Repair, order[r.Class])).ToList();
        parts[kind] = list;
        return list;
    }

    /// <summary>The rank a class of parts can be fitted from.</summary>
    public int TierRank(VesselKind kind, int tier) =>
        Parts(kind).Where(p => p.Tier == tier).Select(p => p.Rank).DefaultIfEmpty(0).Min();

    /// <summary>Where a vessel can go, lowest rank first. Airship trips that carry passengers are left out.</summary>
    public IReadOnlyList<Sector> Sectors(VesselKind kind) {
        if (sectors.TryGetValue(kind, out var cached)) return cached;

        var list = kind == VesselKind.Airship
            ? Services.DataManager.GetExcelSheet<AirshipExplorationPoint>()
                .Where(p => !p.Name.IsEmpty && p.RankReq > 0 && !p.Passengers)
                .Select(p => new Sector((int)p.RowId, p.Name.ExtractText(), "", p.RankReq, p.CeruleumTankReq))
                .ToList()
            : Services.DataManager.GetExcelSheet<SubmarineExploration>()
                .Where(p => !p.StartingPoint && p.RankReq > 0 && !p.Destination.IsEmpty)
                .Select(p => new Sector((int)p.RowId, Capitalised(p.Destination.ExtractText()),
                    p.Map.ValueNullable?.Name.ExtractText() ?? "", p.RankReq, p.CeruleumTankReq))
                .ToList();
        list = list.OrderBy(x => x.Rank).ThenBy(x => x.Id).ToList();
        sectors[kind] = list;
        return list;
    }

    /// <summary>The highest rank a vessel can reach.</summary>
    public static int MaxRank(VesselKind kind) => kind == VesselKind.Airship
        ? (int)Services.DataManager.GetExcelSheet<AirshipExplorationLevel>().Max(r => r.RowId)
        : (int)Services.DataManager.GetExcelSheet<SubmarineRank>().Max(r => r.RowId);

    public Blueprint? Blueprint(uint id) {
        if (Services.DataManager.GetExcelSheet<CompanyCraftDraft>().GetRowOrDefault(id) is not { } draft) return null;

        var needed = new List<(uint, int)>();
        for (var i = 0; i < draft.RequiredItem.Count; i++) {
            var itemId = draft.RequiredItem[i].RowId;
            var count = draft.RequiredItemCount[i];
            if (itemId != 0 && count > 0) needed.Add((itemId, count));
        }
        return new Blueprint(id, Capitalised(draft.Name.ExtractText()), needed);
    }

    private static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static List<CompanyActionInfo> LoadActions() =>
        Services.DataManager.GetExcelSheet<CompanyAction>()
            .Where(a => !a.Name.IsEmpty && a.Icon != 0)
            .Select(a => new CompanyActionInfo(a.RowId, a.Name.ExtractText(), a.Description.ExtractText(), (uint)a.Icon, a.Cost,
                (int)a.FCRank.RowId))
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private List<ProjectRecipe> LoadRecipes() {
        var list = new List<ProjectRecipe>();

        foreach (var sequence in Services.DataManager.GetExcelSheet<CompanyCraftSequence>()) {
            if (sequence.ResultItem.RowId == 0 || Item(sequence.ResultItem.RowId) is not { } result) continue;

            var phases = new List<ProjectPhase>();
            var partNumber = 0;
            foreach (var partRef in sequence.CompanyCraftPart) {
                if (partRef.RowId == 0 || partRef.ValueNullable is not { } part) continue;
                partNumber++;
                var partName = part.CompanyCraftType.ValueNullable?.Name.ExtractText() ?? $"Part {partNumber}";

                var phaseNumber = 0;
                foreach (var processRef in part.CompanyCraftProcess) {
                    if (processRef.RowId == 0 || processRef.ValueNullable is not { } process) continue;

                    var materials = new List<PhaseMaterial>();
                    for (var i = 0; i < process.SupplyItem.Count; i++) {
                        var itemId = process.SupplyItem[i].ValueNullable?.Item.RowId ?? 0;
                        int perSet = process.SetQuantity[i], sets = process.SetsRequired[i];
                        if (itemId == 0 || perSet == 0 || sets == 0) continue;
                        materials.Add(new PhaseMaterial(itemId, perSet, sets));
                    }

                    if (materials.Count == 0) continue;
                    phaseNumber++;
                    phases.Add(new ProjectPhase(partName, partNumber, phaseNumber, materials));
                }
            }

            if (phases.Count == 0) continue;
            var category = sequence.CompanyCraftDraftCategory.ValueNullable?.Name.ExtractText() ?? "";
            // Rows that need no blueprint point at a draft row that doesn't exist.
            uint? blueprint = sequence.CompanyCraftDraft.ValueNullable is null ? null : sequence.CompanyCraftDraft.RowId;
            list.Add(new ProjectRecipe(sequence.RowId, result.Name, category, result.Icon, phases,
                sequence.ResultItem.RowId, sequence.Category, sequence.CompanyCraftType.RowId, blueprint));
        }

        return list.OrderBy(r => r.Category).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
