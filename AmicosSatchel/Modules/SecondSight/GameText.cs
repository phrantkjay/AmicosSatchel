using System;
using System.Runtime.InteropServices;
using Dalamud;
using FFXIVClientStructs.FFXIV.Client.System.String;
using Lumina.Text.ReadOnly;

namespace AmicosSatchel.Modules.SecondSight;

/// <summary>
/// Reads the game's strings without trusting their pointers. A pointer the game has since freed
/// can't be told from a good one, and following it crashes the game with an error .NET can't
/// catch. So the bytes are copied out through the operating system (Dalamud's SafeMemory), which
/// reports unreadable memory as a failure instead; only the copy is ever looked at.
/// </summary>
internal static unsafe class GameText {
    // Anything longer is not a name; treat it as junk rather than read it.
    private const int MaxLength = 512;
    private const int PageSize = 4096;

    // The fields at the start of Utf8String, up to and including StringLength.
    private const int HeaderSize = 0x20;

    /// <summary>Plain text of a string the game owns elsewhere, or "" if it's missing or unreadable.</summary>
    public static string Read(Utf8String* text) {
        if (text == null || !SafeMemory.ReadBytes((nint)text, HeaderSize, out var header) || header.Length < HeaderSize)
            return "";
        return Read(
            (byte*)MemoryMarshal.Read<nint>(header),                // StringPtr, 0x00
            MemoryMarshal.Read<long>(header.AsSpan(0x10)),          // BufUsed
            MemoryMarshal.Read<long>(header.AsSpan(0x18)));         // StringLength
    }

    /// <summary>Plain text of a string held inside a structure that is itself known to be valid.</summary>
    public static string Read(in Utf8String text) => Read(text.StringPtr.Value, text.BufUsed, text.StringLength);

    /// <summary>Plain text of a null-terminated string, or "" if it's missing or unreadable.</summary>
    public static string Read(byte* text) => Copy(text, MaxLength) is { } bytes ? Parse(bytes) : "";

    // Some markers (seen in PvP) have a length but a null text pointer. Utf8String.AsSpan() takes
    // its length from bufUsed (which counts the terminator), not stringLength, which the game's
    // UI text leaves at 0; stringLength only rules out junk.
    private static string Read(byte* text, long bufUsed, long stringLength)
        => stringLength is < 0 or > MaxLength || bufUsed is <= 1 or > MaxLength + 1
            ? ""
            : Copy(text, (int)bufUsed - 1) is { } bytes ? Parse(bytes) : "";

    /// <summary>Copies up to <paramref name="length"/> bytes, stopping at a terminator. Null if unreadable.</summary>
    private static byte[]? Copy(byte* text, int length) {
        if (text == null)
            return null;

        // Stop at the end of the memory page first: what follows may not be readable, or needed.
        var first = Math.Min(length, PageSize - (int)((nuint)text % PageSize));
        if (!SafeMemory.ReadBytes((nint)text, first, out var bytes))
            return null;
        var end = Array.IndexOf(bytes, (byte)0);
        if (end >= 0)
            return bytes[..end];
        if (first == length)
            return bytes;

        if (!SafeMemory.ReadBytes((nint)text + first, length - first, out var rest))
            return null;
        end = Array.IndexOf(rest, (byte)0);
        return [.. bytes, .. end >= 0 ? rest[..end] : rest];
    }

    private static string Parse(byte[] bytes) {
        if (bytes.Length == 0)
            return "";
        try {
            // Not Dalamud's SeString: it looks some codes up in game data, and can stall on junk.
            return new ReadOnlySeStringSpan(bytes).ExtractText();
        } catch (Exception) {
            return ""; // readable, but not text: the game has reused that memory for something else
        }
    }
}
