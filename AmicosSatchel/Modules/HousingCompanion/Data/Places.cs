using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;

namespace AmicosSatchel.Modules.HousingCompanion.Data;

/// <summary>Names of housing districts and worlds, and short descriptions of plots.</summary>
public static class Places {
    /// <summary>The five residential districts, by territory id, with English names to fall back on.</summary>
    private static readonly (uint Id, string Fallback)[] DistrictIds = [
        (339, "Mist"),
        (340, "The Lavender Beds"),
        (341, "The Goblet"),
        (641, "Shirogane"),
        (979, "Empyreum"),
    ];

    private static IReadOnlyList<(uint Id, string Name)>? districts;
    private static IReadOnlyList<(uint Id, string Name, string DataCenter)>? worlds;

    /// <summary>The residential districts, named in the game's language.</summary>
    public static IReadOnlyList<(uint Id, string Name)> Districts => districts ??= DistrictIds
        .Select(d => (d.Id, TerritoryName(d.Id) ?? d.Fallback))
        .ToList();

    /// <summary>Worlds you can play on, sorted by data center and name.</summary>
    public static IReadOnlyList<(uint Id, string Name, string DataCenter)> Worlds => worlds ??= LoadWorlds();

    public static string DistrictName(uint territoryId) =>
        Districts.FirstOrDefault(d => d.Id == territoryId).Name ?? TerritoryName(territoryId) ?? $"District {territoryId}";

    public static uint DistrictIdFor(string name) =>
        Districts.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)).Id;

    public static bool IsDistrict(uint territoryId) => DistrictIds.Any(d => d.Id == territoryId);

    public static string WorldName(uint worldId) =>
        Services.DataManager.GetExcelSheet<World>().GetRowOrDefault(worldId)?.Name.ExtractText() is { Length: > 0 } name ? name : "";

    public static string SizeName(PlotSize size) => size switch {
        PlotSize.Small => "Small",
        PlotSize.Medium => "Medium",
        _ => "Large",
    };

    public static string KindName(EstateKind kind) => kind switch {
        EstateKind.Private => "Private estate",
        EstateKind.FreeCompany => "Free Company estate",
        EstateKind.Shared => "Shared estate",
        EstateKind.Chambers => "Private chambers",
        _ => "Apartment",
    };

    /// <summary>"Mist W5 P12" with the world added when given.</summary>
    public static string Plot(string district, int ward, int plot, string world = "") {
        var text = $"{(district.Length > 0 ? district : "?")} W{ward} P{plot}";
        return world.Length > 0 ? $"{text} ({world})" : text;
    }

    public static string Describe(LotteryEntry e) => Plot(e.District, e.Ward, e.Plot, e.World);

    /// <summary>The nickname if there is one, else where the estate is.</summary>
    public static string Describe(Estate e) {
        if (e.Nickname.Length > 0) return e.Nickname;
        return Where(e);
    }

    /// <summary>Where the estate is, such as "Mist W5 P12, room 3 (Gilgamesh)".</summary>
    public static string Where(Estate e) {
        var district = e.District.Length > 0 ? e.District : "?";
        var place = e.Kind == EstateKind.Apartment
            ? $"{district} W{e.Ward} apartments{(e.Subdivision ? " (subdivision)" : "")}, room {e.Room}"
            : e.Kind == EstateKind.Chambers
                ? $"{district} W{e.Ward} P{e.Plot}, chamber {e.Room}"
                : $"{district} W{e.Ward} P{e.Plot}";
        return e.World.Length > 0 ? $"{place} ({e.World})" : place;
    }

    private static string? TerritoryName(uint id) =>
        Services.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(id)?.PlaceName.ValueNullable?.Name.ExtractText() is { Length: > 0 } name
            ? name
            : null;

    private static List<(uint, string, string)> LoadWorlds() =>
        Services.DataManager.GetExcelSheet<World>()
            .Where(w => w.IsPublic && w.DataCenter.RowId > 0)
            .Select(w => (w.RowId, w.Name.ExtractText(), w.DataCenter.ValueNullable?.Name.ExtractText() ?? ""))
            .Where(w => w.Item2.Length > 0)
            .OrderBy(w => w.Item3).ThenBy(w => w.Item2)
            .ToList();
}
