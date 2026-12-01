using System;

namespace AmicosSatchel.Modules.HousingCompanion.Data;

public enum LotteryPhase {
    /// <summary>Entries are open.</summary>
    Entry,

    /// <summary>Winners are drawn; winners claim their plot and everyone else collects a refund.</summary>
    Results,
}

/// <summary>One lottery cycle: five days of entries, then four days of results.</summary>
public readonly record struct LotteryCycle(DateTime StartUtc) {
    public DateTime EntryEndUtc => StartUtc + Lottery.EntryLength;
    public DateTime ResultsEndUtc => StartUtc + Lottery.CycleLength;

    public LotteryPhase PhaseAt(DateTime utc) => utc < EntryEndUtc ? LotteryPhase.Entry : LotteryPhase.Results;

    /// <summary>When the phase running at <paramref name="utc"/> ends.</summary>
    public DateTime PhaseEndAt(DateTime utc) => PhaseAt(utc) == LotteryPhase.Entry ? EntryEndUtc : ResultsEndUtc;

    public LotteryCycle Next => new(ResultsEndUtc);
}

/// <summary>
/// Works out the housing lottery's phases. Every world runs the same nine-day cycle, changing at the
/// daily reset (15:00 UTC): five days of entries, then four of results. It has kept to this since the
/// lottery began, so one known start date gives every other one. If maintenance ever shifts it, a
/// correction (in minutes) moves the whole schedule.
/// </summary>
public static class Lottery {
    public static readonly TimeSpan CycleLength = TimeSpan.FromDays(9);
    public static readonly TimeSpan EntryLength = TimeSpan.FromDays(5);

    /// <summary>
    /// The start of a known entry period. The entry period that followed ended on 3 December 2026 at
    /// 15:00 UTC, which matches PaissaDB.
    /// </summary>
    public static readonly DateTime KnownStartUtc = new(2026, 8, 21, 15, 0, 0, DateTimeKind.Utc);

    /// <summary>The cycle running at <paramref name="utc"/>.</summary>
    public static LotteryCycle CycleAt(DateTime utc, int correctionMinutes) {
        var anchor = KnownStartUtc.AddMinutes(correctionMinutes);
        var cycles = Math.Floor((utc - anchor).Ticks / (double)CycleLength.Ticks);
        return new LotteryCycle(anchor + TimeSpan.FromTicks((long)cycles * CycleLength.Ticks));
    }

    public static string PhaseName(LotteryPhase phase) => phase == LotteryPhase.Entry ? "Entry period" : "Results period";

    /// <summary>
    /// The correction that makes the phase running at <paramref name="nowUtc"/> end at
    /// <paramref name="phaseEndUtc"/>, kept within half a cycle either way.
    /// </summary>
    public static int CorrectionFor(DateTime nowUtc, DateTime phaseEndUtc, int currentCorrection) {
        var current = CycleAt(nowUtc, currentCorrection);
        var shift = (phaseEndUtc - current.PhaseEndAt(nowUtc)).TotalMinutes + currentCorrection;
        var cycle = CycleLength.TotalMinutes;
        shift %= cycle;
        if (shift > cycle / 2) shift -= cycle;
        if (shift < -cycle / 2) shift += cycle;
        return (int)Math.Round(shift);
    }
}
