using System.Linq;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.STD;
using XIVMap.Shared;
using GameMap = FFXIVClientStructs.FFXIV.Client.Game.UI.Map;

namespace AmicosSatchel.Modules.SecondSight;

/// <summary>
/// Reads the quest and leve markers the game keeps for its own map. Read-only; game thread.
/// </summary>
internal static unsafe class ObjectiveReader {
    /// <param name="criticalEngagements">Sent separately; their event markers are skipped like FATEs'.</param>
    public static List<ObjectiveInfo> Read(List<CriticalEngagementInfo> criticalEngagements) {
        var result = new List<ObjectiveInfo>();
        var map = GameMap.Instance();
        if (map == null || !IsSafeToRead()) {
            names.Clear();
            return result;
        }

        // Names belong to one zone; don't carry them into the next.
        if (namesTerritory != Services.ClientState.TerritoryType) {
            namesTerritory = Services.ClientState.TerritoryType;
            names.Clear();
        }

        foreach (ref readonly var marker in map->QuestMarkers)
            Add(result, ObjectiveKind.Quest, in marker);
        foreach (ref readonly var marker in map->LevequestMarkers)
            Add(result, ObjectiveKind.Leve, in marker);
        Add(result, ObjectiveKind.Leve, in map->ActiveLevequestMarker);
        foreach (var marker in map->UnacceptedQuestMarkers)
            Add(result, ObjectiveKind.NewQuest, in marker);

        // Event markers are the least known part of the game's map data; if one can't be read,
        // keep everything else updating rather than losing the whole map.
        try {
            AddEventMarkers(result, criticalEngagements);
        } catch (System.Exception ex) {
            if (!eventMarkerErrorLogged)
                Services.Log.Warning(ex, "Could not read the game map's event markers; skipping them");
            eventMarkerErrorLogged = true;
        }

        // Keep only the names used this time: if a marker goes and comes back, it's read afresh.
        (names, usedNames) = (usedNames, names);
        usedNames.Clear();
        return result;
    }

    /// <summary>
    /// False while changing zones or loading, when the game may be taking its marker lists, and
    /// the text they point at, apart.
    /// </summary>
    private static bool IsSafeToRead()
        => Services.ClientState.IsLoggedIn
           && Services.ClientState.TerritoryType != 0
           && Services.ObjectTable.LocalPlayer != null
           && !Services.Condition[ConditionFlag.BetweenAreas]
           && !Services.Condition[ConditionFlag.BetweenAreas51];

    // What makes a marker the same one as last time. The tooltip is only its address, so that a
    // marker given a new tooltip is read again; it's never followed from here.
    private readonly record struct MarkerKey(
        uint Territory, uint Map, uint Icon, System.Numerics.Vector3 Position,
        uint Objective, uint Level, ushort Data, sbyte State, int End, nint Tooltip);

    private readonly record struct MarkerName(string Text, long ReadAt);

    // How often the name of a marker the game is keeping current is read again, in case it changed.
    private const long NameRefreshMs = 1000;

    private static Dictionary<MarkerKey, MarkerName> names = [];
    private static Dictionary<MarkerKey, MarkerName> usedNames = [];
    private static uint namesTerritory;

    /// <summary>The marker's name, following the game's pointer to it as rarely as possible.</summary>
    /// <param name="current">
    /// Whether the game is keeping this marker up to date. If not, its tooltip may be long gone,
    /// so a name that was read once is kept for as long as the marker is there.
    /// </param>
    private static string Name(in MapMarkerData data, bool current) {
        if (data.TooltipString == null)
            return "";

        var key = new MarkerKey(data.TerritoryTypeId, data.MapId, data.IconId, data.Position,
            data.ObjectiveId, data.LevelId, data.DataId, data.EventState, data.EndTimestamp, (nint)data.TooltipString);
        if (usedNames.TryGetValue(key, out var name))
            return name.Text;

        var now = System.Environment.TickCount64;
        if (!names.TryGetValue(key, out name) || (current && now - name.ReadAt >= NameRefreshMs)) {
            // A marker left over from another zone: whatever held its name has gone with that zone.
            var leftOver = !current && data.TerritoryTypeId != Services.ClientState.TerritoryType;
            name = new MarkerName(leftOver ? "" : GameText.Read(data.TooltipString), now);
        }
        usedNames[key] = name;
        return name.Text;
    }

    private static bool eventMarkerErrorLogged;

    // An event marker this close (world units) to a FATE is that FATE, which the app already has.
    private const float FateMatchDistance = 2;

