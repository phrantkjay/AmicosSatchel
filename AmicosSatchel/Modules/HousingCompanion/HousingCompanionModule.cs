using System;
using System.Linq;
using AmicosSatchel.Modules.HousingCompanion.Data;
using AmicosSatchel.Modules.HousingCompanion.Game;
using AmicosSatchel.Modules.HousingCompanion.Windows;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Interface.Utility;
using AmicosSatchel.Windows;
using Dalamud.Interface.Windowing;

namespace AmicosSatchel.Modules.HousingCompanion;

/// <summary>Saved settings for the Housing Companion. Its estates, entries and gardens are saved in their own file.</summary>
[Serializable]
public sealed class HousingCompanionSettings {
    /// <summary>On login, sum up what needs doing: plots to claim, refunds, crops, estates to visit.</summary>
    public bool LoginSummary { get; set; } = true;

    /// <summary>Say when a new entry period starts and when it's about to end without an entry from you.</summary>
    public bool LotteryHunting { get; set; }

    /// <summary>Hours before the entry period ends to remind you, while hunting.</summary>
    public int EntryReminderHours { get; set; } = 24;

    /// <summary>Say when the results for your entries are out.</summary>
    public bool ResultsAlerts { get; set; } = true;

    /// <summary>Hours before the results period ends to remind you to claim a plot you won.</summary>
    public int ClaimReminderHours { get; set; } = 24;

    /// <summary>Minutes added to the lottery schedule, if the game's ever differs from the plugin's.</summary>
    public int LotteryCorrectionMinutes { get; set; }

    /// <summary>Days without a visit from the owner before an estate is demolished.</summary>
    public int DemolitionDays { get; set; } = 45;

    /// <summary>Days since your last visit at which to start warning; 0 for no warnings.</summary>
    public int DemolitionWarnDays { get; set; } = 30;

    /// <summary>Hours between tendings before a crop is in trouble.</summary>
    public int TendHours { get; set; } = 24;

    /// <summary>Minutes before tending is due to remind you; 0 for no reminder.</summary>
    public int TendReminderMinutes { get; set; } = 120;

    /// <summary>Say when a crop is ready to harvest.</summary>
    public bool HarvestAlerts { get; set; } = true;

    /// <summary>Fetch entry counts for your lottery entries from PaissaDB on its own, every so often.</summary>
    public bool PaissaAutoRefresh { get; set; }

    /// <summary>Chat sound (1 to 16, like &lt;se.1&gt;) played with reminders; 0 for none.</summary>
    public int AlertSound { get; set; }
}

/// <summary>
/// The personal side of housing: lottery entries and the lottery clock, the estates you own and
/// their demolition timers, garden beds, dates of your own and checklists. Complements PaissaHouse,
/// which finds open plots; this keeps track of the ones you enter and the houses you keep.
/// </summary>
public sealed class HousingCompanionModule : Module {
    public const string Command = "/housing";

    private static readonly string[] SoundNames = ["None", .. Enumerable.Range(1, 16).Select(i => $"Sound {i}")];

    private Configuration? configuration;
    private WindowSystem? windows;
    private CompanionStore? store;
    private PaissaClient? paissa;
    private Watcher? watcher;
    private CompanionWindow? window;

    public override string Id => "HousingCompanion";
    public override string Name => "Housing Companion";

    public override string Description =>
        "Keeps track of your housing: lottery entries and results, the estates you own and their demolition " +
        "timers, garden beds that need tending, dates of your own and checklists. Pairs well with PaissaHouse.";

    public override string Category => "Housing";
    public override string ImageFile => "housing-companion.png";
    // The card has Open and settings buttons; the settings have a window of their own.
    public override bool HasActions => true;
    public override bool HasSettingsWindow => true;

    private ModuleSettingsWindow? settingsWindow;

    public override void OpenSettingsWindow() {
        if (settingsWindow is null) return;
        settingsWindow.IsOpen = true;
        settingsWindow.BringToFront();
    }

    public override void DrawActions() {
        if (ImGui.Button("Open Housing Companion")) window?.Open(null);
        ImGui.SameLine();
        if (ImGui.Button("Housing Companion settings")) OpenSettingsWindow();
        ImGui.SameLine();
        ImGui.TextDisabled($"or type {Command}");
    }

