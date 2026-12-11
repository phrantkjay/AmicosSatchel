using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AmicosSatchel.Windows;

// Minimising the satchel: instead of ImGui's collapse, the window animates into a pill or a
// bubble (the style is picked in the satchel's settings) and springs back open when clicked.
//
// While it animates or is minimised the window has no frame of its own: this code places and
// sizes it every frame and draws the rounded shape itself. Its saved size and place are left
// alone (NoSavedSettings), so the game remembers the full window, never the pill.
public sealed partial class SatchelWindow {
    private enum Phase { Open, Closing, Closed, Opening }

    private const float PillHeight = 30f;
    private const float BubbleSize = 34f;
    private const float GlowPad = 6f;
    // The pill's face, left to right: padding, icon, gap, name, gap, count chip, padding.
    private const float PillPadLeft = 4f, PillIcon = 22f, PillGap = 6f, PillNameGap = 8f, PillPadRight = 8f, ChipPad = 7f;

    private readonly Stopwatch clock = new();
    private Phase phase = Phase.Open;
    private SatchelMinimizeStyle animStyle;      // the style this minimise started with
    private Vector2 openPos, openSize;            // the full window, kept up to date while open
    private Vector2 pillPos, pillSize;            // where the pill or bubble sits, and its size
    private float openRounding;
    private bool dragged;
    private TitleBarButton? minimizeButton;
    private WindowSizeConstraints? savedConstraints;
    private Vector2? savedSize;          // the window's Size setting, cleared while it's minimised
    private bool takenOver;              // whether the size and limits above are cleared right now

    /// <summary>How far along each part of the animation is, worked out each frame.</summary>
    private readonly record struct Frame(Vector2 Pos, Vector2 Size, float Radius, float ContentAlpha, float FaceAlpha, bool Chrome, bool Done);

    private Frame frame;

    private void SetUpMinimize() {
        minimizeButton = new TitleBarButton {
            Icon = FontAwesomeIcon.WindowMinimize,
            IconOffset = new Vector2(1.5f, 0),
            Click = _ => Minimize(),
            ShowTooltip = () => ImGui.SetTooltip("Minimise"),
            Priority = -1,
        };
    }

    /// <summary>/satchel and the plugin installer's buttons: open a minimised satchel, otherwise toggle it.</summary>
    public void ToggleOrRestore() {
        if (IsOpen && phase is Phase.Closed or Phase.Closing) Restore();
        else Toggle();
    }

    public override void OnClose() {
        // Closing while minimised: next time it opens as the full window.
        if (phase == Phase.Open) return;
        FinishOpen();
        putBack = true;
    }

    private bool putBack; // put the window back to its full place and size on the next frame

    private bool AnimationsOn => configuration.AnimateWindow;

    private void Minimize() {
        if (phase != Phase.Open) return;
        var scale = ImGuiHelpers.GlobalScale;
        animStyle = configuration.MinimizeStyle;
        openRounding = theme.WindowRounding * scale;

        if (animStyle == SatchelMinimizeStyle.Bubble) {
            pillSize = new Vector2(BubbleSize + GlowPad * 2) * scale;
            pillPos = openPos;
        } else {
            pillSize = new Vector2(PillWidth(scale), PillHeight * scale);
            pillPos = openPos;
            if (animStyle == SatchelMinimizeStyle.Corner) {
                var viewport = ImGui.GetMainViewport();
                pillPos = viewport.WorkPos + new Vector2(viewport.WorkSize.X - pillSize.X - 16 * scale, 16 * scale);
            }
        }

        // Somewhere the player dragged it before wins, kept on screen in case the resolution changed.
        if (configuration.MinimizedPosition is { } saved) pillPos = ClampToScreen(saved, pillSize);

        phase = Phase.Closing;
        clock.Restart();
    }

    private void Restore() {
        if (phase is Phase.Open or Phase.Opening) return;
        // The window opens back where it was; the pill or bubble keeps its own spot for next time.
        openPos = ClampToScreen(openPos, openSize);
        phase = Phase.Opening;
        clock.Restart();
    }

    private void FinishOpen() {
        phase = Phase.Open;
        clock.Reset();
        Flags &= ~(ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar |
                   ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                   ImGuiWindowFlags.NoMove);
        if (takenOver) {
            SizeConstraints = savedConstraints;
            Size = savedSize;
            savedConstraints = null;
            savedSize = null;
            takenOver = false;
        }
    }