    /// <summary>
    /// The game map's live event markers for the whole zone: PvP objectives (the icon shows the
    /// team holding it), special events and the like. FATEs are skipped.
    /// </summary>
    private static void AddEventMarkers(List<ObjectiveInfo> result, List<CriticalEngagementInfo> criticalEngagements) {
        var agent = AgentMap.Instance();
        if (agent == null)
            return;

        var fates = new List<System.Numerics.Vector3>();
        foreach (var fate in Services.FateTable)
            fates.Add(fate.Position);
        foreach (var ce in criticalEngagements)
            fates.Add(new System.Numerics.Vector3(ce.Position.X, ce.Position.Y, ce.Position.Z));

        // The map agent's own list is refreshed only while the map window is open. In PvP, where
        // objectives change hands all the time, ask the game to build a fresh one instead.
        // While the map window is closed, the tooltips of the agent's list can point at text the
        // game has already freed (an event or mission that has ended since).
        var markers = agent->EventMarkers.AsSpan();
        var current = agent->IsAgentActive();
        if (Services.ClientState.IsPvPExcludingDen && ReadFreshEventMarkers() is { Length: > 0 } fresh) {
            markers = fresh;
            current = true;
        }

        foreach (ref readonly var data in markers) {
            if (data.IconId == 0 || data.TerritoryTypeId == 0 || IsFate(data.Position, fates))
                continue;
            var name = Name(in data, current);
            result.Add(new ObjectiveInfo(
                ObjectiveKind.Event,
                name,
                data.IconId,
                data.TerritoryTypeId,
                data.MapId,
                new Vec3(data.Position.X, data.Position.Y, data.Position.Z),
                data.Radius,
                data.RecommendedLevel));
        }
    }

    // Filled by the game, which owns and grows its storage; kept and reused so it's never freed here.
    private static StdVector<MapMarkerData>* freshMarkers;
    private static bool freshMarkersFailed;

    /// <summary>
    /// The event markers as they are right now, built by the same game function the map window
    /// uses. Empty if it can't be called. Use the result straight away: it and the
    /// text it points at are only good for this frame, and it's emptied before the next call.
    /// </summary>
    private static System.Span<MapMarkerData> ReadFreshEventMarkers() {
        if (freshMarkersFailed)
            return [];
        try {
            var framework = EventFramework.Instance();
            if (framework == null)
                return [];
            if (freshMarkers == null)
                freshMarkers = (StdVector<MapMarkerData>*)System.Runtime.InteropServices.NativeMemory.AllocZeroed((nuint)sizeof(StdVector<MapMarkerData>));
            freshMarkers->Last = freshMarkers->First; // empty it, keeping its storage
            framework->GetEventMapMarkers((ushort)Services.ClientState.TerritoryType, freshMarkers);

            return freshMarkers->AsSpan();
        } catch (System.Exception ex) {
            freshMarkersFailed = true;
            Services.Log.Warning(ex, "Could not ask the game for fresh event markers; using the map window's list");
            return [];
        }
    }

