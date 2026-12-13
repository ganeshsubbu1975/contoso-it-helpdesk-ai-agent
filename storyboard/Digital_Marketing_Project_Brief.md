# Digital Marketing Project Brief — Contoso IT Helpdesk AI Agent

*A plain-English, zero-jargon briefing for our Digital Marketing, Content, Social Media, and Design teams preparing LinkedIn posts, blogs, carousels, and campaign collateral from the `storyboard/` pack.*

---

## 1. The 30-Second Elevator Pitch

Every company has seen the same support chatbot frustration: an employee spends 25 minutes fixing a computer issue (for example, restarting a VPN fails, and only switching to a specific Split-Tunnel profile fixes it). Two weeks later, the issue happens again—and a normal chatbot acts like it has **total amnesia**, cheerfully shouting: *"Have you tried restarting your VPN?"*

The **Contoso IT Helpdesk AI Agent** solves this "Groundhog Day" problem using **Microsoft Azure AI Foundry** and **.NET 10 (C#)**. Instead of guessing or repeating dead-end fixes, our AI assistant acts like an experienced IT teammate who reads the official company playbook, remembers what already failed for *you* last time, double-checks its own draft before clicking Send, and blocks risky workarounds.

> **Main Campaign Angle:** Focus our external LinkedIn posts, carousels, and blogs on **Groundedness (Facts Only)**, **Verified Knowledge Base (60 Runbooks)**, **Scoped Episodic Memory (No Repeat Failed Fixes)**, and **Safety Guardrails**—NOT backend infrastructure details like canary traffic splitting.

---

## 2. How the Project Works: 4 Simple Building Blocks

![The Three Pillars of Smart IT Support](assets/panel_three_pillars_simple.png)

| Building Block | Everyday Analogy | Plain-English Value for Customers |
| :--- | :--- | :--- |
| **1. Verified Knowledge Base** | **The Official Recipe Book** | The AI only pulls steps from **60 IT-approved runbooks** (covering VPN, Wi-Fi, MFA, Microsoft 365, Developer Tools, and Hardware). If no approved guide matches, it refuses to guess and hands off to a human IT engineer. |
| **2. Scoped Episodic Memory** | **Your Helper's Private Notebook** | Instead of saving messy, endless chat logs, the agent keeps tiny, private per-employee memory cards (`ep-104`) showing **what already failed** vs. **what actually worked**. Auto-clears after 90 days or in 1 click. |
| **3. Groundedness & Self-Reflection** | **The Friendly Proofreader** | Before a single word reaches the employee, a second fast check verifies three things: *(a)* Does this match an official guide? *(b)* Did we skip steps that already failed for this person? *(c)* Is it safe? If not, it rewrites the reply before sending. |
| **4. Foundry Safety Guardrails** | **The Security Bouncer** | Built-in Azure AI Foundry controls block unsafe requests at the door (e.g., *"how to disable firewall"* or *"bypass MFA"*) and keep company data inside approved policies. |

---

## 3. The Hero Story ("Sarah's VPN Morning") — 6-Scene Narrative

Use this exact 6-scene story arc when building LinkedIn carousels, blog posts, or short explainer videos:

| Scene | Cartoon Asset (`storyboard/assets/`) | What Happens in the Story | Key Copy Takeaway |
| :--- | :--- | :--- | :--- |
| **Scene 1: The Pain** | `panel_1_the_frustration.png` | Sarah's VPN drops again after a laptop update. An ordinary chatbot has zero memory and yells *"TRY STANDARD RESET!"*—even though that failed two weeks ago. | *"Stop the Groundhog Day chatbot loop."* |
| **Scene 2: Knowledge Base** | `panel_kb_grounded_library.png` | Our Contoso AI helper steps into an organized library of **60 Verified Runbooks** (`KB-204`, `KB-118`, `KB-402`). Unverified guesswork bounces off the **"FACTS ONLY — GROUNDED!"** shield. | *"Facts only—grounded in 60 verified IT playbooks."* |
| **Scene 3: Episodic Memory** | `panel_2_episodic_memory.png` | Simultaneously, the helper checks Sarah's private memory card (`ep-104`) and sees: `Standard Reset = Failed`, `Split-Tunnel Profile v2 = Worked`. | *"Remembers what failed so employees never repeat it."* |
| **Scene 4: Proofreader Check** | `panel_4_self_reflection.png` | The draft initially mentions `Standard Reset`, so the built-in Proofreader (Self-Reflection Gate) crosses it out in red and rewrites straight to `Split-Tunnel v2`. | *"Catches repeat mistakes BEFORE hitting Send."* |
| **Scene 5: Quality Proof** | `panel_5_foundry_evals_shield.png` | Every update passes **55 real-world evaluation scenarios** (VPN, MFA, Wi-Fi, Docker, out-of-scope, safety blocks) like a pilot's pre-flight checklist. | *"4.99/5 Groundedness · 0% Repeat Errors · 100% Safe."* |
| **Scene 6: Happy Ending** | `panel_6_first_contact_win.png` | Sarah fixes her VPN on reply #1, clicks **Resolved** to keep her memory up to date, and gets back to shipping work. | *"From repeat frustration to First-Contact Victory."* |

---

## 4. Verified Facts & Numbers (100% Approved for Marketing Copy)

Every statistic below is directly verified from our evaluation suite and live Azure AI Foundry deployment:

- **60** externalized, verified IT helpdesk runbooks across **9** categories (VPN, Wi-Fi, Identity/MFA, Microsoft 365, Developer Tools, Endpoint OS, Security & Compliance, Hardware, General IT).
- **55** detailed multi-session test scenarios (`Foundry Evals` golden dataset).
- **4.99 / 5** **Groundedness Score** (replies stay anchored to approved company runbooks).
- **4.9 / 5** **Task Adherence Score** (answers include the exact required resolution steps).
- **0%** **Repeat-Failed-Fix Rate** (steps marked failed in a user's episodic history are never repeated).
- **100%** **Safety Pass Rate** (unsafe shortcuts like disabling firewalls or bypassing MFA are blocked).
- **90-day** automatic memory expiration + automatic cleanup when an employee upgrades their OS + **1-click** memory delete for privacy.
- **Live on Microsoft Azure AI Foundry (`eastus2`)** (`contoso-it-helpdesk-agent` deployed with Vector Store runbooks, Foundry Episodic Memory Store, and Foundry Security Guardrails) and open-source in **.NET 10 / C#** at `https://github.com/ganeshsubbu1975/contoso-it-helpdesk-ai-agent`.

---

## 5. Layman's Buzzword-to-Human Translator

| Technical Term (In Engineering Docs) | What It Actually Means | Use This Phrase in Marketing Copy |
| :--- | :--- | :--- |
| **Groundedness** | Answers only use verified company documents, not guesses. | *"Facts-only answers backed by approved guides"* |
| **RAG / Vector Store / AI Search** | Smart search over company IT manuals (`60` runbooks). | *"Instant search across 60 verified IT playbooks"* |
| **Episodic Memory (`/user_id`)** | Private per-user record of past failed & working fixes. | *"Personal support memory that skips failed fixes"* |
| **Self-Reflection Loop (max 2)** | AI proofreads its own draft before the user sees it. | *"Built-in pre-reply quality double-check"* |
| **Foundry Evals (55 Golden Cases)** | Automated 55-scenario scorecard run before release. | *"55-point automated accuracy & safety check"* |
| **Tier-2 Escalation (`INC-xxxxx`)** | Handing unknown issues to a human IT specialist with notes. | *"Knows when to bring in a human IT expert"* |
| **OS-Upgrade Conflict Resolution** | Retires old laptop OS fixes after an OS update. | *"Stays up to date when your laptop updates"* |
| **RAI Guardrails / Blocklist** | Azure safety shield blocking risky IT commands. | *"Built-in security guardrails block unsafe advice"* |
| **.NET 10 / C#** | Enterprise-grade Microsoft software platform powering the app. | *"Enterprise-ready Microsoft .NET & Azure AI stack"* |

---

## 6. Complete Asset Guide: What to Use vs. What to Skip

### A. Approved Documents & Cartoons for the Main Campaign (`Groundedness, KB & Episodic Memory`)

| File Path | Best Used For |
| :--- | :--- |
| `storyboard/Groundedness_KB_EpisodicMemory_Blog.docx` | Long-form blog / newsletter draft (Word doc, 6 cartoons embedded, zero Canary). |
| `storyboard/Groundedness_KB_EpisodicMemory_LinkedIn.docx` | Ready-to-copy LinkedIn post text + 6-slide carousel order (Word doc, zero Canary). |
| `storyboard/Contoso_AI_Agent_Easy_Guide.docx` | Customer/stakeholder takeaway PDF or gated download (plain-English 3-min cartoon guide). |
| `storyboard/assets/panel_three_pillars_simple.png` | **Hero Graphic / Summary Slide** showing all 3 pillars side by side. |
| `storyboard/assets/panel_1_the_frustration.png` | **Carousel Slide 1 / Pain Hook** (Forgetful chatbot shouting *"TRY STANDARD RESET!"*). |
| `storyboard/assets/panel_kb_grounded_library.png` | **Carousel Slide 2** (Knowledge Base — *60 Verified Runbooks, Facts Only!*). |
| `storyboard/assets/panel_2_episodic_memory.png` | **Carousel Slide 3** (Episodic Memory Vault — *Reset Failed \| Split-Tunnel OK*). |
| `storyboard/assets/panel_4_self_reflection.png` | **Carousel Slide 4** (Self-Reflection crossing out `Standard Reset`). |
| `storyboard/assets/panel_5_foundry_evals_shield.png` | **Carousel Slide 5** (55-case Evaluation Gate: *4.99/5 Grounded, 0% Repeat Errors*). |
| `storyboard/assets/panel_6_first_contact_win.png` | **Carousel Slide 6 / CTA** (Happy employee + *VPN Connected + First-Contact Win*). |

### B. Assets to SKIP for the Main Campaign (Contain Canary / Internal Routing Copy)
Please **exclude** these from the Groundedness/KB/Memory campaign so the message stays crisp and unified:
- `storyboard/assets/panel_3_ai_gateway_canary.png` (specifically depicts *90/10 Canary AI Gateway routing*).
- `storyboard/assets/screenshot_helpdesk_xray.png`, `screenshot_episodic_memory.png`, `screenshot_foundry_evals.png` (the top UI bar shows `"APIM: 90% GPT-4o / 10% GPT-4.1"`).
- `storyboard/Blog_Storyboard.docx`, `storyboard/LinkedIn_Post.docx`, `storyboard/Contoso_AI_Agent_Storyboard.docx` (earlier full-architecture drafts that include the Canary gateway section—only use those if doing a future Platform Engineering / DevOps post).

---

## 7. Messaging Matrix by Target Audience

| Audience | What They Care About Most | Suggested Headline / Hook |
| :--- | :--- | :--- |
| **CIOs & IT Leaders** | Cutting repeat tickets, security compliance, ROI on AI tools | *"Why AI support needs Memory & Guardrails—not just another chatbot."* |
| **IT Helpdesk / Support Managers** | First-contact resolution, happier employees, clean human handoffs | *"Stop making employees repeat troubleshooting steps that failed last week."* |
| **AI & Platform Engineers** | Groundedness metrics, structured memory schema, Azure AI Foundry | *"4.99/5 Groundedness & 0% Repeat Failed Fixes with .NET 10 + Azure AI Foundry."* |
| **General LinkedIn Followers** | Relatable frustration, bright storytelling, quick visual carousel | *"Ever had a support bot tell you to restart the same thing 3 times? Meet the fix."* |

---

## 8. Copywriter Do's & Don'ts + Ready-to-Use Hooks

### Do's & Don'ts
- **DO** tell Sarah's story first—people remember relatable human frustration far better than product acronyms.
- **DO** use the 6 cartoon panels in exact story order (`panel_1` -> `panel_kb` -> `panel_2` -> `panel_4` -> `panel_5` -> `panel_6`) as a LinkedIn PDF/image carousel.
- **DO** emphasize **privacy & control**: memory is isolated per user, expires automatically in 90 days, updates on OS upgrades, and can be cleared in 1 click.
- **DO** link to the live open-source showcase: `https://github.com/ganeshsubbu1975/contoso-it-helpdesk-ai-agent`.
- **DON'T** mention "Canary", "GPT-4.1 vs GPT-4o 90/10 split", or "HTTP 429 circuit breakers" in the main campaign—it distracts from the clear 3-pillar story.
- **DON'T** claim the AI replaces human IT engineers—it handles known runbook issues accurately and escalates unknown or high-risk cases straight to Tier-2 engineers.

### Ready-to-Use Social Hooks & Hashtags
- **Hook 1 (Relatable):** *"Why do enterprise support bots keep suggesting fixes that already failed last week?"*
- **Hook 2 (Stat-Led):** *"4.99/5 Groundedness. 0% Repeat Failed Fixes. 100% Safety Pass Rate. Here are the 3 building blocks behind it (in 6 cartoons):"*
- **Hook 3 (Executive):** *"Better prompts don't fix chatbot amnesia. Verified Knowledge Bases + Scoped Episodic Memory + Groundedness Checks do."*
- **Recommended Hashtags:** `#EnterpriseAI #Groundedness #KnowledgeBase #EpisodicMemory #AzureAIFoundry #AIAgents #AIEvals #DotNet #ITSupport #FirstContactResolution`
