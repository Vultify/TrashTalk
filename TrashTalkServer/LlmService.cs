using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services;

namespace TrashTalkServer
{
    public class LlmService(
        TrashTalkConfig config,
        MailSendService mailSendService,
        DialogueHelper dialogueHelper,
        ISptLogger<LlmService> logger)
    {
        private static readonly HttpClient Http = new();
        private static readonly Random Rng = new();

        // Fired (fire-and-forget) whenever the player sends a message into a tracked PMC
        // dialog. Waits a random "typing" delay, builds the prompt from the kill context +
        // thread history, calls the configured backend, and mails the reply back into the
        // same dialog. Every failure path ends in silence, never an error to the player.
        public async Task HandlePlayerMessage(MongoId sessionId, string dialogId, string playerText)
        {
            try
            {
                // Dialogs created before the mod was installed have no captured kill
                // context — synthesize one from the identity the dialog itself stores,
                // so pre-existing PMC messages are fully usable too.
                if (!KillContextStore.TryGet(dialogId, out var ctx))
                {
                    ctx = SynthesizeContext(sessionId, dialogId);
                    if (ctx == null)
                    {
                        logger.Info($"[TrashTalk] Dialog {dialogId} has no kill context and no usable sender info — not replying.");
                        return;
                    }
                }

                int delay = Rng.Next(config.ReplyDelaySecondsMin, config.ReplyDelaySecondsMax + 1);
                logger.Info($"[TrashTalk] {ctx.Nickname} will reply in ~{delay}s...");
                await Task.Delay(TimeSpan.FromSeconds(delay));

                var messages = BuildChatMessages(sessionId, dialogId, ctx, playerText);
                string? reply = await CallLlm(messages);
                if (string.IsNullOrWhiteSpace(reply))
                {
                    return;
                }

                mailSendService.SendUserMessageToPlayer(
                    sessionId,
                    BuildSender(ctx),
                    SanitizeReply(reply),
                    new List<Item>(),
                    null);
            }
            catch (Exception ex)
            {
                logger.Warning($"[TrashTalk] Reply generation failed (bot stays silent): {ex.Message}");
            }
        }

        // Builds a KillContext for a dialog that predates the mod, using the PMC's
        // UserDialogInfo stored on the dialog itself. Kill details stay unknown, but the
        // vanilla opener in the thread history gives the LLM the gist of what happened.
        // Persisted so the rolled personality stays stable across the whole conversation.
        private KillContext? SynthesizeContext(MongoId sessionId, string dialogId)
        {
            var dialogue = dialogueHelper.GetDialogueFromProfile(sessionId, new MongoId(dialogId));
            var pmc = dialogue?.Users?.FirstOrDefault(u => u.Id.ToString() == dialogId);
            if (pmc?.Info == null || string.IsNullOrEmpty(pmc.Info.Nickname))
            {
                return null;
            }

            var personalities = config.Personalities;
            var ctx = new KillContext
            {
                DialogId = dialogId,
                Aid = (int)(pmc.Aid ?? 0),
                Nickname = pmc.Info.Nickname!,
                Side = pmc.Info.Side ?? "Usec",
                Level = (int)(pmc.Info.Level ?? 1),
                MemberCategory = 0,
                Direction = "unknown",
                Personality = personalities.Count > 0
                    ? personalities[Rng.Next(personalities.Count)]
                    : "neutral",
                PlayerName = "the player",
            };
            KillContextStore.Add(ctx);
            return ctx;
        }

        // Belt-and-suspenders: even with prompt guardrails, small models occasionally emit a
        // stray database-ID-shaped token. Strip any long run of hex/alnum gibberish (12+ chars)
        // so an obvious artifact never reaches the player as if it were dialogue.
        private static string SanitizeReply(string reply)
        {
            var cleaned = System.Text.RegularExpressions.Regex.Replace(
                reply, @"\b[a-fA-F0-9]{12,}\b", "").Trim();
            cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s{2,}", " ");
            return cleaned.Trim().Trim('"');
        }

        private UserDialogInfo BuildSender(KillContext ctx)
        {
            var category = (MemberCategory)ctx.MemberCategory;
            return new UserDialogInfo
            {
                Id = new MongoId(ctx.DialogId),
                Aid = ctx.Aid,
                Info = new UserDialogDetails
                {
                    Nickname = ctx.Nickname,
                    Side = ctx.Side,
                    Level = ctx.Level,
                    MemberCategory = category,
                    SelectedMemberCategory = category,
                }
            };
        }

        private List<Dictionary<string, string>> BuildChatMessages(
            MongoId sessionId, string dialogId, KillContext ctx, string latestPlayerText)
        {
            string killLine = ctx.Direction switch
            {
                "victim" => $"The player ({ctx.PlayerName}) killed you {DescribeKill(ctx)}. You messaged them after the raid, and now they are texting with you.",
                "killer" => $"You killed the player ({ctx.PlayerName}) {DescribeKill(ctx)}. You messaged them after the raid, and now they are texting with you.",
                // Pre-mod dialog: exact kill details unknown. Explicitly forbid fabricating
                // specifics — a small model asked "how'd you kill me" here will otherwise
                // invent nonsense (weapons, IDs). Tell it to stay vague/dismissive instead.
                _ => "You and the player crossed paths in a recent raid — one of you killed the other. " +
                     "You do NOT remember the exact details of the fight (the weapon, the distance, where you hit them). " +
                     "If they ask for specifics you don't know, stay vague, brush it off, or change the subject — " +
                     "never invent fake details, weapons, numbers, codes, or IDs. Now they are texting with you.",
            };

            string system = config.SystemPromptTemplate
                .Replace("{nickname}", ctx.Nickname)
                .Replace("{level}", ctx.Level.ToString())
                .Replace("{side}", ctx.Side)
                .Replace("{killLine}", killLine)
                .Replace("{personality}", ctx.Personality);

            var messages = new List<Dictionary<string, string>>
            {
                new() { ["role"] = "system", ["content"] = system }
            };

            // Replay the actual dialog thread (includes the vanilla canned opener and all
            // prior exchanges) so the bot holds a coherent conversation.
            var dialogue = dialogueHelper.GetDialogueFromProfile(sessionId, new MongoId(dialogId));
            var history = dialogue?.Messages?
                .Where(m => !string.IsNullOrWhiteSpace(m.Text))
                .OrderBy(m => m.DateTime ?? 0)
                .TakeLast(config.HistoryMessageLimit)
                .ToList();

            bool latestAlreadyInHistory = false;
            if (history != null)
            {
                foreach (var msg in history)
                {
                    bool fromBot = msg.UserId.ToString() == dialogId;
                    messages.Add(new Dictionary<string, string>
                    {
                        ["role"] = fromBot ? "assistant" : "user",
                        ["content"] = msg.Text!
                    });
                    if (!fromBot && msg.Text == latestPlayerText)
                    {
                        latestAlreadyInHistory = true;
                    }
                }
            }

            // Vanilla stores the player's message before our patch runs, so it's usually
            // already in the history — only append it if it somehow wasn't.
            if (!latestAlreadyInHistory)
            {
                messages.Add(new Dictionary<string, string> { ["role"] = "user", ["content"] = latestPlayerText });
            }

            return messages;
        }

        private static string DescribeKill(KillContext ctx)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(ctx.Weapon)) sb.Append($"with a {ctx.Weapon} ");
            if (!string.IsNullOrEmpty(ctx.BodyPart)) sb.Append($"(hit to the {ctx.BodyPart}) ");
            if (ctx.Distance > 0) sb.Append($"from about {(int)ctx.Distance} meters ");
            if (!string.IsNullOrEmpty(ctx.Location)) sb.Append($"on the map \"{ctx.Location}\" ");
            var result = sb.ToString().Trim();
            return result.Length > 0 ? result : "during the raid";
        }

        private async Task<string?> CallLlm(List<Dictionary<string, string>> messages)
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = config.Llm.Model,
                ["messages"] = messages,
                ["max_tokens"] = config.Llm.MaxTokens,
                ["temperature"] = config.Llm.Temperature,
                ["stream"] = false,
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, config.Llm.Endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrEmpty(config.Llm.ApiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.Llm.ApiKey);
            }

            using var cts = new System.Threading.CancellationTokenSource(
                TimeSpan.FromSeconds(config.Llm.RequestTimeoutSeconds));
            using var response = await Http.SendAsync(request, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.Warning($"[TrashTalk] LLM backend returned {(int)response.StatusCode} — bot stays silent.");
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
            return doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();
        }
    }
}
