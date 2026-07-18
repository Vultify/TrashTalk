using BepInEx;
using BepInEx.Configuration;
using ChatShared;
using HarmonyLib;

namespace TrashTalk
{
    // unblocks the messenger typing input for PMC dialogs, replies come from TrashTalkServer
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

    // chat input needs CanSendMessage true, PMC bots only ever fail the friends-list check,
    // pass that one case but re-verify both ignore lists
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
