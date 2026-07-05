# Agentic Software Factory — Design Specification

> A fully autonomous software factory. Given a high-level requirement, it performs an
> agentic deep-dive and builds the software autonomously, pausing only to email a human
> when it genuinely needs a decision — otherwise running in complete isolation.

---

## 1. Concluded stack

| Concern | Choice |
|---|---|
| Language | C# (.NET) |
| Agent abstraction | Microsoft Agent Framework (MAF) — agents hosted inside Orleans grains |
| Agent runtime | Microsoft Orleans (virtual actors / grains) |
| Durable state | Orleans grain persistence (free with the runtime) |
| Durable execution (replay / memoization) | Thin in-house helper over Orleans persistence (not a separate engine) |
| Orchestration spine | Orleans grain acting as a deterministic driver |
| Meta agent / registry | Orleans grains — authority registry grain + `[StatelessWorker]` router grain |
| State / persistence store | PostgreSQL (Orleans membership + grain state + reminders, RAG, memoization log) |
| RAG retrieval | pgvector (dense) + tsvector/BM25 (lexical) + Reciprocal Rank Fusion |
| Code analysis | tree-sitter (structural) + Roslyn / LSP (semantic) |
| LLM access | LiteLLM-in-Rust (OpenAI-compatible gateway) behind an `ILlmGateway` seam |
| Human-in-the-loop | Provider abstraction (Gmail first; Teams, Slack, ...), async suspend/resume |
| Observability | OpenTelemetry → Prometheus + Grafana (+ distributed tracing); .NET Aspire (dev); Orleans Dashboard |
| Deployment | Cross-platform .NET process: Windows, Linux, macOS, container, Kubernetes, cloud |

The retrieval and change-management layer is built in directly: hybrid retrieval, AST-aware
chunking, a Postgres state store, and shadow-clone change management (detailed in Section 4.5).

---

## 2. Architecture overview

The factory is a **hierarchy of agentic sub-systems**, not a linear pipeline. The top-level
run orchestrates four phases; each phase is itself an orchestration over its own population
of agents.

```
Requirement
   |
   v
RunOrchestration (deterministic driver)
   |-- Deep-dive  (child orchestration) -> typed Spec
   |-- Plan       (child orchestration) -> typed TaskGraph
   |-- Build      (child orchestration) -> typed ChangeSet
   |-- Verify     (child orchestration) -> typed Evidence
   v
Assembled result
```

Key consequences of the hierarchy:

- **Each phase is a child orchestration grain** with its own durable instance, its own
  history, and its own suspend/resume. The driver pattern recurses: the root drives phases;
  each phase drives its agents.
- **History stays bounded.** When a phase completes, its entire internal history collapses
  to a single recorded artifact in the parent. The parent only ever sees the phase's output.
- **The phase is the unit of durability, HITL, and retry.** A crash inside Build replays only
  Build; an email pause inside Plan parks only Plan; Deep-dive's sealed result is untouched.
- **Depth follows real structure, not symmetry.** Deep-dive and Plan likely warrant rich
  internal multi-agent orchestration; Build and Verify may be lighter (a single rich agent in
  one activity). Match machinery to where agent collaboration actually is.
- **The four inter-phase artifact schemas are the highest-leverage design artifact.** They are
  the only thing each level knows about the level below. Get them right and the hierarchy stays
  clean; leave them fuzzy and the levels leak into each other. (See Section 12.)

---

## 3. Core principles

### 3.1 The determinism boundary

Everything hinges on splitting deterministic orchestration from non-deterministic work:

- **Deterministic orchestrator (driver).** Replayed top-to-bottom on every grain reactivation.
  It branches **only** on recorded results. It must contain **no** LLM calls, no clocks, no
  randomness, no I/O. Its job is to decide what to do next based on what is already recorded.
- **Activities / steps.** Everything with a side effect or non-determinism: LLM (reasoner)
  calls, agent dispatch, registry reads, parsing, tool/build/test execution. Each runs once
  and its result is recorded.

This is not just a correctness rule — being a recorded step is exactly what makes a result
survive restart without re-execution.

### 3.2 Event memoization (the token-tax saver)

On grain reactivation, the orchestrator re-runs its deterministic code, but each already-completed
step is **not** re-invoked — its recorded result is replayed from persisted state. The LLM call
does not happen again; **zero tokens are re-billed on recovery.** Orleans grain persistence gives
crash-recovery of state for free; a thin helper short-circuits any step whose result is already
recorded. (Implementation: Section 8, `Step<T>`.)

