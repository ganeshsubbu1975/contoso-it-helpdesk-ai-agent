# LinkedIn Post & 7-Slide Graphic Carousel Pack — Organization Edition

---

## Option 1: Ready-to-Publish Organization LinkedIn Post (Copy & Paste)

> **Why do enterprise support chatbots keep suggesting fixes that already failed last week?** 🔁
>
> Picture this: An engineer spends 25 minutes troubleshooting VPN drops. A standard reset fails, so they switch to Split-Tunnel Profile v2 and get back to work. Two weeks later, an OS update triggers the drop again—and a stateless RAG chatbot cheerfully says: *"Have you tried a Standard Reset?"*
>
> That "Groundhog Day" loop kills adoption. So we built a full reference **IT Helpdesk AI Agent** in **.NET 10 (C#)** on **Microsoft Azure AI Foundry** to show how four architectural layers turn repeat frustration into first-contact resolution:
>
> 🧠 **1. Scoped Episodic Memory (`Cosmos DB /user_id`)**  
> Instead of replaying bloated raw chat logs, our agent persists structured resolution episodes (`ep-104`: what worked, what failed, OS version, 90-day TTL) alongside **60 externalized IT runbooks** (`Azure AI Search` hybrid TF-IDF + vector ranking).
>
> 🛡️ **2. AI Gateway & 90/10 Canary Shield (`Azure API Management`)**  
> Unified model aliases split production traffic (**90% `GPT-4o` Stable / 10% `GPT-4.1` Canary**) with per-user `llm-token-limit` TPM quotas and automatic HTTP `429` circuit-breaker failover—zero agent code changes.
>
> 🔍 **3. Capped Self-Reflection Gate (`GPT-4o-mini`)**  
> Before any reply reaches a client, a fast critique loop checks **Runbook Grounding**, **Memory Consistency**, and **Contoso Safety**. If the draft recommends a fix marked `failed` in the user's history, it self-corrects (max 2 loops) and skips straight to the working fix—or escalates cleanly to Tier-2.
>
> 📊 **4. Continuous Quality Gates (`Foundry Evals`)**  
> Benchmarked across **55 detailed multi-session golden cases** (110 Stable vs. Canary cohort runs):  
> ✅ **4.99 / 5** Groundedness  
> ✅ **4.9 / 5** Task Adherence  
> ✅ **0%** Repeat-Failed-Fix Rate  
> ✅ **Auto-Rollback** to 100% Stable if Canary ever dips below `4.5`
>
> Swipe through the 7-slide visual story below (including our live .NET 10 Blazor Pipeline X-Ray)—and explore the full open-source code, Bicep IaC, Case Study, PRD, and TDD on GitHub:
>
> 🔗 https://github.com/ganeshsubbu1975/contoso-it-helpdesk-ai-agent
>
> How is your team stopping AI agents from repeating past mistakes across sessions?
>
> #AzureAIFoundry #EnterpriseAI #AIAgents #DotNet #CSharp #EpisodicMemory #AIEvals #AzureAPIManagement #PlatformEngineering #ITAutomation

---

## Option 2: 7-Slide Visual LinkedIn Carousel Blueprint

Upload these exact images from `storyboard/assets/` in order for a comic-to-production carousel post:

| Slide | Visual Asset | Slide Headline | Short Slide Copy |
| :--- | :--- | :--- | :--- |
| **Slide 1 (Hook)** | `assets/panel_1_the_frustration.png` | **Stop Repeating Failed Fixes** | Stateless RAG chatbots suffer cross-session amnesia—telling users to retry steps that already failed weeks ago. |
| **Slide 2 (Memory)** | `assets/panel_2_episodic_memory.png` | **Inside the Episodic Memory Vault** | Scoped Cosmos DB `/user_id` episodes recall what worked & failed (`ep-104`) alongside grounded IT runbooks (`KB-204`). |
| **Slide 3 (Gateway)** | `assets/panel_3_ai_gateway_canary.png` | **90/10 Canary AI Gateway + 429 Shield** | Azure APIM splits traffic (`90% GPT-4o / 10% GPT-4.1`), enforces TPM quotas, and auto-fails over on HTTP `429`. |
| **Slide 4 (Reflection)** | `assets/panel_4_self_reflection.png` | **Self-Reflection Catches Repeat Errors** | Before replying, `GPT-4o-mini` crosses out failed steps (`Standard Reset`) and revises straight to `Split-Tunnel v2`. |
| **Slide 5 (Live Proof)** | `assets/screenshot_helpdesk_xray.png` | **Live .NET 10 Pipeline X-Ray** | Real Blazor UI trace: `1` Self-Reflection revision skips `Standard VPN Reset (ep-104)` in `3.3s` with full Diff visibility. |
| **Slide 6 (Evals)** | `assets/panel_5_foundry_evals_shield.png` | **55-Case Foundry Evals Fortress** | Every prompt & model upgrade is gated on `4.99/5` Groundedness & `0%` Repeat-Failed-Fix across Stable vs. Canary cohorts. |
| **Slide 7 (Outcome + CTA)** | `assets/panel_6_first_contact_win.png` | **First-Contact Resolution Victory** | Clients resolve issues on reply #1. Full C# code & docs: `github.com/ganeshsubbu1975/contoso-it-helpdesk-ai-agent`. |
