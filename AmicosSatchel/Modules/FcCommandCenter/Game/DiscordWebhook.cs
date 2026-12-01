using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AmicosSatchel.Modules.FcCommandCenter.Game;

/// <summary>
/// Posts text to a Discord channel through a webhook link an officer pasted in the settings.
/// Only runs when someone presses a Post button. Posts never ping anyone: mentions are switched off.
/// </summary>
public sealed class DiscordWebhook : IDisposable {
    /// <summary>Discord's limit for one message.</summary>
    private const int MessageLimit = 2000;

    private static readonly string[] Hosts = ["discord.com", "discordapp.com", "ptb.discord.com", "canary.discord.com"];

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly CancellationTokenSource stopping = new();
    private int sending;

    public DiscordWebhook() => http.DefaultRequestHeaders.UserAgent.ParseAdd("AmicosSatchel/1.0 (FFXIV Dalamud plugin)");

    /// <summary>Whether a post is on its way.</summary>
    public bool Busy => Volatile.Read(ref sending) > 0;

    /// <summary>What happened to the last post, for showing next to the button.</summary>
    public string Status { get; private set; } = "";

    /// <summary>Whether <paramref name="url"/> looks like a Discord webhook link.</summary>
    public static bool IsWebhook(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        Array.Exists(Hosts, h => string.Equals(uri.Host, h, StringComparison.OrdinalIgnoreCase)) &&
        uri.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal);

    /// <summary>Starts posting <paramref name="text"/>, split into several messages if it's long. False if it can't start.</summary>
    public bool Post(string url, string text, string what) {
        if (!IsWebhook(url)) {
            Status = "Add a Discord webhook link in the module's settings first.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(text) || Interlocked.CompareExchange(ref sending, 1, 0) != 0) return false;

        Status = $"Posting {what}…";
        _ = Task.Run(() => Send(url.Trim(), Split(text.Trim()), what, stopping.Token));
        return true;
    }

    public void Dispose() {
        stopping.Cancel();
        http.Dispose();
        stopping.Dispose();
    }

    private async Task Send(string url, List<string> messages, string what, CancellationToken token) {
        try {
            foreach (var message in messages) {
                var body = new { content = message, allowed_mentions = new { parse = Array.Empty<string>() } };
                using var response = await http.PostAsJsonAsync(url, body, token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) continue;

                Status = response.StatusCode switch {
                    HttpStatusCode.NotFound or HttpStatusCode.Unauthorized =>
                        "Discord didn't recognise the webhook link. It may have been deleted: make a new one and paste it in the settings.",
                    HttpStatusCode.TooManyRequests => "Discord asked to slow down. Try again in a minute.",
                    _ => $"Discord refused the post ({(int)response.StatusCode}).",
                };
                return;
            }
            Status = $"Posted {what} to Discord at {DateTime.Now:t}.";
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            Status = "Discord didn't answer in time. Try again.";
        } catch (HttpRequestException e) {
            Status = $"Couldn't reach Discord: {e.Message}";
        } catch (OperationCanceledException) {
            // Shutting down.
        } finally {
            Volatile.Write(ref sending, 0);
        }
    }

    /// <summary>Splits text into messages Discord accepts, breaking between lines where it can.</summary>
    private static List<string> Split(string text) {
        var messages = new List<string>();
        var current = new StringBuilder();

        foreach (var line in text.Split('\n')) {
            var piece = line;
            while (piece.Length > MessageLimit) {
                Flush();
                messages.Add(piece[..MessageLimit]);
                piece = piece[MessageLimit..];
            }
            if (current.Length + piece.Length + 1 > MessageLimit) Flush();
            if (current.Length > 0) current.Append('\n');
            current.Append(piece);
        }
        Flush();
        return messages;

        void Flush() {
            if (current.Length > 0 && current.ToString().Trim().Length > 0) messages.Add(current.ToString());
            current.Clear();
        }
    }
}
