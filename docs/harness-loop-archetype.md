# The Harnessed-Loop Algorithm — Loop Engineering, Harness Engineering, and Archetypes

> A single, buildable model for the Agentic Software Factory (and any agentic solution on the
> same engine). It fuses two disciplines — **Harness Engineering** (the outer, deterministic,
> durable scaffold) and **Loop Engineering** (the inner, non-deterministic, cognitive cycle) —
> around a third, shared primitive: the **Archetype**, a declarative template that both the
> harness and the loop consult to build any unit of work.
>
> **Built on the core platform in [`agentic_platform_azure_v3.html`](agentic_platform_azure_v3.html)**
> — the five-zone architecture (Client Gateways · Orleans Orchestration · LiteLLM-Rust Gateway ·
> LLM Providers · PostgreSQL). Every element of this machinery lands inside those zones with no new
> infrastructure, and the whole thing runs unchanged on-premise, on any VM, containerized, on
> Kubernetes, or serverless-container — including fully air-gapped (§7).
>
> Companion to [`agentic-software-factory-design.md`](agentic-software-factory-design.md) (the
> concrete .NET/Orleans factory) and [`enterprise-agentic-blueprint.md`](enterprise-agentic-blueprint.md)
> (the reusable engine). This document is the *method* those two describe an *instance* of; it is
> grounded in the proven patterns of the CodeFabric engine (planner→DAG→verify→escalate, the
> tool-calling turn loop, capability-tier routing, shadow-clone approval).

---

## 0. The one-paragraph mental model

A **Harness** is a loom: a rigid, deterministic frame that never itself weaves. A **Loop** is a
shuttle: the only thing that actually moves thread — non-deterministic, reasoning, fallible. An
**Archetype** is the pattern card: a declarative description of *one kind of unit of work* that
tells the frame where to hold and tells the shuttle how to move. You build software by hanging the
right Archetypes on the frame and letting harnessed loops converge — headless, durable, and
resumable — pausing only to email a human when a real decision is required.

Three primitives, one sentence each:

| Primitive | What it is | It never… | It always… |
|---|---|---|---|
| **Harness** | Deterministic durable driver | reasons, calls an LLM, sleeps on a clock | records, routes, gates, validates, suspends/resumes |
| **Loop** | Non-deterministic cognitive cycle | touches durable state directly, decides *what runs next* | perceives → acts → observes → critiques → converges |
| **Archetype** | Declarative template (data, versioned) | contains imperative code | declares a contract, a persona, tools, and policy |

The load-bearing rule that makes all of this correct is one line from the factory spec
(§3.1, the **determinism boundary**): *the Harness is deterministic; every Loop is a single
memoized `Step`.* Everything below is the elaboration of that sentence into a build method.

---

## 1. Why split the discipline in two

Most agent frameworks conflate the scaffold and the reasoning into one object ("an agent") and then
discover the hard way that the reasoning is where correctness, cost, and failure live, while the
scaffold is where durability, security, and replay live — and those two sets of concerns want
opposite engineering.

- The scaffold wants to be **boring**: deterministic, replayable top-to-bottom, no surprises, no
  tokens burned on recovery. You engineer it once and reuse it unchanged across every problem.
- The reasoning wants to be **adaptive**: it must probe, backtrack, self-critique, and know when to
  give up or ask a human. You engineer it *per Archetype*, tuned to the shape of that unit of work.

Splitting them lets you reuse 100% of the harness and vary only the loops. This is exactly the
factory's "reusable engine, opinionated product" (§6) expressed as an engineering practice:
**Harness Engineering is platform work; Loop Engineering is product work; the Archetype is the
contract between them.**

```
                      ┌─────────────────────────────────────────────┐
                      │   HARNESS  (deterministic, durable, reused)  │
   web intake ──▶     │   driver · Step<T> · router · HITL · sandbox │
                      │                                              │
                      │      reads Archetype.Harness + .Contract     │
                      │   ┌──────────────────────────────────────┐   │
                      │   │  Step("loop:n") = one LOOP invocation │   │  ← the determinism
                      │   │  ┌────────────────────────────────┐  │   │    boundary is this box's
                      │   │  │  LOOP (non-deterministic)      │  │   │    edge
                      │   │  │  perceive→act→observe→critique │  │   │
                      │   │  │  reads Archetype.Loop          │  │   │
                      │   │  └────────────────────────────────┘  │   │
                      │   └──────────────────────────────────────┘   │
                      │      records result · maybe parks on HITL     │
                      └─────────────────────────────────────────────┘
                                          │
                                notify human on completion
```

---

## 2. The Archetype — the shared, declarative primitive

An **Archetype** is a versioned, registerable *description of one kind of unit of work*. It is
**data, not code** — so it can be stored in the registry (Postgres), validated, versioned,
retrieved by the router, and referenced by name from a system graph. It is the single artifact both
disciplines read: the Harness reads its **contract + harness policy**; the Loop reads its
**loop spec**.

It generalizes and unifies three things the CodeFabric engine already has as separate structures:
the factory's `AgentCard` (routing + typed I/O + ops), CodeFabric's `RoleConfig` (persona + tool
grants), and `subtasks.Definition` (capability tier for cost-aware model routing). One Archetype =
all three, coherent.

### 2.1 Schema (C#, registry-ready)

