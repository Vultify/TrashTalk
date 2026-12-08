using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Commerce;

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

        // fire-and-forget per player message, random typing delay then reply, failures stay silent
        public async Task HandlePlayerMessage(MongoId sessionId, string dialogId, string playerText)
        {
            try
            {
                // pre-mod dialogs have no captured context, synthesize from the dialog's own sender info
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

        // kill details stay unknown here, persisted so the rolled personality stays stable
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

        // small models leak id-shaped tokens even with prompt guardrails, strip them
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
                // details unknown, forbid inventing them or small models make stuff up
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

            // replay the real thread so the bot keeps a coherent conversation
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

            // vanilla usually stored the player message before our patch ran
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
            var tokenField = TokenField(config.Llm);
            var sendTemperature = config.Llm.Temperature.HasValue;

            for (var attempt = 0; attempt < 2; attempt++)
            {
                var payload = BuildPayload(config.Llm, messages, tokenField, sendTemperature);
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
                var body = await response.Content.ReadAsStringAsync(cts.Token);
                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    return doc.RootElement
                        .GetProperty("choices")[0]
                        .GetProperty("message")
                        .GetProperty("content")
                        .GetString();
                }

                var error = ErrorMessage(body);
                if (attempt == 0 && (int)response.StatusCode == 400)
                {
                    if (tokenField.Length > 0 && Mentions(error, tokenField))
                    {
                        tokenField = tokenField == "max_tokens" ? "max_completion_tokens" : "max_tokens";
                        logger.Warning($"[TrashTalk] LLM backend rejected the token limit field, retrying with '{tokenField}': {error}");
                        continue;
                    }
                    if (sendTemperature && Mentions(error, "temperature"))
                    {
                        sendTemperature = false;
                        logger.Warning($"[TrashTalk] LLM backend rejected 'temperature', retrying without it: {error}");
                        continue;
                    }
                }
                logger.Warning($"[TrashTalk] LLM backend returned {(int)response.StatusCode} — bot stays silent. {error}");
                return null;
            }
            return null;
        }

        internal static string TokenField(LlmConfig llm)
        {
            var field = (llm.TokenLimitField ?? "auto").Trim().ToLowerInvariant();
            if (field is "max_tokens" or "max_completion_tokens") return field;
            if (field == "none") return "";
            return Uri.TryCreate(llm.Endpoint, UriKind.Absolute, out var uri)
                   && (uri.Host.Equals("api.openai.com", StringComparison.OrdinalIgnoreCase)
                       || uri.Host.EndsWith(".openai.azure.com", StringComparison.OrdinalIgnoreCase))
                ? "max_completion_tokens"
                : "max_tokens";
        }

        internal static Dictionary<string, object> BuildPayload(
            LlmConfig llm, List<Dictionary<string, string>> messages, string tokenField, bool sendTemperature)
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = llm.Model,
                ["messages"] = messages,
                ["stream"] = false,
            };
            if (tokenField.Length > 0 && llm.MaxTokens > 0) payload[tokenField] = llm.MaxTokens;
            if (sendTemperature && llm.Temperature.HasValue) payload["temperature"] = llm.Temperature.Value;
            return payload;
        }

        internal static string ErrorMessage(string body)
        {
            var text = body;
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("error", out var err))
                {
                    text = err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var m)
                        ? $"{m.GetString()}{(err.TryGetProperty("param", out var p) && p.ValueKind == JsonValueKind.String ? $" (param: {p.GetString()})" : "")}"
                        : err.ToString();
                }
            }
            catch (JsonException) { }
            text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return text.Length > 300 ? text[..300] + "…" : text;
        }

        private static bool Mentions(string error, string field) =>
            error.Contains(field, StringComparison.OrdinalIgnoreCase);
    }
}
