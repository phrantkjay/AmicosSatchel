using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AmicosSatchel.Windows;

/// <summary>
/// A settings window for a module, in the satchel's theme, for modules whose settings are too long
/// for a drop-down on their card. The module supplies what goes inside.
/// </summary>
public sealed class ModuleSettingsWindow : Window {
    private readonly Configuration configuration;
    private readonly Action drawContent;
    private SatchelTheme theme = SatchelTheme.CrystalBoard;
    private IDisposable? pushedStyle;

    /// <param name="title">Shown in the title bar, such as "Second Sight settings".</param>
    /// <param name="id">Stable id, so the window keeps its place and size.</param>
    public ModuleSettingsWindow(string title, string id, Configuration configuration, Action drawContent)
        : base($"{title}##{id}") {
        this.configuration = configuration;
        this.drawContent = drawContent;

        Size = new Vector2(480, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints {
            MinimumSize = new Vector2(380, 260),
            MaximumSize = new Vector2(1000, 1400),
        };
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
        ImGui.PushTextWrapPos(0);
        drawContent();
        ImGui.PopTextWrapPos();
    }
}
