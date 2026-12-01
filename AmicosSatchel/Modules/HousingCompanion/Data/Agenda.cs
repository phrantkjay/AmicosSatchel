using System;
using System.Collections.Generic;
using System.Linq;

namespace AmicosSatchel.Modules.HousingCompanion.Data;

public enum Urgency {
    /// <summary>Nothing to do yet.</summary>
    Calm,

    /// <summary>Worth a look.</summary>
    Notice,

    /// <summary>Do it soon or lose something.</summary>
    Urgent,

    /// <summary>Finished; shown faded.</summary>
    Done,
}

/// <summary>Something coming up, for the overview's list.</summary>
public readonly record struct AgendaItem(DateTime WhenUtc, string Text, Urgency Urgency, string Tab);

/// <summary>
/// Works out what each entry, estate, bed and date means right now: what to do and by when.
/// Shared by the window, the chat reminders and the login summary.
/// </summary>
public static class Agenda {
    /// <summary>Where an entry stands and what to do about it.</summary>
    public static (string Text, Urgency Urgency) EntryState(LotteryEntry e, DateTime now, int correction) {
        var cycle = CycleOf(e, correction);
        switch (e.Status) {
            case EntryStatus.Entered when now < cycle.EntryEndUtc:
                return ($"Waiting: results {Until(cycle.EntryEndUtc, now)}", Urgency.Calm);
            case EntryStatus.Entered when now < cycle.ResultsEndUtc:
                return ("Results are out: check the placard", Urgency.Notice);
            case EntryStatus.Entered:
                return ("Results period over: did you win?", Urgency.Notice);
            case EntryStatus.Won when now < cycle.ResultsEndUtc:
                return ($"Won! Claim it {Until(cycle.ResultsEndUtc, now)}", Urgency.Urgent);
            case EntryStatus.Won:
                return ("Won, but the time to claim it has passed", Urgency.Urgent);
            case EntryStatus.Purchased:
                return ("Claimed", Urgency.Done);
            case EntryStatus.Lost:
                return ("Didn't win: collect your refund at the placard", Urgency.Notice);
            case EntryStatus.RefundCollected:
                return ("Refund collected", Urgency.Done);
            default:
                return ("Withdrawn", Urgency.Done);
        }
    }

    public static LotteryCycle CycleOf(LotteryEntry e, int correction) =>
        e.CycleStartUtc == default ? Lottery.CycleAt(e.EnteredUtc, correction) : new LotteryCycle(DateTime.SpecifyKind(e.CycleStartUtc, DateTimeKind.Utc));

    /// <summary>Whether the entry still needs something from you.</summary>
    public static bool Open(LotteryEntry e) => e.Status is EntryStatus.Entered or EntryStatus.Won or EntryStatus.Lost;

    /// <summary>When the estate is demolished if you don't visit, or null if not tracked or never visited.</summary>
    public static DateTime? DemolitionUtc(Estate e, HousingCompanionSettings s) =>
        e.TrackDemolition && !e.NoLongerOwned && e.LastEnteredUtc is { } last ? Utc(last).AddDays(s.DemolitionDays) : null;

    /// <summary>When the bed next needs tending: the earliest due crop. Null with nothing planted.</summary>
    public static DateTime? NextTendUtc(GardenBed bed, HousingCompanionSettings s) {
        DateTime? next = null;
        foreach (var slot in bed.Slots) {
            if (slot.CaredForUtc is not { } cared) continue;
            var due = Utc(cared).AddHours(s.TendHours);
            if (next is null || due < next) next = due;
        }
        return next;
    }

    /// <summary>Crops in the bed that are ready now.</summary>
    public static int Ripe(GardenBed bed, DateTime now) => bed.Slots.Count(s => s.RipeUtc is { } ripe && Utc(ripe) <= now);

    /// <summary>When the next crop in the bed will be ready, if one is still growing.</summary>
    public static DateTime? NextRipeUtc(GardenBed bed, DateTime now) {
        DateTime? next = null;
        foreach (var slot in bed.Slots) {
            if (slot.RipeUtc is not { } ripe || Utc(ripe) <= now) continue;
            if (next is null || Utc(ripe) < next) next = Utc(ripe);
        }
        return next;
    }

    /// <summary>The next time a repeating date comes round after <paramref name="after"/>.</summary>
    public static DateTime NextRepeat(Deadline d, DateTime after) {
        var due = Utc(d.DueUtc);
        if (d.Repeat == Repeat.None) return due;
        // Step from the original date so a monthly date stays on its day of the month.
        for (var i = 0; i < 10_000 && due <= after; i++) {
            due = d.Repeat switch {
                Repeat.Daily => due.AddDays(1),
                Repeat.Weekly => due.AddDays(7),
                Repeat.EveryNDays => due.AddDays(Math.Max(1, d.RepeatDays)),
                _ => due.AddMonths(1),
            };
        }
        return due;
    }

