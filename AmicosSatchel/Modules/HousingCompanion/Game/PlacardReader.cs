using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using AmicosSatchel.Modules.HousingCompanion.Data;
using Dalamud.Hooking;
using Lumina.Excel.Sheets;

namespace AmicosSatchel.Modules.HousingCompanion.Game;

/// <summary>What a vacant plot's placard said when it was opened. Ward and plot count from 1.</summary>
public sealed record PlacardReading(
    uint WorldId,
    uint DistrictId,
    int Ward,
    int Plot,
    PlotSize? Size,
    long Price,
    bool Lottery,
    EntryFor? For,
    PlacardPhase Phase,
    int? Entrants,
    DateTime? PhaseEndsUtc,
    DateTime SeenUtc);

public enum PlacardPhase : byte {
    Unknown = 0,
    TakingEntries = 1,
    Results = 2,
    Unavailable = 3,
}

/// <summary>
/// Reads the sale details the game hands to a vacant plot's placard when you open it: who may buy it,
/// the entry count and when the phase ends. Size and price come from the game's housing sheet.
/// Read-only: it calls the game's own function first and only looks at what it was given.
/// </summary>
/// <remarks>
/// The same function PaissaHouse reads. Its signature can move after a game patch; if it isn't found,
/// <see cref="Available"/> is false and the plugin carries on without placard readings.
/// </remarks>
public sealed unsafe class PlacardReader : IDisposable {
    // A movups pair inside the function, where it copies the sale details. Where the function starts
    // comes from the game's own function table, since that distance shifts between patches.
    private const string Signature = "41 0F 10 06 0F 11 43 48 41 0F 10 4E 10 0F 11 4B 58";
    private const int MaxStartOffset = 0x400; // further back than this and it's some other function

    private const byte UnownedHouse = 1;

    private delegate void PlacardDelegate(nint agent, byte housingType, ushort territoryTypeId, byte ward, byte plot,
        short apartment, nint saleInfo, long a8);

    private readonly Hook<PlacardDelegate>? hook;
    private readonly ConcurrentQueue<PlacardReading> readings = new();

    public PlacardReader() {
        try {
            if (!Services.SigScanner.TryScanText(Signature, out var match)) {
                Error = "The placard couldn't be found in this game version.";
                Services.Log.Warning($"{Watcher.Tag} Placard signature not found; placards won't fill in entries.");
                return;
            }

            var start = FunctionStart(match);
            if (start == 0) {
                Error = "The placard changed in this game version.";
                Services.Log.Warning($"{Watcher.Tag} Placard function start doesn't look right; placards won't fill in entries.");
                return;
            }

            hook = Services.GameInterop.HookFromAddress<PlacardDelegate>(start, OnPlacard);
            hook.Enable();
            Services.Log.Information($"{Watcher.Tag} Reading placards (function starts 0x{match - start:X} before its signature).");
        } catch (Exception e) {
            Error = "The placard couldn't be read.";
            Services.Log.Error(e, $"{Watcher.Tag} Couldn't hook the placard.");
            hook?.Dispose();
            hook = null;
        }
    }

    /// <summary>The start of the function an address is in, or 0 if it doesn't look like the placard's.</summary>
    private static nint FunctionStart(nint address) {
        var entry = RtlLookupFunctionEntry((ulong)address, out var imageBase, 0);
        if (entry == null) return 0;
        var start = (nint)(imageBase + *entry); // the entry's first field is the start, relative to the image
        // The first bytes can't be checked: a hook (PaissaHouse's, or this one before a reload) replaces them.
        return start <= address && address - start <= MaxStartOffset && start % 16 == 0 ? start : 0;
    }

    [DllImport("kernel32.dll")]
    private static extern uint* RtlLookupFunctionEntry(ulong controlPc, out ulong imageBase, nint historyTable);

    /// <summary>Whether placards are being read.</summary>
    public bool Available => hook is not null;

    /// <summary>Why placards can't be read, or null.</summary>
    public string? Error { get; }

    public bool TryTake(out PlacardReading reading) => readings.TryDequeue(out reading!);

    public void Dispose() => hook?.Dispose();

    private void OnPlacard(nint agent, byte housingType, ushort territoryTypeId, byte ward, byte plot, short apartment, nint saleInfo, long a8) {
        hook!.Original(agent, housingType, territoryTypeId, ward, plot, apartment, saleInfo, a8);

        try {
            if (housingType != UnownedHouse || saleInfo == 0 || !Places.IsDistrict(territoryTypeId)) return;
            var world = Services.ObjectTable.LocalPlayer?.CurrentWorld.RowId ?? 0;
            if (world == 0) return;

            var p = (byte*)saleInfo;
            var purchase = p[0x00];          // 0 unavailable, 1 first come first served, 2 lottery
            var tenant = p[0x01];            // 1 Free Company, 2 individuals
            var phase = p[0x02];             // 1 taking entries, 2 results, 3 unavailable
            var endsAt = *(uint*)(p + 0x08); // unix seconds
            var entrants = *(uint*)(p + 0x10);

            var (size, price) = LandInfo(territoryTypeId, plot);
            readings.Enqueue(new PlacardReading(
                world, territoryTypeId, ward + 1, plot + 1, size, price,
                Lottery: purchase == 2,
                For: tenant switch { 1 => EntryFor.FreeCompany, 2 => EntryFor.Personal, _ => null },
                Phase: phase is >= 1 and <= 3 ? (PlacardPhase)phase : PlacardPhase.Unknown,
                Entrants: purchase == 2 && entrants < 100_000 ? (int)entrants : null,
                PhaseEndsUtc: endsAt > 1_500_000_000 ? DateTimeOffset.FromUnixTimeSeconds(endsAt).UtcDateTime : null,
                SeenUtc: DateTime.UtcNow));
        } catch (Exception e) {
            Services.Log.Error(e, $"{Watcher.Tag} Couldn't read the placard.");
        }
    }

    /// <summary>The plot's size and price from the HousingLandSet sheet (one row per district, 60 plots each).</summary>
    private static (PlotSize? Size, long Price) LandInfo(uint territory, int plotIndex) {
        uint row = territory switch {
            641 => 3,
            979 => 4,
            _ => territory - 339,
        };
        if (Services.DataManager.GetExcelSheet<HousingLandSet>().GetRowOrDefault(row) is not { } set) return (null, 0);
        if (plotIndex < 0 || plotIndex >= set.LandSet.Count) return (null, 0);

        var land = set.LandSet[plotIndex];
        PlotSize? size = land.PlotSize <= 2 ? (PlotSize)land.PlotSize : null;
        return (size, land.InitialPrice);
    }
}
