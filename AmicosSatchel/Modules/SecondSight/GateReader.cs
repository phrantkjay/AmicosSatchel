using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using XIVMap.Shared;

namespace AmicosSatchel.Modules.SecondSight;

/// <summary>
/// The Gold Saucer's current GATE, from the game's GATE director (what its own map marker and
/// timer use). Read-only; game thread. Null when no GATE is on.
/// </summary>
internal static unsafe class GateReader {
    private const int MaxNameLength = 256;
    private static bool errorLogged;
    private static long loggedStart = -1;

    public static GateInfo? Read() {
        try {
            var manager = GoldSaucerManager.Instance();
            if (manager == null || manager->CurrentGFateDirector == null)
                return null;
            var gate = manager->CurrentGFateDirector;
            var director = &gate->GoldSaucerDirector;
            var now = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime();
            LogTiming(gate, now);
            if (gate->Flags.HasFlag(GFateDirectorFlag.IsFinished))
                return null; // over; the director lingers a while after

            // The game often leaves the title empty, so fall back to the GATE's own name.
            var name = Text(in director->Title);
            if (name.Length == 0)
                name = Text(in gate->MapMarkerTooltipText);
            if (name.Length == 0)
                name = GateName(gate->GateType);

            var position = new Vec3();
            var radius = 0f;
            if (gate->MapMarkerLevelId != 0
                && Services.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Level>().GetRowOrDefault(gate->MapMarkerLevelId) is { } level) {
                position = new Vec3(level.X, level.Y, level.Z);
                radius = level.Radius;
            }

            return new GateInfo(
                name.Length > 0 ? name : "GATE",
                position,
                radius,
                SecondsUntil(gate->EndTimestamp, now),
                SecondsUntil(director->DirectorEndTimestamp, now),
                gate->Flags.HasFlag(GFateDirectorFlag.IsJoined),
                gate->MapMarkerIconId);
        } catch (System.Exception ex) {
            if (!errorLogged)
                Services.Log.Warning(ex, "Could not read the Gold Saucer GATE; skipping it");
            errorLogged = true;
            return null;
        }
    }

    /// <summary>The GATE's name as the game's announcements give it.</summary>
    private static string GateName(GateType type) => type switch {
        GateType.Cliffhanger => "Cliffhanger",
        GateType.VaseOff => "Vase Off",
        GateType.SkinchangeWeCanBelieveIn => "Skinchange We Can Believe In",
        GateType.TheTimeOfMyLife => "The Time of My Life",
        GateType.AnyWayTheWindBlows => "Any Way the Wind Blows",
        GateType.LeapOfFaith => "Leap of Faith",
        GateType.AirForceOne => "Air Force One",
        GateType.SliceIsRight => "The Slice Is Right",
        _ => "",
    };

    private static uint SecondsUntil(long timestamp, long now)
        => timestamp > now && timestamp - now < 3600 ? (uint)(timestamp - now) : 0;

    /// <summary>Once per GATE, writes the raw timer values to the log, to check the countdowns.</summary>
    private static void LogTiming(GFateDirector* gate, long now) {
        // The director's own start time is often 0, so log again whenever the end time or flags change.
        var start = gate->GoldSaucerDirector.DirectorStartTimestamp;
        var key = gate->EndTimestamp * 64L + (long)gate->Flags;
        if (key == loggedStart)
            return;
        loggedStart = key;
        Services.Log.Info($"[gate] now={now} start={start} directorEnd={gate->GoldSaucerDirector.DirectorEndTimestamp} " +
                          $"end={gate->EndTimestamp} type={gate->GateType} flags={gate->Flags} level={gate->MapMarkerLevelId} icon={gate->MapMarkerIconId}");
    }

    private static string Text(in FFXIVClientStructs.FFXIV.Client.System.String.Utf8String text)
        => !text.StringPtr.HasValue || text.StringLength <= 0 || text.StringLength > MaxNameLength
            ? ""
            : SeString.Parse(text.AsSpan()).TextValue;
}
