# Why Your Enterprise Support Bot Keeps Repeating Failed Fixes — And How Episodic Memory & Self-Reflection Fix It

*A 6-scene graphic storyboard and live engineering walkthrough of the **Contoso IT Helpdesk AI Agent**, built in **.NET 10 (C#)** on **Microsoft Azure AI Foundry**, **Azure API Management (AI Gateway)**, **Cosmos DB**, and **Foundry Evals**.*

---

## Scene 1: The Stateless Chatbot Trap ("Groundhog Day" Support)

![Panel 1: The Stateless Chatbot Loop](assets/panel_1_the_frustration.png)

**Story Beat:**  
Two weeks ago, Sarah Chen (a Contoso engineer on macOS 15.2) spent 25 minutes troubleshooting corporate VPN drops. A standard VPN reset failed, and only switching to **Split-Tunnel Profile v2** (`KB-204 Section 3`) solved it.

Today, right after a macOS point update, her VPN disconnects again. When she messages a typical stateless RAG chatbot, it searches static documentation, forgets everything from two weeks ago, and cheerfully yells: *"TRY STANDARD RESET!"*

**Why Baseline RAG Fails Clients:**
- **Zero Cross-Session Memory:** Every chat starts from blank amnesia, forcing clients to repeat steps that already failed.
- **Unchecked Policy Drift:** Without a pre-delivery verification step, first drafts overlook history and repeat dead-end troubleshooting steps.
- **Escalation Overload:** Frustrated employees abandon self-service and flood Tier-2 engineers with repeat tickets.

---

## Scene 2: Inside the Cosmos DB Episodic Memory Vault

![Panel 2: Episodic Memory Vault](assets/panel_2_episodic_memory.png)

**Story Beat:**  
Instead of replaying bloated raw chat transcripts, the Contoso AI Agent pairs **Azure AI Search** (60 externalized IT runbooks in `data/runbooks.json` indexed via TF-IDF + vector embeddings) with a user-scoped **Episodic Memory Store** modeled on **Azure Cosmos DB** (partitioned strictly by `/user_id` with a 90-day TTL and OS-upgrade conflict resolution).

When Sarah asks for help, the agent recalls **`ep-104`** in parallel with **`KB-204`**—instantly seeing what failed (`Standard VPN Reset`) and what worked (`Split-Tunnel Profile v2`) on her macOS device.

### Inside the Live Application: Episodic Memory Partition (`/user_id`)

![Screenshot: Live Blazor Episodic Memory Tab](assets/screenshot_episodic_memory.png)

Notice how `ep-104` stores structured high-signal fields—never raw chat logs—including `device_os`, `steps_tried` outcomes (`failed` vs. `resolved`), `kb_cited`, `model_cohort`, and a 90-day TTL, plus controls for OS-upgrade conflict resolution and one-click user memory purge (`DELETE /api/v1/memory/me`).

---

## Scene 3: The AI Gateway & 90/10 Canary Shield

![Panel 3: AI Gateway & 90/10 Canary Shield](assets/panel_3_ai_gateway_canary.png)

**Story Beat:**  
Before any model generates a single token, requests route through **Azure API Management (AI Gateway)**. Using unified model aliases, the gateway safely splits production traffic—**90% to stable `GPT-4o`** and **10% to candidate `GPT-4.1`**—while enforcing per-user `llm-token-limit` TPM quotas and an automatic **HTTP 429 circuit-breaker shield** that fails over seamlessly with zero agent code changes.

---

## Scene 4: Self-Reflection Catches the Repeat Failure

![Panel 4: Self-Reflection Gate](assets/panel_4_self_reflection.png)

**Story Beat:**  
Even with strong retrieval, an LLM's initial draft often starts with Section 1 of a runbook (`Standard VPN Reset`). Before a single word reaches Sarah, our **capped 2-loop Self-Reflection Gate (`GPT-4o-mini`)** inspects the draft across three rules: **Runbook Grounding**, **Memory Consistency**, and **Contoso Safety**.

It catches the conflict against `ep-104`, slashes out `Standard Reset`, and stamps **REVISE -> SPLIT-TUNNEL v2**—producing an answer that explicitly explains why the previously failed step was skipped.

### Inside the Live Application: Helpdesk & Live Pipeline X-Ray

![Screenshot: Live Helpdesk Chat and Pipeline X-Ray](assets/screenshot_helpdesk_xray.png)

The **Live Pipeline X-Ray** on the right makes every millisecond transparent: the 7-stage Latency Waterfall (`3292 ms` total across retrieval, APIM canary route, draft, `GPT-4o-mini` critique, and revision #1) alongside the **Initial Draft vs. Final Verified Response** diff inspector.

---

## Scene 5: The Foundry Evals Quality Fortress

![Panel 5: Foundry Evals Quality Fortress](assets/panel_5_foundry_evals_shield.png)

**Story Beat:**  
Engineering teams never ship blind prompt or model updates. **Foundry Evals** continuously benchmarks both **Stable (`gpt-4o`)** and **Canary (`gpt-4.1`)** cohorts against a **55-case multi-session golden dataset** (110 total cohort runs) covering all 9 KB categories, memory-conflict traps, out-of-scope Tier-2 escalations, and safety guardrails—automatically rolling back APIM canary weights to `0%` if Groundedness drops below `4.5/5`.

### Inside the Live Application: 55-Case Foundry Evals & OTel Telemetry

![Screenshot: Live Foundry Evals & Stable vs Canary Chart](assets/screenshot_foundry_evals.png)

---

## Scene 6: First-Contact Resolution Victory

![Panel 6: First-Contact Resolution Victory](assets/panel_6_first_contact_win.png)

**Story Beat:**  
Sarah applies Split-Tunnel Profile v2 on the very first reply, clicks **Resolved** (updating her episodic memory automatically), and gets back to shipping code—while IT engineering watches **Groundedness (`4.99/5`)**, **Task Adherence (`4.9/5`)**, and **Repeat-Failed-Fix Rate (`0%`)** hold green across every release.

---

## Try & Explore the Full .NET 10 Reference Project
- **GitHub Repository:** https://github.com/ganeshsubbu1975/contoso-it-helpdesk-ai-agent
- **Stack:** `.NET 10 (C#)` · `Blazor Interactive Server` · `Microsoft Azure AI Foundry` · `Azure API Management (AI Gateway)` · `Azure Cosmos DB` · `Azure AI Search` · `Foundry Evals`
