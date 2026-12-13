# Contoso IT Helpdesk AI Agent — Azure AI Foundry Reference App

A complete, runnable reference implementation and interactive **Azure AI Foundry Command Center UI** built from the project documentation:

- [Case Study](docs/Microsoft_AI_Agent_Case_Study.docx)
- [Product Requirements Document (PRD)](docs/Contoso_IT_Helpdesk_AI_Agent_PRD.docx)
- [Technical Design Document (TDD)](docs/Contoso_IT_Helpdesk_AI_Agent_TDD.docx)

## Architecture Highlights
- **Azure AI Foundry Orchestrator (`backend/orchestrator.py`)**: Executes parallel RAG + Episodic Memory lookup, routes inference through APIM, runs a hard-capped 2-loop Self-Reflection gate, and emits OpenTelemetry traces.
- **APIM AI Gateway & Canary Routing (`backend/ai_gateway.py`)**: Implements weighted `90% GPT-4o / 10% GPT-4.1` traffic splitting, `X-Canary-Cohort` header overrides, `llm-token-limit` TPM quotas, and HTTP `429` circuit-breaker failover.
- **Episodic Memory (`backend/episodic_memory.py`)**: SQLite-backed Cosmos DB emulator partitioned by `/user_id`, enforcing 90-day TTL, semantic recall, and OS-upgrade conflict resolution (`superseded` status).
- **Self-Reflection Engine (`backend/reflection_engine.py`)**: Evaluates drafts with `GPT-4o-mini` across Runbook Grounding, Memory Consistency, and Contoso Safety before user delivery.
- **Foundry Evals (`backend/evals_runner.py`)**: Runs `evals/golden_dataset.jsonl` across Stable (`gpt-4o`) and Canary (`gpt-4.1`) cohorts and automatically rolls back APIM canary weights to `0%` when Canary Groundedness drops below `4.5`.

## Quickstart

```bash
python3 -m backend.server --host 127.0.0.1 --port 8000
```

Open `http://127.0.0.1:8000` in your browser.

## Run Automated Tests

```bash
python3 -m unittest discover -s tests -v
```