### 3.3 Durable state vs durable execution

Orleans persistence gives **durable state** (a grain's data survives restarts) automatically.
**Durable execution** (replay + step memoization) is the thin helper layered on top — this is a
deliberate, accepted trade: we hand-roll the small slice (record step results, check before
re-calling, suspend/resume bookkeeping) rather than adopt a separate durable-execution engine.

### 3.4 Seams (ports & adapters)

Every external dependency sits behind an interface; implementations are swappable and named by
the `AgentCore.[Aspect].[Implementation]` convention (e.g. `Factory.Llm.LiteLLM`,
`Factory.Rag.Postgres`, `Factory.Hitl.Gmail`). Preference: platform abstractions over concrete
library coupling; pragmatic over over-engineered. (Seam list: Section 7.)

### 3.5 Isolation by default

The factory runs headless and only contacts a human through an external channel (email) when it
needs a decision. A parked HITL request consumes no compute and no tokens while waiting.

### 3.6 Data engineering first

Retrieval/ingestion (RAG, parsing, indexing) is the prerequisite layer. Agentic reasoning sits
on top of solid data engineering, not the reverse.

---

## 4. Component design

### 4.1 Agent runtime — Orleans

- Agents are **MAF `AIAgent` instances hosted inside Orleans grains.** The grain gives each agent
  durable state, single-threaded safety, automatic activation/placement, and horizontal scale by
  adding silos — all without code changes.
- **Addressing trap:** dispatch with a **unique grain id per invocation**
  (`"{agentType}/{runId}/{stepId}"`) so concurrent invocations don't serialize on one
  single-threaded activation. Use a stable id only for a deliberate stateful session.
- **Lifecycle:** grains are always addressable but activated on demand and deactivated when idle.
  "Always running" is achieved only where genuinely needed, via a reminder — not by default.

### 4.2 Durable orchestration — Orleans grain as deterministic driver

- The per-run orchestration grain holds the deterministic loop and persists its state + recorded
  step results (Orleans persistence → Postgres).
- Phases are child orchestration grains (Section 2). Artifacts are typed and validated on every
  boundary.
- The driver only branches on recorded results; all non-determinism is pushed into steps.

### 4.3 Meta agent / agent registry — Orleans grains

**Principle: split authority from traffic.**

- **Registry grain (authority).** A single governed grain (e.g. keyed `"default"`) that owns
  registration, validation, and versioning of the catalog. Write-light, so a singleton is fine —
  nothing reads through it on the hot path.
- **Router grain (`[StatelessWorker]`).** Multiple local activations per silo (no chokepoint).
  Holds a cached snapshot of the cards and answers `Route` / `Discover` from cache.

**Agent card** = capability description (router/LLM matches on this) + typed I/O schema (validated
before dispatch) + operational metadata.

**Routing tiers (cheap → expensive):**
1. Rule/tag match on intent — deterministic short-circuit for common intents.
2. Retrieval ranking over cards — in-memory scan for a small N, pgvector top-k at scale.
3. LLM arbitration — **only** when the shortlist is genuinely ambiguous.

**Determinism tie-in:** the orchestrator calls `Route` **as a memoized step**. The router itself
may be non-deterministic (LLM arbitration included) because the orchestrator records the returned
decision; on replay the recorded decision is replayed and the router is not called again.

**Cache freshness:** registry exposes a monotonic `GetVersion()`; the router reloads its snapshot
only when the version moves (poll), or subscribes to a registry change stream (push). Registration
is rare, so a short TTL/version-poll is the low-effort default.

**Dispatch gate:** validate the constructed payload against the card's `InputSchema` before
dispatch. Never hand a sub-agent an unvalidated blob.

**Registration:** seed core agents from config at startup; allow dynamic self-registration plus
heartbeat, with a reminder-driven sweep evicting stale cards.

**Routing decides; the orchestrator dispatches.** Keep the two separate.

### 4.4 LLM gateway — LiteLLM-in-Rust

- A Rust, OpenAI-compatible gateway (e.g. `litellm-rust`, `litellm-rs`, or TensorZero) run as a
  separate process/container. .NET talks OpenAI-compatible HTTP to it; MAF's chat client points at
  the gateway base URL.
- The choice of gateway never touches .NET code — it lives entirely behind `ILlmGateway` and is a
  config swap. Maturity note: TensorZero is the most production-proven Rust option; the LiteLLM-Rust
  projects are newer but config-compatible with LiteLLM.

### 4.5 RAG / retrieval

- **Hybrid retrieval:** pgvector (HNSW) dense + tsvector/BM25 lexical, merged with Reciprocal Rank
  Fusion.
- **AST-aware chunking** via tree-sitter.
- Postgres state store; shadow-clone change management (working tree untouched until an approved diff).
- Behind `IRetriever` / `IVectorStore` (swappable to Qdrant/Weaviate later).

### 4.6 Code analysis — two-tier

- **Structural tier (centralized).** One tree-sitter engine, a grammar per language, uniform
  node-tree API. Used for chunking, symbol extraction, navigation. tree-sitter gives **syntax, not
  semantics.**
- **Semantic tier (delegated).** No universal engine. Roslyn (direct, in-process) for .NET — full
  semantic model, compile, diagnostics, fixes. For other languages, an **LSP client** to the
  appropriate server (gopls, typescript-language-server, pyright). LSP centralizes the *interface*
  while delegating the *work*.
- **In-process vs sidecar:** `TreeSitter.DotNet` (P/Invoke, 28+ grammars, cross-platform) is viable
  in-process for a .NET-dominant factory. If multi-language is first-class, run a **polyglot parsing
  sidecar** (Rust/Node) — a native tree-sitter fault is a segfault, and process isolation keeps it
  from crashing the durable host.
- **Graceful degradation:** a new language gets structural support the moment its grammar exists;
  semantic depth is layered in later when its server is wired.
- All behind one `ICodeAnalyzer` seam with a `language → adapter` router. All deterministic →
  clean activity-side work.

### 4.7 Human-in-the-loop — provider abstraction (async suspend/resume)

HITL is modeled as a **transport-agnostic provider abstraction** (`IHitlProvider`), not tied to
any one channel. Gmail is the first/reference provider; Teams, Slack, and others are additional
providers behind the same contract. The orchestration loop is channel-blind — it hands `HumanGate`
a request and gets an answer keyed by a correlation token, regardless of which channel carried it.

- A durable suspend/resume problem. When an agent needs a human decision, the run sends a request
  through a provider, parks (consuming nothing), and resumes on the human's response.
- **Correlation token (the load-bearing concept).** The run grain's id + step id travels with the
  outbound message and returns with the response, however the provider carries it: email via
  plus-addressing or a subject tag; Teams via the conversation reference / Adaptive Card action
  payload; Slack via thread timestamp or block-action value. Make the token **unguessable** (include
  a signed/random component, not just `runId.stepId`) so the resume path is not an injection vector.
- **Request intent, not presentation.** The request model carries intent — free-text, approval
  (yes/no), or choice (one of N) plus a body. Each provider projects that onto its native affordance
  (email message + reply instructions, Teams Adaptive Card buttons, Slack Block Kit actions). The
  abstraction owns intent; the provider owns rendering.
- **Inbound is provider-specific; resume is shared.** Each provider owns how a response arrives and
  how the token is extracted — Gmail is a polling worker (`users.history.list` with a stored
  `startHistoryId` for deltas, **gated on whether any run is parked** so it sleeps when none, with
  adaptive backoff; chosen over Pub/Sub push to avoid a persistent connection); Teams/Slack are
  webhook receivers. All converge on the same `IHitlResponseSink.SubmitAsync`, which resolves the
  token and resumes the run. Each provider **verifies sender identity** before calling the sink
  (Slack signing secret, Teams Bot Framework auth, etc.) — the multi-provider design's one added
  attack surface, handled at the seam.
- **Park/resume in Orleans:** persist the pending-request state, let the grain deactivate; the
  inbound response (or a timeout reminder) reactivates the grain and resumes the loop.
- **Timeout/escalation** via an Orleans reminder (re-send or route to a fallback approver/provider).
- **Provider selection as policy (optional).** Which provider handles a request can be policy keyed
  on the agent card's operational metadata (security zone, urgency): routine approvals to Teams,
  sensitive production gates to email for the audit trail, after-hours escalations fanned to both.
  Not required day one; the abstraction makes it free later.
- **Tool Approval hook:** MAF's Tool Approval gate (pause before a sensitive tool invocation, wait
  for a human decision) wires directly into `HumanGate`, so a sensitive tool's approval becomes a
  provider HITL park without custom interception.