```csharp
record Archetype(
    // ── Identity ──────────────────────────────────────────────
    string ArchetypeId,                 // stable name, e.g. "code.implement-change"
    string Version,                     // semver; archetypes are versioned like agents
    string Name,

    // ── Intent — the HARNESS's router matches on this (§4.3 registry) ──
    string Capability,                  // prose the router/LLM matches on
    IReadOnlyList<string> Tags,         // cheap rule/keyword pre-filter (tier-1 routing)
    float[]? CapabilityEmbedding,       // optional pgvector match at scale (tier-2 routing)

    // ── Typed contract — the BOUNDARY both sides validate against ──
    JsonElement InputSchema,            // validated before the loop is dispatched
    JsonElement OutputSchema,           // validated before the artifact is recorded

    // ── Loop spec — LOOP ENGINEERING consults this ───────────────
    LoopSpec Loop,

    // ── Decision reuse — HARNESS may SKIP the loop on a learned hit (§6.2) ──
    DecisionCachePolicy Cache,

    // ── Harness policy — HARNESS ENGINEERING consults this ───────
    HarnessPolicy Harness);


record LoopSpec(
    string Persona,                     // system-prompt identity (the "role")
    LoopShape Shape,                    // how the inner cycle is structured (§4.2)
    ToolGrant[] Tools,                  // capabilities the loop may call (read/write/search/...)
    Capability CapabilityTier,          // low|medium|high|critical → cost-aware model routing
    ConvergencePolicy Convergence,      // when the loop is "done" (§4.3)
    EscalationPolicy Escalation,        // what to do when it can't converge (§4.4)
    RetrievalNeed[] Grounding,          // RAG + agent-memory sources injected as context (§6.1, §6.3)
    MemoryPolicy Memory);               // what durable agent memory to recall / write back (§6.3)


record ConvergencePolicy(
    int MaxIterations,                  // hard guard against infinite tool loops (CodeFabric: 20)
    string[] AcceptanceCriteria,        // testable "done" conditions the verifier checks
    string? VerifierArchetypeId,        // a *separate* loop that judges the output (self-critique)
    double Temperature);                // exploration vs determinism of the reasoning


record EscalationPolicy(
    int MaxAttempts,                    // attempts before escalation fires
    EscalationAction OnNonConvergence); // RetryModified | Split | AcceptWithDebt | EscalateToHuman

enum EscalationAction { RetryModified, Split, AcceptWithDebt, EscalateToHuman }

enum LoopShape { SingleShot, ToolCalling, PlanActVerify, DebateThenSynthesize, MapReduce }


record DecisionCachePolicy(              // learn a decision against an intent, reuse w/o the LLM (§6.2)
    bool Cacheable,                     // opt-in; NEVER for side-effecting loops (cache decisions, not effects)
    double ReuseThreshold,              // τ_high: intent cosine ≥ this → reuse the recorded decision, skip LLM
    double WarmStartThreshold,          // τ_low:  ≥ this → inject prior as a strong prior, still run (cheaper)
    CacheInvalidation InvalidateOn,     // Version | ContextSignature | Ttl (flags)
    bool PromoteOnlyIfVerified);        // learn only decisions that converged + verified + not human-rejected

[Flags] enum CacheInvalidation { None = 0, Version = 1, ContextSignature = 2, Ttl = 4 }


record MemoryPolicy(                     // durable agent memory across attempts / runs (§6.3)
    MemoryScope[] Recall,               // scopes to ground on before reasoning: Run (episodic) | Subject (semantic)
    bool Remember,                      // write learned patterns back on success
    string? Retention);                 // e.g. "subject:persistent, run:ephemeral"

enum MemoryScope { Run, Subject }        // episodic (this run) | semantic (durable, cross-run, per subject/domain)


record HarnessPolicy(
    DurabilityGrain Durability,         // WholeLoopAsStep | PerToolStep (§3.2, §6.3)
    HitlGate[] Gates,                   // where a human decision is required, + provider/SLA
    string SecurityZone,                // drives egress identity + provider selection
    EgressGrant[] Egress,               // per-target: M2M/managed-identity | OBO
    IsolationNeed Isolation,            // None | Worktree | Container (build sandbox)
    int MaxConcurrency,                 // dispatch fan-out cap for this archetype
    CostCeiling? Budget);               // optional per-loop spend ceiling (checkpoint-enforced)

enum DurabilityGrain { WholeLoopAsStep, PerToolStep }
enum IsolationNeed   { None, Worktree, Container }
```

### 2.2 Two kinds of Archetype (the recursion hook)

An Archetype describes either:

- an **Agent Archetype** — a single harnessed loop (one persona, one convergence cycle); or
- a **System Archetype** — a *graph of Archetypes* (nodes = archetypes, edges = typed artifacts),
  i.e. an Agentic System. Its `Loop.Shape` is `MapReduce`/graph and its "loop" is the deterministic
  system driver over child archetypes.

Because a System Archetype's nodes are themselves Archetypes, **the model is recursive** — identical
to the factory's "an Agentic System's agents may be child systems" (blueprint §1). The whole
software factory is one top-level System Archetype whose four nodes are the Deep-dive, Plan, Build,
and Verify System Archetypes.

### 2.3 A concrete Archetype (Build phase "implement a change")

```jsonc
{
  "archetypeId": "code.implement-change", "version": "1.2.0",
  "name": "Implement a scoped code change",
  "capability": "Given a task spec + retrieved context, produce compilable file changes as a diff.",
  "tags": ["code", "write", "implement"],
  "inputSchema":  { "$ref": "TaskSpec" },
  "outputSchema": { "$ref": "ChangeSet" },

  "loop": {
    "persona": "You are a senior engineer implementing a scoped change. Read before you write…",
    "shape": "PlanActVerify",
    "tools": ["read_file", "search_symbols", "write_file@shadow"],
    "capabilityTier": "medium",                         // → cost optimizer picks a mid model
    "convergence": {
      "maxIterations": 20,
      "acceptanceCriteria": ["compiles", "targeted tests pass", "diff limited to scoped files"],
      "verifierArchetypeId": "code.verify-change",      // a separate loop judges the output
      "temperature": 0.2
    },
    "escalation": { "maxAttempts": 3, "onNonConvergence": "RetryModified" },
    "grounding": [{ "kind": "hybrid-rag", "query": "symbols + neighbors of target" }],
    "memory": { "recall": ["Run", "Subject"], "remember": true,   // recall codebase gotchas; learn new ones
                "retention": "subject:persistent, run:ephemeral" }
  },

  "cache": {                                            // reuse a learned decision without the LLM (§6.2)
    "cacheable": true, "reuseThreshold": 0.97, "warmStartThreshold": 0.88,
    "invalidateOn": ["Version", "ContextSignature"],    // subject content hash change → invalidate
    "promoteOnlyIfVerified": true                       // only learn decisions that passed verify + approval
  },

  "harness": {
    "durability": "PerToolStep",                        // long/side-effecting → each write is a step
    "gates": [{ "when": "before-merge", "intent": "approval", "provider": "policy", "sla": "8h" }],
    "securityZone": "build",
    "egress": [{ "target": "git", "flow": "managed-identity" }],
    "isolation": "Worktree",                            // shadow clone / worktree per run
    "maxConcurrency": 4,
    "budget": { "softUsd": 1.50 }
  }
}
```

Everything the harness needs to *safely run* this unit and everything the loop needs to *actually
do* it live in one versioned record. Swap this record and you have a different unit of work with the
same engine underneath.

---

## 3. Harness Engineering — the outer discipline

**Definition.** Harness Engineering is the practice of building the deterministic, durable scaffold
that *hosts* loops without ever reasoning itself. Its whole job is: decide what runs next based only
on what is already recorded, run each non-deterministic unit exactly once, record its result,
validate contracts at every boundary, and suspend/resume across human pauses and crashes.

**It is the factory spec's deterministic driver + `Step<T>` + registry + HITL + sandbox (§§3, 4, 8),
named as a discipline.**

### 3.1 The five harness responsibilities

1. **Drive deterministically.** Replay top-to-bottom on every reactivation; branch *only* on
   recorded results. No LLM, no clock, no randomness, no I/O in the driver (spec §3.1).
2. **Memoize every loop.** Each loop invocation is `Step("loop:n", …)`: run once, record, replay for
   free on restart. Zero tokens re-billed on recovery (spec §3.2). This is the seam where a
   non-deterministic loop becomes a deterministic fact.
