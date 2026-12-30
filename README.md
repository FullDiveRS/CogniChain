## this project was made by GLM 5.3 FLASH, you may use it, study it or fork it as long as it retains the MIT licens

# CogniChain

CogniChain is a LangChain-style framework for building AI agents in C#, designed for .NET 8.
It ships an LCEL-equivalent composition model (runnables), prompt templates, chat models,
output parsers, chains, memory, RAG (retrieval-augmented generation), ReAct and tool-calling
agents, multi-agent teams, and tracing — plus a **deep offline integration with
[Cognify](https://github.com/FullDiveRS/Cognify)**, a cognitive-architecture brain that runs
entirely in-process with no API keys and no network.

Everything in this repository runs offline out of the box: the demo, the tests and the
benchmarks all use deterministic mock providers or the offline Cognify brain.

## Packages

| Package | What it gives you |
|---|---|
| `CogniChain.Core` | Runnables (LCEL), prompts, chat-model abstractions, output parsers, JSON schema generation, tracing |
| `CogniChain.Providers.OpenAI` | OpenAI Chat Completions + embeddings (works with any OpenAI-compatible server) |
| `CogniChain.Providers.Anthropic` | Anthropic Messages API (Claude) with tool-use and SSE streaming |
| `CogniChain.Providers.AzureOpenAI` | Azure OpenAI deployments (chat + embeddings) |
| `CogniChain.Memory` | Conversation buffer / window / token-budget / rolling-summary memory, ConversationChain |
| `CogniChain.Retrieval` | Document loaders, text splitters, embedders, vector stores, retrievers, RetrievalQA chain |
| `CogniChain.Agents` | Tools (`@tool`-style), ReAct agent, native tool-calling agent, AgentExecutor, supervisor teams |
| `CogniChain.Cognify` | The Cognify offline brain as a chat model, embedder, vector store, memory and tool bridge |

The Cognify source is vendored under `external/Cognify` (MIT, from
[FullDiveRS/Cognify](https://github.com/FullDiveRS/Cognify), tracking upstream `main`
at commit `30cf90d` — the post-v2.1.1 `src/` layout) so the solution builds and the
offline brain runs with zero external setup. See [docs/COGNIFY.md](docs/COGNIFY.md).

## Quickstart

### 1. A chain: prompt → model → parser (LCEL style)

```csharp
using CogniChain.Core;

var model = MockChatModel.Scripted("Paris.");             // swap for OpenAIChatModel / AnthropicChatModel / CognifyChatModel
var prompt = ChatPromptTemplate.FromMessages(
    (ChatRole.System, "Answer with the city name only."),
    (ChatRole.User, "What is the capital of {country}?"));

var chain = prompt.Pipe(model).Pipe(new TextOutputParser());
var answer = chain.Invoke(CogniChain.Core.Vars.Of(("country", "France")));
// "Paris."
```

### 2. Structured output

```csharp
public sealed class CityInfo
{
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";
    public int PopulationMillions { get; set; }
}

var extract = model.WithStructuredOutput<CityInfo>();
var city = extract.Invoke("Tell me about Paris.");
```

`WithStructuredOutput<T>` generates a JSON schema from `T` (reflection, incl. nested types,
enums and arrays), instructs the model to emit only that JSON, and parses the reply
tolerantly (fences, prose, numbers-as-strings, enum names in any case).

### 3. RAG: index documents and answer with sources

```csharp
using CogniChain.Retrieval;

var embedder = new MockEmbedder(256);                 // or OpenAIEmbedder / CognifyEmbedder
var store = new InMemoryVectorStore();

var docs = new FileLoader("docs", "*.md").LoadAsync().Result;
var chunks = new RecursiveCharacterTextSplitter(chunkSize: 800).SplitAll(docs);
var vectors = embedder.EmbedBatchAsync(chunks.Select(c => c.Text).ToArray()).Result;
await store.AddAsync(chunks, vectors);

var retriever = new Retriever(embedder, store, topK: 4);
var qa = new RetrievalQaChain(model, retriever);
var answer = qa.Invoke("How do I use memory?");
Console.WriteLine(answer.Answer);                     // grounded, cites [n]
```

### 4. An agent that uses tools (ReAct — works with ANY model)

```csharp
using CogniChain.Agents;

var tools = new ITool[]
{
    new LambdaTool("calculator", "Evaluates arithmetic like 2+2*3.",
        args => ToolOutput.Ok(Evaluate(args))),
    new LambdaTool("time", "Current local time.",
        _ => ToolOutput.Ok(DateTime.Now.ToString("u"))),
};

var executor = new AgentExecutor(
    new ReActAgent(model, tools),                     // or ToolCallingAgent for native function calling
    tools,
    maxIterations: 6);

var result = executor.Invoke("What is 12*12 plus one?");
Console.WriteLine(result.Output);                     // "145"
```

Tools can also come from annotated methods (the `@tool` equivalent):

```csharp
class MySkills
{
    [ToolMethod("greet", "Greets someone N times.")]
    public string Greet(string name, int times = 1) => string.Join(" ", Enumerable.Repeat($"Hi {name}!", times));
}
var tools = ToolFactory.FromObject(new MySkills());
```

### 5. Memory across turns

```csharp
using CogniChain.Memory;

var chain = new ConversationChain(model, new ConversationWindowMemory(keepLast: 8));
chain.Invoke(CogniChain.Core.Vars.Of(("input", "My name is Ada.")));
var reply = chain.Invoke(CogniChain.Core.Vars.Of(("input", "What is my name?")));
```

### 6. Multi-agent: a supervisor team

```csharp
var researcher = new AgentExecutor(new ToolCallingAgent(model, researchTools), name: "researcher");
var writer = new AgentExecutor(new ReActAgent(model, writingTools), name: "writer");

var team = new SupervisorTeam(routerModel, new Dictionary<string, AgentExecutor>
{
    ["researcher"] = researcher,
    ["writer"] = writer,
});
var report = team.Invoke("Write a one-paragraph market summary.");
```

### 7. The offline Cognify brain

```csharp
using CogniChain.Cognify;

using var brain = CognifyBrainBuilder.Create("Aria", "A curious assistant.")
    .WithPersonality(openness: 0.9, extraversion: 0.7)
    .WithReasoning()
    .WithThinking()          // chain-of-thought, explainable by design
    .WithMemory()
    .WithEmbeddings()
    .WithEmotions()
    .WithToolModule()
    .WithGoal("learn", 0.8, "curiosity")
    .Build();

brain.Teach("birds are animals");
Console.WriteLine(brain.Ask("what is a bird?"));

// The same brain plugs into every CogniChain abstraction:
var chain = LlmChain.Create(brain.ChatModel, prompt);           // chat model
var rag = new RetrievalQaChain(brain.ChatModel,
    new Retriever(new CognifyEmbedder(brain.Mind), new CognifyVectorStore(brain.Mind)));
brain.Reinforce(0.9);                                           // reward -> the mind learns
await brain.SaveAsync();                                        // persist the whole mind to SQLite
```

Every reply from `CognifyChatModel` carries the mind's confidence, style, recalled memories
and full chain of thought in `ChatResult.Metadata` (`cognify.chain_of_thought`, ...), and
CogniChain tools can be attached into the mind's own cognitive cycle:

```csharp
brain.Mind.AttachTools(myChainTools);   // the mind may call them natively while "thinking"
```

### 8. Tracing

```csharp
var tracer = new InMemoryTracer();                 // or ConsoleTracer / JsonlTracer / CompositeTracer
var config = RunnableConfig.Default.WithTracer(tracer);
await chain.InvokeAsync(CogniChain.Core.Vars.Of(("country", "France")), config);
foreach (var e in tracer.Events) Console.WriteLine($"{e.Kind} {e.Name} {e.Duration?.TotalMilliseconds} ms");
```

## Streaming

Models expose `Stream(...)` returning `IAsyncEnumerable<ChatUpdate>` — text deltas followed
by a final aggregate result. The OpenAI / Anthropic providers parse real SSE token streams;
`MockChatModel` and `CognifyChatModel` chunk their full reply word by word.

## LangChain mapping

| LangChain (Python) | CogniChain |
|---|---|
| `Runnable` / LCEL `|` | `IRunnable<TIn,TOut>` / `.Pipe(...)` |
| `ChatPromptTemplate` | `ChatPromptTemplate` |
| `ChatOpenAI` / `ChatAnthropic` / `AzureChatOpenAI` | `OpenAIChatModel` / `AnthropicChatModel` / `AzureOpenAIChatModel` |
| `FakeListChatModel` | `MockChatModel` |
| `StrOutputParser` / `JsonOutputParser` | `TextOutputParser` / `JsonOutputParser<T>` |
| `StructuredOutputParser` | `StructuredOutputParser<T>` + `model.WithStructuredOutput<T>()` |
| `LLMChain` | `LlmChain` |
| `ConversationBufferMemory` etc. | `ConversationBufferMemory` etc. |
| `@tool` / `BaseTool` | `[ToolMethod]` / `ITool` |
| `create_react_agent` / `AgentExecutor` | `ReActAgent` / `AgentExecutor` |
| `create_tool_calling_agent` | `ToolCallingAgent` |
| `Agent-as-Tool` / supervisor | `AgentAsTool` / `SupervisorTeam` |
| `TextLoader` / `RecursiveCharacterTextSplitter` | `FileLoader` / `RecursiveCharacterTextSplitter` |
| `InMemoryVectorStore` / retriever | `InMemoryVectorStore` / `Retriever` |
| `RetrievalQA` | `RetrievalQaChain` |
| Callbacks | `ITracer` (`ConsoleTracer`, `InMemoryTracer`, `JsonlTracer`) |

## Building and testing

```bash
dotnet build CogniChain.sln
dotnet test tests/CogniChain.Tests          # 94 tests, fully offline
dotnet run --project samples/CogniChain.Demo
dotnet run --project benchmarks/CogniChain.Benchmarks
```

Requires the .NET 8 SDK. No API keys are needed for anything in this repository; add keys
only when you plug in a hosted provider:

```csharp
var model = new OpenAIChatModel(Environment.GetEnvironmentVariable("OPENAI_API_KEY")!, "gpt-4o-mini");
var claude = new AnthropicChatModel(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")!);
var azure = new AzureOpenAIChatModel(endpoint, deployment, apiKey);
```

## Repository layout

```
src/                    the eight CogniChain packages
external/Cognify/       vendored Cognify (MIT) — src/Cognify + src/Cognify.Extension.Addons
tests/                  94 offline tests over every package
samples/CogniChain.Demo console demo (LCEL, RAG, agents, streaming, Cognify, multi-agent)
benchmarks/             micro-benchmarks with a JSON results dump
docs/                   ARCHITECTURE.md, COGNIFY.md, LANGCHAIN_MAPPING.md
.github/workflows/ci.yml  build + test + pack on push/PR
```

## License

MIT. The vendored Cognify source keeps its own MIT license — see
`external/Cognify/LICENSE`.