- (If later deployed scale-to-zero, revisit push-vs-poll for the polling providers: a KEDA cron poll
  job or push → KEDA scaler. Not relevant for always-on Orleans silos.)

**Long-horizon approvals — webhook/callback resume (days to weeks).** The same `HumanGate`
mechanism covers not just minutes-to-hours pauses but multi-day offline approvals (e.g. a finance
reviewer who signs off after several days). A **webhook callback is a first-class resume transport**,
just another `IHitlProvider` ingestion path — not a new concept.

- **Flow.** The provider's `SendAsync` registers the pending request with an external approval / BPM
  system (workflow tool, ServiceNow, custom portal), stamping it with the correlation token and a
  callback URL; the grain deactivates and parks. Days pass — the run is just rows in Postgres,
  costing nothing and surviving every silo restart and redeploy. On approval, the external system
  fires a webhook to an authenticated callback endpoint carrying the token and decision; the endpoint
  verifies it and calls `IHitlResponseSink.SubmitAsync`, which records the answer and reactivates the
  grain to resume from exactly where it suspended.
- **Callback endpoint is an enterprise integration surface** (Section 4.11 auth weight): authenticate
  the caller (mTLS / HMAC signature / signed payload / inbound token) before resolving the token, and
  make the correlation token **unguessable and single-use** — a multi-day pending approval with a
  guessable resume URL is an obvious attack vector.
