using System;
using System.Collections.Generic;
using System.Linq;
using AmicosSatchel.Modules.HousingCompanion.Data;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace AmicosSatchel.Modules.HousingCompanion.Game;

/// <summary>
/// Checks the game about once a second: which estates you own, whether you're inside one, and
/// whether anything is due. Sends the reminders in chat and applies PaissaDB's answers.
/// </summary>
public sealed class Watcher : IDisposable {
    public const string Tag = "[Housing Companion]";

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OwnedInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromMinutes(15);

    /// <summary>Visits are written down at most this often while you stay inside.</summary>
    private static readonly TimeSpan VisitResolution = TimeSpan.FromMinutes(10);

    private readonly CompanionStore store;
    private readonly PaissaClient paissa;
    private readonly HousingCompanionSettings settings;
    private readonly PlacardReader placards = new();
    private DateTime nextCheck;
    private DateTime nextOwnedCheck;
    private DateTime nextAutoRefresh;
    private string? insideKey;
    private DateTime? sessionStart;
    private bool greeted;

    public Watcher(CompanionStore store, PaissaClient paissa, HousingCompanionSettings settings) {
        this.store = store;
        this.paissa = paissa;
        this.settings = settings;
        Services.Framework.Update += OnUpdate;
        Services.ClientState.Logout += OnLogout;
    }

    /// <summary>The character you're playing as "Name@World", or empty when not logged in.</summary>
    public static string Me {
        get {
            var player = Services.ObjectTable.LocalPlayer;
            if (player is null) return "";
            var world = player.HomeWorld.ValueNullable?.Name.ExtractText() ?? "";
            return world.Length > 0 ? $"{player.Name.TextValue}@{world}" : player.Name.TextValue;
        }
    }

    /// <summary>The estate you're standing in, if it's one of yours.</summary>
    public Estate? Inside { get; private set; }

    /// <summary>When PaissaDB says the current entry period ends, from its freshest plots; null if not known.</summary>
    public DateTime? PaissaEntryEndUtc { get; private set; }

    /// <summary>Reads vacant plots' placards when you open them.</summary>
    public PlacardReader Placards => placards;

    /// <summary>The last vacant plot placard you opened, or null.</summary>
    public PlacardReading? LastPlacard { get; private set; }

    /// <summary>When the last placard you opened said the entry period ends; null if not seen.</summary>
    public DateTime? PlacardEntryEndUtc { get; private set; }

    /// <summary>Raised on the game's thread each time a vacant plot's placard is opened.</summary>
    public event Action<PlacardReading>? PlacardRead;

    public void Dispose() {
        Services.ClientState.Logout -= OnLogout;
        Services.Framework.Update -= OnUpdate;
        placards.Dispose();
        store.SaveNow();
    }

    public void PlayAlertSound() {
        if (settings.AlertSound is >= 1 and <= 16) UIGlobals.PlayChatSoundEffect((uint)settings.AlertSound);
    }

    /// <summary>Asks PaissaDB about every world you have entries waiting on. Returns how many were asked.</summary>
    public int RefreshFromPaissa(bool onlyEntryPeriod = false) {
        var now = DateTime.UtcNow;
        var worlds = store.Data.Entries
            .Where(e => e.Status == EntryStatus.Entered && e.WorldId != 0)
            .Where(e => !onlyEntryPeriod || now < Agenda.CycleOf(e, settings.LotteryCorrectionMinutes).EntryEndUtc)
            .Select(e => e.WorldId)
            .Distinct()
            .ToList();
        return worlds.Count(paissa.Request);
    }

