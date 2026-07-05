# Enterprise Agentic AI — Reference Architecture Blueprint

> A reusable technical architecture for building **any** enterprise agentic AI solution. The
> organizing idea: a business problem decomposes into a hierarchy of **Agentic Systems**, each of
> which is itself an orchestration over **multiple agents**. The same engine — deterministic durable
> orchestration, a meta-agent registry, typed contracts, human-in-the-loop, and enterprise auth —
> runs every instantiation. The Software Factory (separate spec) is one such instantiation; a loan
> origination flow or a finance close is another.

---

## 1. The central abstraction: the Agentic System

A **phase is not a step — it is an Agentic System.** An Agentic System is a bounded sub-problem that
produces one clear deliverable, realized as an orchestration over a population of cooperating agents.

The whole solution is a **typed graph of Agentic Systems**:

```
Business input
   |
   v
Solution orchestration (deterministic driver over a system graph)
   |-- Agentic System A  (driver over its own agents) -> typed Artifact A
   |-- Agentic System B  (driver over its own agents) -> typed Artifact B   (consumes A)
   |-- Agentic System C  ...                                                 (fan-out / fan-in)
   v
Assembled business outcome
```

Properties of the abstraction (they hold at every level — the pattern is recursive):

- **An Agentic System is an Orleans orchestration grain** running a deterministic driver loop over
  its agents. It consumes a typed input contract and emits a typed output artifact.
- **Recursion.** An Agentic System may contain sub-systems (child orchestrations), not just agents.
  The solution graph, a system, and a sub-system are all the same shape.
- **The system boundary is the unit of durability, HITL, and retry.** A crash inside one system
  replays only that system; a human pause inside it parks only it; a completed system's artifact is
  sealed in its parent.
- **Bounded history.** When a system completes, its internal history collapses to a single recorded
  artifact in the parent — so history stays bounded however busy a system is internally.
- **Depth follows real structure, not symmetry.** A system with genuine multi-agent collaboration
  warrants internal orchestration; a system that is "one rich agent + a tool" can be a single
  activity. Match machinery to where agent cooperation actually exists.
- **The inter-system typed contracts are the highest-leverage design artifact.** They are the only
  thing each level knows about the level below. Define them precisely first.

**The software factory expressed in this model:** its Agentic Systems are Deep-dive → Plan → Build →
Verify, with contracts Spec → TaskGraph → ChangeSet → Evidence. Swap those systems and contracts and
the same engine solves a different business problem (Section 11).

---

## 2. Concluded stack

| Concern | Choice |
|---|---|
| Language | C# (.NET) |
| Agent abstraction | Microsoft Agent Framework (MAF) — agents hosted inside Orleans grains |
| Agent runtime | Microsoft Orleans (virtual actors / grains) |
| Durable state | Orleans grain persistence (free with the runtime) |
| Durable execution (replay / memoization) | Thin in-house helper over Orleans persistence |
| Orchestration | Orleans grain as a deterministic driver (per Agentic System, recursive) |
| Meta agent / registry | Orleans grains — authority registry grain + `[StatelessWorker]` router grain |
| State / persistence store | PostgreSQL (Orleans membership + grain state + reminders, RAG, memoization log) |
| Knowledge / retrieval | pgvector (dense) + tsvector/BM25 (lexical) + Reciprocal Rank Fusion |
| LLM access | OpenAI-compatible gateway behind an `ILlmGateway` seam |
| Human-in-the-loop | Provider abstraction (email / Teams / Slack / webhook), async suspend/resume |
| Auth / authz | ASP.NET Core auth at edges; `IAuthorizationService` + claims inside Orleans |
| Observability | OpenTelemetry → Prometheus + Grafana (+ distributed tracing); .NET Aspire (dev) |
| Deployment | Cross-platform .NET process: Windows, Linux, macOS, container, Kubernetes, cloud |

---

## 3. Core principles

### 3.1 The determinism boundary

Every Agentic System's driver is split into deterministic orchestration and non-deterministic work:

- **Deterministic orchestrator (driver).** Replayed on every grain reactivation; branches **only** on
  recorded results. No LLM calls, no clocks, no randomness, no I/O.
- **Activities / steps.** All side effects and non-determinism — LLM calls, agent dispatch, registry
  reads, retrieval, tool/action execution. Each runs once and its result is recorded.

### 3.2 Event memoization (durable execution)

On reactivation, the driver re-runs its deterministic code, but each already-completed step replays
its recorded result instead of re-executing — no duplicate side effects, **no LLM tokens re-billed**.
Orleans persistence gives crash-recovery of state; a thin helper (`Step<T>`, Section 8) short-circuits
any step already recorded.

### 3.3 Durable state vs durable execution

Orleans persistence gives **durable state** automatically. **Durable execution** (replay +
memoization) is the thin helper on top — a deliberate, accepted small piece of hand-rolled logic
rather than a separate engine.

### 3.4 Seams (ports & adapters)

Every external dependency sits behind an interface; implementations are swappable and named
`<Solution>.[Aspect].[Implementation]`. Platform abstractions over concrete coupling; pragmatic over
over-engineered.

### 3.5 Isolation by default; humans only when needed

A solution runs headless and contacts a human only through a provider channel when a decision is
required. A parked HITL request consumes no compute and no tokens while waiting — for minutes or for
weeks.

### 3.6 Knowledge/data engineering first

Retrieval and ingestion are the prerequisite layer. Agentic reasoning sits on top of solid retrieval,
not the reverse.

---

## 4. Architecture components

### 4.1 Agent runtime — Orleans

- Agents are **MAF `AIAgent` instances hosted inside Orleans grains** — durable state, single-threaded
  safety, automatic activation/placement, horizontal scale by adding silos.
- **Address with a unique grain id per invocation** (`"{agentType}/{runId}/{stepId}"`) so concurrent
  invocations distribute; a stable id only for a deliberate stateful session.
- Grains are activated on demand and deactivated when idle; "always on" only where needed (a reminder).

### 4.2 The Agentic System — orchestration grain as deterministic driver

- Each Agentic System is an orchestration grain running the generic driver loop (Section 8) over its
  agents, consuming a typed input contract and emitting a typed output artifact.
- Systems compose into a **typed graph** (sequential, fan-out/fan-in, conditional). The graph
  definition is data, not hard-coded — the engine executes any valid system graph.
- Recursion: a system's "agents" may themselves be child systems.

### 4.3 Meta agent / agent registry — Orleans grains

**Split authority from traffic.**

- **Registry grain (authority).** A single governed grain owning registration, validation, and
  versioning of the agent catalog. Write-light, so a singleton is fine — nothing reads through it on
  the hot path.
- **Router grain (`[StatelessWorker]`).** Multiple local activations per silo (no chokepoint); holds
  a cached snapshot and answers `Route`/`Discover` from cache.

**Agent card** = capability description (router/LLM matches on this) + typed I/O schema (validated
before dispatch) + operational metadata (cost, latency, security zone, requiresHITL, concurrency,
grain type).

**Routing tiers (cheap → expensive):** rule/tag match → retrieval ranking (in-memory for small N,
pgvector at scale) → LLM arbitration only when ambiguous.

**Determinism tie-in:** the driver calls `Route` **as a memoized step**, so the router may be
non-deterministic (LLM arbitration) yet replay-stable — the decision is recorded and replayed.

**Cache freshness:** registry exposes a monotonic `GetVersion()`; the router reloads only when it
moves (poll) or subscribes to a change stream (push).

**Dispatch gate:** validate the payload against the card's `InputSchema` before dispatch. Routing
decides; the orchestrator dispatches — keep the two separate. Do **not** expose every agent as a tool
to every other agent (context blowup); cross-agent routing belongs in the registry.

### 4.4 LLM gateway