- **Idempotency / replay protection** matters more at this timescale: external systems retry
  webhooks, reviewers double-click, networks blip. `SubmitAsync` must be idempotent — a second
  delivery of an already-recorded token is a no-op. The memoization helper gives this for free
  (the answer is keyed by step; a duplicate hits the "already recorded" replay path).
- **The resume contract is durable state, not an in-process waiter.** The token and pending state
  live in Postgres, so they outlive restarts, deploys, and even schema changes over a multi-week
  window. Never hold an open connection or in-memory waiter for days — the grain is gone and only
  the database remembers.
- **Timeouts/escalation are first-class here:** an Orleans reminder fires against the SLA to nudge,
  re-notify, escalate to a backup approver, or auto-decide per policy.
- **Typed decision, not free text:** the approval request and response are part of the typed contract
  (approver identity, decision, reason, conditions, timestamp), recorded as the step result for both
  resumption and audit. The same `HitlRequest`/`HitlResponse` shape carries a build-diff approval and
  a finance sign-off; only provider projection and routing policy differ.

> **Applicability beyond the software factory.** This durable, long-horizon HITL engine is reusable
> for general enterprise human-approval workflows (finance review, procurement sign-off, compliance
> gates) — not only the software-factory case. Long-horizon durable suspend/resume is, if anything,
> a stronger fit there than for the factory, and it's Orleans-plus-persistence's home turf. This is a
> capability of the engine, not a change to the factory's opinionated scope (Section 6).

### 4.8 Build sandbox

- The Build phase actually writes, compiles, and tests code, so it runs against an **isolated
  workspace** (container or git worktree per run). Tools: file / build / test / git.
- **Shadow-clone discipline:** the working tree is untouched until an approved diff — which is a
  natural HITL gate ("here's the diff, approve to merge"), routed through any provider.
- Spiky compute: run as event-driven jobs, not inline in the orchestrator.

### 4.9 Persistence — one PostgreSQL

A single Postgres carries, in separate schemas: Orleans membership, grain state, and reminders
(ADO.NET provider); RAG (pgvector + tsvector); and the memoization/step log.

> **Standing awareness:** this Postgres is the most loaded dependency. Fine at this scale; it is
> the first place to split schemas or instances if load ever demands it.

### 4.10 Observability

- **OpenTelemetry** is the backbone — MAF, Orleans, and the orchestration all emit it.
- **.NET Aspire** for development (local orchestration + dashboards).
- **Prometheus + Grafana** for production metrics, plus a **tracing backend (Tempo/Jaeger)** —
  in a multi-agent, multi-grain, multi-step system, **distributed traces** (one trace per run
  across phases/agents/steps) are what you reach for when debugging, so make tracing first-class,
  not an afterthought.
- **Orleans Dashboard** as a complementary grain/silo view.

### 4.11 Authentication & authorization

Auth is not one surface — it's four, and the standard .NET stack is reused on each, but in
different forms. The trap is assuming the ASP.NET Core auth middleware and `[Authorize]` flow
everywhere; most of this system is not an HTTP request pipeline.

**Surface 1 — HTTP edges (full reuse).** The ingress that starts runs, dashboards, and the HITL
provider webhooks are ordinary ASP.NET Core. Use the standard authentication + authorization stack
as-is: OIDC/JWT bearer against the IdP (Entra ID), `[Authorize]`, policy-based authorization,
claims. Reuse the framework, but **not** ASP.NET Core *Identity* (the self-managed user store) —
federate to the external IdP instead of running a membership database.