    /// <summary>Copies size, price and entry count from PaissaDB onto entries for the same plot.</summary>
    public void Apply(PaissaWorld world) {
        var now = DateTime.UtcNow;
        var changed = false;

        foreach (var e in store.Data.Entries.Where(e => e.WorldId == world.WorldId && e.Status == EntryStatus.Entered)) {
            var plot = world.Plots.FirstOrDefault(p => p.DistrictId == e.DistrictId && p.Ward == e.Ward && p.Plot == e.Plot);
            if (plot is null) continue;

            if (e.Price == 0 && plot.Price > 0) {
                e.Price = plot.Price;
                e.Size = plot.Size;
                changed = true;
            }

            // Only trust a count from this entry's own cycle: PaissaDB keeps old readings of quiet plots.
            var cycle = Agenda.CycleOf(e, settings.LotteryCorrectionMinutes);
            // A count you read off the placard yourself wins over an older one from PaissaDB.
            var placardNewer = e.EntrantsFromPlacardUtc is { } seen && seen >= plot.UpdatedUtc;
            if (!placardNewer && plot.Entries is { } entries && plot.PhaseUntilUtc is { } until && until > cycle.StartUtc && until <= cycle.ResultsEndUtc.AddHours(1)) {
                if (e.Entrants != entries || e.EntrantsFromPaissaUtc is null) changed = true;
                e.Entrants = entries;
                e.EntrantsFromPaissaUtc = plot.UpdatedUtc;
                e.EntrantsFromPlacardUtc = null;
            }
        }

        // The most common end time among plots taking entries is when the entry period ends.
        var ends = world.Plots
            .Where(p => p.Phase == PaissaClient.EntryPhase && p.PhaseUntilUtc > now)
            .GroupBy(p => p.PhaseUntilUtc!.Value)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();
        if (ends is not null) PaissaEntryEndUtc = ends.Key;

        if (changed) store.MarkChanged();
    }

    /// <summary>
    /// Keeps the placard you just opened, and brings entries you already have for that plot up to date.
    /// </summary>
    private void ApplyPlacard(PlacardReading r) {
        LastPlacard = r;
        if (r.Lottery && r.Phase == PlacardPhase.TakingEntries && r.PhaseEndsUtc is { } ends) PlacardEntryEndUtc = ends;

        var changed = false;
        foreach (var e in store.Data.Entries.Where(e => e.Status == EntryStatus.Entered && e.WorldId == r.WorldId &&
                                                        e.DistrictId == r.DistrictId && e.Ward == r.Ward && e.Plot == r.Plot)) {
            var cycle = Agenda.CycleOf(e, settings.LotteryCorrectionMinutes);
            if (r.SeenUtc < cycle.StartUtc || r.SeenUtc > cycle.ResultsEndUtc) continue;
            Fill(e, r, keepCycle: true);
            changed = true;
        }
        if (changed) store.MarkChanged();

        PlacardRead?.Invoke(r);
    }

    /// <summary>Copies what a placard said onto an entry.</summary>
    public void Fill(LotteryEntry e, PlacardReading r, bool keepCycle = false) {
        e.WorldId = r.WorldId;
        e.World = Places.WorldName(r.WorldId);
        e.DistrictId = r.DistrictId;
        e.District = Places.DistrictName(r.DistrictId);
        e.Ward = r.Ward;
        e.Plot = r.Plot;
        if (r.Size is { } size) e.Size = size;
        if (r.Price > 0) e.Price = r.Price;
        if (r.For is { } who) e.For = who;
        if (r.Entrants is { } entrants) {
            e.Entrants = entrants;
            e.EntrantsFromPlacardUtc = r.SeenUtc;
            e.EntrantsFromPaissaUtc = null;
        }

        // The placard knows when this entry period ends, so the entry joins the right cycle.
        if (!keepCycle && r.Lottery && r.Phase == PlacardPhase.TakingEntries && r.PhaseEndsUtc is { } ends) {
            e.CycleStartUtc = Lottery.CycleAt(ends.AddHours(-1), settings.LotteryCorrectionMinutes).StartUtc;
        }
    }

    private void OnLogout(int type, int code) {
        greeted = false;
        sessionStart = null;
        nextOwnedCheck = default;
        insideKey = null;
        Inside = null;
        store.SaveNow();
    }

    private void OnUpdate(IFramework framework) {
        store.Tick();
        while (paissa.TryTake(out var world)) Apply(world);
        while (placards.TryTake(out var reading)) ApplyPlacard(reading);

        var now = DateTime.UtcNow;
        if (now < nextCheck) return;
        nextCheck = now + Interval;

        if (!Services.ClientState.IsLoggedIn || Services.ObjectTable.LocalPlayer is null) return;

        try {
            Check(now);
        } catch (Exception e) {
            // Keep going: one bad read shouldn't stop the rest of the module.
            Services.Log.Warning(e, $"{Tag} Couldn't read housing details this time.");
            nextCheck = now + TimeSpan.FromSeconds(10);
        }
    }

