# Changelog

All notable changes to CogniChain are documented here.
This project adheres to [Semantic Versioning](https://semver.org/).

## [0.1.1] — 2026-12-31

Cognify upstream refresh: the vendored brain now tracks upstream `main` and the
integration was adapted to the restructured API.

### Changed

- **Vendored Cognify updated** from the v2.1 snapshot (2026-12-28) to upstream commit
  `30cf90d` (2026-12-30, after the v2.1.1 "cleaned" restructure):
  - The library moved to `external/Cognify/src/Cognify`; upstream modules no longer used
    by CogniChain (Fleet, Skills, Translation, Music, Security, Code, ...) were split out
    upstream.
  - The embeddings, multilingual, code and other optional modules now ship in a second
    upstream assembly, `Cognify.Extension.Addons` — vendored at
    `external/Cognify/src/Cognify.Extension.Addons` and referenced by `CogniChain.Cognify`
    so `WithEmbeddings()` / `WithMultilingual()` keep resolving to real modules.
- **CogniChain.Cognify** adapted to the new API surface:
  - `CognifyEmbedder` / `CognifyVectorStore` now look up the mind's embeddings module via
    `mind.Module<EmbeddingModule>()` (upstream removed the `Mind.SemanticMemory` property;
    the module is reachable through the `Cognify.Core.ISemanticMemory` addon contract).
  - `CognifyBrainBuilder` calls the public `Cognify.AddonModuleCatalog.RegisterModules()`
    in its static constructor: the addon factory registry is populated by upstream's
    `[ModuleInitializer]`, which runs lazily, so the very first `MindBuilder.Build()` in a
    process would otherwise silently receive a "capability missing" placeholder.
- Docs updated (`docs/COGNIFY.md`, `README.md`) for the new vendored layout; packages
  versioned 0.1.1.

### Compatibility

- The Cognify tool contract (`ITool`, `ToolInvocation`, `ToolResult`), `Mind`
  (`ProcessAsync` / `Ask` / `Teach` / `Reinforce` / `SaveAsync`), `MindBuilder` flags,
  `Stimulus`, `MindResponse` metadata and `EmbeddingStore` signatures are unchanged
  upstream — no public CogniChain API changed in this release. 94/94 tests pass in Debug
  and Release; demo and benchmarks verified against the refreshed brain.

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
