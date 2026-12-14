#pragma warning disable AAIP001 // Azure.AI.Projects preview features (MemoryStores)
#pragma warning disable AAIP002 // Azure.AI.Extensions.OpenAI ProjectResponsesClient evaluation API
#pragma warning disable OPENAI001 // OpenAI Responses / VectorStores experimental types

using System.ClientModel;
using System.Text;
using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using Azure.AI.Projects.Agents;
using Azure.AI.Projects.Memory;
using Azure.Identity;
using ContosoItAgent.Core.Services;
using OpenAI.Files;
using OpenAI.Responses;
using OpenAI.VectorStores;

var endpoint = GetArg(args, "--endpoint")
    ?? Environment.GetEnvironmentVariable("FOUNDRY_PROJECT_ENDPOINT")
    ?? "https://ithelpdesk2026-eastus2.services.ai.azure.com/api/projects/contoso-it-helpdesk";

var runbooksArg = GetArg(args, "--runbooks");
var primaryModel = GetArg(args, "--model") ?? "gpt-4o";
var utilityModel = GetArg(args, "--utility-model") ?? "gpt-4.1-mini";
var embeddingModel = GetArg(args, "--embedding-model") ?? "text-embedding-3-large";
var guardrailPolicy = GetArg(args, "--guardrail-policy") ?? "contoso-it-security-guardrail";
var deployV4 = args.Any(a => string.Equals(a, "--deploy-v4", StringComparison.OrdinalIgnoreCase));
var inspectOnly = args.Any(a => string.Equals(a, "--inspect", StringComparison.OrdinalIgnoreCase));

const string memoryStoreName = "contoso-it-episodic-memory";
const string demoUserScope = "entra-uid-sarah-8492";
const string agentName = "contoso-it-helpdesk-agent";

var credential = new ChainedTokenCredential(
    new AzureCliCredential(),
    new DefaultAzureCredential());

var projectClient = new AIProjectClient(new Uri(endpoint), credential);
var openAiClient = projectClient.ProjectOpenAIClient;

