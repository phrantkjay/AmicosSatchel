namespace AmicosSatchel.Windows;

/// <summary>
/// Saved choice of what the satchel window turns into when it's minimised.
/// </summary>
public enum SatchelMinimizeStyle {
    /// <summary>Springs into a rounded pill with the icon, name and how many features are on.</summary>
    Pill,

    /// <summary>Shrinks into a round, glowing bubble with just the icon.</summary>
    Bubble,

    /// <summary>Folds up into its title bar, then rounds off into the pill.</summary>
    Fold,

    /// <summary>Becomes the pill and glides to the top-right corner of the screen.</summary>
    Corner,

    /// <summary>ImGui's own collapse: the window snaps to its title bar.</summary>
    Classic,
}