    private static bool IsFate(System.Numerics.Vector3 position, List<System.Numerics.Vector3> fates) {
        foreach (var fate in fates) {
            if (System.Numerics.Vector3.Distance(position, fate) < FateMatchDistance)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Writes what the game's map holds right now, plus the objective-like objects around (event
    /// objects and non-player NPCs), to the Dalamud log, to learn how content such as a Frontline
    /// map shows its objectives and who holds them. Read-only.
    /// </summary>
    public static int LogMapMarkers() {
        var agent = AgentMap.Instance();
        if (agent == null || !IsSafeToRead())
            return 0;

        var count = 0;
        Services.Log.Information($"[markers] territory {agent->CurrentTerritoryId} map {agent->CurrentMapId} pvp {Services.ClientState.IsPvP} (minimap count {agent->MiniMapMarkerCount}, map count {agent->MapMarkerCount})");
        foreach (ref readonly var data in agent->EventMarkers.AsSpan()) {
            if (data.TerritoryTypeId != 0 && data.TerritoryTypeId != Services.ClientState.TerritoryType) continue; // left over from another zone
            count++;
            var tooltip = GameText.Read(data.TooltipString);
            Services.Log.Information($"[markers] event icon {data.IconId} type {data.MarkerType} state {data.EventState} flags {data.Flags} data {data.DataId} level {data.LevelId} objective {data.ObjectiveId} terr {data.TerritoryTypeId} map {data.MapId} pos {data.Position} r {data.Radius} end {data.EndTimestamp} \"{tooltip}\"");
        }
        var index = 0;
        foreach (ref readonly var marker in agent->MiniMapMarkers) {
            if (marker.MapMarker.IconId != 0)
                Services.Log.Information($"[markers] minimap[{index}] icon {marker.MapMarker.IconId}/{marker.MapMarker.SecondaryIconId} type {marker.DataType} key {marker.DataKey} flags {marker.MapMarker.IconFlags} scale {marker.MapMarker.Scale} at {marker.MapMarker.X},{marker.MapMarker.Y} \"{GameText.Read(marker.MapMarker.Subtext.Value)}\"");
            index++;
        }
        for (var i = 0; i < agent->MapMarkerCount && i < agent->MapMarkers.Length; i++) {
            ref readonly var marker = ref agent->MapMarkers[i];
            Services.Log.Information($"[markers] map icon {marker.MapMarker.IconId}/{marker.MapMarker.SecondaryIconId} type {marker.DataType} key {marker.DataKey} at {marker.MapMarker.X},{marker.MapMarker.Y} \"{GameText.Read(marker.MapMarker.Subtext.Value)}\"");
        }
        foreach (var obj in ObjectiveObjects()) {
            var raw = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)obj.Address;
            Services.Log.Information($"[markers] object {obj.ObjectKind}/{obj.SubKind} base {obj.BaseId} \"{obj.Name.TextValue}\" at {obj.Position} targetable {obj.IsTargetable} nameplate {raw->NamePlateIconId} event {raw->EventId.Id} render {raw->RenderFlags}");
        }
        // Every kind of object around, with a few names, to spot content that uses unusual kinds.
        foreach (var kind in Services.ObjectTable.Where(o => o.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc).GroupBy(o => o.ObjectKind))
            Services.Log.Information($"[markers] kind {kind.Key}: {kind.Count()}: " +
                string.Join(", ", kind.GroupBy(o => (o.BaseId, o.Name.TextValue, o.IsTargetable)).Take(25)
                    .Select(g => $"{g.Count()}x \"{g.Key.TextValue}\" base {g.Key.BaseId}{(g.Key.IsTargetable ? "" : " (untargetable)")}")));
        return count;
    }

    /// <summary>Event objects and non-player NPCs with a name: where map objectives usually live. At most 80.</summary>
    private static IEnumerable<Dalamud.Game.ClientState.Objects.Types.IGameObject> ObjectiveObjects()
        => Services.ObjectTable
            .Where(o => o.ObjectKind is Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj
                            or Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc
                        && o.Name.TextValue.Length > 0)
            .Take(80);

    // Quests seen in progress, and new-quest markers seen not yet taken, this session.
    private static readonly HashSet<uint> seenAccepted = [];
    private static readonly HashSet<uint> seenUntaken = [];

    /// <summary>
    /// The game rebuilds its quest marker lists only when its map window opens, so a quest just
    /// finished (or abandoned) keeps its marker, and a quest just taken keeps its "new quest"
    /// marker, until then. Drops those, judging by the quest's state now. Only a quest seen in the
    /// other state earlier is dropped, so a marker whose id isn't a quest is never hidden.
    /// </summary>
    private static bool IsStale(ObjectiveKind kind, uint questId) {
        var quests = QuestManager.Instance();
        if (questId == 0 || quests == null || kind is not (ObjectiveKind.Quest or ObjectiveKind.NewQuest))
            return false;
        var accepted = quests->IsQuestAccepted(questId);
        var taken = accepted || QuestManager.IsQuestComplete(questId);
        if (kind == ObjectiveKind.Quest) {
            if (accepted)
                seenAccepted.Add(questId);
            return !accepted && seenAccepted.Contains(questId);
        }
        if (!taken)
            seenUntaken.Add(questId);
        return taken && seenUntaken.Contains(questId);
    }

    private static void Add(List<ObjectiveInfo> result, ObjectiveKind kind, in MarkerInfo marker) {
        if (!marker.ShouldRender && kind != ObjectiveKind.NewQuest)
            return;
        if (IsStale(kind, marker.ObjectiveId))
            return;

        var label = GameText.Read(in marker.Label);
        foreach (ref readonly var data in marker.MarkerData.AsSpan()) {
            if (data.IconId == 0 || data.TerritoryTypeId == 0)
                continue;

            var name = label;
            if (Name(in data, current: true) is { Length: > 0 } tooltip)
                name = tooltip;

            result.Add(new ObjectiveInfo(
                kind,
                name,
                data.IconId,
                data.TerritoryTypeId,
                data.MapId,
                new Vec3(data.Position.X, data.Position.Y, data.Position.Z),
                data.Radius,
                data.RecommendedLevel != 0 ? data.RecommendedLevel : marker.RecommendedLevel));
        }
    }
}