    private void Check(DateTime now) {
        var data = store.Data;
        var me = Me;

        if (now >= nextOwnedCheck) {
            nextOwnedCheck = now + OwnedInterval;
            UpdateOwned(data, me, now);
        }

        TrackVisit(data, me, now);

        if (settings.PaissaAutoRefresh && now >= nextAutoRefresh) {
            nextAutoRefresh = now + AutoRefreshInterval;
            RefreshFromPaissa(onlyEntryPeriod: true);
        }

        // Give the estates a moment to load after logging in, so the summary is right.
        sessionStart ??= now;
        if (!greeted && now - sessionStart >= TimeSpan.FromSeconds(6)) Greet(data, now);

        RemindLottery(data, now);
        RemindEstates(data, now);
        RemindGarden(data, now);
        RemindDates(data, now);
    }

    private void UpdateOwned(CompanionData data, string me, DateTime now) {
        if (me.Length == 0) return;
        var changed = false;

        foreach (var (kind, index, found) in HousingReader.ReadOwned()) {
            var estate = data.Estates.FirstOrDefault(e => e.GameKey == found.GameKey);
            if (estate is null) {
                estate = new Estate {
                    Kind = kind,
                    Character = me,
                    GameKey = found.GameKey,
                    // A shared estate is someone else's to keep up; the rest are timed from the owner's visits.
                    TrackDemolition = kind is EstateKind.Private or EstateKind.FreeCompany,
                };
                data.Estates.Add(estate);
                Services.ChatGui.Print($"{Tag} Found your {Places.KindName(kind).ToLowerInvariant()}: {Where(found)}. " +
                                       $"Type {HousingCompanionModule.Command} estates to see it.");
            }

            changed |= Fill(estate, kind, index, found);
            if (estate.NoLongerOwned) {
                estate.NoLongerOwned = false;
                changed = true;
            }
            if (estate.ConfirmedUtc is not { } confirmed || now - confirmed > TimeSpan.FromHours(1)) {
                estate.ConfirmedUtc = now;
                changed = true;
            }

            // The game lists one estate per kind: any other this character had of this kind is gone.
            foreach (var old in data.Estates.Where(e => e != estate && e.FoundInGame && !e.NoLongerOwned && e.Character == me &&
                                                        e.Kind == kind && e.SharedIndex == index)) {
                old.NoLongerOwned = true;
                changed = true;
            }
        }

        if (changed) store.MarkChanged();
    }

    private static bool Fill(Estate estate, EstateKind kind, int index, GameEstate found) {
        var world = Places.WorldName(found.WorldId);
        var district = Places.DistrictName(found.DistrictId);
        var changed = estate.Kind != kind || estate.SharedIndex != index || estate.World != world || estate.District != district ||
                      estate.Ward != found.Ward || estate.Plot != found.Plot || estate.Room != found.Room || estate.Subdivision != found.Subdivision;
        if (!changed) return false;

        estate.Kind = kind;
        estate.SharedIndex = index;
        estate.World = world;
        estate.District = district;
        estate.Ward = found.Ward;
        estate.Plot = found.Plot;
        estate.Room = found.Room;
        estate.Subdivision = found.Subdivision;
        return true;
    }

    private void TrackVisit(CompanionData data, string me, DateTime now) {
        if (HousingReader.ReadInside() is not { } inside) {
            insideKey = null;
            Inside = null;
            return;
        }

        var arrived = insideKey != inside.GameKey;
        insideKey = inside.GameKey;

        // Only the owner's own visits keep a private estate, apartment or chamber standing.
        Inside = data.Estates.FirstOrDefault(e => e.GameKey == inside.GameKey && !e.NoLongerOwned &&
                                                  (e.Kind is EstateKind.FreeCompany or EstateKind.Shared || e.Character.Length == 0 || e.Character == me));
        if (Inside is not { } estate) return;

        var last = estate.LastEnteredUtc is { } l ? Agenda.Utc(l) : (DateTime?)null;
        if (last is { } seen && now - seen < VisitResolution) return;

        if (arrived && last is { } previous && estate.TrackDemolition && settings.DemolitionWarnDays > 0 &&
            now - previous >= TimeSpan.FromDays(settings.DemolitionWarnDays)) {
            Services.ChatGui.Print($"{Tag} Visit noted for {Places.Describe(estate)}, {(int)(now - previous).TotalDays} days after the last one.");
        }

        estate.LastEnteredUtc = now;
        store.MarkChanged();
    }