    /// <summary>Everything with a date in the next <paramref name="within"/>, and anything overdue, soonest first.</summary>
    public static List<AgendaItem> Upcoming(CompanionData data, HousingCompanionSettings s, DateTime now, TimeSpan within) {
        var items = new List<AgendaItem>();
        var until = now + within;

        foreach (var e in data.Entries.Where(Open)) {
            var cycle = CycleOf(e, s.LotteryCorrectionMinutes);
            var plot = Places.Describe(e);
            if (e.Status == EntryStatus.Entered && now < cycle.EntryEndUtc)
                items.Add(new AgendaItem(cycle.EntryEndUtc, $"Lottery results for {plot}", Urgency.Calm, "Lottery"));
            else if (e.Status == EntryStatus.Entered)
                items.Add(new AgendaItem(cycle.EntryEndUtc, $"Check whether you won {plot}", Urgency.Notice, "Lottery"));
            else if (e.Status == EntryStatus.Won && now < cycle.ResultsEndUtc)
                items.Add(new AgendaItem(cycle.ResultsEndUtc, $"Last chance to claim {plot}", Urgency.Urgent, "Lottery"));
            else if (e.Status == EntryStatus.Lost)
                items.Add(new AgendaItem(cycle.ResultsEndUtc, $"Collect your refund for {plot}", Urgency.Notice, "Lottery"));
        }

        foreach (var e in data.Estates) {
            if (DemolitionUtc(e, s) is not { } demolish) continue;
            var warnFrom = s.DemolitionWarnDays > 0 ? demolish.AddDays(s.DemolitionWarnDays - s.DemolitionDays) : demolish.AddDays(-3);
            var urgency = now >= demolish.AddDays(-3) ? Urgency.Urgent : now >= warnFrom ? Urgency.Notice : Urgency.Calm;
            items.Add(new AgendaItem(demolish, $"Visit {Places.Describe(e)} before it's demolished", urgency, "Estates"));
        }

        foreach (var bed in data.Beds) {
            var name = BedName(bed);
            if (NextTendUtc(bed, s) is { } tend)
                items.Add(new AgendaItem(tend, $"Tend {name}", tend <= now.AddMinutes(Math.Max(60, s.TendReminderMinutes)) ? Urgency.Urgent : Urgency.Calm, "Garden"));
            var ripe = Ripe(bed, now);
            if (ripe > 0) items.Add(new AgendaItem(now, $"Harvest {name} ({ripe} ready)", Urgency.Notice, "Garden"));
            else if (NextRipeUtc(bed, now) is { } next) items.Add(new AgendaItem(next, $"{name} ready to harvest", Urgency.Calm, "Garden"));
        }

        foreach (var d in data.Deadlines.Where(d => !d.Done)) {
            var due = Utc(d.DueUtc);
            var urgency = due <= now ? Urgency.Urgent : due <= now.AddMinutes(Math.Max(60, d.RemindMinutes)) ? Urgency.Notice : Urgency.Calm;
            items.Add(new AgendaItem(due, d.Title.Length > 0 ? d.Title : "(untitled date)", urgency, "Dates"));
        }

        return items
            .Where(i => i.WhenUtc <= until || i.Urgency >= Urgency.Notice)
            .OrderByDescending(i => i.WhenUtc <= now && i.Urgency == Urgency.Urgent)
            .ThenBy(i => i.WhenUtc)
            .ToList();
    }

    public static string BedName(GardenBed bed) => bed.Name.Length > 0 ? bed.Name : "garden bed";

    /// <summary>"in 3h 12m", "in 2d 4h", or "now".</summary>
    public static string Until(DateTime whenUtc, DateTime nowUtc) {
        var left = Utc(whenUtc) - nowUtc;
        return left <= TimeSpan.Zero ? "now" : "in " + Span(left);
    }

    /// <summary>"3h 12m ago" and so on.</summary>
    public static string Ago(DateTime whenUtc, DateTime nowUtc) {
        var gone = nowUtc - Utc(whenUtc);
        return gone <= TimeSpan.FromMinutes(1) ? "just now" : Span(gone) + " ago";
    }

    /// <summary>A short length of time: "45m", "3h 12m", "2d 4h".</summary>
    public static string Span(TimeSpan span) {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        if (span.TotalDays >= 1) return $"{(int)span.TotalDays}d {span.Hours}h";
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}h {span.Minutes}m";
        return $"{Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))}m";
    }

    /// <summary>A time in the player's own time zone, such as "Thu 20 Nov, 20:00".</summary>
    public static string Local(DateTime utc, bool withDate = true) {
        var local = Utc(utc).ToLocalTime();
        return withDate ? local.ToString("ddd d MMM, HH:mm") : local.ToString("HH:mm");
    }

    /// <summary>Marks a time read back from the saved file as UTC.</summary>
    public static DateTime Utc(DateTime time) => time.Kind == DateTimeKind.Utc ? time : DateTime.SpecifyKind(time, DateTimeKind.Utc);
}
