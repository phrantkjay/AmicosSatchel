using System.Collections.Generic;
using AmicosSatchel.Modules.HousingCompanion.Data;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AmicosSatchel.Modules.HousingCompanion.Game;

/// <summary>An estate as the game describes it. Ward and plot count from 1, as shown in game.</summary>
public readonly record struct GameEstate(
    string GameKey, uint WorldId, uint DistrictId, int Ward, int Plot, int Room, bool Apartment, bool Subdivision);

/// <summary>An estate the current character owns, and which kind of ownership it is.</summary>
public readonly record struct OwnedEstate(EstateKind Kind, int SharedIndex, GameEstate Estate);

/// <summary>Where you're standing in a residential district. Plot is 0 when you aren't on one.</summary>
public readonly record struct HousingSpot(uint WorldId, uint DistrictId, int Ward, int Plot);

/// <summary>
/// Reads the housing details the game already has. Read-only: it never asks the server for anything
/// or sends input.
/// </summary>
public static unsafe class HousingReader {
    private static readonly (EstateType Type, EstateKind Kind, int Index)[] OwnedSlots = [
        (EstateType.PersonalEstate, EstateKind.Private, 0),
        (EstateType.FreeCompanyEstate, EstateKind.FreeCompany, 0),
        (EstateType.PersonalChambers, EstateKind.Chambers, 0),
        (EstateType.ApartmentRoom, EstateKind.Apartment, 0),
        (EstateType.SharedEstate, EstateKind.Shared, 0),
        (EstateType.SharedEstate, EstateKind.Shared, 1),
    ];

    /// <summary>Every estate the current character owns or shares, as far as the game has loaded them.</summary>
    public static List<OwnedEstate> ReadOwned() {
        var owned = new List<OwnedEstate>();
        foreach (var (type, kind, index) in OwnedSlots) {
            if (FromHouseId(HousingManager.GetOwnedHouseId(type, index)) is { } estate) owned.Add(new OwnedEstate(kind, index, estate));
        }
        return owned;
    }

    /// <summary>The house, apartment or chamber you're inside, or null when you aren't in one.</summary>
    public static GameEstate? ReadInside() {
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsInside()) return null;
        return FromHouseId(housing->GetCurrentIndoorHouseId());
    }

    /// <summary>Where you're standing, while out in a ward; null anywhere else.</summary>
    public static HousingSpot? ReadSpot() {
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsOutside()) return null;

        var territory = (uint)Services.ClientState.TerritoryType;
        var world = Services.ObjectTable.LocalPlayer?.CurrentWorld.RowId ?? 0;
        var ward = housing->GetCurrentWard();
        if (!Places.IsDistrict(territory) || world == 0 || ward < 0) return null;

        var plot = housing->GetCurrentPlot();
        return new HousingSpot(world, territory, ward + 1, plot < 0 ? 0 : plot + 1);
    }

    private static GameEstate? FromHouseId(HouseId id) {
        // Unowned slots come back as 0 or all ones; anything outside the five districts isn't a real estate.
        if (id.Id == 0 || id.Id == ulong.MaxValue) return null;

        uint district = id.TerritoryTypeId;
        uint world = id.WorldId;
        if (!Places.IsDistrict(district) || world == 0 || world >= ushort.MaxValue) return null;

        var ward = id.WardIndex + 1;
        if (ward is < 1 or > 60) return null;

        if (id.IsApartment) {
            var division = id.ApartmentDivision;
            var room = id.RoomNumber;
            return new GameEstate($"{world}-{district}-{ward}-a{division}-{room}", world, district, ward, 0, room, true, division == 1);
        }

        var plot = id.PlotIndex + 1;
        var chamber = id.RoomNumber > 0 ? id.RoomNumber : 0;
        return new GameEstate($"{world}-{district}-{ward}-p{plot}-{chamber}", world, district, ward, plot, chamber, false, false);
    }
}