    /// <summary>Once per login, sums up what needs doing.</summary>
    private void Greet(CompanionData data, DateTime now) {
        greeted = true;
        if (!settings.LoginSummary) return;

        var correction = settings.LotteryCorrectionMinutes;
        var toClaim = data.Entries.Count(e => e.Status == EntryStatus.Won && now < Agenda.CycleOf(e, correction).ResultsEndUtc);
        var toCheck = data.Entries.Count(e => e.Status == EntryStatus.Entered && now >= Agenda.CycleOf(e, correction).EntryEndUtc);
        var refunds = data.Entries.Count(e => e.Status == EntryStatus.Lost);
        var visit = data.Estates.Count(e => Agenda.DemolitionUtc(e, settings) is { } d && settings.DemolitionWarnDays > 0 &&
                                            now >= d.AddDays(settings.DemolitionWarnDays - settings.DemolitionDays));
        var tend = data.Beds.Count(b => Agenda.NextTendUtc(b, settings) is { } due && due <= now.AddHours(2));
        var ripe = data.Beds.Sum(b => Agenda.Ripe(b, now));
        var overdue = data.Deadlines.Count(d => !d.Done && Agenda.Utc(d.DueUtc) <= now);

        var parts = new List<string>();
        if (toClaim > 0) parts.Add(toClaim == 1 ? "a plot you won to claim" : $"{toClaim} plots you won to claim");
        if (toCheck > 0) parts.Add(toCheck == 1 ? "lottery results to check" : $"results to check for {toCheck} entries");
        if (refunds > 0) parts.Add(refunds == 1 ? "a refund to collect" : $"{refunds} refunds to collect");
        if (visit > 0) parts.Add(visit == 1 ? "an estate to visit soon" : $"{visit} estates to visit soon");
        if (tend > 0) parts.Add(tend == 1 ? "a garden bed to tend" : $"{tend} garden beds to tend");
        if (ripe > 0) parts.Add(ripe == 1 ? "a crop to harvest" : $"{ripe} crops to harvest");
        if (overdue > 0) parts.Add(overdue == 1 ? "an overdue date" : $"{overdue} overdue dates");
        if (parts.Count == 0) return;

        Services.ChatGui.Print($"{Tag} You have {Join(parts)}. Type {HousingCompanionModule.Command} to see them.");
    }

    private void RemindLottery(CompanionData data, DateTime now) {
        var correction = settings.LotteryCorrectionMinutes;
        var cycle = Lottery.CycleAt(now, correction);

        if (settings.LotteryHunting && cycle.PhaseAt(now) == LotteryPhase.Entry) {
            var start = cycle.StartUtc.Ticks;
            // Only announce a start that happened recently, not one from days ago when you first log in.
            if (now - cycle.StartUtc < TimeSpan.FromHours(12) && data.MarkSent($"lottery-open@{start}", now)) {
                Say($"A new lottery entry period has started. Entries close {Agenda.Local(cycle.EntryEndUtc)} ({Agenda.Until(cycle.EntryEndUtc, now)}).");
            }

            var entered = data.Entries.Any(e => Agenda.CycleOf(e, correction).StartUtc == cycle.StartUtc && e.Status != EntryStatus.Withdrawn);
            if (!entered && cycle.EntryEndUtc - now <= TimeSpan.FromHours(settings.EntryReminderHours) && data.MarkSent($"lottery-closing@{start}", now)) {
                Say($"Lottery entries close {Agenda.Until(cycle.EntryEndUtc, now)} ({Agenda.Local(cycle.EntryEndUtc)}), and you haven't noted an entry this time.");
            }
        }

        foreach (var e in data.Entries) {
            var entryCycle = Agenda.CycleOf(e, correction);
            var plot = Places.Describe(e);
            var who = e.Character.Length > 0 && e.Character != Me ? $" (entered on {e.Character})" : "";

            if (settings.ResultsAlerts && e.Status == EntryStatus.Entered && now >= entryCycle.EntryEndUtc && now < entryCycle.ResultsEndUtc &&
                data.MarkSent($"results:{e.Id}", now)) {
                Say($"The lottery results are out for {plot}{who}. Check its placard to see if you won.");
            }

            if (e.Status == EntryStatus.Won && now < entryCycle.ResultsEndUtc &&
                entryCycle.ResultsEndUtc - now <= TimeSpan.FromHours(settings.ClaimReminderHours) && data.MarkSent($"claim:{e.Id}", now)) {
                Say($"Don't forget to claim {plot}{who} at its placard by {Agenda.Local(entryCycle.ResultsEndUtc)} " +
                    $"({Agenda.Until(entryCycle.ResultsEndUtc, now)}), or you lose the plot and half the deposit.");
            }
        }
    }