    public override void Enable(ModuleContext context) {
        configuration = context.Configuration;
        windows = context.Windows;
        var settings = configuration.HousingCompanion;

        store = new CompanionStore(Services.PluginInterface.ConfigDirectory.FullName);
        paissa = new PaissaClient();
        watcher = new Watcher(store, paissa, settings);
        window = new CompanionWindow(store, watcher, paissa, configuration);
        windows.AddWindow(window);
        settingsWindow = new ModuleSettingsWindow("Housing Companion settings", "HousingCompanionSettings", configuration, DrawSettingsWindow);
        windows.AddWindow(settingsWindow);

        Services.Commands.AddHandler(Command, new CommandInfo(OnCommand) {
            HelpMessage = "Open the Housing Companion. Add a tab name to jump to it, such as \"/housing lottery\".",
        });
    }

    public override void Disable() {
        Services.Commands.RemoveHandler(Command);
        if (window is not null) windows?.RemoveWindow(window);
        if (settingsWindow is not null) windows?.RemoveWindow(settingsWindow);
        settingsWindow = null;
        watcher?.Dispose();
        paissa?.Dispose();
        store?.Dispose();

        window = null;
        watcher = null;
        paissa = null;
        store = null;
        windows = null;
        configuration = null;
    }

    /// <summary>The settings window's contents.</summary>
    private void DrawSettingsWindow() {
        if (configuration is null) return;
        var s = configuration.HousingCompanion;
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;


        var summary = s.LoginSummary;
        if (ImGui.Checkbox("Sum up what needs doing when I log in", ref summary)) {
            s.LoginSummary = summary;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Lottery");

        var hunting = s.LotteryHunting;
        if (ImGui.Checkbox("I'm looking for a plot: tell me when entries open and before they close", ref hunting)) {
            s.LotteryHunting = hunting;
            changed = true;
        }
        if (s.LotteryHunting) {
            var hours = s.EntryReminderHours;
            ImGui.SetNextItemWidth(120 * scale);
            if (ImGui.InputInt("Hours before entries close to remind me", ref hours, 1)) {
                s.EntryReminderHours = Math.Clamp(hours, 1, 96);
                changed = true;
            }
        }

        var results = s.ResultsAlerts;
        if (ImGui.Checkbox("Tell me when the results for my entries are out", ref results)) {
            s.ResultsAlerts = results;
            changed = true;
        }

        var claim = s.ClaimReminderHours;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.InputInt("Hours before the results period ends to remind me to claim a plot I won", ref claim, 1)) {
            s.ClaimReminderHours = Math.Clamp(claim, 1, 96);
            changed = true;
        }

        var auto = s.PaissaAutoRefresh;
        if (ImGui.Checkbox("Fetch entry counts for my entries from PaissaDB every so often", ref auto)) {
            s.PaissaAutoRefresh = auto;
            changed = true;
        }
        ImGui.TextDisabled("Only asks PaissaDB for the worlds you entered on. Off: only when you press Check PaissaDB.");

        ImGui.Spacing();
        ImGui.TextDisabled("Estates");

        var demolition = s.DemolitionDays;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.InputInt("Days without a visit before an estate is demolished", ref demolition, 1)) {
            s.DemolitionDays = Math.Clamp(demolition, 1, 365);
            changed = true;
        }

        var warn = s.DemolitionWarnDays;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.InputInt("Days since my last visit to start warning me (0 = off)", ref warn, 1)) {
            s.DemolitionWarnDays = Math.Clamp(warn, 0, s.DemolitionDays);
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Garden");

        var tend = s.TendHours;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.InputInt("Hours between tendings", ref tend, 1)) {
            s.TendHours = Math.Clamp(tend, 1, 72);
            changed = true;
        }

        var tendMinutes = s.TendReminderMinutes;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.InputInt("Minutes before tending is due to remind me (0 = off)", ref tendMinutes, 15)) {
            s.TendReminderMinutes = Math.Clamp(tendMinutes, 0, 24 * 60);
            changed = true;
        }

        var harvest = s.HarvestAlerts;
        if (ImGui.Checkbox("Tell me when a crop is ready to harvest", ref harvest)) {
            s.HarvestAlerts = harvest;
            changed = true;
        }

        ImGui.Spacing();
        var sound = s.AlertSound;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.Combo("Reminder sound", ref sound, SoundNames, SoundNames.Length)) {
            s.AlertSound = sound;
            changed = true;
            watcher?.PlayAlertSound();
        }

        if (changed) configuration.Save();
    }

    private void OnCommand(string command, string args) {
        if (window is null) return;
        var tab = args.Trim();
        if (tab.Length == 0 && window.IsOpen) window.IsOpen = false;
        else window.Open(tab.Length == 0 ? null : tab);
    }
}
