using System;
using System.Collections.Generic;
using System.Linq;

namespace AmicosSatchel.Modules.HousingCompanion.Data;

/// <summary>
/// Everything the Housing Companion keeps, for every character on this PC. Saved as one JSON file.
/// </summary>
public sealed class CompanionData {
    public int Version { get; set; } = 1;

    public List<Estate> Estates { get; set; } = [];
    public List<LotteryEntry> Entries { get; set; } = [];
    public List<Deadline> Deadlines { get; set; } = [];
    public List<GardenBed> Beds { get; set; } = [];
    public List<Checklist> Checklists { get; set; } = [];

    /// <summary>Growth time last used for each seed, so planting it again fills it in.</summary>
    public Dictionary<string, float> SeedGrowthDays { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Chat reminders already sent, by key, with when they were sent, so none repeats.</summary>
    public Dictionary<string, DateTime> Sent { get; set; } = [];

    /// <summary>Records that the reminder <paramref name="key"/> went out. False if it already had.</summary>
    public bool MarkSent(string key, DateTime now) => Sent.TryAdd(key, now);

    /// <summary>Fixes anything missing from an older or hand-edited file and forgets old reminders.</summary>
    public void Tidy() {
        Estates ??= [];
        Entries ??= [];
        Deadlines ??= [];
        Beds ??= [];
        Checklists ??= [];
        SeedGrowthDays = new Dictionary<string, float>(SeedGrowthDays ?? [], StringComparer.OrdinalIgnoreCase);
        Sent ??= [];

        foreach (var bed in Beds) bed.Slots ??= [];
        foreach (var list in Checklists) list.Items ??= [];

        var forgetBefore = DateTime.UtcNow.AddDays(-120);
        foreach (var key in Sent.Where(p => p.Value < forgetBefore).Select(p => p.Key).ToList()) Sent.Remove(key);
    }
}

public enum EstateKind {
    Private,
    FreeCompany,
    Shared,
    Chambers,
    Apartment,
}

/// <summary>A house, apartment or private chamber one of your characters owns.</summary>
public sealed class Estate {
    public Guid Id { get; set; } = Guid.NewGuid();
    public EstateKind Kind { get; set; }

    /// <summary>The character the estate was found on or added for.</summary>
    public string Character { get; set; } = "";

    public string World { get; set; } = "";
    public string District { get; set; } = "";

    /// <summary>Ward and plot as the game shows them (from 1); 0 when not known.</summary>
    public int Ward { get; set; }

    public int Plot { get; set; }

    /// <summary>Apartment or private chamber number; 0 for a whole house.</summary>
    public int Room { get; set; }

    /// <summary>For an apartment: whether the building is in the subdivision.</summary>
    public bool Subdivision { get; set; }

    /// <summary>Which of a character's two shared estates this is (0 or 1).</summary>
    public int SharedIndex { get; set; }

    /// <summary>Identifies the estate in the game, or empty for one added by hand.</summary>
    public string GameKey { get; set; } = "";

    /// <summary>Optional name of your own, such as "Beach house".</summary>
    public string Nickname { get; set; } = "";

    public string Notes { get; set; } = "";

    /// <summary>Last time you were inside, as seen by the plugin or set by hand.</summary>
    public DateTime? LastEnteredUtc { get; set; }

    /// <summary>Last time the game said this character owns it.</summary>
    public DateTime? ConfirmedUtc { get; set; }

    /// <summary>Warn before the automatic demolition timer runs out.</summary>
    public bool TrackDemolition { get; set; } = true;

    /// <summary>The character owns a different estate of this kind now, or you said you gave it up.</summary>
    public bool NoLongerOwned { get; set; }

    public bool FoundInGame => GameKey.Length > 0;
}

public enum PlotSize {
    Small,
    Medium,
    Large,
}

public enum EntryFor {
    Personal,
    FreeCompany,
}

public enum EntryStatus {
    /// <summary>Entered; waiting for, or not yet checked against, the results.</summary>
    Entered,
    Won,
    Purchased,
    Lost,
    RefundCollected,
    Withdrawn,
}

/// <summary>A lottery entry (bid) on one plot in one cycle.</summary>
public sealed class LotteryEntry {
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Character { get; set; } = "";

    /// <summary>The world's row in the game's World sheet; 0 when not known.</summary>
    public uint WorldId { get; set; }

    public string World { get; set; } = "";

    /// <summary>The district's territory id (Mist is 339); 0 when not known.</summary>
    public uint DistrictId { get; set; }

    public string District { get; set; } = "";
    public int Ward { get; set; } = 1;
    public int Plot { get; set; } = 1;
    public PlotSize Size { get; set; }
    public EntryFor For { get; set; }

    /// <summary>The plot's price in gil, held as a deposit while you wait.</summary>
    public long Price { get; set; }

    /// <summary>How many entries the plot has, from the placard or PaissaDB; null when not known.</summary>
    public int? Entrants { get; set; }

    /// <summary>When PaissaDB last gave the entry count; null if you typed it in.</summary>
    public DateTime? EntrantsFromPaissaUtc { get; set; }

    /// <summary>When the count was read off the placard in game; null if it wasn't.</summary>
    public DateTime? EntrantsFromPlacardUtc { get; set; }

    public DateTime EnteredUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Start of the lottery cycle the entry belongs to.</summary>
    public DateTime CycleStartUtc { get; set; }

    public EntryStatus Status { get; set; }
    public string Notes { get; set; } = "";
}

public enum Repeat {
    None,
    Daily,
    Weekly,
    EveryNDays,
    Monthly,
}

/// <summary>A housing date of your own: a move, a payment, an event at your house and so on.</summary>
public sealed class Deadline {
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTime DueUtc { get; set; } = DateTime.UtcNow.AddDays(1);
    public Repeat Repeat { get; set; }

    /// <summary>Days between repeats when <see cref="Repeat"/> is <see cref="Repeat.EveryNDays"/>.</summary>
    public int RepeatDays { get; set; } = 7;

    /// <summary>Minutes before it's due to remind in chat; 0 for no reminder.</summary>
    public int RemindMinutes { get; set; } = 60;

    public bool Done { get; set; }
}

/// <summary>A garden patch or flowerpot, with one slot per bed in it.</summary>
public sealed class GardenBed {
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";

    /// <summary>The estate it's at, if you picked one.</summary>
    public Guid? EstateId { get; set; }

    public List<GardenSlot> Slots { get; set; } = [];
}

public sealed class GardenSlot {
    public string Seed { get; set; } = "";
    public DateTime? PlantedUtc { get; set; }

    /// <summary>How long the seed takes to grow, in days.</summary>
    public float GrowthDays { get; set; }

    public DateTime? LastTendedUtc { get; set; }
    public DateTime? FertilizedUtc { get; set; }

    public bool Planted => PlantedUtc is not null;

    public DateTime? RipeUtc => PlantedUtc is { } planted && GrowthDays > 0 ? planted.AddDays(GrowthDays) : null;

    /// <summary>When the crop was last looked after: tended, or else planted.</summary>
    public DateTime? CaredForUtc => LastTendedUtc is { } tended && tended > (PlantedUtc ?? DateTime.MinValue) ? tended : PlantedUtc;

    public void Clear() {
        Seed = "";
        PlantedUtc = null;
        GrowthDays = 0;
        LastTendedUtc = null;
        FertilizedUtc = null;
    }
}

public sealed class Checklist {
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public List<ChecklistItem> Items { get; set; } = [];
}

public sealed class ChecklistItem {
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}
