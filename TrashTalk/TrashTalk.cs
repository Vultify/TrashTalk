using BepInEx;
using BepInEx.Configuration;
using ChatShared;
using HarmonyLib;

namespace TrashTalk
{
    // Client side of TrashTalk: unblocks the messenger's typing input for regular user
    // dialogues (the PMC killer/victim messages) so the player can reply. The bot's
    // dynamic responses are generated server-side (see TrashTalkServer).
    [BepInPlugin("com.vultify.trashtalk", "TrashTalk", "1.0.0")]
    public class TrashTalkPlugin : BaseUnityPlugin
    {
        internal static ConfigEntry<bool> ModEnabled;

        private void Awake()
        {
            ModEnabled = Config.Bind(
                "1. General",
                "Enable Mod",
                true,
                "Master toggle — enables or disables replying to PMC messages");

            new Harmony("com.vultify.trashtalk").PatchAll(typeof(CanSendMessagePatch));

            Logger.LogInfo("[TrashTalk] Client plugin loaded.");
        }
    }

    // The client only shows the chat input when DialogueClass.CanSendMessage returns true,
    // and for a normal user dialogue that requires the sender to be in your friends list —
    // which PMC bots never are. This postfix unblocks exactly that one case: a plain
    // UserMessage dialogue that failed ONLY the friends-list check. The two ignore-list
    // checks are re-verified here so blocked/blocking users stay unmessageable.
    [HarmonyPatch(typeof(DialogueClass), nameof(DialogueClass.CanSendMessage))]
    internal static class CanSendMessagePatch
    {
        [HarmonyPostfix]
        private static void Postfix(DialogueClass __instance, ref bool __result, ref string error)
        {
            if (__result || TrashTalkPlugin.ModEnabled == null || !TrashTalkPlugin.ModEnabled.Value)
                return;

            if (__instance.Type != EMessageType.UserMessage)
                return;

            if (SocialNetworkClass.IgnoringYouList.Contains(__instance.Profile))
                return;

            if (__instance.Profile?.Info == null || __instance.Profile.Info.Ignored)
                return;

            __result = true;
            error = null;
        }
    }
}