    private void RemindEstates(CompanionData data, DateTime now) {
        if (settings.DemolitionWarnDays <= 0) return;

        foreach (var e in data.Estates) {
            if (Agenda.DemolitionUtc(e, settings) is not { } demolish || e.LastEnteredUtc is not { } last) continue;
            var days = (int)(now - Agenda.Utc(last)).TotalDays;
            var left = demolish - now;
            var lastKey = Agenda.Utc(last).Ticks;

            if (left <= TimeSpan.FromDays(3) && data.MarkSent($"demolish-soon:{e.Id}@{lastKey}", now)) {
                data.MarkSent($"demolish:{e.Id}@{lastKey}", now);
                Say($"{Places.Describe(e)} hasn't had a visit from you for {days} days. Go inside {(left > TimeSpan.Zero ? Agenda.Until(demolish, now) : "as soon as you can")} " +
                    $"to stop the automatic demolition timer (check Ctrl+U Timers in game).");
            } else if (days >= settings.DemolitionWarnDays && data.MarkSent($"demolish:{e.Id}@{lastKey}", now)) {
                Say($"You last went inside {Places.Describe(e)} {days} days ago. Estates are demolished after {settings.DemolitionDays} days without a visit.");
            }
        }
    }

    private void RemindGarden(CompanionData data, DateTime now) {
        foreach (var bed in data.Beds) {
            var name = Agenda.BedName(bed);

            if (settings.TendReminderMinutes > 0 && Agenda.NextTendUtc(bed, settings) is { } due &&
                due - now <= TimeSpan.FromMinutes(settings.TendReminderMinutes) && data.MarkSent($"tend:{bed.Id}@{due.Ticks}", now)) {
                Say(due > now
                    ? $"{name} needs tending {Agenda.Until(due, now)} ({Agenda.Local(due, withDate: false)})."
                    : $"{name} is overdue for tending: it was due {Agenda.Ago(due, now)}.");
            }

            if (!settings.HarvestAlerts) continue;
            var ripe = new List<string>();
            for (var i = 0; i < bed.Slots.Count; i++) {
                var slot = bed.Slots[i];
                if (slot.RipeUtc is not { } ready || Agenda.Utc(ready) > now || slot.PlantedUtc is not { } planted) continue;
                if (data.MarkSent($"ripe:{bed.Id}:{i}@{Agenda.Utc(planted).Ticks}", now)) ripe.Add(slot.Seed.Length > 0 ? slot.Seed : $"bed {i + 1}");
            }
            if (ripe.Count > 0) Say($"Ready to harvest in {name}: {Join(ripe)}.");
        }
    }

    private void RemindDates(CompanionData data, DateTime now) {
        foreach (var d in data.Deadlines.Where(d => !d.Done && d.RemindMinutes > 0)) {
            var due = Agenda.Utc(d.DueUtc);
            if (due - now > TimeSpan.FromMinutes(d.RemindMinutes) || now - due > TimeSpan.FromDays(1)) continue;
            if (!data.MarkSent($"date:{d.Id}@{due.Ticks}", now)) continue;
            var title = d.Title.Length > 0 ? d.Title : "A housing date";
            Say(due > now ? $"{title} is {Agenda.Until(due, now)} ({Agenda.Local(due)})." : $"{title} is due now.");
        }
    }

    private void Say(string text) {
        Services.ChatGui.Print($"{Tag} {text}");
        PlayAlertSound();
        store.MarkChanged();
    }

    private static string Where(GameEstate e) =>
        e.Apartment
            ? $"{Places.DistrictName(e.DistrictId)} W{e.Ward} apartments, room {e.Room} ({Places.WorldName(e.WorldId)})"
            : $"{Places.DistrictName(e.DistrictId)} W{e.Ward} P{e.Plot}{(e.Room > 0 ? $", chamber {e.Room}" : "")} ({Places.WorldName(e.WorldId)})";

    private static string Join(List<string> parts) =>
        parts.Count == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " and " + parts[^1];
}
