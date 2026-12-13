# LinkedIn Post & Visual Carousel Pack — Organization Edition

---

## Option 1: Ready-to-Publish Organization LinkedIn Post (Copy & Paste)

> **Why do enterprise support chatbots keep suggesting fixes that already failed last week?**
>
> A client restarts their VPN, clears cache, nothing works—finally a senior engineer gives them the real fix. Two weeks later, after an OS update, the issue returns... and a stateless RAG chatbot cheerfully asks them to try that same failed reset all over again.
>
> We built a reference **IT Helpdesk AI Agent** in **.NET 10 (C#)** on **Microsoft Azure AI Foundry** to show how **Episodic Memory + Self-Reflection + AI Gateway Canary Routing + Foundry Evals** turn "Groundhog Day" support into first-contact resolution:
>
> **1️⃣ Structured Episodic Memory (Cosmos DB `/user_id`)**  
> Instead of replaying bloated raw chat logs, our agent extracts compact resolution episodes (`device_os`, `steps_tried`, `outcome`, 90-day TTL, OS-upgrade conflict resolution) and recalls them in parallel with **60 externalized IT runbooks** (`Azure AI Search` hybrid TF-IDF + vector ranking).
>
> **2️⃣ Capped Self-Reflection Gate (`GPT-4o-mini`)**  
> Before any reply reaches a client, a fast critique loop checks 3 rules: Runbook Grounding, Memory Consistency, and Contoso Safety. If the draft recommends a step marked `failed` in that user's episodic history, it self-corrects (hard-capped at 2 loops) and skips straight to the working resolution—or auto-escalates to Tier-2 with full context.
>
> **3️⃣ AI Gateway Canary Routing (Azure API Management)**  
> Model upgrades (`90% GPT-4o Stable` / `10% GPT-4.1 Canary`), `llm-token-limit` TPM quotas, and HTTP `429` circuit-breaker failovers live cleanly in the gateway—zero agent code changes required.
>
> **4️⃣ Continuous Quality Gates (`Foundry Evals`)**  
> Every change is benchmarked across a **55-case multi-session golden dataset** (110 Stable vs. Canary cohort runs):
> ✅ **4.99 / 5** Groundedness  
> ✅ **4.9 / 5** Task Adherence  
> ✅ **0%** Repeat-Failed-Fix Rate  
> ✅ **Auto-Rollback** to 100% Stable if Canary ever dips below `4.5`
>
> Swipe through the 4-panel visual storyboard (plus live Blazor X-Ray screenshots) below—or explore the full open-source **.NET 10** code, Bicep IaC, Case Study, PRD, and TDD on GitHub:
>
> 🔗 https://github.com/ganeshsubbu1975/contoso-it-helpdesk-ai-agent
>
> How is your engineering team preventing AI agents from repeating past mistakes across sessions?
>
> #AzureAIFoundry #EnterpriseAI #AIAgents #DotNet #CSharp #EpisodicMemory #AIEvals #AzureAPIManagement #PlatformEngineering #ITAutomation

---

## Option 2: 5-Slide LinkedIn Document / Image Carousel Blueprint

Upload the images in `storyboard/assets/` in this exact order as a multi-image post or PDF carousel:

| Slide | Visual Asset | Headline | Short Slide Caption |
| :--- | :--- | :--- | :--- |
| **Slide 1 (Hook)** | `assets/panel_1_the_frustration.png` | **Stop Repeating Failed Fixes** | Stateless RAG chatbots suffer cross-session amnesia—asking users to retry steps that already failed weeks ago. |
| **Slide 2 (Memory)** | `assets/panel_2_episodic_memory.png` | **Give Your Agent Episodic Memory** | Scoped Cosmos DB `/user_id` episodes recall what worked & failed (`ep-104`) alongside grounded IT runbooks (`KB-204`). |
| **Slide 3 (Reflection + Gateway)** | `assets/panel_3_self_reflection.png` | **Self-Reflection + 90/10 Canary AI Gateway** | `GPT-4o-mini` catches repeated failed steps before delivery while Azure APIM safely splits `90% GPT-4o / 10% GPT-4.1`. |
| **Slide 4 (Proof in Code)** | `assets/screenshot_helpdesk_xray.png` | **Live .NET 10 Pipeline X-Ray** | Real Blazor UI trace: `1` Self-Reflection revision skips `Standard VPN Reset (ep-104)` and lands on `Split-Tunnel Profile v2` in `3.3s`. |
| **Slide 5 (Outcomes & CTA)** | `assets/panel_4_first_contact_win.png` | **4.99/5 Groundedness · 0% Repeat Errors** | Verified across 55 golden cases in Foundry Evals. Full C# code & docs: `github.com/ganeshsubbu1975/contoso-it-helpdesk-ai-agent`. |
