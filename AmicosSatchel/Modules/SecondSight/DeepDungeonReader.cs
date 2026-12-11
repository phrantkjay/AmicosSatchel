using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using Lumina.Excel.Sheets;
using XIVMap.Shared;

namespace AmicosSatchel.Modules.SecondSight;

/// <summary>
/// The deep dungeon the player is in, from the game's deep dungeon director: the floor, the two
/// cairns' progress, pomanders and the room map. Only what the game's own deep dungeon UI shows;
/// rooms the player hasn't revealed are left out. Read-only; game thread. Null outside one.
/// </summary>
internal static unsafe class DeepDungeonReader {
    private const ushort RevealedFlag = (ushort)DeepDungeonRoomFlags.Revealed;
    private static bool errorLogged;
    private static string loggedKey = "";

    /// <summary>Whether the player is in a deep dungeon right now (cheap; used per object).</summary>
    public static bool InDeepDungeon() {
        var framework = EventFramework.Instance();
        return framework != null && framework->GetInstanceContentDeepDungeon() != null;
    }

    public static DeepDungeonInfo? Read() {
        try {
            var framework = EventFramework.Instance();
            if (framework == null)
                return null;
            var dd = framework->GetInstanceContentDeepDungeon();
            if (dd == null)
                return null;

            var dungeon = Services.DataManager.GetExcelSheet<DeepDungeon>().GetRowOrDefault(dd->DeepDungeonId);
            var name = dungeon?.Name.ExtractText() ?? "";
            if (name.Length == 0)
                name = FallbackName(dd->DeepDungeonId);

            var pomanders = new List<DeepDungeonItemCount>();
            var items = Services.DataManager.GetExcelSheet<DeepDungeonItem>();
            foreach (ref var item in dd->Items) {
                if (item.ItemId == 0 || item.Count == 0)
                    continue;
                if (items.GetRowOrDefault(item.ItemId) is not { } row)
                    continue;
                var itemName = row.Name.ExtractText();
                if (itemName.Length == 0)
                    itemName = row.Singular.ExtractText();
                pomanders.Add(new DeepDungeonItemCount(itemName, item.Count, row.Icon, item.IsActive));
            }

            var stones = ReadStones(dd, dungeon);

            // The room map, with rooms the player hasn't revealed blanked out.
            var rooms = new List<ushort>(25);
            foreach (var room in dd->MapData) {
                var flags = (ushort)room;
                rooms.Add((flags & RevealedFlag) != 0 ? flags : (ushort)0);
            }

            sbyte playerRoom = -1;
            var partyRooms = new List<sbyte>();
            var me = Services.ObjectTable.LocalPlayer?.EntityId ?? 0;
            foreach (ref var member in dd->Party) {
                if (member.EntityId == 0 || member.EntityId == 0xE0000000)
                    continue;
                if (member.EntityId == me) playerRoom = member.RoomIndex;
                else partyRooms.Add(member.RoomIndex);
            }

            LogOnce(dd, playerRoom, rooms);
            return new DeepDungeonInfo(
                dd->DeepDungeonId, name, dd->Floor, dd->PassageProgress, dd->ReturnProgress,
                dd->WeaponLevel, dd->ArmorLevel, dd->HoardCount,
                pomanders, stones, rooms, playerRoom, partyRooms);
        } catch (System.Exception ex) {
            if (!errorLogged)
                Services.Log.Warning(ex, "Could not read the deep dungeon; skipping it");
            errorLogged = true;
            return null;
        }
    }

    /// <summary>Heaven-on-High's magicite or Eureka Orthos's demiclones, by the dungeon's own slots.</summary>
    private static List<DeepDungeonItemCount> ReadStones(InstanceContentDeepDungeon* dd, DeepDungeon? dungeon) {
        var stones = new List<DeepDungeonItemCount>();
        if (dungeon is not { } d)
            return stones;
        for (var i = 0; i < dd->Magicite.Length && i < d.MagiciteSlot.Count; i++) {
            var count = dd->Magicite[i];
            var rowId = d.MagiciteSlot[i].RowId;
            if (count == 0 || rowId == 0)
                continue;
            if (dd->DeepDungeonId == 2 && Services.DataManager.GetExcelSheet<DeepDungeonMagicStone>().GetRowOrDefault(rowId) is { } stone)
                stones.Add(new DeepDungeonItemCount(stone.Name.ExtractText(), count, stone.Icon, false));
            else if (dd->DeepDungeonId >= 3 && Services.DataManager.GetExcelSheet<DeepDungeonDemiclone>().GetRowOrDefault(rowId) is { } clone)
                stones.Add(new DeepDungeonItemCount(clone.TitleCase.ExtractText(), count, clone.Icon, false));
        }
        return stones;
    }

    private static string FallbackName(uint id) => id switch {
        1 => "Palace of the Dead",
        2 => "Heaven-on-High",
        3 => "Eureka Orthos",
        4 => "Pilgrim's Traverse",
        _ => "Deep dungeon",
    };

    /// <summary>Writes the raw values to the log whenever the floor or cairns change, to check how they read.</summary>
    private static void LogOnce(InstanceContentDeepDungeon* dd, sbyte room, List<ushort> rooms) {
        var key = $"{dd->DeepDungeonId}/{dd->Floor}/{dd->PassageProgress}/{dd->ReturnProgress}/{room}/{string.Join(",", rooms)}";
        if (key == loggedKey)
            return;
        loggedKey = key;
        Services.Log.Info($"[deep dungeon] id={dd->DeepDungeonId} floor={dd->Floor} passage={dd->PassageProgress} " +
                          $"return={dd->ReturnProgress} aetherpool=+{dd->WeaponLevel}/+{dd->ArmorLevel} hoards={dd->HoardCount} layout={dd->ActiveLayoutIndex} room={room} at {Services.ObjectTable.LocalPlayer?.Position} rooms=[{string.Join(",", rooms)}]");
    }
}
