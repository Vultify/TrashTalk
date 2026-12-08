using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrashTalkServer
{
    public class LlmConfig
    {
        [JsonPropertyName("endpoint")] public string Endpoint { get; set; } = "http://localhost:11434/v1/chat/completions";
        [JsonPropertyName("model")] public string Model { get; set; } = "llama3.2";
        [JsonPropertyName("apiKey")] public string ApiKey { get; set; } = "";
        [JsonPropertyName("maxTokens")] public int MaxTokens { get; set; } = 150;
        [JsonPropertyName("temperature")] public double? Temperature { get; set; } = 0.9;
        [JsonPropertyName("tokenLimitField")] public string TokenLimitField { get; set; } = "auto";
        [JsonPropertyName("requestTimeoutSeconds")] public int RequestTimeoutSeconds { get; set; } = 120;
    }

    public class TrashTalkConfig
    {
        [JsonPropertyName("llm")] public LlmConfig Llm { get; set; } = new();

        // random wait sells the typing illusion and hides LLM latency
        [JsonPropertyName("replyDelaySecondsMin")] public int ReplyDelaySecondsMin { get; set; } = 15;
        [JsonPropertyName("replyDelaySecondsMax")] public int ReplyDelaySecondsMax { get; set; } = 75;

        [JsonPropertyName("historyMessageLimit")] public int HistoryMessageLimit { get; set; } = 12;

        // SPT only messages you on a 7% victim / 16% killer roll. Null leaves those alone;
        // set a percentage to override. 100 makes every raid produce a message.
        [JsonPropertyName("victimResponseChancePercent")] public double? VictimResponseChancePercent { get; set; }
        [JsonPropertyName("killerResponseChancePercent")] public double? KillerResponseChancePercent { get; set; }

        [JsonPropertyName("personalities")] public List<string> Personalities { get; set; } = new()
        {
            "cocky and taunting — you think the fight proved you're better, and you enjoy rubbing it in",
            "bitter and resentful — you're angry about how the fight went down and looking to blame anyone but yourself",
            "grudgingly respectful — a professional who acknowledges a good play when they see one, but keeps it short",
            "unhinged and intense — you take this raid far too personally and it shows",
            "dry and darkly funny — everything is material for a joke, even dying",
            "barely bothered — you've done hundreds of raids, this was Tuesday for you, monosyllabic energy",
        };

        [JsonPropertyName("systemPromptTemplate")] public string SystemPromptTemplate { get; set; } =
            "You are \"{nickname}\", a level {level} {side} PMC mercenary in the world of Escape from Tarkov. " +
            "{killLine} " +
            "Your personality: {personality}. " +
            "You are texting with them through the game's messenger. Stay fully in character at all times. " +
            "Write like a real person texting: 1-2 short sentences, lowercase is fine, no emojis, profanity is fine. " +
            "Never mention being an AI, never break character, never discuss anything outside the world of Tarkov. " +
            "Never output long strings of random letters and numbers, database IDs, or codes — talk like a person, not a computer. " +
            "Do not use quotation marks around your reply. Respond only with the message text itself.";

        public static TrashTalkConfig Load()
        {
            try
            {
                var modDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
                var path = Path.Combine(modDir, "config.json");
                if (File.Exists(path))
                {
                    return JsonSerializer.Deserialize<TrashTalkConfig>(File.ReadAllText(path)) ?? new TrashTalkConfig();
                }
            }
            catch (Exception)
            {
                // broken config falls through to defaults, never kills the server
            }
            return new TrashTalkConfig();
        }
    }
}
