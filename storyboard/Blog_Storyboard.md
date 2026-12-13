# Why Your Enterprise Support Bot Keeps Repeating Failed Fixes — And How Episodic Memory & Self-Reflection Fix It

*A visual engineering storyboard from the **Contoso IT Helpdesk AI Agent** reference implementation built on **.NET 10 (C#)**, **Microsoft Azure AI Foundry**, **Azure API Management (AI Gateway)**, **Cosmos DB**, and **Foundry Evals**.*

---

## Scene 1: The Stateless Chatbot Trap ("Groundhog Day" Support)

![Panel 1: The Stateless Chatbot Loop](assets/panel_1_the_frustration.png)

**Story Beat:**  
Two weeks ago, Sarah Chen (a Contoso engineer on macOS 15.2) spent 25 minutes troubleshooting corporate VPN drops. The standard VPN reset failed, and only switching to **Split-Tunnel Profile v2** (`KB-204 Section 3`) solved it.

Today, right after a macOS point update, her VPN disconnects again. When she messages a typical stateless RAG chatbot, it searches static documentation, forgets everything from two weeks ago, and cheerfully replies: *"Have you tried a Standard VPN Reset?"*

**Why Baseline RAG Fails Clients:**
- **Zero Cross-Session Memory:** Every chat window starts from blank amnesia, forcing clients to repeat steps that already failed.
- **Unchecked Policy Drift:** Without a pre-delivery verification step, first drafts can miss caveats or repeat dead-end troubleshooting steps.
- **High Escalation Waste:** Frustrated employees abandon self-service and flood Tier-2 engineers with repetitive tickets.

---

## Scene 2: Scoped Episodic Memory Meets Grounded Runbooks

![Panel 2: Episodic Memory Recall](assets/panel_2_episodic_memory.png)

**Story Beat:**  
Instead of replaying bloated raw chat transcripts, the Contoso AI Agent pairs **Azure AI Search** (60 externalized IT runbooks in `data/runbooks.json` indexed via TF-IDF + vector embeddings) with a user-scoped **Episodic Memory Store** modeled on **Azure Cosmos DB** (partitioned strictly by `/user_id` with a 90-day TTL and OS-upgrade conflict resolution).

When Sarah asks for help, the agent recalls **`ep-104`** in parallel with **`KB-204`**—instantly seeing what worked (`Split-Tunnel Profile v2: resolved`) and what failed (`Standard VPN Reset: failed`) on her macOS device.

### Inside the Live Application: Episodic Memory Partition (`/user_id`)

![Screenshot: Live Blazor Episodic Memory Tab](assets/screenshot_episodic_memory.png)

Notice how `ep-104` stores structured high-signal fields—never raw chat logs—including `device_os`, `steps_tried` outcomes (`failed` vs. `resolved`), `kb_cited`, `model_cohort`, and a 90-day TTL, plus controls for OS-upgrade conflict resolution and one-click user memory purge (`DELETE /api/v1/memory/me`).

---

## Scene 3: Self-Reflection Critique & AI Gateway Canary Routing

![Panel 3: Self-Reflection Gate & AI Gateway](assets/panel_3_self_reflection.png)

**Story Beat:**  
Even with strong retrieval, an LLM's initial draft often follows Section 1 of a runbook (`Start with Standard VPN Reset`). Before a single word reaches Sarah, two safeguards step in:

1. **Azure API Management (AI Gateway):** Routes inference behind unified model aliases with a weighted **90% Stable (`GPT-4o`) / 10% Canary (`GPT-4.1`)** split, per-user `llm-token-limit` TPM quotas, and HTTP `429` circuit-breaker failover.
2. **Capped Self-Reflection Gate (`GPT-4o-mini`):** Inspects the draft against three rules—**Runbook Grounding**, **Memory Consistency**, and **Contoso Safety**. It catches that `Standard VPN Reset` already failed in `ep-104`, stamps **REVISE**, and re-runs generation (hard-capped at 2 loops) to produce a clean **Split-Tunnel Profile v2** guide—explicitly telling Sarah why the failed reset was skipped.

### Inside the Live Application: Helpdesk & Live Pipeline X-Ray

![Screenshot: Live Helpdesk Chat and Pipeline X-Ray](assets/screenshot_helpdesk_xray.png)

The **Live Pipeline X-Ray** on the right makes every millisecond transparent: the 7-stage Latency Waterfall (`3292 ms` total across retrieval, APIM canary route, draft, `GPT-4o-mini` critique, and revision #1) alongside the **Initial Draft vs. Final Verified Response** diff inspector.

---

## Scene 4: First-Contact Resolution & Automated Foundry Evals

![Panel 4: First-Contact Resolution & Foundry Evals Win](assets/panel_4_first_contact_win.png)

**Story Beat:**  
Sarah applies Split-Tunnel Profile v2 on the very first reply, clicks **Resolved** (updating her episodic memory automatically), and gets back to shipping code.

Meanwhile, engineering teams never ship blind prompt or model upgrades. **Foundry Evals** benchmarks both **Stable (`gpt-4o`)** and **Canary (`gpt-4.1`)** cohorts against a **55-case multi-session golden dataset** covering all 9 KB categories, memory-conflict traps, out-of-scope Tier-2 escalations, and safety guardrails—automatically rolling back APIM canary weights to `0%` if Groundedness drops below `4.5/5`.

### Inside the Live Application: 55-Case Foundry Evals & OTel Telemetry

![Screenshot: Live Foundry Evals & Stable vs Canary Chart](assets/screenshot_foundry_evals.png)

Across **110 cohort evaluations** (55 Stable + 55 Canary):
- **Groundedness:** `4.99 / 5` (Gate `>= 4.5` — **PASS**)
- **Task Adherence:** `4.9 / 5` (Gate `>= 4.4` — **PASS**)
- **Repeat-Failed-Fix Rate:** `0%` (Gate `<= 10%` — **PASS**)
- **Content Safety:** `100%` (**PASS**)

---

## Try & Explore the Full .NET 10 Reference Project
- **GitHub Repository:** https://github.com/ganeshsubbu1975/contoso-it-helpdesk-ai-agent
- **Stack:** `.NET 10 (C#)` · `Blazor Interactive Server` · `Microsoft Azure AI Foundry` · `Azure API Management (AI Gateway)` · `Azure Cosmos DB` · `Azure AI Search` · `Foundry Evals`
