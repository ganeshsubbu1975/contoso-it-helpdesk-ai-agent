# Contoso IT Helpdesk AI Agent — Azure AI Foundry (.NET 10 / C#)

A **100% C# (.NET 10)** enterprise reference application with an interactive **Blazor Interactive Server Command Center UI**, Minimal REST APIs, externalized IT runbooks, Azure API Management (AI Gateway) canary routing, scoped episodic memory, capped self-reflection, and Foundry Evals.

Supports both **zero-key Local Simulator Mode** (`SimulationMode = true`) and **Live Azure Container Apps Hosting** (`SimulationMode = false`).

## Documentation (`docs/` & `storyboard/`)
- [Case Study](docs/Microsoft_AI_Agent_Case_Study.docx)
- [Product Requirements Document (PRD)](docs/Contoso_IT_Helpdesk_AI_Agent_PRD.docx)
- [Technical Design Document (TDD)](docs/Contoso_IT_Helpdesk_AI_Agent_TDD.docx)
- [Easy Cartoon Guide (Markdown)](storyboard/Easy_Visual_Guide.md) | [Easy Cartoon Guide (Word)](storyboard/Contoso_AI_Agent_Easy_Guide.docx)
- [Groundedness, KB & Memory Blog (Word)](storyboard/Groundedness_KB_EpisodicMemory_Blog.docx) | [Markdown](storyboard/Blog_Storyboard.md)
- [Groundedness, KB & Memory LinkedIn (Word)](storyboard/Groundedness_KB_EpisodicMemory_LinkedIn.docx) | [Markdown](storyboard/LinkedIn_Post.md)
- [Full Architecture Storyboard Pack (Word)](storyboard/Contoso_AI_Agent_Storyboard.docx) | [Blog Pack](storyboard/Blog_Storyboard.docx) | [LinkedIn Pack](storyboard/LinkedIn_Post.docx)

## Architecture Highlights (.NET 10 Solution — `ContosoItAgent.sln`)
- **`src/ContosoItAgent.Core`**:
  - `Abstractions/`: Clean DI contracts (`IKnowledgeBase`, `IEpisodicMemoryStore`, `ILlmInferenceClient`, `IAzureTokenProvider`).
  - `Azure/`: Production Azure REST/SDK adapters using `DefaultAzureCredential`:
    - `AzureApimLlmInferenceClient`: Calls Azure APIM AI Gateway (`it-agent-primary` / `it-agent-utility`), forwards `X-User-Id` and `X-Canary-Cohort`, parses `X-Canary-Cohort-Resolved` & `X-Remaining-TPM`, enforces structured JSON `GPT-4o-mini` critique with a deterministic safety floor.
    - `AzureAiSearchKnowledgeBase`: Queries semantic index `it-runbooks-idx` and ingests `data/runbooks.json` via `POST /api/v1/admin/ingest-kbs`.
    - `AzureCosmosEpisodicMemoryStore`: Queries & upserts `/user_id`-partitioned episodes with 90-day TTL (`7776000` seconds) using Entra RBAC or Cosmos key auth.
  - `Services/`:
    - `AgentOrchestrator`: Parallel RAG + Episodic Memory retrieval, APIM canary routing, capped 2-loop Self-Reflection, Tier-2 auto-escalation (`INC-xxxxx`), and `ActivitySource` OpenTelemetry tags.
    - `SimulatedLlmInferenceClient`, `KnowledgeBaseIndex`, `EpisodicMemoryStore`, `AiGatewayService`, `SelfReflectionEngine`: Zero-dependency local simulation implementations.
    - `FoundryEvalsRunner`: Runs `evals/golden_dataset.jsonl` (**55 detailed multi-session golden cases** across all 9 KB categories) across Stable (`gpt-4o`) and Canary (`gpt-4.1`) cohorts with automated APIM rollback.
- **`src/ContosoItAgent.Web`**: ASP.NET Core 10 Minimal APIs (`/api/v1/*`), `/healthz` + `/readyz` probes, and **Blazor Interactive Server** UI.
- **`infra/`**: Complete production Bicep (`main.bicep`, `main.bicepparam`), APIM AI Gateway XML policy (`apim-ai-gateway-policy.xml`), and `deploy.sh`.
- **`Dockerfile` & `azure.yaml`**: Multi-stage `.NET 10` container build + Azure Developer CLI (`azd`) manifest.
- **`.github/workflows/ci-cd-azure.yml`**: CI gate running xUnit + 55-case Foundry Evals + CD deployment via Azure OIDC.

