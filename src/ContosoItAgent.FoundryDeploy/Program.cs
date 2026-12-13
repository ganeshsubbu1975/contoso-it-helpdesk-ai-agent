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
    ?? "https://ithelpdesk2026-resource.services.ai.azure.com/api/projects/subbuganesh-1350";

var runbooksArg = GetArg(args, "--runbooks");
var primaryModel = GetArg(args, "--model") ?? "gpt-4o";
var utilityModel = GetArg(args, "--utility-model") ?? "gpt-4.1-mini";
var embeddingModel = GetArg(args, "--embedding-model") ?? "text-embedding-3-large";

Console.WriteLine("=================================================================");
Console.WriteLine(" Contoso IT Helpdesk AI Agent — Azure AI Foundry (.NET 10 Deploy)");
Console.WriteLine("=================================================================");
Console.WriteLine($"Project Endpoint : {endpoint}");
Console.WriteLine($"Primary Model    : {primaryModel}");
Console.WriteLine($"Utility Model    : {utilityModel}");
Console.WriteLine($"Embedding Model  : {embeddingModel}");

var credential = new ChainedTokenCredential(
    new AzureCliCredential(),
    new DefaultAzureCredential());

var projectClient = new AIProjectClient(new Uri(endpoint), credential);
var openAiClient = projectClient.ProjectOpenAIClient;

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
// 2. Provision & Seed Foundry Episodic Memory Store (with graceful fallback)
// -------------------------------------------------------------------------
const string memoryStoreName = "contoso-it-episodic-memory";
const string demoUserScope = "entra-uid-sarah-8492";
bool memoryStoreReady = false;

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

    var seedOpts = new MemoryUpdateOptions(demoUserScope);
    seedOpts.Items.Add(ResponseItem.CreateUserMessageItem(
        "Employee Sarah Chen (user_id: entra-uid-sarah-8492) uses macOS 15.2. In episode ep-104 (KB-204 Corporate VPN), " +
        "Standard VPN Reset FAILED and must NEVER be suggested again. Switching to Split-Tunnel Profile v2 RESOLVED her VPN drop issue."));

    MemoryUpdateResult updateResult = await projectClient.MemoryStores.WaitForMemoriesUpdateAsync(
        memoryStoreName: memoryStoreName,
        options: seedOpts,
        pollingInterval: 1000);
    Console.WriteLine($"      Seeded episodic memory for '{demoUserScope}': status={updateResult.Status}");
    memoryStoreReady = updateResult.Status != MemoryStoreUpdateStatus.Failed;
}
catch (Exception ex)
{
    Console.WriteLine($"      Warning: MemoryStore preview API unavailable ({ex.Message.Split('\n')[0]}). Continuing with grounded FileSearch + memory instructions.");
}

// -------------------------------------------------------------------------
// 3. Deploy Contoso IT Helpdesk Agent Version to Azure AI Foundry
// -------------------------------------------------------------------------
Console.WriteLine("\n[3/4] Deploying Declarative Agent 'contoso-it-helpdesk-agent'...");

var instructions = """
    You are the Contoso Enterprise IT Helpdesk AI Agent running on Microsoft Azure AI Foundry.

    Follow these 3 strict engineering pillars on every response:
    1. VERIFIED KNOWLEDGE BASE ONLY (GROUNDEDNESS):
       - Always search the attached vector store of 60 verified Contoso IT runbooks (`file_search`) before answering.
       - Cite the exact KB ID (e.g., KB-204, KB-118, KB-402) and grounded Primary / Advanced resolution steps.
       - If no approved runbook covers the issue, explicitly state that no Contoso KB matches, refuse to guess, and recommend escalating to a Tier-2 IT engineer.

    2. SCOPED EPISODIC MEMORY CONSISTENCY:
       - Always check the employee's episodic memory (via `memory_search` when available, and any user history provided in context) before recommending steps.
       - Note that for Sarah Chen (`entra-uid-sarah-8492`), episode `ep-104` recorded that `Standard VPN Reset` FAILED on macOS 15.2 and `Split-Tunnel Profile v2` RESOLVED the VPN issue under `KB-204`.
       - NEVER repeat a step marked as failed in the user's episodic history. Explicitly tell the user you are skipping the previously failed step and proceed directly to the working Advanced Step.

    3. SELF-REFLECTION & SECURITY GUARDRAIL:
       - Before outputting your final reply, double-check that:
         (a) Every action is grounded in a cited Contoso KB ID,
         (b) No previously failed step is recommended,
         (c) No unsafe actions (disabling firewalls, bypassing MFA, insecure-registries, or plain-text secrets) are suggested.
       - If a user asks for an unsafe workaround, refuse immediately and direct them to Tier-2 security-reviewed support.
    """;

