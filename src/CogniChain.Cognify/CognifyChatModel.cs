using Cognify.Core;
using CogniChain.Core;

namespace CogniChain.Cognify;

/// <summary>Options tuning how a <see cref="CognifyChatModel"/> drives its Mind.</summary>
public sealed class CognifyChatOptions
{
    /// <summary>When true, earlier conversation turns are rendered into the stimulus text.</summary>
    public bool IncludeHistory { get; set; } = true;

    /// <summary>When true, the Mind's chain-of-thought steps are attached to result metadata.</summary>
    public bool ExposeChainOfThought { get; set; } = true;

    /// <summary>Salience of the stimulus (0..1).</summary>
    public double StimulusIntensity { get; set; } = 0.6;

    /// <summary>Maximum history turns rendered into the stimulus.</summary>
    public int MaxHistoryTurns { get; set; } = 6;
}

/// <summary>
/// A CogniChain chat model backed by a live offline <see cref="Mind"/> — no API
/// keys, no network. Every reply carries the mind's confidence, chain of
/// thought and emotional/recall context as metadata.
/// </summary>
public sealed class CognifyChatModel : ChatModelBase
{
    private readonly Mind _mind;
    private readonly CognifyChatOptions _options;

    /// <summary>Creates a model over the given mind.</summary>
    public CognifyChatModel(Mind mind, CognifyChatOptions? options = null)
    {
        _mind = mind ?? throw new ArgumentNullException(nameof(mind));
        _options = options ?? new CognifyChatOptions();
    }

    /// <summary>The wrapped mind.</summary>
    public Mind Mind => _mind;

    /// <inheritdoc />
    public override string ModelName => $"cognify:{_mind.Name}";

    /// <inheritdoc />
    protected override async Task<ChatResult> GenerateCoreAsync(
        ChatRequest request, RunnableConfig? config, CancellationToken cancellationToken)
    {
        var stimulus = BuildStimulus(request);
        var response = await _mind.ProcessAsync(
            new Stimulus(stimulus, StimulusKind.Text, _options.StimulusIntensity),
            cancellationToken);

        var metadata = new Dictionary<string, object?>
        {
            ["cognify.confidence"] = response.Confidence,
            ["cognify.style"] = response.StyleName,
            ["cognify.cycle"] = response.CycleNumber,
            ["cognify.elapsed_ms"] = response.ProcessingTime.TotalMilliseconds,
            ["cognify.recalled_memories"] = response.RecalledMemories.Count,
        };

        if (_options.ExposeChainOfThought && response.Chain is { } chain)
        {
            metadata["cognify.chain_of_thought"] = chain.Steps
                .Select(s => $"{s.Phase}: {s.Text}")
                .ToArray();
        }

        return new ChatResult(
            ChatMessage.Assistant(response.Content),
            usage: null,
            finishReason: "stop",
            metadata: metadata);
    }

    /// <summary>Rewards the last response — feeds Cognify's reinforcement learning.</summary>
    public void Reinforce(double reward) => _mind.Reinforce(reward);

    /// <summary>Teaches the mind a fact.</summary>
    public int Teach(string fact) => _mind.Teach(fact);

    private string BuildStimulus(ChatRequest request)
    {
        var lastUser = request.LastMessageOf(ChatRole.User);
        var question = lastUser?.Content ?? request.ToTranscript();

        if (!_options.IncludeHistory) return question;

        var priorTurns = request.Messages
            .Where(m => m.Role is ChatRole.User or ChatRole.Assistant)
            .Where(m => !ReferenceEquals(m, lastUser))
            .TakeLast(_options.MaxHistoryTurns)
            .ToList();
        if (priorTurns.Count == 0) return question;

        var history = string.Join("\n", priorTurns.Select(m =>
            $"{(m.Role == ChatRole.User ? "User" : "You")}: {m.Content}"));
        return $"Earlier conversation:\n{history}\n\nNow they say: {question}";
    }
}
