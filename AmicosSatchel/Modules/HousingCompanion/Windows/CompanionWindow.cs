using System;
using System.Linq;
using System.Numerics;
using AmicosSatchel.Modules.HousingCompanion.Data;
using AmicosSatchel.Modules.HousingCompanion.Game;
using AmicosSatchel.Windows;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AmicosSatchel.Modules.HousingCompanion.Windows;

/// <summary>
/// The Housing Companion: one tab per part, in the satchel's theme.
/// Each tab lives in its own file (CompanionWindow.*.cs).
/// </summary>
public sealed partial class CompanionWindow : Window {
    private enum Tab {
        Overview,
        Lottery,
        Estates,
        Garden,
        Dates,
        Checklists,
    }

    private static readonly (Tab Tab, string Label, string[] Aliases)[] Tabs = [
        (Tab.Overview, "Overview", ["overview", "home"]),
        (Tab.Lottery, "Lottery", ["lottery", "bids", "entries", "lotto"]),
        (Tab.Estates, "Estates", ["estates", "houses", "house", "demolition"]),
        (Tab.Garden, "Garden", ["garden", "gardening", "crops", "plants"]),
        (Tab.Dates, "Dates", ["dates", "deadlines", "reminders"]),
        (Tab.Checklists, "Checklists", ["checklists", "lists", "todo"]),
    ];

    private readonly CompanionStore store;
    private readonly Watcher watcher;
    private readonly PaissaClient paissa;
    private readonly Configuration configuration;

    private SatchelTheme theme = SatchelTheme.CrystalBoard;
    private IDisposable? pushedStyle;
    private Tab? jumpTo;

    public CompanionWindow(CompanionStore store, Watcher watcher, PaissaClient paissa, Configuration configuration)
        : base("Housing Companion##HousingCompanion") {
        this.store = store;
        this.watcher = watcher;
        this.paissa = paissa;
        this.configuration = configuration;

        Size = new Vector2(760, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints {
            MinimumSize = new Vector2(540, 360),
            MaximumSize = new Vector2(1800, 1400),
        };
    }

    private CompanionData Data => store.Data;
    private HousingCompanionSettings Settings => configuration.HousingCompanion;
    private static float Scale => ImGuiHelpers.GlobalScale;

    /// <summary>Opens the window, on the tab whose name or alias is <paramref name="tab"/> if given.</summary>
    public void Open(string? tab) {
        IsOpen = true;
        if (tab is null) return;

        var match = Tabs.FirstOrDefault(t => t.Aliases.Any(a => a.StartsWith(tab, StringComparison.OrdinalIgnoreCase)));
        if (match.Label is null) Services.ChatGui.PrintError($"{Watcher.Tag} No tab called \"{tab}\".");
        else jumpTo = match.Tab;
    }

    public override void PreDraw() {
        theme = SatchelTheme.For(configuration.Theme);
        pushedStyle = SatchelStyle.Push(theme);
    }

    public override void PostDraw() {
        pushedStyle?.Dispose();
        pushedStyle = null;
    }

    public override void Draw() {
        using var content = SatchelStyle.PushContent(theme);
        DrawHeader();

        using var tabBar = ImRaii.TabBar("##HousingTabs", ImGuiTabBarFlags.FittingPolicyScroll);
        if (!tabBar) return;

        foreach (var (tab, label, _) in Tabs) {
            var flags = jumpTo == tab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            using var item = ImRaii.TabItem($"{label}###{label}", flags);
            if (!item) continue;

            using var child = ImRaii.Child($"##{label}Body", new Vector2(-1, -1), false);
            if (!child) continue;

            switch (tab) {
                case Tab.Overview: DrawOverview(); break;
                case Tab.Lottery: DrawLottery(); break;
                case Tab.Estates: DrawEstates(); break;
                case Tab.Garden: DrawGarden(); break;
                case Tab.Dates: DrawDates(); break;
                case Tab.Checklists: DrawChecklists(); break;
            }
        }

        jumpTo = null;
    }

    /// <summary>The lottery phase, always in view.</summary>
    private void DrawHeader() {
        var now = DateTime.UtcNow;
        var cycle = Lottery.CycleAt(now, Settings.LotteryCorrectionMinutes);
        var phase = cycle.PhaseAt(now);

        ImGui.TextColored(theme.Heading, "Housing lottery:");
        ImGui.SameLine();
        ImGui.TextUnformatted(Lottery.PhaseName(phase));
        ImGui.SameLine();
        ImGui.TextDisabled($"ends {Agenda.Local(cycle.PhaseEndAt(now))} · {Agenda.Until(cycle.PhaseEndAt(now), now)}");

        if (watcher.Inside is { } inside) {
            var chip = $"In {Places.Describe(inside)}";
            var chipWidth = ImGui.CalcTextSize(chip).X + 18 * Scale;
            ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - chipWidth));
            SatchelStyle.Chip(chip, theme.ChipBg, theme.ChipText);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("You're inside one of your estates: this visit is counted.");
        }
    }

    // Small controls shared by the tabs.

    private void Heading(string text) {
        ImGui.Spacing();
        ImGui.TextColored(theme.Heading, text);
        var start = ImGui.GetCursorScreenPos() - new Vector2(0, ImGui.GetStyle().ItemSpacing.Y * 0.6f);
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.GetWindowDrawList().AddLine(start, start + new Vector2(width, 0), ImGui.GetColorU32(theme.CardBorder));
    }

    private static void Hint(string text) {
        using var wrap = ImRaii.TextWrapPos(0);
        ImGui.TextDisabled(text);
    }

    /// <summary>Text coloured by how pressing it is.</summary>
    private void StateText(string text, Urgency urgency) {
        switch (urgency) {
            case Urgency.Urgent: ImGui.TextColored(theme.Error, text); break;
            case Urgency.Notice: ImGui.TextColored(theme.AccentText, text); break;
            case Urgency.Done: ImGui.TextDisabled(text); break;
            default: ImGui.TextUnformatted(text); break;
        }
    }

    private static void GoodText(string text) => ImGui.TextColored(ImGuiColors.HealerGreen, text);

    /// <summary>A delete button that only works while Ctrl is held, so nothing goes by accident.</summary>
    private static bool DeleteButton(string label = "Delete") {
        var ctrl = ImGui.GetIO().KeyCtrl;
        bool clicked;
        using (ImRaii.Disabled(!ctrl)) clicked = ImGui.SmallButton(label);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Hold Ctrl and click to delete.");
        return clicked && ctrl;
    }

    private void Changed() => store.MarkChanged();
}