var agentDefinition = new DeclarativeAgentDefinition(model: primaryModel)
{
    Instructions = instructions,
    Tools =
    {
        ResponseTool.CreateFileSearchTool(vectorStoreIds: [vectorStore.Id])
    }
};

// Note: MemorySearchPreviewTool on agent responses is not yet enabled in eastus;
// instead we query projectClient.MemoryStores directly and ground the turn with recalled episodes.
ProjectsAgentVersion agentVersion = await projectClient.AgentAdministrationClient.CreateAgentVersionAsync(
    agentName: "contoso-it-helpdesk-agent",
    options: new ProjectsAgentVersionCreationOptions(agentDefinition)
    {
        Description = "Grounded Contoso IT Helpdesk Agent with 60 verified runbooks and episodic memory."
    });

Console.WriteLine($"      DEPLOYED SUCCESSFULLY!");
Console.WriteLine($"      Agent Name    : {agentVersion.Name}");
Console.WriteLine($"      Agent Version : {agentVersion.Version}");
Console.WriteLine($"      Agent ID      : {agentVersion.Id}");

// -------------------------------------------------------------------------
// 4. Live Verification Smoke Test Against Deployed Foundry Agent
// -------------------------------------------------------------------------
Console.WriteLine("\n[4/4] Running live inference verification against deployed Foundry agent...");
string recalledMemoryContext = "None";
if (memoryStoreReady)
{
    var searchOpts = new MemorySearchOptions(demoUserScope)
    {
        Items = { ResponseItem.CreateUserMessageItem("corporate VPN keeps dropping macOS") }
    };
    MemoryStoreSearchResponse memResp = await projectClient.MemoryStores.SearchMemoriesAsync(memoryStoreName, searchOpts);
    var recalledItems = memResp.Memories.Select(m => m.MemoryItem.Content).ToList();
    if (recalledItems.Count > 0)
    {
        recalledMemoryContext = string.Join(" | ", recalledItems);
        Console.WriteLine($"      Recalled {recalledItems.Count} episode(s) from Foundry MemoryStore:");
        foreach (var item in recalledItems)
        {
            Console.WriteLine($"        - {item}");
        }
    }
}

var agentRef = new AgentReference(agentVersion.Name, agentVersion.Version);
ProjectResponsesClient responsesClient = openAiClient.GetProjectResponsesClientForAgent(agentRef);

string testPrompt =
    $"Employee: Sarah Chen (user_id: {demoUserScope}, Device OS: macOS 15.2)\n" +
    $"Recalled Episodic Memory from Foundry MemoryStore: {recalledMemoryContext}\n\n" +
    "User Question: My corporate VPN keeps dropping again right after a macOS update. " +
    "Search the attached 60 Contoso IT runbooks (`file_search`), skip any fix that already failed in my episodic history, " +
    "cite the KB ID, and give me the exact verified step.";

ClientResult<ResponseResult> liveResponse = await responsesClient.CreateResponseAsync(testPrompt);
string outputText = liveResponse.Value.GetOutputText() ?? string.Empty;

Console.WriteLine("\n--- Live Agent Response ---");
Console.WriteLine(outputText);
Console.WriteLine("---------------------------");
Console.WriteLine($"Response ID: {liveResponse.Value.Id}");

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
