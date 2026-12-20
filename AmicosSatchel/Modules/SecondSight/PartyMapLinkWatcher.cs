using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using XIVMap.Shared;

namespace AmicosSatchel.Modules.SecondSight;

/// <summary>
/// Collects the map links (&lt;flag&gt;) people post in party, cross-world party and alliance chat,
/// so the map can list a treasure map run in order. Only reads chat; nothing is sent or changed.
/// </summary>
internal sealed class PartyMapLinkWatcher : IDisposable {
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(2);
    private const int MaxLinks = 40;
    // World units (about yalms). The same person posting within this of an earlier link is a repost.
    private const float SameSpot = 3;
    // While a posted spot is this close, the game's log message ids are written to the Dalamud
    // log, to learn which one means "the treasure coffer was opened" for marking maps done.
    private const float LogNear = 60;

    private readonly PipeServer pipe;
    private readonly List<PartyMapLink> links = [];
    private long lastId;

    public PartyMapLinkWatcher(PipeServer pipe) {
        this.pipe = pipe;
        Services.ChatGui.ChatMessage += OnChatMessage;
        Services.ChatGui.LogMessage += OnLogMessage;
    }

    public void Dispose() {
        Services.ChatGui.ChatMessage -= OnChatMessage;
        Services.ChatGui.LogMessage -= OnLogMessage;
    }

    private void OnChatMessage(IHandleableChatMessage message) {
        try {
            if (message.LogKind is not (XivChatType.Party or XivChatType.CrossParty or XivChatType.Alliance))
                return;

            var mapLinks = message.Message.Payloads.OfType<MapLinkPayload>().ToList();
            if (mapLinks.Count == 0) return;

            var sender = SenderName(message.Sender);
            var now = DateTimeOffset.UtcNow;
            links.RemoveAll(l => now.ToUnixTimeSeconds() - l.PostedAt > KeepFor.TotalSeconds);

            var added = false;
            foreach (var link in mapLinks) {
                var territory = link.TerritoryType.RowId;
                if (territory == 0) continue;
                // A map link's raw position is the world position times 1000.
                var x = link.RawX / 1000f;
                var z = link.RawY / 1000f;
                if (links.Any(l => l.Sender == sender && l.TerritoryId == territory
                                   && MathF.Abs(l.X - x) < SameSpot && MathF.Abs(l.Z - z) < SameSpot))
                    continue;

                lastId = Math.Max(lastId + 1, now.ToUnixTimeMilliseconds());
                links.Add(new PartyMapLink(lastId, sender, territory, link.Map.RowId, x, z, now.ToUnixTimeSeconds()));
                added = true;
            }
            if (!added) return;

            if (links.Count > MaxLinks) links.RemoveRange(0, links.Count - MaxLinks);
            pipe.PublishMapLinks(new PartyMapLinksMessage(links.ToArray()));
        } catch (Exception e) {
            Services.Log.Warning(e, "[maps] Couldn't read a map link from party chat.");
        }
    }

    /// <summary>The character's name, without the party number or cross-world icon in front of it.</summary>
    private static string SenderName(SeString sender) {
        if (sender.Payloads.OfType<PlayerPayload>().FirstOrDefault() is { } player && player.PlayerName.Length > 0)
            return player.PlayerName;
        var name = new string(sender.TextValue.Where(c => char.IsLetter(c) || c is ' ' or '\'' or '-').ToArray()).Trim();
        return name.Length > 0 ? name : "Someone";
    }

    private void OnLogMessage(ILogMessage message) {
        try {
            if (links.Count == 0 || Services.ObjectTable.LocalPlayer is not { } player) return;
            var territory = Services.ClientState.TerritoryType;
            var position = player.Position;
            if (!links.Any(l => l.TerritoryId == territory
                                && (l.X - position.X) * (l.X - position.X) + (l.Z - position.Z) * (l.Z - position.Z) < LogNear * LogNear))
                return;
            Services.Log.Information($"[maps] log message {message.LogMessageId} near a posted map: {message.FormatLogMessageForDebugging()}");
        } catch (Exception e) {
            Services.Log.Debug(e, "[maps] Couldn't describe a log message.");
        }
    }
}
