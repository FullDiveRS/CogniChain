# CogniChain overview

CogniChain is a LangChain-style framework for building AI agents in C# on .NET 8.
Its core abstraction is the runnable: typed, streamable, traceable units composed
with Pipe into chains (the LCEL equivalent). On top of runnables it provides chat
prompt templates, chat models (OpenAI, Anthropic, Azure OpenAI, deterministic mocks),
typed output parsers with reflection-generated JSON schemas, conversation memory,
retrieval-augmented generation, and agents that reason and call tools.
Everything composes: the same retriever works in a QA chain, a vector-backed memory,
or as a tool inside a ReAct agent.