3. **Route via the registry.** `Route` is itself a memoized step over the Archetype catalog —
   rule/tag match → retrieval → LLM arbitration only when ambiguous (spec §4.3). The router matches
   on `Archetype.Capability/Tags/Embedding`.
4. **Gate at every contract and every HITL point.** Validate payloads against `InputSchema` before
   dispatch and artifacts against `OutputSchema` before recording. Park on `HumanGate` where the
   Archetype declares a gate — for minutes or for weeks — consuming nothing while parked (spec §4.7).
5. **Isolate side effects.** Where `Harness.Isolation` demands it, run the loop's tools in a
   worktree/container; never touch the working tree until an approved diff (spec §4.8, CodeFabric
   shadow-clone discipline).

### 3.2 Durability granularity is a harness decision, per Archetype

The harness reads `Archetype.Harness.Durability` to choose how finely to checkpoint a loop
(blueprint §4.6):

- **`WholeLoopAsStep`** — short/read-only loops (analyzer, verifier, planner). The entire loop is one
  `Step`. Simple; a crash re-runs the whole loop (cheap, no side effects lost).
- **`PerToolStep`** — long/side-effecting loops (implementer). Each tool call inside the loop is its
  own `Step`, so a crash resumes *mid-loop* without repeating a file write or re-billing prior turns.
  Side-effecting tools carry idempotency keys.

This is the single most important tuning knob the harness owns, and it is declared, not hard-coded.

### 3.3 What the harness guarantees (and what it refuses to do)

- **Guarantees:** exactly-once side effects, replay-safe recovery, bounded history (a completed
  loop/system collapses to one recorded artifact), typed boundaries, identity propagation
  (edge → run → system → loop → tool via `RequestContext`), auditable decision trace (the
  memoization log + OTel spans).
- **Refuses:** to make any semantic decision. The harness does not know *whether* a diff is correct
  or *which* approach is better. It only knows what was recorded and what the Archetype's policy
  says. All judgment is delegated to loops.

---

## 4. Loop Engineering — the inner discipline

**Definition.** Loop Engineering is the practice of building the non-deterministic cognitive cycle
that actually makes progress on a unit of work: it perceives context, acts through tools, observes
results, critiques itself, and converges on an artifact — or escalates. **It is CodeFabric's
`Executor.RunTurn` tool-calling loop plus the verify/advisor/escalation micro-cycle, named as a
discipline.**

A loop is the *only* place the LLM lives. It is wrapped, whole, inside a single harness `Step`, so
from the harness's point of view a loop is a pure function `input → artifact` that happens to be
expensive and fallible.

### 4.1 The canonical inner cycle

```text
Loop(archetype, input, groundedContext):
    messages = [ Persona(archetype), Task(input), groundedContext ]
    for i in 0 .. archetype.Convergence.MaxIterations:
        response = LLM(model = route(archetype.CapabilityTier), messages, tools = archetype.Tools)

        if response.hasToolCalls:
            for call in response.toolCalls:
                messages += ToolResult(dispatch(call))     # perceive → act → observe
            continue

        candidate = response.artifact
        verdict = Verify(archetype, candidate)             # self-critique (own or verifier archetype)
        if verdict.passed:
            return Validate(candidate, archetype.OutputSchema)   # typed, then hand back to harness
        messages += Critique(verdict.gaps)                 # feed gaps back; iterate
    raise NonConvergence                                   # → harness consults Escalation policy
```

This is directly CodeFabric's `RunTurn` (the tool-calling `for i < maxIterations` loop with a
terminal-tool exit) extended with an explicit verify-and-critique step so the loop *knows when it is
done* rather than just when the model stopped talking.

### 4.2 Loop shapes (chosen by `Archetype.Loop.Shape`)

Loop Engineering is largely the art of picking and tuning the right **shape** for a unit of work:

| Shape | Cycle | Use when | CodeFabric analog |
|---|---|---|---|
| `SingleShot` | one call, no tools | cheap, bounded transforms (summarize, commit message) | low-tier subtasks |
| `ToolCalling` | call → tools → repeat until stop | most read/analyze/implement work | `RunTurn` |
| `PlanActVerify` | plan → act → verify → critique → repeat | side-effecting work needing acceptance checks | implementer + verifier |
| `DebateThenSynthesize` | N independent attempts → judge → synthesize | wide solution space, high stakes (architecture) | architect + planner |
| `MapReduce` | fan-out over items → reduce | a *System* Archetype: the driver over child archetypes | DAG executor |

### 4.3 Convergence — the loop must know "done"

The weakest point of naive agents is that they stop when the model stops, not when the work is
correct. Loop Engineering fixes this with an explicit `ConvergencePolicy`:

