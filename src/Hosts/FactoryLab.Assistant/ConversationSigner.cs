using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FactoryLab.Contracts.Api;
using Microsoft.Extensions.Options;

namespace FactoryLab.Assistant;

/// <summary>
/// Signs the assistant replies this host produces, so a caller cannot slip forged "assistant" turns into the
/// conversation it sends back (the host stays stateless: the caller keeps the history).
/// Signatures form a chain: each one covers the previous signature plus every message since it, so it vouches for
/// the whole conversation up to that reply. Editing, dropping or reordering any earlier message breaks the chain.
/// </summary>
public sealed class ConversationSigner
{
    public const int MinKeyBytes = 32;

    private readonly byte[] _key;

    public ConversationSigner(IOptions<AssistantOptions> options, ILogger<ConversationSigner> logger)
    {
        var configured = options.Value.SigningKey;
        if (string.IsNullOrWhiteSpace(configured))
        {
            _key = RandomNumberGenerator.GetBytes(MinKeyBytes);
            logger.LogInformation("Assistant:SigningKey is not set; using a random key, so conversations end when this process restarts.");
        }
        else
        {
            _key = Encoding.UTF8.GetBytes(configured);
            if (_key.Length < MinKeyBytes)
                throw new InvalidOperationException($"Assistant:SigningKey must be at least {MinKeyBytes} bytes.");
        }
    }

    internal ConversationSigner(byte[] key) => _key = key;

    /// <summary>True when every assistant message carries the signature this host gave it.</summary>
    public bool Verify(IReadOnlyList<AssistantChatMessage> messages)
    {
        string? previous = null;
        var start = 0;
        for (var i = 0; i < messages.Count; i++)
        {
            if (messages[i].Role != AssistantRoles.Assistant) continue;

            var expected = Sign(previous, messages.Skip(start).Take(i + 1 - start));
            if (messages[i].Signature is not { } actual ||
                !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(actual)))
                return false;

            previous = expected;
            start = i + 1;
        }
        return true;
    }

    /// <summary>Signature for <paramref name="reply"/> answering <paramref name="history"/> (already verified).</summary>
    public string SignReply(IReadOnlyList<AssistantChatMessage> history, string reply)
    {
        var last = -1;
        for (var i = history.Count - 1; i >= 0; i--)
        {
            if (history[i].Role == AssistantRoles.Assistant) { last = i; break; }
        }
        var previous = last < 0 ? null : history[last].Signature;
        return Sign(previous, history.Skip(last + 1).Append(new AssistantChatMessage(AssistantRoles.Assistant, reply)));
    }

    private string Sign(string? previous, IEnumerable<AssistantChatMessage> messages)
    {
        // Explicit JSON framing, so no choice of content can make two different conversations serialize alike.
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("previous", previous);
            json.WriteStartArray("messages");
            foreach (var m in messages)
            {
                json.WriteStartArray();
                json.WriteStringValue(m.Role);
                json.WriteStringValue(m.Content);
                json.WriteEndArray();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Base64Url.EncodeToString(HMACSHA256.HashData(_key, buffer.ToArray()));
    }
}
