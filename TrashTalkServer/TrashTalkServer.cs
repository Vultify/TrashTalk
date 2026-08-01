using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Services.Bot;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Locales;

namespace TrashTalkServer
{
    public record TrashTalkMetadata : IModMetadata
    {
        public string ModGuid { get; init; } = "com.vultify.trashtalk";
        public string Name    { get; init; } = "TrashTalkServer";
        public string Author  { get; init; } = "Vultify";
        public string License { get; init; } = "MIT";
        public string? Url    { get; init; } = "";

        public bool HasPrepatcher { get; init; } = false;

        public SemanticVersioning.Version Version { get; init; }
            = new SemanticVersioning.Version("2.0.0", false);

        public SemanticVersioning.Range SptVersion { get; init; }
            = new SemanticVersioning.Range("~4.1.0", false);

        public List<string>?                                 Contributors      { get; init; } = new();
        public List<string>?                                 Incompatibilities { get; init; } = new();
        public Dictionary<string, SemanticVersioning.Range>? ModDependencies   { get; init; } = new();
    }

    // intercepts player replies to PMC messages and mails back an LLM response
    [Injectable(TypePriority = OnLoadOrder.PostLoad)]
    public class TrashTalkMod(
        ISptLogger<TrashTalkMod> logger,
        ISptLogger<LlmService> llmLogger,
        MailSendService mailSendService,
        DialogueHelper dialogueHelper,
        MatchBotDetailsCacheService botDetailsCache,
        LocaleService localeService,
        PmcChatResponseConfig pmcChatResponseConfig,
        IEnumerable<IRuntimePatch> patches) : IOnLoad
    {
        public Task OnLoadAsync(CancellationToken cancellationToken)
        {
            var config = TrashTalkConfig.Load();
            KillContextStore.LoadFromDisk();

            PatchState.Config = config;
            PatchState.BotDetailsCache = botDetailsCache;
            PatchState.LocaleService = localeService;
            PatchState.Llm = new LlmService(config, mailSendService, dialogueHelper, llmLogger);

            ApplyResponseChanceOverrides(config, pmcChatResponseConfig);

            // enabled here rather than at Preload so PatchState is populated first
            var enabled = 0;
            foreach (var patch in patches)
            {
                patch.Enable();
                enabled++;
            }

            // an empty injection would otherwise no-op in silence
            if (enabled == 0)
            {
                logger.Error("[TrashTalk] No runtime patches were resolved — PMC replies will not work.");
            }
            else
            {
                logger.Debug($"[TrashTalk] {enabled} patches active, backend {config.Llm.Endpoint} ({config.Llm.Model}).");
            }

            logger.Success("[TrashTalk] Server mod loaded.");
            return Task.CompletedTask;
        }

        // SPT only messages you on a 7% victim / 16% killer roll, which makes testing a slog.
        // Null leaves SPT's own value alone, so this is opt-in.
        private void ApplyResponseChanceOverrides(TrashTalkConfig config, PmcChatResponseConfig spt)
        {
            if (config.VictimResponseChancePercent is double victim)
            {
                spt.Victim.ResponseChancePercent = victim;
                logger.Debug($"[TrashTalk] Victim message chance overridden to {victim}%.");
            }

            if (config.KillerResponseChancePercent is double killer)
            {
                spt.Killer.ResponseChancePercent = killer;
                logger.Debug($"[TrashTalk] Killer message chance overridden to {killer}%.");
            }
        }
    }
}
