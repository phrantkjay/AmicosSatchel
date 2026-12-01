using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmicosSatchel.Modules.HousingCompanion.Data;

/// <summary>
/// Loads and saves the Housing Companion's data: one JSON file in the plugin's config folder.
/// Changes are saved a moment after they happen, so typing doesn't write the file on every key.
/// </summary>
public sealed class CompanionStore : IDisposable {
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions Json = new() {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string path;
    private DateTime? saveDue;

    public CompanionStore(string configFolder) {
        var folder = Path.Combine(configFolder, "HousingCompanion");
        Directory.CreateDirectory(folder);
        path = Path.Combine(folder, "housing.json");
        Data = Load();
    }

    public CompanionData Data { get; }

    public void MarkChanged() => saveDue ??= DateTime.UtcNow + SaveDelay;

    /// <summary>Saves pending changes once their delay has passed. Call every frame or so.</summary>
    public void Tick() {
        if (saveDue is { } due && DateTime.UtcNow >= due) SaveNow();
    }

    public void SaveNow() {
        saveDue = null;
        var temp = path + ".tmp";
        try {
            File.WriteAllText(temp, JsonSerializer.Serialize(Data, Json));
            File.Move(temp, path, overwrite: true);
        } catch (Exception e) {
            Services.Log.Error(e, $"[Housing Companion] Couldn't save {path}.");
        }
    }

    public void Dispose() {
        if (saveDue is not null) SaveNow();
    }

    private CompanionData Load() {
        CompanionData? data = null;
        if (File.Exists(path)) {
            try {
                data = JsonSerializer.Deserialize<CompanionData>(File.ReadAllText(path), Json);
            } catch (Exception e) {
                // Keep the unreadable file so nothing is lost, and start fresh.
                Services.Log.Error(e, $"[Housing Companion] Couldn't read {path}; keeping it as .broken.");
                File.Copy(path, path + ".broken", overwrite: true);
            }
        }

        data ??= new CompanionData();
        data.Tidy();
        return data;
    }
}
