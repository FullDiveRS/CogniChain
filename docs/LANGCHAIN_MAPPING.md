# LangChain → CogniChain mapping

CogniChain follows LangChain's mental model; names and shapes are chosen so experience
transfers. This table is the complete correspondence.

## Composition (LCEL)

| LangChain | CogniChain | Notes |
|---|---|---|
| `Runnable` | `IRunnable<TIn, TOut>` | Typed; async-first; streaming + batch built in |
| `runnable \| other` | `a.Pipe(b)` | C# has no chainable `\|` on generics; same semantics |
| `RunnableLambda` | `Runnable.Lambda(...)` / `RunnableLambda<TIn,TOut>` | sync or async delegates |
| `RunnablePassthrough` | `Runnable.Passthrough<T>()` | |
| `RunnableParallel` | `Runnable.Parallel(...)` | branches run in order, output is a dict |
| `RunnableBranch` | `Runnable.Router(...)` | route function picks the branch |
| `.with_retry()` | `.WithRetry(maxAttempts, delay)` | |
| `.with_config(...)` | `RunnableConfig` parameter | carries cancellation, tracer, metadata, run name |
| `.batch([...])` | `.Batch(inputs, config)` | |

## Prompts, models, parsers

| LangChain | CogniChain | Notes |
|---|---|---|
| `PromptTemplate` | `PromptTemplate` | `{var}` syntax, `{{`/`}}` escapes, `.Partial(...)` |
| `ChatPromptTemplate.from_messages` | `ChatPromptTemplate.FromMessages(...)` | fluent `AddSystem/AddUser/AddAssistant` |
| `FewShotPromptTemplate` | `FewShotChatPromptTemplate` | chat-native few-shot |
| `ChatOpenAI` / `ChatAnthropic` / `AzureChatOpenAI` | `OpenAIChatModel` / `AnthropicChatModel` / `AzureOpenAIChatModel` | SSE streaming + tool calls |
| `FakeListChatModel` / `FakeEmbeddings` | `MockChatModel` / `MockEmbedder` | deterministic; script, echo, JSON, tool-call replies |
| `StrOutputParser` | `TextOutputParser` | |
| `JsonOutputParser` | `JsonOutputParser<T>` | strips fences/prose, case-insensitive, lenient numbers & enums |
| `CommaSeparatedListOutputParser` | `CommaSeparatedListOutputParser` | also `NumberedListOutputParser` |
| `PydanticToolsParser` / `with_structured_output` | `StructuredOutputParser<T>` / `model.WithStructuredOutput<T>()` | JSON schema generated from the C# type via reflection |
| `LLMChain` | `LlmChain.Create(model, prompt[, parser])` | |
| `load_llm` etc. | not applicable | instantiate models directly |

## Memory, RAG, tools, agents

| LangChain | CogniChain | Notes |
|---|---|---|
| `ConversationBufferMemory` | `ConversationBufferMemory` | |
| `ConversationBufferWindowMemory` | `ConversationWindowMemory` | |
| `ConversationTokenBufferMemory` | `TokenBufferMemory` | chars/4 estimate |
| `ConversationSummaryMemory` | `SummaryChatMemory` | rolling summary via a model |
| `VectorStoreRetrieverMemory` | `VectorChatMemory` (CogniChain.Retrieval) | recall + recent turns |
| `ConversationChain` | `ConversationChain` | auto-uses vector recall when available |
| `TextLoader` / `WebBaseLoader` | `FileLoader` / `WebLoader` | light HTML stripping |
| `CharacterTextSplitter` | `CharacterTextSplitter` | |
| `RecursiveCharacterTextSplitter` | `RecursiveCharacterTextSplitter` | same separator ladder |
| `OpenAIEmbeddings` | `OpenAIEmbedder` / `AzureOpenAIEmbedder` | also `CognifyEmbedder` (offline) |
| `InMemoryVectorStore` | `InMemoryVectorStore` | cosine + metadata filter |
| `as_retriever()` | `new Retriever(embedder, store, topK)` | a runnable |
| `RetrievalQA` | `RetrievalQaChain` | returns answer + sources |
| `@tool` / `BaseTool` | `[ToolMethod(...)]` + `ToolFactory.FromObject` / `ITool` + `LambdaTool` | JSON-schema parameters auto-built |
| `create_react_agent` | `ReActAgent` | text protocol, works with any model incl. offline brains |
| `create_tool_calling_agent` | `ToolCallingAgent` | native function calling |
| `AgentExecutor` | `AgentExecutor` | iteration budget, tool-error recovery, memory, tracing |
| `Agent-as-Tool` | `AgentAsTool` | |
| `Supervisor` (LangGraph) | `SupervisorTeam` | `NEXT:` / `FINISH:` routing protocol |
| Sequential handoffs | `AgentPipeline` | |
| Callbacks / tracing | `ITracer` + `ConsoleTracer` / `InMemoryTracer` / `JsonlTracer` | event kinds: Run/Llm/Tool lifecycle, AgentStep, Error |
| LangSmith | wire a custom `ITracer` | ship events as JSONL to your backend |

## Deliberate differences

1. **Static C# typing over dynamic dicts.** Chains are `IRunnable<TIn, TOut>`; variable
   bags (`Vars`) are `IReadOnlyDictionary<string, object?>` only where prompts need them.
2. **Sync and async coexist.** Interfaces default the sync path to sync-over-async; hot
   paths (mock providers, local stores) are genuinely synchronous.
3. **Tool errors are observations.** Instead of failing the run, a failed tool returns an
   error observation the agent can react to — matching modern LangGraph behaviour.
4. **Structured output is reflection-based.** No Pydantic dependency; the JSON schema comes
   from C# types (nested types, enums, arrays, nullability).
5. **Offline-first.** Deterministic mocks and the Cognify brain make every workflow runnable
   without keys — CI never calls a hosted API.
