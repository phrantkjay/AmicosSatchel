using System;
using System.Collections.Generic;
using System.Linq;

namespace AmicosSatchel.Modules.FcCommandCenter.Data;

// Snapshots are copies of what the game showed, read when someone opened the chest, the
// workshop console or the member list. They are replaced as a whole, newest capture wins.

public sealed class ChestItem {
    public uint ItemId { get; set; }
    public bool HighQuality { get; set; }
    public int Quantity { get; set; }
}

public sealed class ChestPage {
    public DateTime CapturedUtc { get; set; }
    public List<ChestItem> Items { get; set; } = [];
}

public sealed class ChestSnapshot {
    /// <summary>Item pages by number (1 to 5). Each page is captured on its own, when it was viewed.</summary>
    public Dictionary<int, ChestPage> Pages { get; set; } = [];

    public long Gil { get; set; }
    public DateTime? GilCapturedUtc { get; set; }

    /// <summary>Gil each time it changed, oldest first.</summary>
    public List<GilReading> GilHistory { get; set; } = [];

    public List<ChestItem> Crystals { get; set; } = [];
    public DateTime? CrystalsCapturedUtc { get; set; }

    public string CapturedBy { get; set; } = "";
}

public sealed class GilReading {
    public DateTime Utc { get; set; }
    public long Gil { get; set; }
}

public enum VesselKind {
    Submersible,
    Airship,
}

public sealed class Vessel {
    public VesselKind Kind { get; set; }

    /// <summary>Slot in the workshop, from 0.</summary>
    public int Slot { get; set; }

    public string Name { get; set; } = "";
    public int Rank { get; set; }

    /// <summary>When the current voyage ends; null when the vessel is docked.</summary>
    public DateTime? ReturnUtc { get; set; }

    /// <summary>
    /// Parts fitted, as rows in the SubmarinePart or AirshipExplorationPart sheet:
    /// hull, stern (rigging), bow (forecastle), bridge (aftcastle). Empty in boards saved before parts were read.
    /// </summary>
    public List<int> PartIds { get; set; } = [];

    /// <summary>When it was registered; null when unknown.</summary>
    public DateTime? RegisteredUtc { get; set; }
}

public sealed class VoyageSnapshot {
    public DateTime CapturedUtc { get; set; }
    public string CapturedBy { get; set; } = "";
    public List<Vessel> Vessels { get; set; } = [];
}

public sealed class Member {
    public string Name { get; set; } = "";
    public string World { get; set; } = "";

    /// <summary>Job abbreviation, such as "WHM".</summary>
    public string Job { get; set; } = "";

    public DateTime LastSeenUtc { get; set; }

    /// <summary>First time this member showed up in the list.</summary>
    public DateTime FirstSeenUtc { get; set; }

    /// <summary>Last time the member list showed them online; null if never seen online.</summary>
    public DateTime? LastOnlineUtc { get; set; }

    /// <summary>Their FC rank's name, such as "Recruit"; empty when it couldn't be read.</summary>
    public string Rank { get; set; } = "";

    /// <summary>When the command center first saw them at this rank.</summary>
    public DateTime? RankSinceUtc { get; set; }
}

public sealed class RosterSnapshot {
    public DateTime CapturedUtc { get; set; }
    public List<Member> Members { get; set; } = [];

    /// <summary>The FC's rank names, highest first, as last read from the game.</summary>
    public List<string> RankNames { get; set; } = [];
}

/// <summary>
/// What the workshop guide knows about the FC's progress, from what the game showed.
/// Every field only moves forward, so merging two copies keeps the furthest along.
/// </summary>
public sealed class WorkshopStatus {
    /// <summary>The FC's rank (1 to 30); 0 when not read yet.</summary>
    public int FcRank { get; set; }

    /// <summary>When the game first showed that the FC owns an estate.</summary>
    public DateTime? EstateSeenUtc { get; set; }

    /// <summary>When someone using the command center was first inside the FC's workshop.</summary>
    public DateTime? WorkshopSeenUtc { get; set; }

    /// <summary>Submersible sectors the FC has found, as rows in the SubmarineExploration sheet.</summary>
    public List<int> UnlockedSectors { get; set; } = [];

    /// <summary>Submersible sectors the FC has surveyed at least once.</summary>
    public List<int> ExploredSectors { get; set; } = [];

    public DateTime? SectorsReadUtc { get; set; }

    /// <summary>Copies anything further along from <paramref name="other"/>. True if anything changed.</summary>
    public bool Absorb(WorkshopStatus other) {
        var changed = false;
        if (other.FcRank > FcRank) {
            FcRank = other.FcRank;
            changed = true;
        }
        changed |= Earliest(EstateSeenUtc, other.EstateSeenUtc, v => EstateSeenUtc = v);
        changed |= Earliest(WorkshopSeenUtc, other.WorkshopSeenUtc, v => WorkshopSeenUtc = v);

        if (other.SectorsReadUtc > (SectorsReadUtc ?? DateTime.MinValue)) {
            UnlockedSectors = [.. UnlockedSectors.Union(other.UnlockedSectors).Order()];
            ExploredSectors = [.. ExploredSectors.Union(other.ExploredSectors).Order()];
            SectorsReadUtc = other.SectorsReadUtc;
            changed = true;
        }
        return changed;
    }

    private static bool Earliest(DateTime? mine, DateTime? theirs, Action<DateTime?> set) {
        if (theirs is null || (mine is not null && mine <= theirs)) return false;
        set(theirs);
        return true;
    }
}