- **Acceptance criteria** are testable (compiles, tests pass, schema-valid) — checked mechanically
  where possible, by a **verifier archetype** where judgment is needed. The verifier is *itself a
  harnessed loop* (CodeFabric's `RoleVerifier`/`RoleQA`), so its verdict is recorded and replay-safe.
- **`MaxIterations`** is the hard guard against infinite tool loops (CodeFabric fixes this at 20).
- **Temperature** is tuned per archetype: low for implementers (0.2), higher for divergent shapes.

### 4.4 Escalation — the loop must know "I'm stuck"

When a loop cannot converge within `MaxAttempts`, the harness consults the Archetype's
`EscalationPolicy` and takes one of four actions — lifted directly from CodeFabric's advisor
(`RoleAdvisor`):

- **`RetryModified`** — the description was ambiguous/too broad; a *revising loop* rewrites the task
  and retries.
- **`Split`** — the unit is too big for one loop; split into child archetypes (dynamic sub-graph).
- **`AcceptWithDebt`** — the remaining gap is non-critical; record the debt on the artifact and
  proceed (surfaced later at the approval gate).
- **`EscalateToHuman`** — blocked on a real decision; the harness parks on `HumanGate` and waits
  (minutes to weeks). **This is the only path from a stuck loop to a human**, and it is a harness
  action, not a loop action — the loop merely signals non-convergence.

This is the precise handshake between the two disciplines: **the loop reasons and may fail; the
harness decides what failure means and whether a human is needed.**

---

## 5. The unified algorithm

One recursive pattern. The **harness driver** (deterministic) instantiates a **loop** from an
**Archetype** for each unit of work, runs it as a memoized step, gates on contracts and HITL, and
recurses for System Archetypes. This is the factory's core algorithm (spec §8) with Archetypes and
the loop/harness split made explicit.

```text
# ══════════════════════════════════════════════════════════════════════════
#  HARNESS  (deterministic driver — replayed top-to-bottom; branches only on
#            recorded results; no LLM / clock / random / IO except via Step)
# ══════════════════════════════════════════════════════════════════════════

Step<T>(stepId, func):                          # the memoization seam (spec §8)
    if state.Results.has(stepId): return state.Results[stepId]   # REPLAY — 0 tokens
    r = await func(); state.Results[stepId] = r; await Persist(); return r


RunArchetype(archetypeId, input):               # entry point for ANY unit of work
    A = Registry.Resolve(archetypeId)           # the Archetype (data)
    Validate(input, A.InputSchema)              # typed boundary IN

    if A is SystemArchetype:                     # ── recurse: drive a graph of archetypes ──
        artifacts = {}
        for node in TopoOrder(A.Graph):          # nodes = archetypes, edges = typed artifacts
            sub = GatherInputs(node, input, artifacts)
            artifacts[node.id] = await Step(node.id, () => RunArchetype(node.archetypeId, sub))
        out = Assemble(artifacts)
    else:                                         # ── an Agent Archetype: run ONE harnessed loop ──
        out = await DriveLoop(A, input)

    Validate(out, A.OutputSchema)                # typed boundary OUT
    return out


DriveLoop(A, input):                             # the harness/loop handshake
    for attempt in 0 .. A.Loop.Escalation.MaxAttempts:
        # GROUNDING = hybrid RAG  +  recalled durable agent memory (§6.1, §6.3), recorded so replay is stable
        grounded = await Step("ground:"+attempt, () =>
            Merge(Retrieve(A.Loop.Grounding, input),
                  Memory.Recall(A.Id, A.Loop.Memory.Recall, input)))
        sandbox  = A.Harness.Isolation != None ? await Provision(A.Harness.Isolation) : null

        # ── The DECISION step. Its RESULT is recorded (Tier-0 within-run replay); its COMPUTE
        #    may be served from the learned cross-run cache (Tier-1) — skipping the LLM entirely.
        result = await Step("decide:"+attempt, () => DecideOrReuse(A, input, grounded, sandbox))

        if result.converged:
            for gate in A.Harness.Gates.where(g => g.triggersOn(result)):
                answer = await HumanGate("hitl:"+gate.id, gate.Request(result))   # park; days OK
                if answer.rejected:
                    LearnFromHuman(A, input, grounded, answer)   # human override → high-trust cache entry (§6.2)
                    continue                                     # loop again with human feedback
            LearnIfTrustworthy(A, input, grounded, result)       # promote decision to cache (§6.2)
            RememberIf(A, result)                                # write durable agent memory (§6.3)
            return result.artifact

        # non-convergence → the HARNESS decides what failure means (loop only signalled it)
        switch A.Loop.Escalation.OnNonConvergence:
            RetryModified:   input = await Step("revise:"+attempt, () => Revise(A, input, result)); continue
            Split:           return await RunArchetype(A.Loop.Escalation.SplitInto, input)   # dynamic sub-graph
            AcceptWithDebt:  return result.artifact.withDebt(result.gaps)
            EscalateToHuman: answer = await HumanGate("stuck:"+attempt, StuckRequest(result)); ...
    raise Exhausted


# ── Learned Decision Cache: reuse a decision against an intent without the LLM (§6.2) ──
DecideOrReuse(A, input, grounded, sandbox):
    if A.Cache.Cacheable:
        key = DecisionKey(A.Id, A.Version, Signature(input, grounded))    # id@version + context digest
        hit = DecisionCache.NearestValid(key)                             # exact btree, else pgvector near-match
        if hit and hit.similarity >= A.Cache.ReuseThreshold:
            return Converged(hit.decision)                                # REUSE — no LLM call at all
        prior = (hit and hit.similarity >= A.Cache.WarmStartThreshold) ? hit.decision : null
        return Loop(A, input, grounded, sandbox, prior)                   # warm-started or cold
    return Loop(A, input, grounded, sandbox, prior=null)


# ══════════════════════════════════════════════════════════════════════════
#  LOOP  (non-deterministic — the ONLY place the LLM lives; §4.1)
# ══════════════════════════════════════════════════════════════════════════

Loop(A, input, grounded, sandbox, prior):
    msgs = [ A.Loop.Persona, TaskOf(input), grounded ]
    if prior: msgs += PriorDecisionHint(prior)                # warm-start from a near-miss cache hit
    for i in 0 .. A.Loop.Convergence.MaxIterations:
        model = Route(A.Loop.CapabilityTier)                  # cost-aware model routing
        resp  = LLM(model, msgs, tools = A.Loop.Tools, temperature = A.Loop.Convergence.Temperature)
        if resp.hasToolCalls:
            msgs += resp.toolCalls.map(c => ToolResult(Dispatch(c, sandbox)))   # perceive/act/observe
            continue
        verdict = Verify(A, resp.candidate)                   # verifier archetype OR mechanical checks
        if verdict.passed: return Converged(resp.candidate)
        msgs += Critique(verdict.gaps)                        # self-correct and iterate
    return NonConverged(lastGaps)


# ══════════════════════════════════════════════════════════════════════════
#  ROUTING & HITL  (harness sub-steps)
# ══════════════════════════════════════════════════════════════════════════
# Routing is the same mechanism as DecideOrReuse, one level up: the intent→archetype choice is
# itself a cacheable learned decision, so a repeat intent drops from tier-3 LLM arbitration to a
# tier-0 vector lookup (§6.2).
Route(intent):  learned-decision-cache hit? → reuse ;  else  rule-match → retrieve top-k over
                Archetype cards → LLM-arbitrate only if ambiguous → promote the result to the cache
HumanGate(id, req): if recorded → replay; else sign unguessable token, MarkPending, provider.Send,
                    SetReminder(SLA); grain parks (consumes nothing); resume on provider callback
```

**Why this is correct under restart** (spec §8, restated for the split): the driver re-runs from the
top; every recorded `Step` — including each `decide:n` (whether the loop ran or the cache served it),
each per-tool step, each routing decision, each grounding retrieval, and each parked `HumanGate` —
replays instantly with no re-execution and no re-billing. The only non-determinism is *inside*
`Loop`, and `Loop` is always inside a `Step`, so replay is deterministic. **The decision cache never
breaks this:** it only affects *first-run compute* (was the LLM called, or was a learned decision
reused?); the outcome is recorded at `decide:n`, so replay reproduces exactly what happened even if
the cache has since changed. The harness/loop boundary **is** the determinism boundary.

---

## 6. Knowledge & memory — grounding, learned decisions, agent state

Three distinct planes sit under every loop, all backed by the one Postgres + pgvector (spec §4.9),
each answering a different question. Keeping them separate is what makes the system both cheap and
correct.

| Plane | Question it answers | Effect on the loop | Keyed by |
|---|---|---|---|
| **RAG grounding** (§6.1) | "what knowledge does this loop need to reason well?" | *feeds* the loop | intent / query → chunks |
| **Learned decision cache** (§6.2) | "have we already decided this intent — can we skip the LLM?" | *replaces* the loop | intent + archetype@version + context signature → recorded decision |
| **Agent memory / state** (§6.3) | "what has this agent done or learned that must persist?" | *resumes / warm-starts / grounds* the loop | scope (run / subject) |

> **RAG grounds reasoning; the decision cache short-circuits it; agent memory carries it forward.**
> All three are retrieval over the same store; only *what* they retrieve and *how the harness uses
> it* differ. `Step<T>` memoization is a fourth, orthogonal plane — exact replay *within* one run —
> and it is the spine that keeps the other three replay-safe.

### 6.1 RAG grounding (harness-provided, loop-consumed)

Declared per archetype in `LoopSpec.Grounding`. The harness runs retrieval as the memoized
`Step("ground:n", …)` and injects the result into the loop's opening context — hybrid pgvector dense
+ tsvector/BM25 lexical + Reciprocal Rank Fusion, AST-aware chunks for code (spec §4.5), behind
`IRetriever`.

- **Determinism.** Retrieval is non-deterministic (the index moves as the codebase/knowledge is
  re-ingested), but its result is *recorded*, so replay grounds the loop on exactly what it saw.
- **Grounding is a merge point.** Recalled agent memory (§6.3) is just another retrieval source
  merged into the same grounded context — the loop cannot tell knowledge-RAG from memory-RAG, and it
  shouldn't have to.
- **Data engineering first** (spec §3.6): the ingestion pipeline for each system's grounding is the
  prerequisite layer; reuse the uniform `IRetriever` contract, vary only the ingestion per domain.

### 6.2 The Learned Decision Cache — reuse a decision against an intent, without the LLM

**The requirement:** learn a decision against an intent and reuse it later without re-calling the
LLM. This is a *second tier* of memoization, and it must be understood against the first:

- **Tier 0 — exact within-run replay (`Step<T>`).** Keyed by `stepId`. Deterministic; the
  restart-safety spine. Reuses a result only *within the same run*. Already the engine's core.
- **Tier 1 — semantic cross-run decision cache (the "learned" tier).** Keyed by a **decision key** =
  normalized intent + `archetypeId@version` + a **context signature** (a digest of the salient
  inputs — for code archetypes, include the subject's content hash so a codebase change invalidates).
  On a hit, the harness returns the recorded decision and **the loop / LLM never runs**.

**What may be cached** (opt-in via `DecisionCachePolicy.Cacheable`):

- **Routing decisions** (intent → which archetype) — safest, highest-value. This literally *learns
  the router's tier-3 LLM arbitration*, so repeat intents collapse from an LLM call to a vector
  lookup (`Route` in §5).
- **Idempotent, side-effect-free loop outcomes** — classify, identify-affected-files, summarize,
  extract. Cache the *artifact*.
- **Never a side-effecting loop.** You cache the *decision or plan*, never the *effect*. An
  implementer's file writes are never served from cache; only its recorded plan may prime a
  warm-start.

**Match modes** (two thresholds tune the risk/reward):

- **Exact-key or high-similarity hit** (cosine ≥ `ReuseThreshold τ_high`) → **reuse**, skip the LLM.
- **Near-miss** (`WarmStartThreshold τ_low` ≤ sim < τ_high) → **warm-start**: inject the prior
  decision as a strong prior and still run the loop. Cheaper than cold, safer than blind reuse.
- **Below τ_low** → cold LLM.

**Correctness (the load-bearing rule).** The cache lookup is wrapped *inside* the memoized
`Step("decide:n", …)`. The harness records which decision was used, so replay reproduces exactly what
happened even though the cache may have changed since. This is precisely the discipline the factory
already applies to the router (spec §4.3: "the orchestrator records the returned decision; on replay
the recorded decision is replayed"). **A live cache read never happens on replay.**

**Promotion — this is the "learning" (only trustworthy decisions are kept):**

- A decision is promoted to the cache only if it **converged AND passed verification AND was not
  rejected at a HITL gate** (`PromoteOnlyIfVerified`). Failed, debt-laden, or human-rejected
  decisions are not learned (or are stored as negative examples that suppress reuse).
- **Human corrections are first-class training signal.** When a human overrides a decision at a HITL
  gate, the harness writes the *human's* decision to the cache with elevated trust (`LearnFromHuman`
  in §5). The next matching intent reuses the human's answer without asking again — **so the decision
  cache actively reduces future HITL parks.** This is genuine learning against intent, and the
  single highest-value feedback loop in the system.

**Invalidation:**

- **Archetype version bump** — the key embeds `@version`, so a new persona/policy invalidates cleanly.
- **Context-signature change** — e.g. the subject content hash moved (the codebase changed), so a
  stale code decision is not reused.
- **TTL + outcome tracking** — decisions whose later verification/human feedback proved them wrong
  are demoted or evicted; track `hit_count` and `last_good` to prune.

**Store.** A `decision_cache` table in the same Postgres, beside the RAG store (one dependency, spec
§4.9): pgvector index on the intent embedding + a btree on the exact key + a JSONB `decision` +
provenance columns (`archetype_version`, `context_sig`, `converged`, `verified`, `human_approved`,
`hit_count`, `created_at`). Behind an `IDecisionCache` seam.

> **Net effect.** The router's expensive LLM arbitration, repeated idempotent reasoning, and
> repeated human approvals for the same intent all collapse to a vector lookup. Where `Step<T>` saves
> tokens *within* a run, the decision cache saves them *across* runs — and, uniquely, saves *human
> attention* by not re-asking a question a human already answered.

### 6.3 Agent state & memory persistence

"Agent state" is three different things; conflating them is the classic mistake. Keep them separate:

**1. Run / step state (harness-owned).** The memoization log + recorded `Step` results. Durable in
Postgres via Orleans grain persistence — the spine of resumability (spec §3.2). Already covered.

**2. Loop working memory (per-invocation).** The conversation messages, scratch, and tool-call trace
*inside* one loop. Its persistence is governed by `Archetype.Harness.Durability`:

- **`WholeLoopAsStep`** → working memory is **ephemeral**; a crash re-runs the whole loop (cheap,
  read-only work, no side effects lost).
- **`PerToolStep`** → working memory is **checkpointed incrementally** (each tool call is its own
  step), so a crash resumes *mid-loop* without repeating a side effect or re-billing prior turns
  (blueprint §4.6).

This resolves the apparent tension with spec §4.1 ("dispatch with a unique grain id per invocation"
so agent grains don't serialize): the loop grain stays effectively **stateless per invocation** (no
bottleneck, horizontally scalable), and anything that must survive is written to the run grain's step
log or to the durable memory store below — **never held in a long-lived agent grain**.

**3. Cross-run agent memory (learned patterns).** CodeFabric's `JobMemory` — "patterns discovered so
far," fed to the replanner — generalized into durable, accumulating, scoped knowledge an agent
carries between attempts and across runs. It lives **not** in the ephemeral loop grain but behind an
`IAgentMemory` seam in Postgres, scoped by:

- **Run scope (episodic)** — what happened *this run* (approaches tried, dead ends hit). Grounds
  retries and replans within the run; discarded when the run seals.
- **Subject scope (semantic, durable)** — knowledge about a domain/codebase (conventions, gotchas,
  recurring structures). Grounds *future* runs on the same subject. This is the memory that makes the
  factory get better at a codebase over time.

```csharp
interface IAgentMemory {
    Task<IReadOnlyList<Memory>> Recall(string archetypeId, MemoryScope scope, string query, int k);
    Task Remember(string archetypeId, MemoryScope scope, Memory memory);   // idempotent, keyed
}
enum MemoryScope { Run, Subject }
```

Agent memory is retrieved and injected as grounding (§6.1) — it is *RAG over the agent's own
history* — and written via `Remember` when a loop discovers a durable pattern or when a run seals
(`RememberIf` in §5). Because recall flows through the same grounded-context merge, no loop needs
special-casing to benefit from it.

> **Why the three-way split matters.** It lets loop invocations stay stateless and horizontally
> scalable (spec §4.1) while agents still accumulate durable, growing memory — the two are only in
> tension if you conflate "the agent" with "the agent's memory." Separate them and both properties
> hold at once.

---

## 7. Running on the core platform — the five zones, deploy-anywhere

**Hard constraint: this entire machinery is built *on* the core platform in
[`agentic_platform_azure_v3.html`](agentic_platform_azure_v3.html) and must run unchanged
on-premise, on any VM, containerized, on Kubernetes, or on serverless-container hosts — including
fully air-gapped.** The payoff of the Harness/Loop/Archetype split is that it introduces **no new
infrastructure and no new datastore**: every element lands inside an existing zone of that diagram.

### 7.1 Where each element lands (nothing new is added)

| Platform zone (diagram) | Diagram element | HLA machinery it hosts |
|---|---|---|
| **Zone 1 — Client & Event Gateways** | Web UI/Chat, Slack/Teams, Background Triggers, API Webhooks | The **web intake edge** (§8) and every **`IHitlProvider`** ingestion path (send request out / resume on reply). The "submit and walk away" + notify surface. |
| **Zone 2 — Orleans Orchestration** | Grains hosting MAF, reasoning engine, multi-agent orchestrator, `IHitlProvider`, state auto-persist | Both disciplines live here. The **Harness** (`RunArchetype` driver, `Step<T>`, `DriveLoop`) is the deterministic grain; the **Loop** *is* the MAF agent inside the grain. System/Agent Archetype grains, the router grain, and `HumanGate` park/resume are all Zone-2 grains. |
| **Zone 3 — LiteLLM-Rust Gateway** | Dynamic Router, Token Tracker, Resiliency, Guardrails | **Every loop LLM call egresses here.** Capability-tier model routing → **Dynamic Router** + model-affinity; per-archetype budget ceilings + cost accounting → **Token Tracker**; PII/prompt-injection screening of grounded context → **Guardrails**; provider failover → **Resiliency**. `ILlmGateway` points at this. |
| **Zone 4 — External LLM Providers** | OpenAI, Anthropic, DeepSeek, **Local / vLLM** | The models loops call. **Local/vLLM is the on-prem / air-gapped path** — no external vendor required; failover chain is primary → secondary → local. |
| **Zone 5 — PostgreSQL (one instance)** | `grain_state_store`, `pgvector_store` | The entire durable spine. See §7.2. |

**The three knowledge/memory planes (§6) require no new database — they are rows and indexes in the
one Postgres the diagram already draws:**

| §6 plane / structure | Lands in Zone-5 card | Note |
|---|---|---|
| `Step<T>` memoization log + grain/agent state (§6.3 tiers 1–2) | `grain_state_store` | The diagram already says "Serialised MAF agent state per grain · Complete chat history (all turns) · write-through on each call · partitioned by tenant_id." That *is* loop working-memory persistence. |
| RAG chunks + embeddings (§6.1) | `pgvector_store` | Exactly the card's "Knowledge base chunks · embeddings · semantic search for RAG." |
| **`decision_cache`** (§6.2) | `pgvector_store` (same instance) | New table + pgvector index on intent embedding + btree on exact key. Co-located, one PG. |
| **`IAgentMemory`** subject/run scope (§6.3 tier 3) | `pgvector_store` | New table; retrieved as grounding — RAG over the agent's own history. |
| Archetype registry catalog | `grain_state_store` (authority grain) + Zone-2 router cache | Grain-persisted; router holds a cached snapshot (spec §4.3). |

Everything the two prior turns added — decision cache, agent memory, the Archetype registry — slots
into existing Zone-5 cards on the **same single Postgres instance** (spec §4.9). No sixth zone.

### 7.2 Deploy-anywhere — three portable parts

The whole platform is exactly **three runtime pieces**, each portable across every target:

1. **The .NET Orleans host** (Zones 1+2, co-hostable in one process) — an ordinary cross-platform
   .NET process (Windows/Linux/macOS).
2. **The LiteLLM-Rust gateway** (Zone 3) — a single native binary / sidecar container.
3. **PostgreSQL + pgvector** (Zone 5) — managed, self-hosted, or embedded.

| Target | How it runs | Notes |
|---|---|---|
| **On-prem / air-gapped** | Self-hosted PG; silo on a Linux/Windows VM or bare metal; **Zone 4 → Local/vLLM** (Qwen/Llama) | **Zero internet egress.** The four Azure-shaped surfaces are swapped at their seams (§7.3). This is the strictest target and it is fully supported. |
| **Single VM** | Co-host silo + gateway + PG on one box | Dev or small prod. Orleans localhost clustering or single-node ADO.NET. |
| **Container** | 3 containers (silo, gateway, PG) via compose, or one pod | Grain code identical to VM. |
| **Kubernetes** | Silo = Deployment (`minReplicas ≥ 1`), gateway = Deployment/DaemonSet, PG = StatefulSet/managed | Scale by replica count sharing the PG membership table — **no code change** (spec §9). |
| **Serverless (container-serverless)** | Stateless edges scale-to-zero; silo stays clustered & warm (≥ 2 for HA) | Decision, not limitation — see below. |

**Serverless — the settled decision.** Orleans is a **clustered, always-on** virtual-actor model —
**not** FaaS scale-to-zero (spec §9, blueprint §8). This is a *decision, not a limitation*:

- **The Orleans silo (Zone 2) stays clustered and always-on** — `minReplicas ≥ 1`, and **≥ 2 for
  HA**. **We deliberately accept giving up scale-to-zero of the silo, because the always-on cluster
  *is* the resiliency and scalability story** (below). Scale-to-zero of the *silo* would trade those
  away for idle-cost savings the park model already delivers — a bad trade for this system.
- **The stateless surfaces still scale-to-zero freely:** the **web intake edge**, the **HITL webhook
  receivers** (Zone 1), and the **LiteLLM-Rust gateway** (Zone 3) run on ACA / Cloud Run / Fargate /
  Knative with `minReplicas = 0`. Only the durable spine stays warm.
- **Why keeping the silo warm gives *true resiliency and scalability* (the reason for the trade):**
  - **Resiliency.** Run ≥ 2 silos sharing the Postgres membership table. A silo crash → its grains
    reactivate on a surviving silo from persisted state, and the memoization spine replays every
    recorded `Step` with **zero re-billed tokens** — a mid-run crash resumes exactly where it was.
    Parked HITL runs are just Postgres rows, so they survive any silo restart, redeploy, or
    node loss (spec §3.2, §4.7). Self-healing placement rebalances automatically.
  - **Scalability (horizontal, primary).** **Add silos sharing the membership table — no code
    change** (spec §9, blueprint §8). Virtual-actor placement distributes grains; `[StatelessWorker]`
    routers scale per silo; the unique-grain-id-per-invocation discipline (spec §4.1) spreads the
    loop population so nothing serializes on one activation. Scale out by raising the replica count.
  - **Idle cost is already near-zero without FaaS:** idle grains deactivate and a parked run consumes
    nothing (spec §3.5) — so the always-on posture costs only one small warm cluster, not per-run
    compute. You get serverless-like economics *and* a resilient, scalable cluster.
- **The escape hatch remains open but unused by default.** If a future deployment genuinely mandates
  scale-to-zero of the *durable spine itself*, that is a deliberate swap behind the `IWorkflow` seam
  (spec §11 keeps Durable Task / others as fallbacks) — an explicit re-architecture chosen for that
  environment, not this design's default.

### 7.3 Zero cloud lock-in — every Azure box is one adapter behind a seam

The diagram is drawn Azure-style, but **no application code is Azure-coupled**. Each cloud-shaped
dependency is a named seam (spec §3.4, §7) with an on-prem adapter:

| Concern | Diagram / Azure default | On-prem / air-gapped swap | Seam |
|---|---|---|---|
| Edge identity | Entra ID (OIDC/JWT) | Keycloak / any OIDC IdP | standard ASP.NET Core auth |
| Workload identity (egress) | Azure Managed Identity | vaulted cert/secret, SPIFFE/SPIRE | `ITokenBroker` |
| HITL channel | Gmail / Teams | SMTP, self-hosted Mattermost, generic webhook | `IHitlProvider` |
| LLM inference | OpenAI / Anthropic | **Local / vLLM** (Zone 4) | `ILlmGateway` (Zone 3) |
| Secrets | Azure Key Vault | HashiCorp Vault / OS keychain | secrets seam |
| Persistence | Azure DB for PostgreSQL | self-hosted / embedded PG + pgvector | Orleans ADO.NET provider |
| Vector store | pgvector on the same PG | pgvector (unchanged) or Qdrant/Weaviate | `IVectorStore` |

> **The identical grain code runs on Azure and air-gapped on a single Linux VM — only provider
> configuration changes** (spec §9: "the grain code never changes dev → prod; only provider
> configuration does"). Preserving that property is a hard invariant (§11.12): the default adapters
> may be Azure, but a complete on-prem adapter set must always exist and be selectable by config
> alone.

---

## 8. The web intake → detached execution → notify lifecycle

The user requirement: *a web interface where the team submits work and walks away; the system runs
in complete isolation, may wait a long time for inputs, and notifies on completion.* This maps onto
**Zone 1 → Zone 2** of the platform (§7) and is a direct consequence of the harness being durable
and HITL being park/resume — it needs no new machinery, only a lifecycle framing.

```
   ┌─────────┐  submit   ┌──────────────┐  start run   ┌────────────────────────────┐
   │  Team   │──────────▶│  Web intake  │─────────────▶│  RunArchetype(top-system)  │
   │ (web UI)│           │ (ASP.NET     │  (fire &     │  headless, isolated grain  │
   └─────────┘           │  Core edge)  │   forget)    └────────────┬───────────────┘
        ▲                └──────────────┘                           │
        │                                                           │ needs a decision?
        │   notify (email/Teams/web push) on:                       ▼
        │   • HITL gate reached  • job completed  • job failed   HumanGate parks
        └───────────────────────────────────────────────────────  (minutes → weeks,
                        answer via web/email/webhook  ◀───────────  consumes nothing)
```

1. **Intake (synchronous, seconds).** The team submits a requirement through the web UI. The edge
   authenticates (OIDC/JWT), seeds identity into `RequestContext` (spec §4.11), starts the top-level
   run grain, and **returns immediately with a run id**. The submitter walks away.
2. **Detached execution (headless, isolated).** The run drives the top System Archetype
   autonomously. Grains activate on demand and **deactivate when idle** — a run waiting on a human is
   *just rows in Postgres*, costing no compute and no tokens, surviving every restart/redeploy
   (spec §3.5, §4.7). This is the "waits for a long time" requirement, for free.
3. **Human touchpoints, only when required.** When a loop escalates or an Archetype gate fires, the
   harness parks on `HumanGate` and notifies the team through the configured provider (email first;
   Teams/Slack/web push later). The person answers from the web UI, a reply, or an external
   approval-system webhook — the correlation token resumes the exact step.
4. **Completion notification.** On terminal success/failure the harness fires a notification with the
   run id and a link to the assembled artifact + decision trace. The web UI is authoritative for
   reviewing the diff and approving the merge (CodeFabric: "admin UI authoritative for actions").

The web layer is a thin `IHitlProvider` + run-intake edge over the same durable engine — no separate
job system.

---

## 9. Method — building any new software with this

A repeatable procedure. Steps 1–4 are **Loop/Archetype design** (product work); steps 5–7 are
**Harness configuration** (reused platform, policy only); step 8 is operate.

1. **Decompose into System Archetypes.** Find the bounded sub-problems that each yield one clear
   deliverable. For the factory: Deep-dive → Plan → Build → Verify. Let depth follow real structure,
   not symmetry (blueprint §9.1).
2. **Define the typed contracts (the edges).** Spec → TaskGraph → ChangeSet → Evidence. This is the
   highest-leverage step; do it first and precisely (spec §12). Contracts are the Archetypes'
   `InputSchema`/`OutputSchema`.
3. **Author the Agent Archetypes.** For each unit of work inside a system, write one Archetype:
   persona, `LoopShape`, tool grants, capability tier, convergence + escalation. Reuse CodeFabric's
   proven personas as a starting library (planner, analyzer, implementer, reviewer, verifier,
   advisor, replanner, architect, qa, merger, resolver).
4. **Choose loop shape + convergence per Archetype.** SingleShot for cheap transforms; PlanActVerify
   for side-effecting work; DebateThenSynthesize where the solution space is wide. Give each testable
   acceptance criteria and a verifier archetype where judgment is needed.
5. **Set harness policy per Archetype.** Durability grain (whole-loop vs per-tool), isolation
   (worktree for anything that writes), egress identity per target (M2M/managed vs OBO), security
   zone, concurrency, budget ceiling.
6. **Place the HITL gates.** Where a human decision is genuinely required; classify minutes-to-hours
   (email/Teams) vs days-to-weeks (webhook/BPM); set provider + SLA/escalation per gate
   (blueprint §9.4).
7. **Set knowledge & memory policy (§6).** Per archetype: the RAG grounding sources; the
   `DecisionCachePolicy` (which decisions are cacheable, reuse/warm-start thresholds, invalidation
   keys — start with routing decisions and idempotent read-only loops only); the `MemoryPolicy`
   (which scopes to recall, whether to remember). Build the ingestion pipeline for each system's
   grounding.
8. **Register + wire.** Seed the Archetype registry from config; provision the `decision_cache` and
   `IAgentMemory` stores alongside RAG in the one Postgres; register authz policies once (edge +
   cluster filter); tag OTel spans with run / system / archetype / decision rationale and
   cache-hit/miss.
9. **Submit and operate.** Point the web intake (Zone 1) at the top System Archetype. Everything
   below is the reused engine — and it gets cheaper and needs fewer human touchpoints over time as
   the decision cache and subject memory fill in.
10. **Pick the deployment target (§7).** The same build runs on-prem/air-gapped, single VM,
    container, K8s, or serverless-container. Choose the LLM path (external vs Local/vLLM) and swap
    the four Azure-shaped seams for on-prem adapters where required — config only, no code change.

**What you reuse unchanged, every time:** the harness (driver + `Step<T>` + registry + HITL + auth +
sandbox + observability), the retrieval/decision-cache/memory planes, the loop cycle, and this
algorithm. **What you author per software:** the system graph, the typed contracts, the
**Archetypes**, and the per-archetype grounding/cache/memory policies. That is the whole point of the
split.

---

## 10. Mapping to the concrete stacks

| Concept here | Agent Factory (.NET/Orleans) spec | CodeFabric (proven) |
|---|---|---|
| Harness / deterministic driver | `RunOrchestrationGrain` driver (§4.2, §8) | `Engine.Orchestrate` + `DAGExecutor` |
| `Step<T>` memoization | thin helper over Orleans persistence (§3.2, §8) | checkpoint-based durability (turn/subtask/gate boundaries) |
| Loop (inner cycle) | MAF agent in a grain, `Invoke` (§4.1) | `Executor.RunTurn` tool-calling loop |
| Archetype (identity+routing) | `AgentCard` (§7) | — |
| Archetype (persona+tools) | MAF system prompt + function tools | `RoleConfig` + `ToolSet` (11 roles) |
| Archetype (capability tier) | `AgentOps.cost/latency` | `subtasks.Definition.CapabilityRequired` → cost optimizer |
| Convergence / verify | typed `OutputSchema` validation | `RoleVerifier` / `RoleQA` structured verdicts |
| Escalation actions | (open item) | `RoleAdvisor`: retry_modified / split / accept_with_debt / escalate |
| RAG grounding (§6.1) | `IRetriever` pgvector + tsvector + RRF (§4.5) | hybrid retrieval + AST chunking + rerank companion |
| Learned decision cache (§6.2) | memoized `Route` as recorded step (§4.3, §8); `IDecisionCache` (new) | — (new capability; extends the router) |
| Agent memory (§6.3) | `IAgentMemory` over Postgres (new); grain persistence (§3.2) | `JobMemory` (patterns → replanner) |
| HITL park/resume | `HumanGate` + `IHitlProvider` (§4.7) | approval gates + autonomy levels + notifications |
| Isolation | build sandbox, shadow-clone (§4.8) | shadow clones / worktrees, apply-on-approve |
| Web intake + notify | ASP.NET edge + provider notifications (§4.11) | admin UI authoritative + email/Teams/desktop |
| System Archetype recursion | hierarchy of Agentic Systems (blueprint §1) | plan → DAG of subtasks (levels, barriers) |

The Agent Factory spec supplies the durable Orleans runtime and the security/identity spine;
CodeFabric supplies the battle-tested loop, role library, capability-tier routing, escalation
taxonomy, and shadow-clone approval. **This document is the algorithm that unifies them: Archetypes
hung on a harness, run as loops.**

---

## 11. Design invariants (do not violate without discussion)

1. **The harness never reasons; the loop never persists.** All judgment is in loops; all durable
   state and control flow is in the harness. The boundary between them is the determinism boundary.
2. **Every loop is exactly one memoized `Step`.** No LLM call exists outside a `Step`. Recovery
   re-bills zero tokens.
3. **The Archetype is data, versioned, and the single source of both contract and behavior.** No
   persona, tool grant, or gate is hard-coded in a loop or driver — it is read from the Archetype.
4. **Typed contracts are validated at every boundary** — in before dispatch, out before recording.
5. **A human is reached only through `HumanGate`, only where an Archetype declares a gate or a loop
   escalates to human.** Parked runs consume nothing and may wait for weeks.
6. **Isolation before any write.** Anything that mutates runs in a worktree/container; the working
   tree changes only on approved diff.
7. **Recursion is uniform.** A System Archetype, an Agent Archetype, and the whole factory are the
   same shape and run through the same `RunArchetype`.
8. **Cache decisions, never effects.** The learned decision cache serves routing choices and
   idempotent, side-effect-free outcomes only — never a side-effecting loop's effects.
9. **Decision reuse is recorded, never live on replay.** Every cache lookup lives inside the
   `decide:n` step; replay reproduces the recorded outcome regardless of the cache's current state.
10. **Only trustworthy decisions are learned.** Promote to the cache only what converged, verified,
    and was not human-rejected; a human override is learned with elevated trust so it is not re-asked.
11. **The agent is not its memory.** Loop invocations stay stateless and horizontally scalable;
    durable agent memory lives behind `IAgentMemory`, not in a long-lived agent grain.
12. **No cloud lock-in; deploy-anywhere is non-negotiable (§7).** Every element lands in an existing
    zone of the core platform — no new infrastructure, no sixth zone, one Postgres. Every external
    dependency is a seam; default adapters may be Azure, but a complete on-prem / air-gapped adapter
    set (Local/vLLM inference, self-hosted IdP, vaulted workload identity, self-hosted PG) must
    always exist and be selectable by configuration alone — the grain code never changes.

---

*Companion documents: [`agentic-software-factory-design.md`](agentic-software-factory-design.md),
[`enterprise-agentic-blueprint.md`](enterprise-agentic-blueprint.md). Grounded in the CodeFabric
engine (`internal/faber-core/engine`, `internal/faberwork/agents`, `internal/faberwork/subtasks`).*
