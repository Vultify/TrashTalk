# TrashTalk

The PMCs you kill (and the ones who kill you) can text you — and now you can text back. Every reply is generated live by an LLM, in character.

## Features

- Unlocks the reply box on PMC killer/victim messages
- Bots answer what you actually typed, remember the conversation, and know how the kill went down (weapon, distance, map)
- Every PMC rolls a personality — cocky, bitter, respectful, unhinged, darkly funny, or barely bothered — and keeps it for the whole conversation
- Works on fresh kill messages and PMC messages already sitting in your inbox
- Replies arrive after a configurable, realistic "typing" delay (15–75s default)
- Backend unreachable? Nothing breaks — the bot just doesn't text back

## Requirements

- A local LLM (free — [Ollama](https://ollama.com) recommended) **or** your own OpenAI-compatible API key (Groq, OpenRouter, OpenAI, ...)
- Solo SPT only — not Fika compatible

## Install

1. Extract the release zip into your SPT root folder (it contains `BepInEx` and `SPT` folders).
2. Set up an LLM backend — the default config points at local Ollama (`ollama pull llama3.2`); for a cloud API edit `SPT/user/mods/TrashTalk/config.json` (endpoint, model, apiKey).
3. Kill a PMC or get killed, check your messages after the raid, and talk back.

## Compatibility

- SPT 4.0.x

## Bugs & feedback

Open an [issue](../../issues) or leave a comment on the mod page. See [CHANGELOG.md](CHANGELOG.md) for version history.