- An **OpenAI-compatible gateway** (e.g. a Rust gateway such as TensorZero, or a managed/Python LiteLLM
  proxy) run as a separate process; .NET talks OpenAI-compatible HTTP to it via `ILlmGateway`, and the
  MAF chat client points at the gateway base URL. The gateway gives central routing, fallbacks, key
  management, and spend control; the choice never touches application code.

### 4.5 Knowledge / retrieval tier

- **Hybrid retrieval:** pgvector (HNSW) dense + tsvector/BM25 lexical, merged with Reciprocal Rank
  Fusion, behind `IRetriever` / `IVectorStore` (swappable backend).
- **Domain ingestion** is per solution: chunk and index whatever the agents must ground on
  (documents, records, code, tickets). For code-heavy domains, AST-aware chunking; for document
  domains, semantic + structural chunking. The retrieval contract is uniform; the ingestion is
  domain-specific.

### 4.6 Tools / actions

- **Function tools = an agent's own capabilities.** Any C# method (instance methods included) becomes
  a tool via `AIFunctionFactory.Create(...)`; the MAF function-invoking loop calls them automatically.
- **Durability choice per agent:** short/read-only agent → wrap the whole `RunAsync` as one memoized
  step; long/side-effecting agent → surface each tool call as its own memoized step (via MAF Tool
  Approval or declaration-only tools) so a crash resumes mid-agent without repeating side effects or
  re-billing prior turns. Side-effecting tools need idempotency keys or must be durable steps.
- **Enterprise egress** (systems of record, APIs) goes through a policy gateway, with `ITokenBroker`
  selecting the OAuth2 flow **per target** on the rule of whose authority the call carries:
  **M2M / client-credentials** (default, system-scoped — the agent acts as itself; prefer **managed
  identity** over a client secret where available; headless-run-friendly, no expiring user session)
  for trusted first-class actions, and **on-behalf-of (OBO)** only where the downstream must enforce
  the *user's own* entitlements. Give each agent/zone a distinct, narrowly scoped client/managed
  identity — never one shared super-client. Token acquisition, not request auth (Section 6).
- **Isolated execution** where a tool runs untrusted/heavy work (e.g. building code, large
  computations): a container or worktree per run, event-driven, not inline in the orchestrator.
  Optional capability, used only by solutions that need it.

### 4.7 Human-in-the-loop — provider abstraction (incl. long-horizon)

HITL is a **transport-agnostic provider abstraction** (`IHitlProvider`). The driver hands `HumanGate`
a request and gets an answer keyed by a correlation token, regardless of channel.

- **Two legs:** "send request out" (provider-specific) and "resume via the shared
  `IHitlResponseSink`." Providers: email (polling), Teams/Slack (webhook receivers), and a generic
  **webhook/callback** provider for integration with external approval/BPM systems.
- **Correlation token** (run grain id + step id, signed/unguessable, ideally single-use) travels out
  and back, however the provider carries it.
- **Request intent, not presentation:** free-text / approval / choice + body; each provider renders to
  its native affordance (email reply, Adaptive Card, Block Kit, portal task).
- **Long-horizon approvals (days to weeks).** The same mechanism covers offline approvals — e.g. a
  finance or compliance reviewer who signs off after several days. The provider registers the request
  with an external system and supplies a callback URL; the grain parks (just rows in Postgres,
  surviving restarts and redeploys); on approval the external system fires a webhook to an
  authenticated endpoint, which verifies it and calls the sink to resume from the exact step. This is
  Orleans-plus-persistence's home turf.
- **Robustness at this timescale:** authenticate the callback (mTLS/HMAC/signed token); make
  `SubmitAsync` idempotent (the memoization helper gives this — duplicate deliveries hit the
  already-recorded replay path); keep the resume contract in Postgres (never an in-memory waiter);
  use Orleans reminders for SLA timeout/escalation/auto-decision.
- **Typed decision:** approver identity, decision, reason, conditions, timestamp recorded as the step
  result for resumption and audit.
- **Provider selection as policy** keyed on operational metadata (zone, urgency): routine approvals to
  Teams, sensitive gates to email/webhook for audit, escalations fanned out.

