using System.IO;
using AmicosSatchel.Windows;
using Dalamud.Bindings.ImGui;
using StackAssist;
using StackAssist.Core.Commands;
using StackAssist.Core.Configuration;

namespace AmicosSatchel.Modules.StackAssist;

/// <summary>
/// StackAssist inside the satchel: bulk-opening reward containers with loot tracking. The code is
/// StackAssist's own (linked from the "Stack Assist" folder); this module only starts and stops it,
/// gives it a folder of its own and makes it follow the satchel's theme.
/// </summary>
public sealed class StackAssistModule : Module {
    private Configuration? configuration;
    private StackAssistHost? host;

    public override string Id => "StackAssist";
    public override string Name => "StackAssist";

    public override string Description =>
        "Open whole stacks of Venture Coffers, Materiel Containers and card packs from the inventory right-click menu, " +
        "one at a time and safely, and keep track of what they gave you: loot summaries, history and drop statistics.";

    public override string Category => "Inventory";
    public override string ImageFile => "stack-assist.png";
    // StackAssist keeps its settings in its own window, so the card just has buttons to open it.
    public override bool HasActions => true;
    public override bool HasSettingsWindow => true;

    public override void OpenSettingsWindow() => host?.OpenTab(MainTab.Settings);

    public override void Enable(ModuleContext context) {
        configuration = context.Configuration;
        var pluginInterface = Services.PluginInterface;
        pluginInterface.Create<StackAssistDalamud>();

        host = new StackAssistHost(new HostOptions(
            context.Windows,
            Path.Combine(pluginInterface.GetPluginConfigDirectory(), "StackAssist"),
            Path.Combine(pluginInterface.AssemblyLocation.DirectoryName!, "images", "modules", "stack-assist.png"),
            "Amico's Satchel",
            SatchelTheme));
    }

    public override void Disable() {
        host?.Dispose();
        host = null;
        configuration = null;
    }

    public override void DrawActions() {
        if (host is null) return;

        if (ImGui.Button("Open StackAssist")) host.ToggleMain();
        ImGui.SameLine();
        if (ImGui.Button("StackAssist settings")) host.OpenTab(MainTab.Settings);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Uses the satchel's theme. Its settings and history are kept apart from the standalone StackAssist plugin's.");
        ImGui.SameLine();
        ImGui.TextDisabled("or type /stackassist");
    }

    /// <summary>StackAssist has the same two themes as the satchel.</summary>
    private UiTheme SatchelTheme() =>
        configuration?.Theme == SatchelThemeId.WaxAndParchment ? UiTheme.WaxAndParchment : UiTheme.CrystalBoard;
}
