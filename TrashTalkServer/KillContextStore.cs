using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrashTalkServer
{
    // one PMC dialog's context, captured when the vanilla message fires, dialog id = bot profile id
    public class KillContext
    {
        [JsonPropertyName("dialogId")] public string DialogId { get; set; } = "";
        [JsonPropertyName("aid")] public int Aid { get; set; }
        [JsonPropertyName("nickname")] public string Nickname { get; set; } = "";
        [JsonPropertyName("side")] public string Side { get; set; } = "";
        [JsonPropertyName("level")] public int Level { get; set; } = 1;
        [JsonPropertyName("memberCategory")] public int MemberCategory { get; set; }

        // "victim" = the player killed this bot; "killer" = this bot killed the player.
        [JsonPropertyName("direction")] public string Direction { get; set; } = "victim";

        [JsonPropertyName("weapon")] public string Weapon { get; set; } = "";
        [JsonPropertyName("bodyPart")] public string BodyPart { get; set; } = "";
        [JsonPropertyName("distance")] public double Distance { get; set; }
        [JsonPropertyName("location")] public string Location { get; set; } = "";
        [JsonPropertyName("personality")] public string Personality { get; set; } = "";
        [JsonPropertyName("playerName")] public string PlayerName { get; set; } = "";
    }

    // file-backed, the dialogs persist in the profile so context has to persist too
    public static class KillContextStore
    {
        private static readonly ConcurrentDictionary<string, KillContext> Contexts = new();
        private static string StorePath =>
            Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "trashtalk_dialogs.json");

        public static void LoadFromDisk()
        {
            try
            {
                if (!File.Exists(StorePath)) return;
                var loaded = JsonSerializer.Deserialize<KillContext[]>(File.ReadAllText(StorePath));
                if (loaded == null) return;
                foreach (var ctx in loaded)
                {
                    Contexts[ctx.DialogId] = ctx;
                }
            }
            catch (Exception)
            {
                // corrupt store file, start fresh
            }
        }

        public static void Add(KillContext ctx)
        {
            Contexts[ctx.DialogId] = ctx;
            Persist();
        }

        public static bool TryGet(string dialogId, out KillContext ctx)
        {
            return Contexts.TryGetValue(dialogId, out ctx!);
        }

        private static void Persist()
        {
            try
            {
                File.WriteAllText(StorePath, JsonSerializer.Serialize(Contexts.Values,
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception)
            {
                // best-effort, in-memory store keeps working
            }
        }
    }
}
