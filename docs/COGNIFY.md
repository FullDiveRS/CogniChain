# The Cognify integration

Cognify (https://github.com/FullDiveRS/Cognify) is a cognitive-architecture library for
.NET 8: a `Mind` with fourteen pluggable modules (reasoning, thinking, memory, emotions,
personality, goals, embeddings, multilingual, tools, code, media generation, ...) that runs
**fully offline in-process** — no API keys, no GPU, no network. CogniChain treats it as a
first-class citizen: the same offline brain plugs into chains, RAG, agents and memory.

The Cognify source is vendored at `external/Cognify` (MIT) so the solution builds with zero
setup. The snapshot tracks upstream `main` (commit `30cf90d`, 2026-12-30, after the v2.1.1
"cleaned" restructure): the library now lives at `external/Cognify/src/Cognify` and the
optional modules (embeddings, multilingual, code, translation, media skills, ...) at
`external/Cognify/src/Cognify.Extension.Addons`. CogniChain references both projects;
referencing the Addons assembly registers the addon module factories with `MindBuilder`
(upstream does this via a `[ModuleInitializer]`, and `CognifyBrainBuilder` additionally
calls the public `AddonModuleCatalog.RegisterModules()` up front so the very first
`Build()` in a process always gets real modules, not "capability missing" placeholders).
The embedder/vector-store adapters bind to the embeddings module through its
`Cognify.Core.ISemanticMemory` contract / concrete `Cognify.Embeddings` types.
Once Cognify publishes a NuGet package, `CogniChain.Cognify` can switch to a
`PackageReference` without API changes.

## The mapping

| Cognify concept | CogniChain adapter |
|---|---|
| `Mind` | `CognifyBrain` (wrapper with `Ask`/`Teach`/`Reinforce`/`SaveAsync`) |
| `MindBuilder` fluent builder | `CognifyBrainBuilder` (adds CogniChain tool attachment + goals) |
| `MindResponse.Content` | `CognifyChatModel : IChatModel` — the brain as a chat model |
| `MindResponse.Chain` (`ChainOfThought`) | `ChatResult.Metadata["cognify.chain_of_thought"]` (string[] of steps) |
| `MindResponse.Confidence / StyleName / CycleNumber / RecalledMemories` | `cognify.confidence`, `cognify.style`, `cognify.cycle`, `cognify.recalled_memories` metadata |
| `EmbeddingModule.Embed` (in `Cognify.Extension.Addons`) | `CognifyEmbedder : IEmbedder` |
| `EmbeddingStore` (in `Cognify.Extension.Addons`) | `CognifyVectorStore : IVectorStore` (documents indexed for RAG are also visible to the mind) |
| `MemoryModule.Remember` | `CognifyChatMemory : IChatMemory` (mirrors every turn into the mind) |
| `ToolModule.Registry` + `ITool` | `CognifyToolBridge.AttachTools(...)` / `AsChainTool(...)` — two-way tool adaptation |
| `Mind.Reinforce` | `CognifyBrain.Reinforce` — reward the last reply (needs `WithSelfLearning`) |
| `SqliteMindStore` | `WithPersistence("mind.db")` + `SaveAsync()` |

## Building a brain

```csharp
using var brain = CognifyBrainBuilder.Create("Aria", "A curious assistant.")
    .WithPersonality(openness: 0.9, extraversion: 0.7)
    .WithReasoning()
    .WithThinking()        // chain-of-thought generation
    .WithMemory()
    .WithEmotions()
    .WithEmbeddings()
    .WithMultilingual()
    .WithSelfLearning()    // enables Reinforce
    .WithToolModule()      // built-in tools + bridge target
    .WithGoal("learn", 0.8, "curiosity")
    .WithPersistence("aria.db")
    .WithTools(myChainTools)   // CogniChain tools, callable inside cognitive cycles
    .Build();
```

## What "deep integration" means in practice

1. **Explainability surfaces as metadata.** Every `CognifyChatModel` reply carries the
   mind's chain of thought, confidence, response style and recalled memories — inspect via
   `ChatResult.Metadata`, or watch the live `ThoughtStream` on `brain.Mind.Stream`.
2. **One brain, every abstraction.** The same `CognifyChatModel` instance can back an
   `LlmChain`, a `RetrievalQaChain`, a `ReActAgent` and a `ConversationChain`.
3. **Shared semantic memory.** `CognifyVectorStore` wraps the mind's own `EmbeddingStore`:
   documents you index for RAG become part of the mind's semantic memory, and its
   embeddings module finds neighbors during cognitive cycles.
4. **Tools flow both ways.**
   - `brain.Mind.AttachTools(chainTools)` registers CogniChain tools into Cognify's
     `ToolRegistry`; the mind may invoke them natively during a cycle when the user's text
     matches (or explicitly, via `mind.Tools.Invoke(...)`).
   - `CognifyToolBridge.AsChainTool(cognifyTool)` wraps any Cognify built-in tool (clock,
     calculator, web search...) as a CogniChain `ITool` for hosted-model agents.
5. **Learning loop.** `brain.Reinforce(reward)` rewards the last response — Cognify's
   reinforcement learning adjusts style selection over time. Persist the learned state
   with `SaveAsync()`.

## Honest limitations

- The offline brain is a compact cognitive simulation (rules, hashed n-gram embeddings, a
  micro neural net), not a frontier LLM: answers to unknown topics are honest "teach me"
  responses. Pair it with a hosted provider for knowledge-heavy work — the adapters make
  that a one-line swap.
- Streaming from the brain is word-chunked (Cognify has no token stream).
- Cognify does not expose a bulk memory wipe; `CognifyChatMemory.Clear()` clears the
  adapter transcript only.

## Verified by tests

`tests/CogniChain.Tests/CognifyTests.cs` runs the real brain in-process: builds a mind,
chats through an `LlmChain`, teaches facts, embeds, indexes and searches the vector store,
registers a CogniChain tool into the mind's registry and invokes it through Cognify's tool
module, mirrors chat memory, persists the mind to SQLite, and runs a full `AgentExecutor`
over the offline brain.