**Surface 2 — inside the Orleans cluster (the important one).** Grain-to-grain calls are Orleans
messages, not HTTP requests, so the ASP.NET Core auth *middleware*, `HttpContext`, and
`[Authorize]` attribute do not run on them. You reuse the authorization **engine**
(`ClaimsPrincipal`, `IAuthorizationService`, your policies) but enforce it through an Orleans
**grain call filter** (the middleware-equivalent interception point for grain calls), and you
propagate identity across grain hops via Orleans **`RequestContext`** (ambient context that flows
with the logical call chain across grains and silos). Concretely:

```csharp
// (1) At the HTTP edge, after standard ASP.NET Core auth, seed identity into the call chain.
//     Propagate a compact, SERIALIZABLE claims set (or the validated access token) — not a raw
//     ClaimsPrincipal, which does not serialize cleanly across the cluster.
RequestContext.Set("claims", user.Claims.Select(c => (c.Type, c.Value)).ToArray());
await grainFactory.GetGrain<IRunGrain>(runId).Start(requirement);

// (2) Reconstruct the principal anywhere inside the cluster (RequestContext flows it for free).
static ClaimsPrincipal CurrentPrincipal() {
    var claims = (ValueTuple<string,string>[])(RequestContext.Get("claims") ?? Array.Empty<...>());
    return new ClaimsPrincipal(new ClaimsIdentity(
        claims.Select(c => new Claim(c.Item1, c.Item2)), authenticationType: "orleans"));
}

// (3) Enforce with the SAME engine + the SAME policies, via an incoming grain call filter.
sealed class AuthorizationGrainFilter(IAuthorizationService authz) : IIncomingGrainCallFilter
{
    public async Task Invoke(IIncomingGrainCallContext ctx)
    {
        var policy = ctx.ImplementationMethod.GetCustomAttribute<GrainAuthorizeAttribute>()?.Policy;
        if (policy is not null)
        {
            // resource = ctx (or a domain object) enables resource-based authz: "act on THIS run/zone"
            var result = await authz.AuthorizeAsync(CurrentPrincipal(), resource: ctx, policy);
            if (!result.Succeeded) throw new UnauthorizedAccessException(policy);
        }
        await ctx.Invoke();
    }
}

// (4) Annotate sensitive grain methods with the same policy names registered in DI.
[GrainAuthorize("CanApproveMerge")] Task ApproveMerge(MergeRequest r);
```

```csharp
// Policies are registered ONCE and shared by the API host and the silo (same DI / same code).
services.AddAuthorization(o => {
    o.AddPolicy("CanStartRun",     p => p.RequireRole("factory.operator"));
    o.AddPolicy("CanApproveMerge", p => p.RequireClaim("zone", "build").RequireRole("approver"));
});
siloBuilder.AddIncomingGrainCallFilter<AuthorizationGrainFilter>();   // register the filter on the silo
```

