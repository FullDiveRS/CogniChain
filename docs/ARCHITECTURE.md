# CogniChain architecture

## Component map

```mermaid
graph TB
    subgraph "CogniChain packages"
        Core["CogniChain.Core<br/>runnables · prompts · parsers<br/>chat models · tracing"]
        OpenAI["CogniChain.Providers.OpenAI"]
        Anthropic["CogniChain.Providers.Anthropic"]
        Azure["CogniChain.Providers.AzureOpenAI"]
        Memory["CogniChain.Memory<br/>buffer · window · token · summary"]
        Retrieval["CogniChain.Retrieval<br/>loaders · splitters · stores · QA"]
        Agents["CogniChain.Agents<br/>tools · ReAct · tool-calling<br/>executor · teams"]
        Cognify["CogniChain.Cognify<br/>offline brain adapters"]
    end

    subgraph external
        Upstream["Cognify (vendored)<br/>Mind · MindBuilder · 14 modules"]
    end

    Providers["hosted LLM APIs<br/>(optional)"]

    Memory --> Core
    Retrieval --> Core
    Retrieval --> Memory
    Agents --> Core
    Agents --> Memory
    OpenAI --> Core
    Anthropic --> Core
    Azure --> Core
    Cognify --> Core
    Cognify --> Agents
    Cognify --> Retrieval
    Cognify --> Upstream
    OpenAI -.-> Providers
    Anthropic -.-> Providers
    Azure -.-> Providers
```

## Core abstractions

| Abstraction | File | Purpose |
|---|---|---|
| `IRunnable<TIn,TOut>` | `Runnable/IRunnable.cs` | The LCEL primitive: `InvokeAsync` (abstract), `Invoke`, `StreamAsync`, `Batch` (defaulted). Config (`RunnableConfig`) flows cancellation, a tracer and metadata through every step. |
| `RunnableSequence` | `Runnable/RunnableSequence.cs` | Two-step composition created by `.Pipe(...)`; emits `RunStart/RunEnd` trace events. |
| `ChatModelBase` | `Runnable/IChatModel.cs` | Provider base class: wraps `GenerateCoreAsync` with `LlmStart/LlmEnd` tracing and a default stream implementation. |
| `MockChatModel` / `MockEmbedder` | `Runnable/MockChatModel.cs`, `Embeddings.cs` | Deterministic offline providers for tests and demos; scripts, echoes or JSON replies; hashed-bigram embeddings. |
| `PromptTemplate` / `ChatPromptTemplate` | `Prompts/` | `{var}` substitution with `{{`/`}}` escaping, partial binding, few-shot rendering to `ChatRequest`. |
| Output parsers | `OutputParsers/` | `TextOutputParser`, `JsonOutputParser<T>` (fence/prose tolerant), list parsers, `StructuredOutputParser<T>` with reflection JSON-schema generation (`JsonSchemaGenerator`). |
| `ITracer` | `Tracing/` | `ConsoleTracer`, `InMemoryTracer`, `JsonlTracer`, `CompositeTracer` receiving lifecycle events (`RunStart/End`, `LlmStart/End`, `ToolStart/End`, `AgentStep`, `Error`). |

## Design decisions

1. **Typed composition.** Chains are generic: `IRunnable<Vars, ChatRequest>` pipes into
   `IRunnable<ChatRequest, ChatResult>` pipes into `IRunnable<ChatResult, string>`. No
   `object` shuffling at step boundaries.
2. **Defaults on the interface, extensions for classes.** C# default interface methods are
   only reachable through the interface type, so the sync `Invoke` / `Batch` /
   `EmbedBatchAsync` / `SplitAll` conveniences are exposed as extension methods too.
3. **Zero mandatory dependencies.** The core uses only BCL types (`System.Text.Json`,
   `HttpClient`). Providers are self-contained packages that share no private code —
   like LangChain, each integration stands alone. The vendored Cognify adds one
   dependency (`Microsoft.Data.Sqlite`) for mind persistence.
4. **Errors are data.** Tools return `ToolOutput.Fail` instead of throwing; the executor
   feeds the error back as an observation so the agent can recover. Parser failures raise
   `OutputParserException` carrying the raw model output.
5. **Agent protocol isolation.** `ReActAgent` (text protocol, any model) and
   `ToolCallingAgent` (native function calling) are interchangeable behind `IAgent`;
   `AgentExecutor` owns the loop, iteration budget, tracing and memory.

## Agent execution flow

```mermaid
sequenceDiagram
    participant U as Caller
    participant E as AgentExecutor
    participant A as IAgent
    participant M as ChatModel
    participant T as ToolRegistry

    U->>E: Invoke(input)
    loop up to MaxIterations
        E->>A: PlanAsync(state: input + steps + memory)
        A->>M: chat request (scratchpad)
        M-->>A: reply
        alt Final Answer
            A-->>E: AgentFinish(output)
            E-->>U: AgentResult
        else Action
            A-->>E: AgentAction(tool calls)
            E->>T: RunAsync(argsJson)
            T-->>E: ToolOutput (observation)
        end
    end
    E-->>U: AgentResult(HitMaxIterations: true)
```

## Multi-agent topologies

- **`AgentPipeline`** — sequential handoffs; each specialist receives the previous output.
- **`AgentAsTool`** — any executor becomes a tool, enabling hierarchical teams.
- **`SupervisorTeam`** — a router model repeatedly picks `NEXT: <member>` or `FINISH: <answer>`;
  member outputs accumulate in a shared transcript and later members see the progress so far.
