using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AmicosSatchel.Modules.HousingCompanion.Data;

namespace AmicosSatchel.Modules.HousingCompanion.Game;

/// <summary>An open plot as PaissaDB lists it. Ward and plot count from 1, as shown in game.</summary>
public sealed record PaissaPlot(
    uint DistrictId, int Ward, int Plot, PlotSize Size, long Price, int? Entries, int? Phase, DateTime? PhaseUntilUtc, DateTime UpdatedUtc);

/// <summary>Every open plot PaissaDB knows on one world.</summary>
public sealed record PaissaWorld(uint WorldId, DateTime FetchedUtc, List<PaissaPlot> Plots);

/// <summary>
/// Reads open plots and lottery entry counts from PaissaDB, the database behind PaissaHouse.
/// Only asks when told to, at most once every few minutes per world, and backs off if PaissaDB says
/// it's busy. Sends nothing but the world's id.
/// </summary>
public sealed class PaissaClient : IDisposable {
    /// <summary>PaissaDB's phase number for plots taking entries.</summary>
    public const int EntryPhase = 1;

    private const string BaseUrl = "https://paissadb.zhu.codes";
    private static readonly TimeSpan MinimumGap = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan BusyBackoff = TimeSpan.FromMinutes(30);

    private readonly HttpClient http;
    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentQueue<PaissaWorld> results = new();
    private readonly Dictionary<uint, DateTime> lastAsked = [];
    private DateTime blockedUntil;
    private int pending;

    public PaissaClient() {
        http = new HttpClient { BaseAddress = new Uri(BaseUrl), Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AmicosSatchel/1.0 (FFXIV Dalamud plugin)");
    }

    /// <summary>Whether a request is under way.</summary>
    public bool Busy => Volatile.Read(ref pending) > 0;

    /// <summary>Why the last request failed, or null if it worked.</summary>
    public string? LastError { get; private set; }

    /// <summary>When PaissaDB last answered.</summary>
    public DateTime? LastAnsweredUtc { get; private set; }

    /// <summary>When the world can next be asked about, or null if it can be asked now.</summary>
    public DateTime? NextAllowedUtc(uint worldId) {
        var now = DateTime.UtcNow;
        var next = blockedUntil;
        if (lastAsked.TryGetValue(worldId, out var asked) && asked + MinimumGap > next) next = asked + MinimumGap;
        return next > now ? next : null;
    }

    /// <summary>Asks PaissaDB about <paramref name="worldId"/> unless it was asked recently. True if a request went out.</summary>
    public bool Request(uint worldId) {
        if (worldId == 0 || NextAllowedUtc(worldId) is not null) return false;
        lastAsked[worldId] = DateTime.UtcNow;
        Interlocked.Increment(ref pending);
        _ = Task.Run(() => Fetch(worldId, stopping.Token));
        return true;
    }

    /// <summary>A finished answer, if one has come in. Call from the framework thread.</summary>
    public bool TryTake(out PaissaWorld world) => results.TryDequeue(out world!);

    public void Dispose() {
        stopping.Cancel();
        http.Dispose();
        stopping.Dispose();
    }

    private async Task Fetch(uint worldId, CancellationToken token) {
        try {
            using var response = await http.GetAsync($"/worlds/{worldId}", token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) {
                blockedUntil = DateTime.UtcNow + BusyBackoff;
                LastError = "PaissaDB is busy; trying again later.";
                return;
            }
            response.EnsureSuccessStatusCode();

            await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: token).ConfigureAwait(false);
            results.Enqueue(new PaissaWorld(worldId, DateTime.UtcNow, Parse(json.RootElement)));
            LastAnsweredUtc = DateTime.UtcNow;
            LastError = null;
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            // Shutting down.
        } catch (Exception e) {
            LastError = "Couldn't reach PaissaDB.";
            Services.Log.Warning(e, $"[Housing Companion] PaissaDB request for world {worldId} failed.");
        } finally {
            Interlocked.Decrement(ref pending);
        }
    }

    private static List<PaissaPlot> Parse(JsonElement world) {
        var plots = new List<PaissaPlot>();
        if (!world.TryGetProperty("districts", out var districts) || districts.ValueKind != JsonValueKind.Array) return plots;

        foreach (var district in districts.EnumerateArray()) {
            if (!district.TryGetProperty("open_plots", out var open) || open.ValueKind != JsonValueKind.Array) continue;
            foreach (var p in open.EnumerateArray()) {
                if (Int(p, "district_id") is not { } districtId || Int(p, "ward_number") is not { } ward || Int(p, "plot_number") is not { } plot) continue;
                plots.Add(new PaissaPlot(
                    (uint)districtId,
                    // PaissaDB counts wards and plots from 0.
                    ward + 1,
                    plot + 1,
                    Int(p, "size") switch { 0 => PlotSize.Small, 1 => PlotSize.Medium, _ => PlotSize.Large },
                    Long(p, "price") ?? 0,
                    Int(p, "lotto_entries"),
                    Int(p, "lotto_phase"),
                    Long(p, "lotto_phase_until") is { } until ? DateTimeOffset.FromUnixTimeSeconds(until).UtcDateTime : null,
                    Double(p, "last_updated_time") is { } updated ? DateTimeOffset.FromUnixTimeMilliseconds((long)(updated * 1000)).UtcDateTime : DateTime.UtcNow));
            }
        }
        return plots;
    }

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var i) ? i : null;

    private static double? Double(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
