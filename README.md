# Contoso IT Helpdesk AI Agent — Azure AI Foundry (.NET 10 / C#)

A **100% C# (.NET 10)** reference implementation with an interactive **Blazor Interactive Server Command Center UI** and Minimal REST APIs, backed by externalized IT runbooks, Azure API Management (AI Gateway) canary routing, scoped episodic memory, capped self-reflection, and Foundry Evals.

## Documentation (`docs/`)
- [Case Study](docs/Microsoft_AI_Agent_Case_Study.docx)
- [Product Requirements Document (PRD)](docs/Contoso_IT_Helpdesk_AI_Agent_PRD.docx)
- [Technical Design Document (TDD)](docs/Contoso_IT_Helpdesk_AI_Agent_TDD.docx)

## Architecture Highlights (.NET 10 Solution — `ContosoItAgent.sln`)
- **`src/ContosoItAgent.Core`**: Pure C# agent engine implementing:
  - `AgentOrchestrator`: Parallel RAG + Episodic Memory retrieval, APIM canary routing, hard-capped 2-loop Self-Reflection, Tier-2 auto-escalation (`INC-xxxxx`), and OpenTelemetry trace emission.
  - `AiGatewayService`: Weighted `90% GPT-4o / 10% GPT-4.1` canary routing, `X-Canary-Cohort` header overrides, `llm-token-limit` TPM enforcement, HTTP `429` circuit-breaker failover, and automated rollback.
  - `EpisodicMemoryStore`: Cosmos DB `/user_id` partition emulator with 90-day TTL, semantic recall, OS-upgrade conflict resolution (`superseded` status), and `DELETE /api/v1/memory/me`.
  - `SelfReflectionEngine`: `GPT-4o-mini` 3-rule Critique Gate (Runbook Grounding, Memory Consistency, and Safety Guardrails).
  - `KnowledgeBaseIndex`: Hybrid TF-IDF + cosine vector search over `data/runbooks.json` (**60 externalized IT helpdesk runbooks** across 9 categories) with thread-safe hot-reload.
  - `FoundryEvalsRunner`: Runs `evals/golden_dataset.jsonl` (15 multi-session golden cases) across Stable (`gpt-4o`) and Canary (`gpt-4.1`) cohorts and automatically rolls back APIM canary weights to `0%` on Release Gate failure.
- **`src/ContosoItAgent.Web`**: ASP.NET Core 10 Minimal APIs (`/api/v1/*`) + interactive **Blazor Interactive Server** UI (`Components/Pages/Home.razor` & `Components/Panels/*`) featuring:
  - **Helpdesk & Pipeline X-Ray** (chat, stage latency waterfall, Initial Draft vs. Verified Diff, Critique JSON, Recalled Episodes)
  - **Episodic Memory** (`/user_id` cards, OS-upgrade conflict simulation, reset, purge)
  - **AI Gateway & Canary** (live `90/10` split slider, TPM meter, 429 circuit-breaker & degradation simulators, APIM XML viewer)
  - **Foundry Evals & OTel** (one-click golden suite runner, Release Gate scorecards, SVG Stable vs. Canary comparison chart, live trace stream)
  - **Runbooks & Tickets** (category filter, instant search across 60 runbooks, `Reload JSON` hot-reload, Tier-2 escalation queue)
- **`data/runbooks.json`**: 60 editable IT helpdesk runbooks across Networking & VPN, Identity, Endpoint OS, Microsoft 365, Developer Tools, and Security & Hardware (hot-reloadable via UI or `POST /api/v1/kbs/reload`).
- **`tests/ContosoItAgent.Tests`**: xUnit test suite (`AgentPipelineTests.cs`, 16 test executions).
- **`infra/`**: Azure Bicep template (`main.bicep`) and APIM AI Gateway policy (`apim-ai-gateway-policy.xml`).

## Quickstart

```bash
dotnet run --project src/ContosoItAgent.Web
```

Then open `http://127.0.0.1:5055` in your browser.

## Run Automated Tests

```bash
dotnet test ContosoItAgent.sln
```
