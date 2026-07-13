using System.Collections.Generic;
using System.Threading.Tasks;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services;

namespace TrashTalkServer
{
    public record TrashTalkMetadata : AbstractModMetadata
    {
        public override string ModGuid       { get; init; } = "com.vultify.trashtalk";
        public override string Name          { get; init; } = "TrashTalkServer";
        public override string Author        { get; init; } = "Vultify";
        public override string License       { get; init; } = "MIT";
        public override string Url           { get; init; } = "";
        public override bool?  IsBundleMod   { get; init; } = false;

        public override SemanticVersioning.Version Version { get; init; }
            = new SemanticVersioning.Version("1.0.0", false);

        public override SemanticVersioning.Range SptVersion { get; init; }
            = new SemanticVersioning.Range("~4.0.13", false);

        public override List<string>                                 Contributors      { get; init; } = new();
        public override List<string>                                 Incompatibilities { get; init; } = new();
        public override Dictionary<string, SemanticVersioning.Range> ModDependencies   { get; init; } = new();
    }

    // Server side of TrashTalk: intercepts the player's replies to PMC killer/victim
    // messages, calls the configured LLM backend (local Ollama by default, or any
    // OpenAI-compatible API), and inserts the bot's dynamic response back into the dialogue.
    [Injectable(TypePriority = OnLoadOrder.PostDBModLoader)]
    public class TrashTalkMod(
        ISptLogger<TrashTalkMod> logger,
        ISptLogger<LlmService> llmLogger,
        MailSendService mailSendService,
        DialogueHelper dialogueHelper,
        MatchBotDetailsCacheService botDetailsCache,
        LocaleService localeService) : IOnLoad
    {
        public Task OnLoad()
        {
            var config = TrashTalkConfig.Load();
            KillContextStore.LoadFromDisk();

            PatchState.Config = config;
            PatchState.BotDetailsCache = botDetailsCache;
            PatchState.LocaleService = localeService;
            PatchState.Llm = new LlmService(config, mailSendService, dialogueHelper, llmLogger);

            new VictimResponsePatch().Enable();
            new KillerResponsePatch().Enable();
            new SendMessagePatch().Enable();

            logger.Success("[TrashTalk] Server mod loaded — PMC dialog replies active " +
                           $"(backend: {config.Llm.Endpoint}, model: {config.Llm.Model}).");
            return Task.CompletedTask;
        }
    }
}
