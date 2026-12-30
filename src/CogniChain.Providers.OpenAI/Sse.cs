using System.Runtime.CompilerServices;
using System.Text;

namespace CogniChain.Providers.OpenAI;

/// <summary>Minimal Server-Sent-Events reader for streaming chat completions.</summary>
internal static class Sse
{
    /// <summary>
    /// Yields the payload of every <c>data:</c> line in the stream.
    /// Callers treat the literal <c>[DONE]</c> payload as end-of-stream.
    /// </summary>
    public static async IAsyncEnumerable<string> ReadDataAsync(
        Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null) yield break;
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            yield return line.Length > 5 ? line[5..].TrimStart() : string.Empty;
        }
    }
}