Key points: the **policies are identical** to the edge — you register them once and the grain
filter calls the same `IAuthorizationService.AuthorizeAsync(principal, resource, policy)`; only the
*enforcement point* moves from middleware to a grain filter. Passing the call context (or a domain
object) as the `resource` gives you **resource-based authorization** ("can this user act on this
run / this security zone"), which is what you actually want in a multi-tenant factory. `RequestContext`
values must be serializable, so propagate claims/tokens, not the `ClaimsPrincipal` object itself.
Secure the cluster *transport* (TLS between silos) separately as infrastructure auth.

**Surface 3 — agent → enterprise egress (not request auth).** When a tool calls a system of record
(SAP RFC, an enterprise API via the policy gateway), that is token acquisition / workload identity,
not request authentication. The `ITokenBroker` seam acquires the token and selects **per target**
between two OAuth2 flows, on the rule of **whose authority the downstream call must carry**:

- **M2M / client-credentials (the default for system-scoped actions).** The token represents the
  *agent/service itself* — a fixed workload identity with its own narrowly granted scopes, no user in
  the picture. Use it where the agent is a trusted first-class actor (reading reference data, writing
  to a queue, an internal API, the SAP integration account's own role). Prefer **managed identity**
  (`Azure.Identity` `ManagedIdentityCredential`) over a client-id+secret where the platform offers it
  — same client-credentials semantics, no secret to store/rotate/leak — and fall back to
  client-credentials with vaulted secret/cert for third-party or on-prem targets. This flow is also
  the **headless-run-friendly** one: app tokens carry no user session that expires mid-run.
- **On-behalf-of (OBO) for user-scoped actions.** Exchanges the user's token so the downstream
  enforces the *user's own* entitlements (row-level permissions, data filtering, approval authority).
  Use it only where user-scoped enforcement is genuinely required — using M2M there recreates the
  confused-deputy problem (Section 5).

Least-privilege rule: give each agent / security zone a **distinct client (or managed) identity** with
narrowly scoped grants — never one shared super-client. Reuse .NET libraries (Microsoft.Identity.Web /
MSAL / `Azure.Identity`) for both flows behind the broker. This is the "policy gateway + per-agent
managed identity, least privilege per zone" line in Section 5.

**Identity propagation is the spine, and it is why MCP was rejected.** The acting user's identity
must flow edge → run grain → phase grains → tools (via `RequestContext`) so both authorization
decisions and downstream calls act as the right subject. If it doesn't propagate, agents operate
with ambient service authority instead of per-user least privilege — the confused-deputy problem
(Section 5).

**Headless-run caveat (a real design item, not config).** An autonomous run starts for a user, then
runs for hours and may act at 3 a.m. when the user is gone — and delegated user tokens expire.
Resolve two ways, together: capture what's needed up front (refreshable delegated tokens for OBO, or
the user's authorization decisions recorded as claims at submission), **and** gate genuinely
sensitive egress (merge / deploy / write to a system of record) back through the HITL approval
provider — which is also where a live, current identity re-enters the loop. Token lifetime / OBO
refresh / acting-as is an explicit design item (Section 12).

---

## 5. Integration / wire policy — no MCP on the wire

- **MCP is rejected as the integration contract across the enterprise trust boundary.** Its trust
  model assumes client and server share a blast radius: identity doesn't propagate (confused-deputy
  / ambient authority instead of per-user least privilege), governance can't grip a dynamically
  discovered tool list, and server-supplied tool descriptions/results are a context-injection and
  rug-pull vector. It is fine *inside* a product where you own both ends and identity is already
  established.
- **Internal everywhere = native typed contracts** (the registry, typed I/O schemas, validated,
  versioned, governed).
- **Enterprise tool calls go through a policy gateway + per-agent managed identity** (least
  privilege, audit, security zones) — not MCP.
- **A2A** fits better than MCP *only* at a genuine external boundary (keeps agents opaque, designed
  with enterprise identity in mind). Inside the factory, the native registry is simpler.
- Optional: use MCP **strictly internally**, behind your own policy/identity layer, wrapping your
  own systems — never as the external contract. Not day one.

---

## 6. Positioning & non-goals

- **Lightweight, self-contained .NET** vs a control-plane platform (e.g. AgentField). Lead the
  pitch with **operational footprint** and **single-runtime coherence** (one .NET host, one
  concurrency/dependency model your ops team already runs).
- Support with the **clean distribution / supply-chain** story: versioned assemblies, no Python
  runtime to provision, a smaller auditable supply chain.
- **Qualify the IP claim honestly:** .NET IL decompiles (e.g. ILSpy), so "compiled binary" is not
  source secrecy unless obfuscated — and even then it's a speed bump. Don't overclaim.
- **Non-goal: a general agent platform.** Stay deliberately smaller — an opinionated factory that
  does one job well inside existing infra. Orleans is the just-enough runtime substrate; resist
  drifting into rebuilding a control plane.
- **Reusable engine, opinionated product.** A nuance to the above, not a contradiction: the durable
  long-horizon HITL engine (suspend/resume, webhook/callback approvals, typed decisions) is reusable
  for general enterprise human-approval workflows — finance review, procurement, compliance gates
  (Section 4.7). That is the *engine* generalizing, while the software factory built on it stays
  opinionated and narrow.

---

## 7. Seams (interfaces)

```csharp
// Orchestration / durable execution
interface IWorkflow                  // deterministic driver abstraction (engine-swappable)

// Meta agent / registry (Orleans grains)
interface IAgentRegistryGrain        // authority: register/deregister/heartbeat/version/snapshot
interface IAgentRouterGrain          // [StatelessWorker]: Route / Discover over cached cards
interface IAgentGrain                // MAF agent hosted in a grain: Invoke

// LLM
interface ILlmGateway                // OpenAI-compatible HTTP to the Rust gateway

// Retrieval / RAG
interface IRetriever                 // hybrid retrieve (pgvector + tsvector + RRF)
interface IVectorStore               // swappable vector backend

// Code analysis
interface ICodeAnalyzer              // language -> adapter: tree-sitter (structural) + Roslyn/LSP (semantic)

// Human-in-the-loop
interface IHitlProvider               // a channel: Gmail / Teams / Slack / webhook — send request out, own ingestion
interface IHitlResponseSink          // shared resume path: providers funnel parsed responses here
interface IPendingHitlRegistry       // which runs are parked (gate polling providers)

// Auth (cross-cutting)
IIncomingGrainCallFilter             // in-cluster authz enforcement (uses IAuthorizationService + policies)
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

## 8. Core algorithm

The whole system is one recursive pattern: a **deterministic driver** whose every
non-deterministic unit is a **memoized step**, with **meta-agent routing** as a step and
**HITL** as a durable suspend/resume.

```text
# ── Memoization helper (the "small helper") ───────────────────────────────
# Wraps any non-deterministic / side-effecting unit so it runs once, is recorded,
# and is replayed on reactivation. Backed by Orleans grain persistence (-> Postgres).

async Step<T>(stepId, func):
    if state.Results.contains(stepId):
        return state.Results[stepId]          # REPLAY — no re-execution, no token cost
    result = await func()                     # FIRST RUN — real side effect
    state.Results[stepId] = result
    await state.WriteStateAsync()             # checkpoint to Postgres
    return result


# ── Top-level run (RunOrchestrationGrain, keyed by runId) ─────────────────
# Deterministic: branches only on recorded results.

RunFactory(requirement):
    spec   = await ChildPhase("deep-dive", IDeepDiveGrain, requirement)   # -> Spec
    plan   = await ChildPhase("plan",      IPlanGrain,     spec)          # -> TaskGraph
    change = await ChildPhase("build",     IBuildGrain,    plan)          # -> ChangeSet
    evid   = await ChildPhase("verify",    IVerifyGrain,   change)        # -> Evidence
    return Assemble(spec, plan, change, evid)

ChildPhase(id, grainType, input):
    # each phase is its own orchestration grain; its internal history collapses
    # to a single recorded artifact in the parent (bounded history;
    # phase = unit of durability / HITL / retry)
    return await Step(id, () =>
        GetGrain(grainType, runId + "/" + id).Run(input))


# ── Generic phase driver loop (runs inside each phase grain) ──────────────
# Deterministic: never calls LLM / clock / random / IO directly — only via Step().

PhaseRun(input):
    ctx = { input, scratch: [] }
    n = 0
    loop:
        decision = await Step("decide:" + n, () => Router.Route(ctx))   # meta-routing, memoized

        if decision.done:
            artifact = await Step("emit:" + n, () => BuildArtifact(ctx))
            Validate(artifact, phase.OutputSchema)                       # typed boundary
            return artifact

        Validate(decision.payload, decision.card.InputSchema)           # typed dispatch gate

        if decision.requiresHitl:
            answer = await HumanGate("hitl:" + n, decision.hitlRequest)  # suspend / resume
            ctx.scratch.append(answer)
            n += 1
            continue

        result = await Step("dispatch:" + n, () =>
            GetGrain(IAgentGrain, decision.agentId + "/" + runId + "/" + n)
                .Invoke(decision.payload))                               # unique id -> no bottleneck
        ctx.scratch.append(result)
        n += 1


# ── Meta-agent routing (inside Router, [StatelessWorker]) ─────────────────
# Invoked via Step() by the phase loop, so its non-determinism is recorded
# and replay-stable.

Route(ctx):
    cards = cache.SnapshotIfFresh(registry.GetVersion())    # version-poll cache refresh
    hit = RuleMatch(ctx.intent, cards)                      # tier 1: deterministic short-circuit
    if hit: return Decide(hit)
    shortlist = Retrieve(ctx.intent, cards, k)              # tier 2: in-memory rank | pgvector top-k
    if Unambiguous(shortlist): return Decide(shortlist[0])
    return await LlmArbitrate(ctx, shortlist)               # tier 3: LLM only when ambiguous


# ── HITL suspend / resume (provider-agnostic) ─────────────────────────────

HumanGate(stepId, request):
    if state.Results.contains(stepId):
        return state.Results[stepId]            # already answered (replay path)
    token = Sign(runId, stepId)                 # unguessable correlation token
    PendingHitl.MarkPending(token)
    provider = SelectProvider(request)          # policy: zone/urgency -> Gmail | Teams | Slack
    provider.SendAsync(request, token)          # provider carries the token natively
    SetReminder(stepId, timeout)                # escalation / fallback approver or provider
    # grain parks on idle — consumes nothing while waiting

# Resume path (out of band, per provider):
#   Provider ingest (Gmail = gated polling; Teams/Slack = webhook) verifies sender identity,
#   extracts the token, then -> GetGrain(IRunGrain, runId).SubmitHitl(token, answer)
#   SubmitHitl records answer at stepId, WriteStateAsync(), reactivates the loop.
```

**Why this is correct under restart:** the driver re-runs from the top on reactivation, but every
`Step(...)` whose result is recorded returns instantly from state — no LLM re-call, no re-dispatch,
no duplicate side effect. A parked `HumanGate` returns its recorded answer once present. The only
non-determinism (LLM reasoning, routing arbitration) lives inside steps, so replay is deterministic.

---

## 9. Deployment

- Orleans runs as an **ordinary cross-platform .NET process** — Windows, Linux, macOS, container,
  Kubernetes, cloud. **The grain code never changes** dev → prod; only provider configuration does.
- **Dev:** single in-process silo, localhost clustering, in-memory storage; F5 debugging into
  grains; `TestingHost` in-process cluster for CI. (Never ship memory storage to production.)
- **Prod:** point clustering, grain persistence, and reminders at **the same Postgres** via the
  ADO.NET provider; run the Orleans Postgres SQL scripts once; flip config from
  `UseLocalhostClustering`/`AddMemoryGrainStorage` to the ADO.NET equivalents.
- **Scaling:** add silos sharing the Postgres membership table — no code change. Orleans is a
  **clustered, always-on** model (keep ≥ 1 silo up); it is **not** scale-to-zero serverless.
- Co-hosting the silo with the web API/client in one process is a fine, convenient pattern.

---

## 10. Build sequencing (for VS Code)

1. Solution skeleton + seams (Section 7); `Step<T>` memoization helper.
2. `AgentCard` + `IAgentRegistryGrain` with grain-persisted catalog (static seed from config).
3. `[StatelessWorker]` router with version-poll cache + rule/in-memory matching.
4. `RunOrchestrationGrain` driver calling `Route` through `Step`, dispatching with unique ids.
5. One phase end to end (Deep-dive) producing its typed artifact.
6. HITL park/resume (`HumanGate` + `IHitlProvider`; Gmail polling provider first, Teams/Slack later).
7. RAG (`IRetriever`: pgvector + tsvector + RRF) and `ICodeAnalyzer` (tree-sitter + Roslyn).
8. Remaining phases; build sandbox; pgvector capability matching; dynamic registration + heartbeat.
9. Observability wiring (OTel + Aspire dev, Prometheus/Grafana + tracing prod).

---

## 11. Alternatives considered & rejected (kept so they aren't relitigated)

- **MAF Workflows + Durable Extension** — the native MAF durable spine (RequestPort HITL,
  checkpointing, Durable Task lineage). Sound, but we chose Orleans as the runtime; MAF remains the
  *agent* layer, not the orchestration spine.
- **Dapr Workflow** — viable durable spine, but: sidecar + placement process model; event-sourcing
  replay constraints; scale-to-zero conflicts with actor-backed workflows; and ACA managed Dapr does
  not currently support the actor/workflow SDK. Set aside in favor of Orleans.
- **DBOS** — architecturally elegant (in-process library + Postgres, no separate server) and a great
  philosophical fit, but **no .NET SDK** (TS/Python/Go/Java/Kotlin only), so its core value is
  unreachable for an all-.NET factory.
- **Durable Task / pg_durable / Elsa / Workflow Core** — real .NET durable-execution options
  (Durable Task is the closest "DBOS for .NET"). Kept as known fallbacks behind the `IWorkflow`
  seam; not needed given Orleans + the memoization helper.
- **MCP on the wire** — rejected as the cross-boundary integration contract (Section 5).

---

## 12. Open design items

- **The four inter-phase artifact schemas** (Spec, TaskGraph, ChangeSet, Evidence) — the
  highest-leverage piece. Define these precisely first.
- **The `Step<T>` helper details** — id scheme, serialization of recorded results, idempotency of
  side effects on first-run-then-crash-before-record.
- **Per-phase orchestrator-vs-activity split** — for each phase, exactly what is deterministic
  (driver) vs what is a step.
- **Push-vs-poll for HITL ingestion** — revisit only if a future deployment is scale-to-zero.
- **Headless-run identity** — token lifetime, OBO refresh, and acting-as for runs that outlive the
  user's session; which egress actions must re-gate through HITL for a live identity (Section 4.11).
