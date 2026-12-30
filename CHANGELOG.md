# Changelog

All notable changes to CogniChain are documented here.
This project adheres to [Semantic Versioning](https://semver.org/).

## [0.1.0] — 2026-12-27

Initial release.

### Added

- **CogniChain.Core** — `IRunnable<TIn,TOut>` (LCEL composition with `Pipe`, `Parallel`,
  `Router`, `WithRetry`), `RunnableConfig` (cancellation + tracing), prompt templates
  (`PromptTemplate`, `ChatPromptTemplate`, few-shot), chat model abstraction with SSE-ready
  streaming (`IChatModel`, `ChatModelBase`), deterministic `MockChatModel`/`MockEmbedder`,
  output parsers (text, JSON, lists, structured-with-schema + `WithStructuredOutput<T>`),
  reflection JSON-schema generator, `LlmChain`, tracing (`ConsoleTracer`, `InMemoryTracer`,
  `JsonlTracer`, `CompositeTracer`).
- **CogniChain.Providers.OpenAI** — Chat Completions + embeddings, tool calling, SSE
  streaming, OpenAI-compatible base-URL override.
- **CogniChain.Providers.Anthropic** — Messages API (Claude), tool_use/tool_result blocks,
  SSE streaming with usage, system parameter handling.
- **CogniChain.Providers.AzureOpenAI** — deployment-based chat + embeddings.
- **CogniChain.Memory** — buffer / window / token-budget / rolling-summary memories and
  `ConversationChain` with vector-recall detection.
- **CogniChain.Retrieval** — text/file/web loaders, character + recursive splitters,
  embedder abstraction, in-memory vector store with metadata filtering, `Retriever`,
  `RetrievalQaChain` (answer + sources), `VectorChatMemory`.
- **CogniChain.Agents** — `ITool`/`LambdaTool`/`ToolRegistry`, `[ToolMethod]` reflection
  tool factory, `ReActAgent` (text protocol) and `ToolCallingAgent` (native function
  calling), `AgentExecutor` (iteration budget, error-as-observation recovery, memory,
  tracing), `AgentAsTool`, `AgentPipeline`, `SupervisorTeam`.
- **CogniChain.Cognify** — deep integration with the offline Cognify brain (vendored at
  `external/Cognify`): `CognifyChatModel` (chain-of-thought + emotion metadata),
  `CognifyEmbedder`, `CognifyVectorStore`, `CognifyChatMemory`, two-way tool bridge,
  `CognifyBrainBuilder`/`CognifyBrain` with teach/reinforce/SQLite persistence.
- **tests** — 94 offline tests covering every package, including live tests of the real
  Cognify mind.
- **samples/CogniChain.Demo** — eight-section offline demo (LCEL, structured output, RAG,
  ReAct, streaming, memory, multi-agent, Cognify brain).
- **benchmarks** — micro-benchmarks (prompt formatting, chain invokes, vector search,
  agent loop, memory) with JSON results.
- **CI** — GitHub Actions workflow: restore → build → test → pack.
