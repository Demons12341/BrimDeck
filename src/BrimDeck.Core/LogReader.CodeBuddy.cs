using System.Buffers;
using System.Text.Json;

namespace BrimDeck.Core;

public sealed partial class LogReader
{
    // Craft 4.12.2 stores per-request totals in a mutable index, not in the CLI's transcripts.
    // Walk only Data/*/CodeBuddyIDE/*/history/*/*, never the adjacent auth or message trees.
    private static IEnumerable<FileInfo> CraftIndexes(string data)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        IEnumerable<DirectoryInfo> folders = [new(data)];
        foreach (var part in new[] { "*", "CodeBuddyIDE", "*", "history", "*", "*" })
            folders = folders.SelectMany(dir => dir.EnumerateDirectories(part, options));
        return folders.SelectMany(dir => dir.EnumerateFiles("index.json", options));
    }

    // Keep at most one request in the buffer. The much longer list of message references
    // preceding requests is consumed token by token.
    private static void ReadCraftIndex(string file, CacheItem item)
    {
        using var stream = SharedFile.Open(file);
        var buffer = ArrayPool<byte>.Shared.Rent(Chunk);
        int held = 0;
        var state = new JsonReaderState();
        bool requests = false;
        try
        {
            while (true)
            {
                int read = stream.Read(buffer.AsSpan(held));
                held += read;
                var reader = new Utf8JsonReader(buffer.AsSpan(0, held), read == 0, state);
                while (true)
                {
                    var before = reader;
                    if (!reader.Read()) break;
                    if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
                        requests = reader.ValueTextEquals("requests"u8);
                    if (!requests || reader.CurrentDepth != 2 || reader.TokenType != JsonTokenType.StartObject) continue;
                    if (!JsonDocument.TryParseValue(ref reader, out var request))
                    {
                        reader = before;
                        break;
                    }
                    using (request) AddCraftRequest(file, item, request.RootElement);
                }
                if (read == 0)
                {
                    if (reader.TokenType != JsonTokenType.EndObject) throw new JsonException();
                    break;
                }
                state = reader.CurrentState;
                int consumed = (int)reader.BytesConsumed;
                held -= consumed;
                buffer.AsSpan(consumed, held).CopyTo(buffer);
                if (held < buffer.Length) continue;
                if (held >= 1 << 20) throw new JsonException();
                var larger = ArrayPool<byte>.Shared.Rent(held * 2);
                buffer.CopyTo(larger, 0);
                ArrayPool<byte>.Shared.Return(buffer);
                buffer = larger;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void AddCraftRequest(string file, CacheItem item, JsonElement request)
    {
        var id = request.Get("id").Text();
        var usage = request.Get("usage");
        if (id.Length == 0 || usage.ValueKind != JsonValueKind.Object ||
            request.Get("startedAt").Date() is not { } time || time < item.Cutoff) return;
        long input = usage.Get("inputTokens").Count();
        long read = Math.Min(input, usage.Get("cacheTokens").Count());
        long write = Math.Min(input - read, usage.Get("cachedWriteTokens").Count());
        var model = CraftModel(Path.GetDirectoryName(file)!, request);
        Add(item, new("cb:craft:" + id, time, model, input - read - write, read, write, 0, usage.Get("outputTokens").Count()));
    }

    // Each message repeats the model in a JSON string named extra. Read just the first
    // available one, skipping the body and limiting the size of any individual message.
    private sealed record CraftMessage([property: System.Text.Json.Serialization.JsonPropertyName("extra")] string? Extra);

    private static string CraftModel(string folder, JsonElement request)
    {
        foreach (var message in request.Get("messages").Items().Take(3))
        {
            var id = message.Text();
            if (!Guid.TryParseExact(id, "N", out _)) continue;
            try
            {
                using var stream = SharedFile.Open(Path.Combine(folder, "messages", id + ".json"));
                if (stream.Length > 256 * 1024 || JsonSerializer.Deserialize<CraftMessage>(stream)?.Extra is not { } extra) continue;
                using var data = JsonDocument.Parse(extra);
                if (data.RootElement.Get("modelId").Text() is { Length: > 0 } model) return model;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return "unknown";
    }
}
