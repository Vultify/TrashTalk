# TrashTalk

The PMCs you kill (and the ones who kill you) can text you — and now you can text back. Every reply is generated live by an LLM, in character.

## Quick start

1. Extract the release zip into your SPT root folder (it contains `BepInEx` and `SPT` folders).
2. Point it at a brain: the default config expects local [Ollama](https://ollama.com) (`ollama pull llama3.2`), or edit `SPT/user/mods/TrashTalk/config.json` for any OpenAI-compatible API (Groq, OpenRouter, OpenAI, ...).
3. Kill a PMC or get killed, check your messages after the raid, talk back.

## What the bots know

- What you actually typed, plus the whole conversation so far
- How the kill went down — weapon, distance, map
- Their own personality, rolled once per PMC and kept for the whole thread: cocky, bitter, respectful, unhinged, darkly funny, or barely bothered

Old PMC messages already sitting in your inbox work too. Replies come in after a realistic typing delay (15–75s, configurable). If the backend is unreachable nothing breaks — the bot just leaves you on read.

## The fine print

Solo SPT 4.0.x only — not Fika compatible. Bugs: [issues](../../issues) or the mod page. History: [CHANGELOG.md](CHANGELOG.md).