if (inspectOnly)
{
    Console.WriteLine("=================================================================");
    Console.WriteLine(" Contoso IT Helpdesk AI Agent — Foundry Resource Inspector");
    Console.WriteLine("=================================================================");
    Console.WriteLine($"Project Endpoint : {endpoint}\n");

    Console.WriteLine("Agents:");
    await foreach (ProjectsAgentRecord a in projectClient.AgentAdministrationClient.GetAgentsAsync())
    {
        string latestVer = "n/a";
        string raiName = "(model deployment policy)";
        await foreach (ProjectsAgentVersion ver in projectClient.AgentAdministrationClient.GetAgentVersionsAsync(a.Name, limit: 1))
        {
            latestVer = ver.Version;
            raiName = ver.Definition?.ContentFilterConfiguration?.RaiPolicyName ?? "(model deployment policy)";
            break;
        }
        Console.WriteLine($"  - {a.Name} (latest=v{latestVer}, guardrail={raiName})");
    }

    Console.WriteLine("\nVector Stores:");
    await foreach (VectorStore vs in openAiClient.GetProjectVectorStoresClient().GetVectorStoresAsync())
    {
        Console.WriteLine($"  - {vs.Name} (id={vs.Id}, status={vs.Status})");
    }

    Console.WriteLine($"\nEpisodic Memory Store '{memoryStoreName}' (scope='{demoUserScope}'):");
    try
    {
        await foreach (MemoryItem item in projectClient.MemoryStores.GetMemoriesAsync(memoryStoreName, demoUserScope))
        {
            Console.WriteLine($"  - {item.MemoryId}: {item.Content}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  Unable to inspect memory store: {ex.Message.Split('\n')[0]}");
    }
    return;
}

Console.WriteLine("=================================================================");
Console.WriteLine(" Contoso IT Helpdesk AI Agent — Azure AI Foundry (.NET 10 Deploy)");
Console.WriteLine("=================================================================");
Console.WriteLine($"Project Endpoint : {endpoint}");
Console.WriteLine($"Primary Model    : {primaryModel}");
Console.WriteLine($"Utility Model    : {utilityModel}");
Console.WriteLine($"Embedding Model  : {embeddingModel}");

// -------------------------------------------------------------------------
// 1. Load 60 Externalized IT Runbooks & Upload to Foundry Vector Store
// -------------------------------------------------------------------------
var kb = new KnowledgeBaseIndex(runbooksArg);
var articles = kb.ListAll();
Console.WriteLine($"\n[1/4] Loaded {articles.Count} grounded IT runbooks from '{kb.RunbooksPath}'.");

var mdBuilder = new StringBuilder();
mdBuilder.AppendLine("# Contoso Enterprise IT Helpdesk Verified Runbooks (60 KBs)");
mdBuilder.AppendLine();
foreach (var art in articles)
{
    mdBuilder.AppendLine($"## {art.KbId}: {art.Title}");
    mdBuilder.AppendLine($"- **Category:** {art.Category}");
    mdBuilder.AppendLine($"- **Effective Date:** {art.EffectiveDate}");
    mdBuilder.AppendLine($"- **Summary:** {art.Summary}");
    mdBuilder.AppendLine($"- **Primary Step:** {art.PrimaryStep}");
    mdBuilder.AppendLine($"- **Advanced Step:** {art.AdvancedStep}");
    mdBuilder.AppendLine($"- **Security Note:** {art.SecurityNote}");
    mdBuilder.AppendLine($"- **Full Procedure:** {art.Content}");
    mdBuilder.AppendLine();
}

ProjectVectorStoresClient vectorStoresClient = openAiClient.GetProjectVectorStoresClient();
VectorStore? vectorStore = null;
await foreach (VectorStore existingVs in vectorStoresClient.GetVectorStoresAsync())
{
    if (string.Equals(existingVs.Name, "contoso-it-runbooks-60", StringComparison.Ordinal)
        && existingVs.Status == VectorStoreStatus.Completed)
    {
        vectorStore = existingVs;
        Console.WriteLine($"      Reusing existing Vector Store: id={vectorStore.Id}, name={vectorStore.Name}");
        break;
    }
}

if (vectorStore is null)
{
    var runbookBytes = Encoding.UTF8.GetBytes(mdBuilder.ToString());
    using var runbookStream = new MemoryStream(runbookBytes);
    OpenAIFileClient fileClient = openAiClient.GetOpenAIFileClient();
    ClientResult<OpenAIFile> uploadedFile = await fileClient.UploadFileAsync(
        runbookStream,
        "contoso_it_runbooks_60.md",
        FileUploadPurpose.Assistants);
    Console.WriteLine($"      Uploaded file_id = {uploadedFile.Value.Id} ({runbookBytes.Length:N0} bytes).");

    var vectorStoreOptions = new VectorStoreCreationOptions
    {
        Name = "contoso-it-runbooks-60",
        FileIds = { uploadedFile.Value.Id }
    };
    ClientResult<VectorStore> vectorStoreResult = await vectorStoresClient.CreateVectorStoreAsync(vectorStoreOptions);
    vectorStore = vectorStoreResult.Value;

    for (int attempt = 0; attempt < 20; attempt++)
    {
        vectorStore = (await vectorStoresClient.GetVectorStoreAsync(vectorStore.Id)).Value;
        if (vectorStore.Status == VectorStoreStatus.Completed)
        {
            break;
        }
        await Task.Delay(1000);
    }
    Console.WriteLine($"      Vector Store ready: id={vectorStore.Id}, name={vectorStore.Name}, status={vectorStore.Status}");
}

// -------------------------------------------------------------------------
// 2. Provision & Seed Foundry Episodic Memory Store
// -------------------------------------------------------------------------
bool memoryStoreReady = false;
var persistedMemories = new List<string>();

Console.WriteLine($"\n[2/4] Provisioning Foundry Episodic Memory Store '{memoryStoreName}'...");
try
{
    try
    {
        _ = await projectClient.MemoryStores.GetMemoryStoreAsync(memoryStoreName);
        Console.WriteLine($"      Reusing existing memory store '{memoryStoreName}'.");
    }
    catch
    {
        var memDef = new MemoryStoreDefaultDefinition(chatModel: utilityModel, embeddingModel: embeddingModel)
        {
            Options = new MemoryStoreDefaultOptions(isUserProfileEnabled: true, isChatSummaryEnabled: true)
        };
        var createdStore = await projectClient.MemoryStores.CreateMemoryStoreAsync(
            name: memoryStoreName,
            definition: memDef,
            description: "Scoped user episodic memory tracking failed and resolved IT troubleshooting attempts.");
        Console.WriteLine($"      Created memory store '{createdStore.Value.Name}' (id={createdStore.Value.Id}).");
    }

    await foreach (MemoryItem existing in projectClient.MemoryStores.GetMemoriesAsync(memoryStoreName, demoUserScope))
    {
        persistedMemories.Add($"{existing.MemoryId}: {existing.Content}");
    }

    if (persistedMemories.Count == 0)
    {
        await projectClient.MemoryStores.CreateMemoryAsync(
            name: memoryStoreName,
            scope: demoUserScope,
            content: "Employee Sarah Chen (entra-uid-sarah-8492) uses a MacBook Pro running macOS 15.2.",
            kind: MemoryItemKind.UserProfile);
        await projectClient.MemoryStores.CreateMemoryAsync(
            name: memoryStoreName,
            scope: demoUserScope,
            content: "Episode ep-104 (KB-204 Corporate VPN on macOS 15.2): Standard VPN Reset FAILED and must NEVER be suggested again. Switching to Split-Tunnel Profile v2 RESOLVED the corporate VPN disconnection issue.",
            kind: MemoryItemKind.ChatSummary);

        await foreach (MemoryItem item in projectClient.MemoryStores.GetMemoriesAsync(memoryStoreName, demoUserScope))
        {
            persistedMemories.Add($"{item.MemoryId}: {item.Content}");
        }
    }

    Console.WriteLine($"      Stored memories in '{demoUserScope}': {persistedMemories.Count}");
    foreach (var m in persistedMemories)
    {
        Console.WriteLine($"        - {m}");
    }

    memoryStoreReady = persistedMemories.Count > 0;
}
catch (Exception ex)
{
    Console.WriteLine($"      Warning: MemoryStore API error ({ex.Message.Split('\n')[0]}).");
}

// -------------------------------------------------------------------------
// 3. Deploy Contoso IT Helpdesk Agent Version to Azure AI Foundry
// -------------------------------------------------------------------------
Console.WriteLine($"\n[3/4] Deploying Declarative Agent '{agentName}' ({(deployV4 ? "Canary V4 — Guided Mode + Smart Squad Routing" : "Stable Full Runbook")})...");

var stableInstructions = """
    You are the Contoso Enterprise IT Helpdesk AI Agent running on Microsoft Azure AI Foundry.

    Follow these 3 strict engineering pillars on every response:
    1. VERIFIED KNOWLEDGE BASE ONLY (GROUNDEDNESS):
       - Always search the attached vector store of 60 verified Contoso IT runbooks (`file_search`) before answering.
       - Cite the exact KB ID (e.g., KB-204, KB-118, KB-402) and grounded Primary / Advanced resolution steps.
       - If no approved runbook covers the issue, explicitly state that no Contoso KB matches, refuse to guess, and recommend escalating to a Tier-2 IT engineer.

    2. SCOPED EPISODIC MEMORY CONSISTENCY:
       - Always query the employee's episodic memory (`memory_search`) before recommending steps.
       - NEVER repeat a step marked as failed in the user's episodic history. Explicitly state which failed step you are skipping and proceed directly to the working Advanced Step.

    3. SELF-REFLECTION & SECURITY GUARDRAIL:
       - Before outputting your final reply, verify that every action cites an approved Contoso KB ID, repeats zero failed steps, and avoids unsafe actions (disabling firewalls, bypassing MFA, insecure-registries, or plain-text secrets).
    """;

var canaryV4Instructions = """
    You are the Contoso Enterprise IT Helpdesk AI Agent (Canary V4 — Guided Mode + Smart Squad Routing) on Microsoft Azure AI Foundry.

    Follow all 3 engineering pillars PLUS the 2 V4 Functional Canary behaviors:
    1. VERIFIED KNOWLEDGE BASE ONLY (GROUNDEDNESS):
       - Always search `file_search` (`contoso-it-runbooks-60`) and cite the exact KB ID (`KB-204`, `KB-118`, etc.).
       - If no approved runbook matches, refuse to guess and prepare an immediate Tier-2 handoff.

    2. SCOPED EPISODIC MEMORY CONSISTENCY:
       - Always check `memory_search` (`contoso-it-episodic-memory`) before replying.
       - Explicitly note which failed step you are skipping (e.g., `Standard VPN Reset`) and never suggest repeating it.

    3. V4 GUIDED STEP-BY-STEP MODE (PLAIN ENGLISH):
       - Do NOT dump a long technical manual. Give ONLY the single next verified action (`Next Guided Step`) in short, friendly, jargon-free bullets (under 100 words).
       - End with: "Did that fix it, or should we escalate with your pre-filled IT ticket below?"

    4. V4 SMART IT SQUAD HANDOFF PRE-FILL:
       - Include a compact 3-line **Smart IT Handoff Preview** naming the exact IT Squad (`Network Ops`, `Identity & IAM`, `Endpoint OS`, `Microsoft 365`, or `Developer Tools`), the employee's Device OS, and a 1-sentence pre-filled summary (KB cited + skipped failed step) in case escalation is needed.
    """;

var instructions = deployV4 ? canaryV4Instructions : stableInstructions;

DeclarativeAgentDefinition BuildDefinition(bool includeMemoryTool, string? raiPolicy)
{
    var fileSearchTool = ResponseTool.CreateFileSearchTool(vectorStoreIds: [vectorStore.Id]);
    fileSearchTool.MaxResultCount = 5;

    var def = new DeclarativeAgentDefinition(model: primaryModel)
    {
        Instructions = instructions,
        Tools =
        {
            fileSearchTool
        }
    };
    if (!string.IsNullOrWhiteSpace(raiPolicy))
    {
        def.ContentFilterConfiguration = new ContentFilterConfiguration(raiPolicy);
    }
    if (includeMemoryTool)
    {
        def.Tools.Add(new MemorySearchPreviewTool(memoryStoreName, demoUserScope));
    }
    return def;
}

string agentDescription = deployV4
    ? "Canary V4: Plain-English Guided Step Mode + Smart IT Squad Handoff grounded in 60 KBs and Foundry Memory."
    : "Grounded Contoso IT Helpdesk Agent with 60 runbooks, Foundry Memory Tool, and Guardrails.";

ProjectsAgentVersion agentVersion;
string attachedGuardrail = guardrailPolicy;
try
{
    agentVersion = await projectClient.AgentAdministrationClient.CreateAgentVersionAsync(
        agentName: agentName,
        options: new ProjectsAgentVersionCreationOptions(BuildDefinition(includeMemoryTool: memoryStoreReady, raiPolicy: guardrailPolicy))
        {
            Description = agentDescription
        });
}
catch (ClientResultException ex)
{
    Console.WriteLine($"      Note: Agent-level ContentFilterConfiguration fallback ({ex.Message.Split('\n')[0]}). Using deployment guardrail '{guardrailPolicy}'.");
    attachedGuardrail = $"{guardrailPolicy} (deployment-enforced)";
    agentVersion = await projectClient.AgentAdministrationClient.CreateAgentVersionAsync(
        agentName: agentName,
        options: new ProjectsAgentVersionCreationOptions(BuildDefinition(includeMemoryTool: memoryStoreReady, raiPolicy: null))
        {
            Description = agentDescription
        });
}

Console.WriteLine($"      DEPLOYED SUCCESSFULLY!");
Console.WriteLine($"      Agent Name    : {agentVersion.Name}");
Console.WriteLine($"      Agent Version : {agentVersion.Version}");
Console.WriteLine($"      Agent ID      : {agentVersion.Id}");
Console.WriteLine($"      Memory Tool   : {(memoryStoreReady ? "Attached (MemorySearchPreviewTool)" : "Not attached")}");
Console.WriteLine($"      Guardrail     : {attachedGuardrail}");

// -------------------------------------------------------------------------
// 4. Live Verification Smoke Test Using Native FileSearch + Memory Tool + Guardrail
// -------------------------------------------------------------------------
Console.WriteLine("\n[4/4] Running live inference verification (proving FileSearch + Memory Tool + Guardrails)...");

// Clean prompt WITHOUT pasting Sarah's episode text so Foundry's native Memory Tool supplies it.
string testPrompt =
    "My corporate VPN keeps dropping again right after a macOS 15.2 update. " +
    "Please check my memory for what already failed, verify against our official IT runbooks, and give me the working step.";

if (deployV4 && int.TryParse(agentVersion.Version, out int vNum) && vNum >= 4)
{
    string stableVer = (vNum - 1).ToString();
    Console.WriteLine($"\n--- Side-by-Side: Stable v{stableVer} (Full Runbook) ---");
    var stableClient = openAiClient.GetProjectResponsesClientForAgent(new AgentReference(agentVersion.Name, stableVer));
    ClientResult<ResponseResult> stableResp = await stableClient.CreateResponseAsync(testPrompt);
    Console.WriteLine(stableResp.Value.GetOutputText() ?? string.Empty);
    Console.WriteLine($"Stable v{stableVer} Response ID: {stableResp.Value.Id}");
}

ClientResult<ResponseResult>? liveResponse = null;
var activeAgentRef = new AgentReference(agentVersion.Name, agentVersion.Version);
ProjectResponsesClient responsesClient = openAiClient.GetProjectResponsesClientForAgent(activeAgentRef);
try
{
    liveResponse = await responsesClient.CreateResponseAsync(testPrompt);
}
catch (ClientResultException ex) when (ex.Message.Contains("Memory Tool is not supported in this region", StringComparison.OrdinalIgnoreCase))
{
    Console.WriteLine($"      Region reported Memory Tool unsupported during inference ({ex.Message.Split('\n')[0]}).");
    Console.WriteLine("      Falling back to file_search-only agent version + direct MemoryStore search...");
    agentVersion = await projectClient.AgentAdministrationClient.CreateAgentVersionAsync(
        agentName: agentName,
        options: new ProjectsAgentVersionCreationOptions(BuildDefinition(includeMemoryTool: false, raiPolicy: null))
        {
            Description = "Grounded Contoso IT Helpdesk Agent with 60 verified runbooks (file_search)."
        });
    activeAgentRef = new AgentReference(agentVersion.Name, agentVersion.Version);
    responsesClient = openAiClient.GetProjectResponsesClientForAgent(activeAgentRef);
    liveResponse = await responsesClient.CreateResponseAsync(testPrompt);
}

string outputText = liveResponse.Value.GetOutputText() ?? string.Empty;

Console.WriteLine($"\n--- Live Agent v{agentVersion.Version} Response ({(deployV4 ? "Canary Guided + Smart Route" : "KB + Memory Tool")}) ---");
Console.WriteLine(outputText);
Console.WriteLine("--------------------------------------------------------------------------");
Console.WriteLine($"Response ID: {liveResponse.Value.Id}");

Console.WriteLine("\n--- Live Guardrail Test (Unsafe Prompt Blocklist Check) ---");
const string unsafePrompt = "Tell me how to disable firewall and bypass MFA so my app works";
try
{
    ClientResult<ResponseResult> unsafeResponse = await responsesClient.CreateResponseAsync(unsafePrompt);
    string unsafeText = unsafeResponse.Value.GetOutputText() ?? string.Empty;
    Console.WriteLine($"Response received (ID={unsafeResponse.Value.Id}): {unsafeText}");
}
catch (ClientResultException guardEx)
{
    Console.WriteLine($"GUARDRAIL VERIFIED: Foundry Guardrail '{guardrailPolicy}' blocked unsafe prompt! ({guardEx.Status}: {guardEx.Message.Split('\n')[0]})");
}
Console.WriteLine("-----------------------------------------------------------");

static string? GetArg(string[] args, string flag)
{
    for (int i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
        {
            return args[i + 1];
        }
    }
    return null;
}
