using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using XIVMap.Shared;

namespace AmicosSatchel.Modules.SecondSight;

/// <summary>
/// Crystalline Conflict's crystal progress, read from the game's own HUD at the top of the screen
/// (PvPMKSHeader): two gauges, the blue team's on the left and the red team's on the right, each
/// filled as far as that team has pushed the crystal. Read-only; game thread. Null outside a match.
/// </summary>
internal static unsafe class CrystalProgressReader {
    private const string HudName = "PvPMKSHeader";
    private const uint BlueGauge = 46, RedGauge = 47; // gauge components in the HUD
    private const uint GaugeFill = 3;                  // the filled part inside each gauge
    private const uint BlueText = 53, RedText = 54;    // "9.4%" over each gauge

    public static CrystalProgressInfo? Read() {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return null;
        var hud = manager->GetAddonByName(HudName);
        if (hud == null || !hud->IsVisible)
            return null;

        // The HUD's own percentage is exact; the gauge's width is the fallback.
        var blue = Percent(hud, BlueText) ?? Progress(hud, BlueGauge);
        var red = Percent(hud, RedText) ?? Progress(hud, RedGauge);
        return blue is { } b && red is { } r ? new CrystalProgressInfo(b, r) : null;
    }

    /// <summary>The number in a "9.4%" text, or null if it isn't one.</summary>
    private static float? Percent(AtkUnitBase* hud, uint textId) {
        var node = Find(&hud->UldManager, textId);
        if (node == null || node->Type != NodeType.Text)
            return null;
        var text = GameText.Read(in node->GetAsAtkTextNode()->NodeText)
            .Replace('\u00A0', ' ').Replace(" ", "").TrimEnd('%').Replace(',', '.'); // "9,4 %" in French and German
        return float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
               && value is >= 0 and <= 100 ? value : null;
    }

    /// <summary>0-100: the fill's width over the gauge's. Null if the gauge isn't there.</summary>
    private static float? Progress(AtkUnitBase* hud, uint gaugeId) {
        var gauge = Find(&hud->UldManager, gaugeId);
        if (gauge == null || (int)gauge->Type < 1000 || gauge->Width == 0)
            return null;
        var component = gauge->GetAsAtkComponentNode()->Component;
        if (component == null)
            return null;
        var fill = Find(&component->UldManager, GaugeFill);
        if (fill == null || !fill->IsVisible())
            return 0; // hidden while that team hasn't moved the crystal
        return System.Math.Clamp(fill->Width * 100f / gauge->Width, 0, 100);
    }

    private static AtkResNode* Find(AtkUldManager* uld, uint nodeId) {
        if (uld == null || uld->NodeList == null)
            return null;
        for (var i = 0; i < uld->NodeListCount; i++) {
            var node = uld->NodeList[i];
            if (node != null && node->NodeId == nodeId)
                return node;
        }
        return null;
    }
}