### 4.8 Authentication & authorization

Four surfaces, the standard .NET stack reused in different forms.

- **HTTP edges (full reuse).** Ingress, dashboards, HITL webhooks are ordinary ASP.NET Core: OIDC/JWT
  against the IdP (e.g. Entra ID), `[Authorize]`, policy-based authz, claims. Reuse the framework, not
  ASP.NET Core *Identity* (federate to the IdP, don't run a user store).
- **Inside the Orleans cluster (the important one).** Grain calls are not HTTP, so middleware /
  `HttpContext` / `[Authorize]` don't run. Reuse the authorization **engine** — `ClaimsPrincipal`,
  `IAuthorizationService`, the same policies — but enforce via an Orleans **grain call filter**, and
  propagate identity across grain hops via **`RequestContext`**:

```csharp
// Edge: after ASP.NET auth, seed a serializable claims set into the call chain.
RequestContext.Set("claims", user.Claims.Select(c => (c.Type, c.Value)).ToArray());
await grainFactory.GetGrain<ISolutionGrain>(runId).Start(input);

// Anywhere in the cluster: reconstruct the principal (RequestContext flows it for free).
static ClaimsPrincipal CurrentPrincipal() {
    var claims = (ValueTuple<string,string>[])(RequestContext.Get("claims") ?? Array.Empty<...>());
    return new ClaimsPrincipal(new ClaimsIdentity(
        claims.Select(c => new Claim(c.Item1, c.Item2)), "orleans"));
}

// Enforce with the SAME engine + policies, via a grain call filter (middleware-equivalent).
sealed class AuthorizationGrainFilter(IAuthorizationService authz) : IIncomingGrainCallFilter {
    public async Task Invoke(IIncomingGrainCallContext ctx) {
        var policy = ctx.ImplementationMethod.GetCustomAttribute<GrainAuthorizeAttribute>()?.Policy;
        if (policy is not null) {
            var r = await authz.AuthorizeAsync(CurrentPrincipal(), resource: ctx, policy);
            if (!r.Succeeded) throw new UnauthorizedAccessException(policy);
        }
        await ctx.Invoke();
    }
}
```

  Policies are registered once and shared by the API host and the silo; only the enforcement point
  moves from middleware to a grain filter. Passing the call context as `resource` enables
  resource-based authz ("act on this run / this zone"). `RequestContext` values must be serializable —
  propagate claims/tokens, not a raw `ClaimsPrincipal`. Secure cluster transport (silo TLS) separately.
- **Enterprise egress (not request auth).** `ITokenBroker` selects per target between **M2M /
  client-credentials** (default; managed identity preferred over secrets; system-scoped;
  headless-friendly) and **OBO** (user-scoped enforcement only), with a distinct narrowly scoped
  identity per agent/zone. Microsoft.Identity.Web / MSAL / `Azure.Identity` back both flows.
- **Identity propagation is the spine** (and why MCP is rejected): the acting user's identity must flow
  edge → solution grain → system grains → tools, or agents act with ambient authority — the
  confused-deputy problem.
- **Headless-run caveat:** runs may outlive the user's session; delegated tokens expire. Capture
  refreshable tokens / recorded authorization up front, and re-gate sensitive egress through HITL for
  a live identity.

### 4.9 Persistence — one PostgreSQL

One Postgres carries Orleans membership, grain state, and reminders (ADO.NET provider); RAG (pgvector +
tsvector); and the memoization/step log. It is the most loaded dependency — the first place to split
by schema/instance if load demands.

### 4.10 Observability

- **OpenTelemetry** backbone. **.NET Aspire** for dev dashboards. **Prometheus + Grafana** for prod
  metrics, plus a **tracing backend (Tempo/Jaeger)** — distributed traces (one trace per run across
  systems/agents/steps) are the primary debugging instrument, so make tracing first-class.
- **Orleans Dashboard** for runtime/grain health. The authoritative **decision trace** is the
  memoization/step log plus the OTel spans (tag spans with run id, system, chosen agent, rationale) —
  not the Orleans Dashboard, which is runtime health only.

---

## 5. Integration / wire policy — no MCP on the wire

- **MCP is rejected as the cross-boundary integration contract.** Its trust model assumes client and
  server share a blast radius: identity doesn't propagate (confused-deputy), a dynamic tool list can't
  be governed, and server-supplied descriptions/results are an injection/rug-pull vector. Fine *inside*
  a product where you own both ends and identity is established.
- **Internal = native typed contracts** (registry, typed I/O schemas, validated, versioned, governed).
- **Enterprise tool calls go through a policy gateway + per-agent managed identity** — not MCP.
- **A2A** fits better than MCP only at a genuine external boundary (opaque agents, enterprise identity).
- Optional: MCP **strictly internally**, behind your own policy/identity layer; never as the external
  contract.

---

## 6. Seams (interfaces)

```csharp
// Orchestration / durable execution
interface IWorkflow                  // deterministic driver abstraction (engine-swappable)

// Meta agent / registry (Orleans grains)
interface IAgentRegistryGrain        // authority: register/deregister/heartbeat/version/snapshot
interface IAgentRouterGrain          // [StatelessWorker]: Route / Discover over cached cards
interface IAgentGrain                // MAF agent hosted in a grain: Invoke
interface IAgenticSystemGrain        // an Agentic System: Run(typed input) -> typed artifact

// LLM
interface ILlmGateway                // OpenAI-compatible HTTP to the gateway

// Knowledge / retrieval
interface IRetriever                 // hybrid retrieve (pgvector + tsvector + RRF)
interface IVectorStore               // swappable vector backend

// Human-in-the-loop
interface IHitlProvider              // channel: email / Teams / Slack / webhook — send out, own ingestion
interface IHitlResponseSink          // shared resume path: providers funnel parsed responses here
interface IPendingHitlRegistry       // which runs are parked (gate polling providers)

// Auth (cross-cutting)
IIncomingGrainCallFilter             // in-cluster authz (uses IAuthorizationService + policies)
interface ITokenBroker               // egress: selects M2M (client-creds/managed identity) | OBO per target
```

**Agent card schema:**

```csharp
record AgentCard(
    string AgentId, string Version,
    string Capability,                 // prose the router/LLM matches on
    IReadOnlyList<string> Tags,        // cheap rule/keyword pre-filter
    float[]? CapabilityEmbedding,      // optional, for pgvector retrieval at scale
    JsonElement InputSchema,           // validated before dispatch (typed contract gate)
    JsonElement OutputSchema,
    AgentOps Ops);                     // cost, latencyHint, securityZone, requiresHitl,
                                       // maxConcurrency, grainType
```

---

## 7. Core algorithm

One recursive pattern at every level: a **deterministic driver** whose non-deterministic units are
**memoized steps**, with **meta-agent routing** as a step and **HITL** as durable suspend/resume.

```text
# ── Memoization helper (the "small helper") ───────────────────────────────
async Step<T>(stepId, func):
    if state.Results.contains(stepId):
        return state.Results[stepId]          # REPLAY — no re-execution, no token cost
    result = await func()                     # FIRST RUN — real side effect
    state.Results[stepId] = result
    await state.WriteStateAsync()             # checkpoint to Postgres
    return result


# ── Solution orchestration: execute a typed graph of Agentic Systems ──────
# The graph (nodes = systems, edges = typed artifacts) is DEFINITION, not hard-coded.
SolveProblem(input):
    artifacts = {}
    for system in TopologicalOrder(SolutionGraph):
        sysInput = GatherInputs(system, input, artifacts)          # typed edges in
        artifacts[system.id] = await Step(system.id, () =>
            GetGrain(IAgenticSystemGrain, runId + "/" + system.id).Run(sysInput))
        Validate(artifacts[system.id], system.OutputContract)      # typed edge out
    return Assemble(artifacts)
# Fan-out/fan-in and conditional edges fall out of the graph; a system may be a child graph.


# ── Generic Agentic System driver (runs inside each system grain) ─────────
# Deterministic: never calls LLM / clock / random / IO directly — only via Step().
SystemRun(input):
    ctx = { input, scratch: [] }; n = 0
    loop:
        decision = await Step("decide:" + n, () => Router.Route(ctx))   # meta-routing, memoized
        if decision.done:
            artifact = await Step("emit:" + n, () => BuildArtifact(ctx))
            Validate(artifact, system.OutputContract)
            return artifact
        Validate(decision.payload, decision.card.InputSchema)           # typed dispatch gate
        if decision.requiresHitl:
            answer = await HumanGate("hitl:" + n, decision.hitlRequest)  # suspend / resume
            ctx.scratch.append(answer); n += 1; continue
        result = await Step("dispatch:" + n, () =>
            GetGrain(IAgentGrain, decision.agentId + "/" + runId + "/" + n)
                .Invoke(decision.payload))                               # unique id -> no bottleneck
        ctx.scratch.append(result); n += 1


# ── Meta-agent routing (Router, [StatelessWorker]; invoked via Step) ──────
Route(ctx):
    cards = cache.SnapshotIfFresh(registry.GetVersion())
    hit = RuleMatch(ctx.intent, cards);            if hit: return Decide(hit)      # tier 1
    shortlist = Retrieve(ctx.intent, cards, k)                                      # tier 2
    if Unambiguous(shortlist): return Decide(shortlist[0])
    return await LlmArbitrate(ctx, shortlist)                                       # tier 3 (LLM)


# ── HITL suspend / resume (provider-agnostic; minutes to weeks) ───────────
HumanGate(stepId, request):
    if state.Results.contains(stepId): return state.Results[stepId]   # already answered (replay)
    token = Sign(runId, stepId)                  # unguessable, single-use
    PendingHitl.MarkPending(token)
    provider = SelectProvider(request)           # policy: zone/urgency -> email|Teams|Slack|webhook
    provider.SendAsync(request, token)           # provider carries token natively / registers callback
    SetReminder(stepId, timeout)                 # SLA escalation / fallback
    # grain parks on idle — consumes nothing, survives restarts for days/weeks

# Resume (out of band, per provider): ingest verifies sender identity, extracts token,
#   -> GetGrain(ISolutionGrain, runId).SubmitHitl(token, answer)
#   SubmitHitl records answer at stepId (idempotent), WriteStateAsync(), reactivates the loop.
```

**Correctness under restart:** the driver re-runs from the top; every recorded `Step` replays
instantly (no LLM re-call, no re-dispatch, no duplicate side effect); a parked `HumanGate` returns its
recorded answer once present. Non-determinism lives only inside steps, so replay is deterministic.

---

## 8. Deployment & scaling

- **Runs anywhere** as an ordinary cross-platform .NET process — Windows, Linux, macOS, container, K8s,
  cloud. Grain code never changes dev → prod; only provider configuration does.
- **Dev:** single in-process silo, localhost clustering, in-memory storage; `TestingHost` for CI.
- **Prod:** point clustering, grain persistence, and reminders at one Postgres (ADO.NET provider).
- **Horizontal scaling (primary):** add silos sharing the Postgres membership table — no code change.
  Virtual-actor placement distributes grains; `[StatelessWorker]` routers scale per silo automatically;
  the unique-grain-id discipline lets the agent population spread. Activation rebalancing self-levels.
- **Vertical scaling (tuning):** bigger silos hold more warm grains; bounded by one machine and no HA —
  size nodes vertically, scale out horizontally.
- **Clustered, always-on** (≥1 silo, usually ≥2 for HA); not scale-to-zero. On K8s, a silo is a normal
  deployment; scale the replica count to scale the cluster; `minReplicas ≥ 1`.
- **Watch the Postgres backplane** — the one shared resource that grows with silo count.

---

## 9. Applying the blueprint to a new business problem

A repeatable method to instantiate the blueprint for any enterprise agentic problem:

1. **Decompose into Agentic Systems.** Find the bounded sub-problems that each produce a distinct
   deliverable or decision. Each becomes a system. Let depth follow real structure, not symmetry.
2. **Define the inter-system typed contracts.** The artifact on each graph edge — this is the
   highest-leverage step; do it first and precisely.
3. **Define each system's agents and their cards.** Capability prose + typed I/O schema + ops metadata
   (cost, zone, requiresHITL). Seed the registry; allow dynamic registration where agents are runtime.
4. **Identify HITL gates.** Where a human decision is required. Classify minutes-to-hours (chat/email)
   vs days-to-weeks (webhook/BPM callback); choose provider and SLA/escalation per gate.
5. **Identify tools and enterprise egress.** What each agent touches; per target choose the token flow
   (M2M/client-credentials or managed identity for system-scoped, OBO for user-scoped); isolation
   needs; which actions must re-gate through HITL for a live identity.
6. **Identify retrieval/knowledge needs.** What each system grounds on; build the ingestion pipeline;
   reuse the hybrid `IRetriever`.
7. **Map auth/authz.** Who can start a run, who can approve each gate, per-zone policies — registered
   once, enforced at the edge and in the cluster filter.
8. **Wire observability.** Tag spans with run id, system, agent, decision rationale; build/point a
   decision-trace view at the memoization log + traces.

What you reuse unchanged across every problem: the runtime, the durable driver + memoization, the
meta-agent registry, the HITL engine, the auth model, the LLM gateway, persistence, observability,
and the core algorithm. What changes per problem: the **system graph**, the **typed contracts**, the
**agent population/cards**, the **ingestion**, and the **HITL/egress policies**.

---

## 10. Worked examples (same engine, different systems)

**Software Factory** (the reference instantiation)
- Systems: Deep-dive → Plan → Build → Verify
- Contracts: Spec → TaskGraph → ChangeSet → Evidence
- HITL: diff/merge approval (hours, email/Teams). Tools: retrieval, code analysis, isolated build.

**Loan origination**
- Systems: Intake → Underwriting → Compliance → Approval
- Contracts: Application → RiskAssessment → ComplianceReport → Decision
- HITL: underwriter review (hours, Teams); compliance/credit-committee sign-off (days, webhook/BPM).
  Egress: core banking + bureau APIs via gateway + OBO.

**Finance month-end close**
- Systems: Collect → Reconcile → Review → Report
- Contracts: LedgerExtract → ReconciliationSet → ReviewedAdjustments → CloseReport
- HITL: controller review/approval (days, webhook), with reminder-driven SLA escalation.
  Egress: ERP/GL systems via managed identity.

**Claims processing**
- Systems: Intake → Adjudication → Fraud-check → Settlement
- Contracts: Claim → Adjudication → FraudVerdict → SettlementInstruction
- HITL: adjuster approval over threshold (hours/days); SIU referral (long-horizon, webhook).

In each case the four phases of the factory become four (or N) domain Agentic Systems with their own
typed contracts and agent populations — the engine underneath is identical.

---

## 11. Per-implementation design checklist

- [ ] System graph defined (nodes, typed edges, fan-out/fan-in, conditionals)
- [ ] Inter-system typed contracts defined precisely
- [ ] Each system's agent population + cards (capability, typed I/O, ops metadata)
- [ ] HITL gates classified (short vs long-horizon) with provider + SLA/escalation per gate
- [ ] Tools/actions + enterprise egress (per-target M2M/managed-identity vs OBO; isolation needs)
- [ ] Ingestion pipeline for each system's retrieval/grounding needs
- [ ] Authz policies (start, per-gate approval, per-zone) registered once; edge + cluster enforcement
- [ ] Observability tags + decision-trace view (memoization log + traces)
- [ ] `Step<T>` id scheme + side-effect idempotency (first-run-then-crash-before-record)
- [ ] Headless-run identity (token lifetime / OBO refresh / re-gate sensitive egress through HITL)
