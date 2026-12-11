namespace AmicosSatchel.Windows;

/// <summary>
/// Saved choice of how the satchel window lays out its features.
/// </summary>
public enum SatchelView {
    /// <summary>One large card per feature with its picture, description and settings.</summary>
    Cards,

    /// <summary>One slim row per feature; the description shows on hover and the gear opens settings.</summary>
    Compact,

    /// <summary>A grid of tiles with large artwork; clicking one shows its details under the grid.</summary>
    Tiles,

    /// <summary>Feature names down the left, the chosen feature's details and settings on the right.</summary>
    Sidebar,
}
