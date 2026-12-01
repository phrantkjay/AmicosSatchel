// Written by publish-second-sight.ps1 in the XIV Map Project folder. Run that script after
// changing the map app; don't edit these values by hand.

namespace AmicosSatchel.Modules.SecondSight;

/// <summary>The Amico's Second Sight build this version of the satchel downloads.</summary>
internal static class AppRelease {
    /// <summary>GitHub account that hosts the release. Empty until the app is first published.</summary>
    public const string Owner = "phrantkjay";
    public const string Repository = "AmicosSatchel";
    public const string Tag = "second-sight-2026.12.01-1717";
    public const string FileName = "AmicosSecondSight.exe";

    /// <summary>SHA-256 of the exe, as lowercase hex. A download that doesn't match is thrown away.</summary>
    public const string Sha256 = "f63cf7d2fde706a64b253e04bf4f60b1d2b0f62b8d36865ad26bc6b090f3a82a";

    public const long SizeBytes = 78803050;

    /// <summary>The message format (XIVMap.Shared Protocol.Version) this build of the map speaks.</summary>
    public const int ProtocolVersion = 18;

    public static bool IsPublished => Owner.Length > 0 && Tag.Length > 0 && Sha256.Length == 64;

    public static string DownloadUrl => $"https://github.com/{Owner}/{Repository}/releases/download/{Tag}/{FileName}";
}