    /// <summary>Called first thing in PreDraw: sets up the window for this frame of the animation.</summary>
    private void PrepareMinimize() {
        // The minimise button, or ImGui's collapse arrow for the Classic style.
        var classic = configuration.MinimizeStyle == SatchelMinimizeStyle.Classic && phase == Phase.Open;
        if (classic) Flags &= ~ImGuiWindowFlags.NoCollapse;
        else Flags |= ImGuiWindowFlags.NoCollapse;
        if (minimizeButton is not null) {
            var listed = TitleBarButtons.Contains(minimizeButton);
            if (!classic && !listed) TitleBarButtons.Insert(0, minimizeButton);
            else if (classic && listed) TitleBarButtons.Remove(minimizeButton);
        }

        if (phase == Phase.Open) {
            if (putBack) {
                ImGui.SetNextWindowPos(openPos, ImGuiCond.Always);
                ImGui.SetNextWindowSize(openSize, ImGuiCond.Always);
                putBack = false;
            }
            return;
        }

        frame = Evaluate(clock.Elapsed.TotalMilliseconds);
        if (frame.Done) {
            if (phase == Phase.Closing) phase = Phase.Closed;
            else if (phase == Phase.Opening) {
                ImGui.SetNextWindowPos(openPos, ImGuiCond.Always);
                ImGui.SetNextWindowSize(openSize, ImGuiCond.Always);
                FinishOpen();
                return;
            }
            frame = Evaluate(double.MaxValue);
        }

        // Take over the window's place and size. Dalamud sets the window's Size and size limits every
        // frame, which would win over ours, so both are cleared until the window is open again.
        if (!takenOver) {
            savedConstraints = SizeConstraints;
            savedSize = Size;
            SizeConstraints = null;
            Size = null;
            takenOver = true;
        }
        ImGui.SetNextWindowPos(phase == Phase.Closed ? pillPos : frame.Pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(frame.Size, ImGuiCond.Always);

        const ImGuiWindowFlags frameless = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar |
                                           ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground |
                                           ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove;
        if (frame.Chrome) Flags = (Flags & ~frameless) | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
        else Flags |= frameless;
    }

    /// <summary>Extra styles for a frameless frame: no padding or border, so the drawn shape is the whole window.</summary>
    private IDisposable? PushFramelessStyle() {
        if (phase == Phase.Open || frame.Chrome) return null;
        return ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero)
            .Push(ImGuiStyleVar.WindowBorderSize, 0f)
            .Push(ImGuiStyleVar.WindowRounding, 0f)
            .Push(ImGuiStyleVar.WindowMinSize, Vector2.One);
    }

