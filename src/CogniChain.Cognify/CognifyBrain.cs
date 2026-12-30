using Cognify.Core;
using CogniChain.Agents;
using CogniChain.Core;

namespace CogniChain.Cognify;

/// <summary>
/// Builds an offline Cognify brain pre-wired into the CogniChain world:
/// a <see cref="Mind"/> plus a <see cref="CognifyChatModel"/> adapter, with
/// CogniChain tools attached so the mind can call them during its cycles.
/// </summary>
public sealed class CognifyBrainBuilder
{
    private readonly MindBuilder _builder;
    private readonly string _name;
    private readonly List<ITool> _tools = new();
    private bool _manualOnlyTools;

    static CognifyBrainBuilder()
    {
        // Cognify ≥ round 33 ships the embeddings / multilingual / code ...
        // modules in the Cognify.Extension.Addons assembly and binds them to
        // MindBuilder via a factory registry. That registry is populated by
        // the addon assembly's [ModuleInitializer], which the CLR only runs
        // lazily on first use of the assembly — too late for the very first
        // Build() in a process (the mind would silently get a
        // "capability missing" placeholder instead of the real module).
        // RegisterModules() is public and idempotent, so call it up front.
        global::Cognify.AddonModuleCatalog.RegisterModules();
    }

    private CognifyBrainBuilder(string name, string? description)
    {
        _name = name;
        _builder = MindBuilder.Create(name).Describe(description ?? $"A focused agent brain named {name}.");
    }

    /// <summary>Starts building a brain.</summary>
    public static CognifyBrainBuilder Create(string name, string? description = null)
        => new(name, description);

    /// <summary>Sets the mind's personality (Big Five, 0..1).</summary>
    public CognifyBrainBuilder WithPersonality(
        double? openness = null, double? conscientiousness = null, double? extraversion = null,
        double? agreeableness = null, double? neuroticism = null)
    {
        _builder.WithPersonality(p => p.Traits(openness, conscientiousness, extraversion, agreeableness, neuroticism));
        return this;
    }

    /// <summary>Enables rule-based reasoning and knowledge induction.</summary>
    public CognifyBrainBuilder WithReasoning(bool enabled = true)
    {
        _builder.WithReasoning(enabled: enabled);
        return this;
    }

    /// <summary>Enables the thinking module (chain-of-thought generation).</summary>
    public CognifyBrainBuilder WithThinking(bool enabled = true)
    {
        _builder.WithThinking(enabled: enabled);
        return this;
    }

    /// <summary>Enables emotional appraisal.</summary>
    public CognifyBrainBuilder WithEmotions(bool enabled = true)
    {
        _builder.WithEmotions(enabled: enabled);
        return this;
    }

    /// <summary>Enables associative memory.</summary>
    public CognifyBrainBuilder WithMemory(bool enabled = true)
    {
        _builder.WithMemory(enabled: enabled);
        return this;
    }

    /// <summary>Enables self-learning (lexicon, reinforcement).</summary>
    public CognifyBrainBuilder WithSelfLearning(bool enabled = true)
    {
        _builder.WithSelfLearning(enabled: enabled);
        return this;
    }

    /// <summary>Enables the embeddings module (semantic vectors, similarity).</summary>
    public CognifyBrainBuilder WithEmbeddings(bool enabled = true)
    {
        _builder.WithEmbeddings(enabled: enabled);
        return this;
    }

    /// <summary>Enables multilingual detection/translation.</summary>
    public CognifyBrainBuilder WithMultilingual(bool enabled = true)
    {
        _builder.WithMultilingual(enabled: enabled);
        return this;
    }

    /// <summary>Adds an initial goal to the mind's goal system.</summary>
    public CognifyBrainBuilder WithGoal(string goalName, double priority = 0.5, params string[] tags)
    {
        _builder.WithGoals(g => g.AddGoal(goalName, priority, tags));
        return this;
    }

    /// <summary>Enables the tools module (with Cognify's built-in tools).</summary>
    public CognifyBrainBuilder WithToolModule(bool enabled = true)
    {
        _builder.WithTools(enabled: enabled);
        return this;
    }

    /// <summary>Attaches CogniChain tools the mind may call during its cycles (also enables the tools module).</summary>
    public CognifyBrainBuilder WithTools(IEnumerable<ITool> tools, bool manualOnly = false)
    {
        _builder.WithTools();
        _tools.AddRange(tools);
        _manualOnlyTools = manualOnly;
        return this;
    }

    /// <summary>Persists the entire mind state to a SQLite file.</summary>
    public CognifyBrainBuilder WithPersistence(string path)
    {
        _builder.WithPersistence(path);
        return this;
    }

    /// <summary>Builds the mind and wraps it as a CogniChain brain.</summary>
    public CognifyBrain Build()
    {
        var mind = _builder.Build();
        if (_tools.Count > 0)
        {
            mind.AttachTools(_tools, _manualOnlyTools);
        }
        return new CognifyBrain(mind);
    }
}

/// <summary>
/// A live offline brain: the raw Cognify <see cref="Mind"/>, its CogniChain
/// chat-model adapter and convenient teach/ask/save helpers in one object.
/// </summary>
public sealed class CognifyBrain : IDisposable
{
    /// <summary>The wrapped mind.</summary>
    public Mind Mind { get; }

    /// <summary>The chat-model adapter over the mind.</summary>
    public CognifyChatModel ChatModel { get; }

    /// <summary>Creates the wrapper (prefer <see cref="CognifyBrainBuilder"/>).</summary>
    public CognifyBrain(Mind mind, CognifyChatOptions? options = null)
    {
        Mind = mind ?? throw new ArgumentNullException(nameof(mind));
        ChatModel = new CognifyChatModel(mind, options);
    }

    /// <summary>Asks the mind a question and returns the plain answer.</summary>
    public string Ask(string question) => Mind.Ask(question).Content;

    /// <summary>Teaches the mind a fact.</summary>
    public int Teach(string fact) => Mind.Teach(fact);

    /// <summary>Rewards the last response (0..1).</summary>
    public void Reinforce(double reward) => Mind.Reinforce(reward);

    /// <summary>Persists the entire mind state.</summary>
    public Task SaveAsync(CancellationToken cancellationToken = default)
        => Mind.SaveAsync(null, cancellationToken);

    /// <inheritdoc />
    public void Dispose() => Mind.Dispose();
}
