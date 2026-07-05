# Buildsmith

> **Hand it a requirement; it forges the software.** An autonomous software factory on .NET and
> Microsoft Orleans that works headless — deep-diving, planning, building, and verifying — and comes
> to you only when a decision needs your word.

Buildsmith is an autonomous, durable software factory. Give it a high-level requirement and it runs
in complete isolation — pausing only to reach a human when it genuinely needs a decision, and
resuming exactly where it left off even weeks later. It is built on one recursive pattern: a
**deterministic durable Harness** hosts non-deterministic **Loops**, each instantiated from a
declarative, versioned **Archetype**.

## Design

The full design lives in [`docs/`](docs/):

- [`harness-loop-archetype.md`](docs/harness-loop-archetype.md) — the unifying algorithm
  (Harness · Loop · Archetype), plus RAG grounding, the learned decision cache, agent memory, the
  five-zone platform mapping, and deploy-anywhere.
- [`agentic-software-factory-design.md`](docs/agentic-software-factory-design.md) — the concrete
  .NET/Orleans factory.
- [`enterprise-agentic-blueprint.md`](docs/enterprise-agentic-blueprint.md) — the reusable engine.
- [`agentic_platform_azure_v3.html`](docs/agentic_platform_azure_v3.html) — the five-zone core
  platform diagram.

## The engine in one paragraph

The **Harness** is deterministic and durable: it drives, routes, gates, validates typed contracts,
and suspends/resumes — it never reasons. Every non-deterministic unit (an LLM/loop call, routing,
retrieval, a tool) is wrapped as a single memoized `Step`, so a crash re-bills **zero tokens**. The
**Loop** is the only place the LLM lives: perceive → act → observe → critique → converge. An
**Archetype** is the versioned data both consult — the Harness reads its contract and policy; the
Loop reads its persona, tools, and convergence.

## Stack

| Concern | Choice |
|---|---|
| Language / runtime | C# on **.NET 10** |
| Agent runtime | Microsoft Orleans (virtual actors) + Microsoft Agent Framework |
| Durable execution | thin `Step<T>` memoization over Orleans grain persistence |
| LLM access | LiteLLM-Rust proxy behind `ILlmGateway` (platform Zone 3) |
| Persistence / RAG | PostgreSQL + pgvector |
| Human-in-the-loop | provider abstraction (Gmail first; Teams/Slack/webhook) |

Runs unchanged on-premise, on any VM, containerized, on Kubernetes, or serverless-container —
including fully air-gapped (Local/vLLM). See `docs/harness-loop-archetype.md` §7.

## Repository layout

```
src/
  Buildsmith.Core/        # domain-neutral HLA engine: Step<T>, Archetype model, seams
    Orchestration/        #   Step<T> memoization + the deterministic driver seam
    Archetypes/           #   Archetype, LoopSpec, HarnessPolicy, registry
    Routing/ Hitl/ Llm/ Rag/ Memory/ Auth/   # the ports (seams)
  Buildsmith.Factory/     # the software-factory instance
    Contracts/            #   Spec → TaskGraph → ChangeSet → Evidence (the four typed contracts)
tests/
  Buildsmith.Core.Tests/  # Step<T> memoization proof
docs/                     # design specifications
```

Not yet scaffolded (next steps): `Buildsmith.Grains` (Orleans implementations), `Buildsmith.Api`
(ASP.NET Core edge — web intake + HITL webhooks), `Buildsmith.Host` (silo host), and the deploy
manifests.

## Build & test

```bash
dotnet build Buildsmith.sln
dotnet test
```

Requires the .NET 10 SDK (pinned in `global.json`).

## Status

Early scaffold. Landed: the solution skeleton, the `Step<T>` memoization helper (the determinism
boundary in code), the Archetype model, the engine seam interfaces, and the four typed inter-phase
contracts. Next: the Orleans grains that implement the driver and one phase (Deep-dive) end to end.

## License

TBD.
