namespace CogniChain.Core;

/// <summary>
/// The classic LLM chain (the LangChain LLMChain equivalent): format a chat
/// prompt with variables, invoke the model, and parse the reply.
/// </summary>
public sealed class LlmChain<TOut> : IRunnable<IReadOnlyDictionary<string, object?>, TOut>
{
    private readonly IChatModel _model;
    private readonly ChatPromptTemplate _prompt;
    private readonly IRunnable<ChatResult, TOut> _parser;

    private LlmChain(IChatModel model, ChatPromptTemplate prompt, IRunnable<ChatResult, TOut> parser)
    {
        _model = model;
        _prompt = prompt;
        _parser = parser;
    }

    /// <summary>Creates a chain returning the raw assistant text.</summary>
    public static LlmChain<string> Create(IChatModel model, ChatPromptTemplate prompt)
        => new(model, prompt, new TextOutputParser());

    /// <summary>Creates a chain with a custom output parser.</summary>
    public static LlmChain<TOut> Create(IChatModel model, ChatPromptTemplate prompt, IOutputParser<TOut> parser)
        => new(model, prompt, parser);

    /// <summary>The prompt template used by the chain.</summary>
    public ChatPromptTemplate Prompt => _prompt;

    /// <summary>The model invoked by the chain.</summary>
    public IChatModel Model => _model;

    /// <inheritdoc />
    public async Task<TOut> InvokeAsync(
        IReadOnlyDictionary<string, object?> input,
        RunnableConfig? config = null,
        CancellationToken cancellationToken = default)
    {
        var request = await _prompt.InvokeAsync(input, config, cancellationToken);
        var result = await _model.InvokeAsync(request, config, cancellationToken);
        return await _parser.InvokeAsync(result, config, cancellationToken);
    }
}

/// <summary>Non-generic factory helpers for <see cref="LlmChain{TOut}"/>.</summary>
public static class LlmChain
{
    /// <summary>Creates a chain returning the raw assistant text.</summary>
    public static LlmChain<string> Create(IChatModel model, ChatPromptTemplate prompt)
        => CogniChain.Core.LlmChain<string>.Create(model, prompt);

    /// <summary>Creates a chain with a custom output parser.</summary>
    public static LlmChain<TOut> Create<TOut>(IChatModel model, ChatPromptTemplate prompt, IOutputParser<TOut> parser)
        => CogniChain.Core.LlmChain<TOut>.Create(model, prompt, parser);
}
