using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Dialog;
using SPTarkov.Server.Core.Services;

namespace TrashTalkServer
{
    // Shared state for the static patch bodies — populated once by TrashTalkMod.OnLoad.
    internal static class PatchState
    {
        public static LlmService? Llm;
        public static TrashTalkConfig? Config;
        public static MatchBotDetailsCacheService? BotDetailsCache;
        public static LocaleService? LocaleService;
        public static readonly Random Rng = new();

        public static string RollPersonality()
        {
            var list = Config?.Personalities;
            if (list == null || list.Count == 0)
            {
                return "neutral";
            }
            return list[Rng.Next(list.Count)];
        }

        // Aggressor.WeaponName / similar fields aren't display names — they're locale keys
        // of the form "<templateId> Name" or "<templateId> ShortName". Resolve to the real
        // localized weapon name; if that fails (unknown/custom item) return empty so a raw
        // id never gets fed to the model as if it were a weapon.
        public static string ResolveWeaponName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "";
            }

            // Already a plain readable name? (no long hex run) — keep it.
            if (!System.Text.RegularExpressions.Regex.IsMatch(raw, @"[a-fA-F0-9]{12,}"))
            {
                return raw.Trim();
            }

            var locale = LocaleService?.GetLocaleDb("en");
            if (locale != null)
            {
                if (locale.TryGetValue(raw, out var direct) && IsClean(direct))
                {
                    return direct.Trim();
                }
                // Extract the id and try both key suffixes.
                var m = System.Text.RegularExpressions.Regex.Match(raw, @"([a-fA-F0-9]{12,})");
                if (m.Success)
                {
                    var id = m.Groups[1].Value;
                    if (locale.TryGetValue($"{id} ShortName", out var s) && IsClean(s)) return s.Trim();
                    if (locale.TryGetValue($"{id} Name", out var n) && IsClean(n)) return n.Trim();
                }
            }

            // Couldn't resolve — better to say nothing about the weapon than emit an id.
            return "";
        }

        private static bool IsClean(string? value)
        {
            return !string.IsNullOrWhiteSpace(value)
                && !System.Text.RegularExpressions.Regex.IsMatch(value, @"[a-fA-F0-9]{12,}");
        }
    }

    // Captures kill context the moment vanilla decides a PMC the player killed might
    // message them. We capture every victim regardless of vanilla's response-chance roll —
    // contexts for dialogs that never get created are harmless and it keeps this simple.
    public class VictimResponsePatch : AbstractPatch
    {
        protected override MethodBase? GetTargetMethod()
        {
            return typeof(PmcChatResponseService).GetMethod(
                nameof(PmcChatResponseService.SendVictimResponse),
                BindingFlags.Instance | BindingFlags.Public);
        }

        [PatchPostfix]
        public static void Postfix(MongoId sessionId, IEnumerable<Victim> pmcVictims, PmcData pmcData)
        {
            foreach (var victim in pmcVictims)
            {
                try
                {
                    if (victim.ProfileId == null || string.IsNullOrEmpty(victim.Name))
                    {
                        continue;
                    }

                    int.TryParse(victim.AccountId, out int aid);
                    KillContextStore.Add(new KillContext
                    {
                        DialogId = victim.ProfileId.Value.ToString(),
                        Aid = aid,
                        Nickname = victim.Name!,
                        Side = victim.Side ?? "Usec",
                        Level = (int)(victim.Level ?? 1),
                        MemberCategory = 0,
                        Direction = "victim",
                        Weapon = PatchState.ResolveWeaponName(victim.Weapon),
                        BodyPart = victim.BodyPart ?? "",
                        Distance = victim.Distance ?? 0,
                        Location = victim.Location ?? "",
                        Personality = PatchState.RollPersonality(),
                        PlayerName = pmcData.Info?.Nickname ?? "the player",
                    });
                }
                catch (Exception)
                {
                    // one bad victim record shouldn't stop the rest
                }
            }
        }
    }

    // Same capture for the opposite direction: the PMC that killed the player.
    public class KillerResponsePatch : AbstractPatch
    {
        protected override MethodBase? GetTargetMethod()
        {
            return typeof(PmcChatResponseService).GetMethod(
                nameof(PmcChatResponseService.SendKillerResponse),
                BindingFlags.Instance | BindingFlags.Public);
        }

        [PatchPostfix]
        public static void Postfix(MongoId sessionId, PmcData pmcData, Aggressor killer)
        {
            try
            {
                if (killer?.ProfileId == null)
                {
                    return;
                }

                var botDetails = PatchState.BotDetailsCache?.GetBotById(killer.ProfileId.Value);
                if (botDetails == null)
                {
                    return;
                }

                KillContextStore.Add(new KillContext
                {
                    DialogId = killer.ProfileId.Value.ToString(),
                    Aid = (int)(botDetails.Aid ?? 0),
                    Nickname = botDetails.Nickname ?? killer.Name ?? "PMC",
                    Side = killer.Side ?? "Usec",
                    Level = (int)(botDetails.Level ?? 1),
                    MemberCategory = 0,
                    Direction = "killer",
                    Weapon = PatchState.ResolveWeaponName(killer.WeaponName),
                    BodyPart = killer.BodyPart ?? "",
                    Distance = 0,
                    Location = "",
                    Personality = PatchState.RollPersonality(),
                    PlayerName = pmcData.Info?.Nickname ?? "the player",
                });
            }
            catch (Exception)
            {
                // capture is best-effort
            }
        }
    }

    // The single choke point every typed player reply flows through. Vanilla has already
    // stored the player's message in the dialog by the time this postfix runs; if the
    // dialog is a tracked PMC, fire the LLM reply pipeline in the background.
    public class SendMessagePatch : AbstractPatch
    {
        protected override MethodBase? GetTargetMethod()
        {
            return typeof(DialogueController).GetMethod(
                nameof(DialogueController.SendMessage),
                BindingFlags.Instance | BindingFlags.Public);
        }

        private static HashSet<string>? _chatBotIds;

        [PatchPostfix]
        public static void Postfix(DialogueController __instance, MongoId sessionId, SendMessageRequest request)
        {
            var llm = PatchState.Llm;
            if (llm == null || string.IsNullOrEmpty(request?.DialogId) || string.IsNullOrEmpty(request?.Text))
            {
                return;
            }

            // SPT's built-in chatbots (SPT Friend, Commando) handle their own replies —
            // never answer on their behalf. No stored-context gate here: dialogs from
            // before the mod was installed get their context synthesized downstream.
            if (IsChatBot(__instance, request!.DialogId!))
            {
                return;
            }

            _ = Task.Run(() => llm.HandlePlayerMessage(sessionId, request.DialogId!, request.Text!));
        }

        private static bool IsChatBot(DialogueController controller, string dialogId)
        {
            if (_chatBotIds == null)
            {
                try
                {
                    var field = typeof(DialogueController).GetField(
                        "DialogueChatBots", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var bots = field?.GetValue(controller) as System.Collections.IEnumerable;
                    var ids = new HashSet<string>();
                    if (bots != null)
                    {
                        foreach (var bot in bots)
                        {
                            var info = bot?.GetType().GetMethod("GetChatBot")?.Invoke(bot, null);
                            var id = info?.GetType().GetProperty("Id")?.GetValue(info)?.ToString();
                            if (id != null)
                            {
                                ids.Add(id);
                            }
                        }
                    }
                    _chatBotIds = ids;
                }
                catch (Exception)
                {
                    _chatBotIds = new HashSet<string>();
                }
            }
            return _chatBotIds.Contains(dialogId);
        }
    }
}