## Local Mode vs. Azure Live Mode

| Layer | Local Simulator (`SimulationMode: true`) | Live Azure Hosting (`SimulationMode: false`) |
| --- | --- | --- |
| **Compute** | Local `dotnet run` (`http://127.0.0.1:5055`) | Azure Container Apps (`ca-contoso-it-agent-prod`, HTTPS `:8080`) |
| **LLM & Gateway** | `SimulatedLlmInferenceClient` + `AiGatewayService` | `AzureApimLlmInferenceClient` -> APIM `StandardV2` -> `gpt-4o` / `gpt-4.1` / `gpt-4o-mini` |
| **Runbooks (60 KBs)** | `KnowledgeBaseIndex` (`data/runbooks.json`) | `AzureAiSearchKnowledgeBase` (`srch-contoso-it-*` semantic index `it-runbooks-idx`) |
| **Episodic Memory** | `EpisodicMemoryStore` (`data/contoso_state.json`) | `AzureCosmosEpisodicMemoryStore` (Cosmos DB `contoso-it-agent/episodes`, `/user_id`, 90d TTL) |
| **Auth** | Local persona dropdown (`X-User-Id`) | System-Assigned Managed Identity (`DefaultAzureCredential`) + Entra ID |

## Quickstart (Local Simulator)

```bash
dotnet run --project src/ContosoItAgent.Web
```

Open `http://127.0.0.1:5055` in your browser.

## Deploy to Azure

### Option 1: Azure CLI Script (`infra/deploy.sh`)
```bash
chmod +x infra/deploy.sh
./infra/deploy.sh rg-contoso-it-agent-prod eastus2 prod v1
```
This deploys **Log Analytics, Application Insights, Key Vault, ACR, Azure AI Services (`gpt-4o`, `gpt-4.1`, `gpt-4o-mini`, `text-embedding-3-large`), Azure AI Search, Cosmos DB (`/user_id`), APIM `StandardV2`, Container Apps**, assigns least-privilege Managed Identity RBAC roles, builds the `.NET 10` Docker image in ACR, and ingests all 60 runbooks into `it-runbooks-idx`.

### Option 2: Azure Developer CLI (`azd`)
```bash
azd auth login
azd up
```

### Option 3: Deploy Declarative Agent & 60 Runbooks directly to an Azure AI Foundry Project (C#)
```bash
az login
# Provision an eastus2 Foundry resource/project supporting native Memory Tool (if needed):
az deployment group create --resource-group <your-rg> --template-file infra/foundry-eastus2.bicep

# Deploy 60 runbooks, Memory Store, Agent, and run live smoke test:
dotnet run --project src/ContosoItAgent.FoundryDeploy -- --endpoint https://ithelpdesk2026-eastus2.services.ai.azure.com/api/projects/contoso-it-helpdesk

# Deploy V4 Canary (Plain-English Guided Mode + Smart IT Squad Routing) alongside V3 Stable:
dotnet run --project src/ContosoItAgent.FoundryDeploy -- --deploy-v4 --endpoint https://ithelpdesk2026-eastus2.services.ai.azure.com/api/projects/contoso-it-helpdesk

# Inspect live agents, Vector Stores, and Episodic Memories stored in Foundry:
dotnet run --project src/ContosoItAgent.FoundryDeploy -- --inspect --endpoint https://ithelpdesk2026-eastus2.services.ai.azure.com/api/projects/contoso-it-helpdesk
```
Uploads `data/runbooks.json` into a Foundry Vector Store (`contoso-it-runbooks-60`), provisions & seeds an Episodic Memory Store (`contoso-it-episodic-memory`), deploys Foundry Guardrails (`contoso-unsafe-it-workarounds` blocklist + `contoso-it-security-guardrail` RAI policy), attaches `FileSearchTool` + `MemorySearchPreviewTool` to `contoso-it-helpdesk-agent` (`gpt-4o`), and verifies both grounded KB recall and unsafe prompt blocking.

## Run Automated Tests

```bash
dotnet test ContosoItAgent.sln
```