    /// <summary>
    /// Called at the start of Draw. Returns true when this code drew the window (the pill, the bubble
    /// or a shape mid-animation) and the normal contents should be skipped.
    /// </summary>
    private bool DrawMinimized(out float contentAlpha) {
        contentAlpha = 1f;
        if (phase == Phase.Open) {
            // Keep the full window's place and size, to animate from and come back to.
            openPos = ImGui.GetWindowPos();
            openSize = ImGui.GetWindowSize();
            return false;
        }
        if (frame.Chrome) {
            contentAlpha = frame.ContentAlpha;
            return false;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var drawList = ImGui.GetWindowDrawList();
        var bubble = animStyle == SatchelMinimizeStyle.Bubble;

        // The shape: a glow ring for the bubble, then the body and its gold edge.
        var bodyMin = pos;
        var bodyMax = pos + size;
        if (bubble) {
            var pad = MathF.Min(GlowPad * scale, size.X / 4);
            bodyMin += new Vector2(pad);
            bodyMax -= new Vector2(pad);
            var center = (bodyMin + bodyMax) / 2;
            var radius = (bodyMax.X - bodyMin.X) / 2;
            for (var i = 4; i >= 1; i--)
                drawList.AddCircleFilled(center, radius + i * pad / 4, ImGui.GetColorU32(theme.Accent with { W = 0.07f * frame.FaceAlpha }));
        }
        var rounding = MathF.Min(frame.Radius, MathF.Min(bodyMax.X - bodyMin.X, bodyMax.Y - bodyMin.Y) / 2);
        drawList.AddRectFilled(bodyMin, bodyMax, ImGui.GetColorU32(theme.WindowBg with { W = MathF.Max(theme.WindowBg.W, 0.94f) }), rounding);
        drawList.AddRect(bodyMin, bodyMax, ImGui.GetColorU32(theme.Border), rounding, ImDrawFlags.None, MathF.Max(1f, 1.5f * scale));

        if (frame.FaceAlpha > 0) DrawFace(drawList, bodyMin, bodyMax, frame.FaceAlpha, bubble, scale);

        // Minimised: click to open, drag to move.
        if (phase == Phase.Closed) {
            ImGui.SetCursorScreenPos(pos);
            ImGui.InvisibleButton("##Minimized", size);
            if (ImGui.IsItemActivated()) dragged = false;
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 3f)) {
                dragged = true;
                pillPos += ImGui.GetIO().MouseDelta;
            }
            if (ImGui.IsItemDeactivated()) {
                if (!dragged) Restore();
                else {
                    // Remember where it was put, for every minimise from now on.
                    configuration.MinimizedPosition = pillPos;
                    configuration.Save();
                }
            }
            if (ImGui.IsItemHovered() && !ImGui.IsItemActive())
                ImGui.SetTooltip(bubble ? $"{Title}\nClick to open, drag to move" : "Click to open, drag to move");
        }
        return true;
    }

    /// <summary>The pill's face (icon, name, how many are on) or the bubble's icon.</summary>
    private void DrawFace(ImDrawListPtr drawList, Vector2 min, Vector2 max, float alpha, bool bubble, float scale) {
        var icon = Services.Textures.GetFromFile(iconPath).GetWrapOrEmpty();
        var height = max.Y - min.Y;
        var tint = ImGui.GetColorU32(new Vector4(1, 1, 1, alpha));

        if (bubble) {
            var iconSize = (max.X - min.X) * 0.72f;
            var iconMin = (min + max) / 2 - new Vector2(iconSize / 2);
            drawList.AddImage(icon.Handle, iconMin, iconMin + new Vector2(iconSize), Vector2.Zero, Vector2.One, tint);
            return;
        }

        drawList.PushClipRect(min, max, true);
        var x = min.X + PillPadLeft * scale;
        var imageSize = MathF.Min(PillIcon * scale, height - 6 * scale);
        drawList.AddImage(icon.Handle, new Vector2(x, min.Y + (height - imageSize) / 2), new Vector2(x + imageSize, min.Y + (height + imageSize) / 2),
            Vector2.Zero, Vector2.One, tint);
        x += imageSize + PillGap * scale;

        {
            var nameSize = ImGui.CalcTextSize(Title);
            drawList.AddText(new Vector2(x, min.Y + (height - nameSize.Y) / 2), ImGui.GetColorU32(theme.Heading with { W = alpha }), Title);
            x += nameSize.X + PillNameGap * scale;
        }

        var count = OnCountText();
        var textSize = ImGui.CalcTextSize(count);
        var chipMin = new Vector2(x, min.Y + (height - textSize.Y) / 2 - 1 * scale);
        var chipMax = chipMin + textSize + new Vector2(ChipPad * 2 * scale, 2 * scale);
        drawList.AddRectFilled(chipMin, chipMax, ImGui.GetColorU32(theme.ChipBg with { W = theme.ChipBg.W * alpha }), (chipMax.Y - chipMin.Y) / 2);
        drawList.AddText(chipMin + new Vector2(ChipPad * scale, 1 * scale), ImGui.GetColorU32(theme.ChipText with { W = alpha }), count);
        drawList.PopClipRect();
    }

    private string OnCountText() => $"{modules.Modules.Count(modules.IsEnabled)} of {modules.Modules.Count} on";

    private float PillWidth(float scale) {
        var nameWidth = ImGui.CalcTextSize(Title).X;
        var chipWidth = ImGui.CalcTextSize(OnCountText()).X + ChipPad * 2 * scale;
        return (PillPadLeft + PillIcon + PillGap + PillNameGap + PillPadRight) * scale + nameWidth + chipWidth;
    }

    private static Vector2 ClampToScreen(Vector2 pos, Vector2 size) {
        var viewport = ImGui.GetMainViewport();
        var min = viewport.WorkPos;
        var max = viewport.WorkPos + viewport.WorkSize - size;
        return Vector2.Clamp(pos, min, Vector2.Max(min, max));
    }

    // ---- The timelines ----

    /// <summary>Where the window is <paramref name="ms"/> milliseconds into closing or opening, for the chosen style.</summary>
    private Frame Evaluate(double ms) {
        var speed = AnimationsOn ? 1.0 : 0.0;
        var t = speed == 0 ? double.MaxValue : ms;
        var titleHeight = ImGui.GetFrameHeight();
        var pillRadius = MathF.Min(pillSize.X, pillSize.Y) / 2;
        var open = new Box(openPos, openSize, openRounding);
        var pill = new Box(pillPos, pillSize, pillRadius);
        var pillHere = pill with { Pos = animStyle == SatchelMinimizeStyle.Corner ? openPos : pillPos };

        if (phase == Phase.Closing) {
            // 1. The contents fade out in the full window.
            const double fade = 120;
            if (t < fade) return Chrome(open, 1 - (float)(t / fade));
            t -= fade;

            switch (animStyle) {
                case SatchelMinimizeStyle.Fold: {
                    // 2. Fold up into the title bar, 3. round off into the pill.
                    var folded = open with { Size = new Vector2(openSize.X, titleHeight) };
                    if (t < 220) return Shape(Lerp(open, folded, EaseInOut(t / 220)), 0);
                    t -= 220;
                    return Morph(folded, pill, t, 320);
                }
                case SatchelMinimizeStyle.Corner: {
                    // 2. Become the pill where the window was, 3. glide to the corner.
                    if (t < 320) return Morph(open, pillHere, t, 320, done: false);
                    t -= 320;
                    var glide = EaseInOut(Math.Min(1, t / 420));
                    return Shape(Lerp(pillHere, pill, glide), 1, t >= 420);
                }
                default:
                    // 2. Spring into the pill (or bubble).
                    return Morph(open, pill, t, 380);
            }
        }

        if (phase == Phase.Opening) {
            // The face fades while the shape springs back; the contents fade in once it's full size.
            var openFull = open;
            double shapeTime;
            Frame? early = null;
            switch (animStyle) {
                case SatchelMinimizeStyle.Fold: {
                    var folded = open with { Size = new Vector2(openSize.X, titleHeight) };
                    if (t < 260) early = Shape(Lerp(pill, folded, EaseInOut(t / 260)), Fade(t, 100));
                    else if (t < 260 + 380) early = Shape(Lerp(folded, openFull, Spring((t - 260) / 380)), 0);
                    shapeTime = 640;
                    break;
                }
                case SatchelMinimizeStyle.Corner: {
                    if (t < 380) early = Shape(Lerp(pill, pillHere, EaseInOut(t / 380)), 1);
                    else if (t < 380 + 380) early = Shape(Lerp(pillHere, openFull, Spring((t - 380) / 380)), Fade(t - 380, 100));
                    shapeTime = 760;
                    break;
                }
                default:
                    if (t < 380) early = Shape(Lerp(pill, openFull, Spring(t / 380)), Fade(t, 100));
                    shapeTime = 380;
                    break;
            }
            if (early is { } f) return f;
            t -= shapeTime;
            const double fadeIn = 180;
            return t < fadeIn ? Chrome(open, (float)(t / fadeIn)) : Chrome(open, 1) with { Done = true };
        }

        // Closed: the finished pill or bubble.
        return Shape(pill, 1, true);
    }

    private readonly record struct Box(Vector2 Pos, Vector2 Size, float Radius);

    private static Frame Chrome(Box s, float contentAlpha) => new(s.Pos, s.Size, s.Radius, contentAlpha, 0, true, false);

    private static Frame Shape(Box s, float faceAlpha, bool done = false) =>
        new(s.Pos, Vector2.Max(s.Size, new Vector2(4)), s.Radius, 0, faceAlpha, false, done);

    /// <summary>Springs from one shape to another, with the face fading in near the end.</summary>
    private static Frame Morph(Box from, Box to, double t, double duration, bool done = true) {
        var p = Math.Min(1, t / duration);
        return Shape(Lerp(from, to, Spring(p)), (float)Math.Clamp((p - 0.55) / 0.45, 0, 1), done && p >= 1);
    }

    private static float Fade(double t, double duration) => (float)Math.Clamp(1 - t / duration, 0, 1);

    private static Box Lerp(Box a, Box b, double t) {
        var f = (float)t;
        return new Box(Vector2.Lerp(a.Pos, b.Pos, f), Vector2.Lerp(a.Size, b.Size, f), a.Radius + (b.Radius - a.Radius) * Math.Clamp(f, 0, 1));
    }

    /// <summary>Ease-out with a small overshoot, so the shape settles with a little bounce.</summary>
    private static double Spring(double t) {
        t = Math.Clamp(t, 0, 1);
        const double s = 1.25, c = s + 1;
        return 1 + c * Math.Pow(t - 1, 3) + s * Math.Pow(t - 1, 2);
    }

    private static double EaseInOut(double t) {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }
}
