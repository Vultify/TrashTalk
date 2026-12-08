# Changelog

All notable changes to TrashTalk are documented here. Format follows [Keep a Changelog](https://keepachangelog.com/); versions follow [SemVer](https://semver.org/).

## [Unreleased]
### Fixed
- OpenAI's own API: requests now send `max_completion_tokens` instead of `max_tokens` when the endpoint is api.openai.com (or Azure OpenAI). Its reasoning models (and newer chat models) answer `max_tokens` with HTTP 400, so every reply failed silently.
- When the backend rejects the token-limit field or `temperature` with a 400, the request is retried once without it (or with the other field name), and the backend's error message is now logged instead of only the status code.
### Added
- `llm.tokenLimitField` in `config.json`: `auto` (default), `max_tokens`, `max_completion_tokens` or `none`. `llm.temperature` can be set to `null` to leave it out of the request.

## [2.0.0] - 2026-08-01
### Added
- `victimResponseChancePercent` and `killerResponseChancePercent` in `config.json` — override how often PMCs message you. SPT's own rates are 7% (victim) and 16% (killer), which makes testing a mod like this slow; set either to 100 and every eligible raid produces a message. Leave them `null` to keep SPT's values.
### Changed
- Now targets SPT 4.1.0 — requires SPT 4.1.x and will not load on 4.0.x
- Server mod rebuilt for .NET 10 and the 4.1 mod API (interface-based metadata, async load, DI-managed patches)
- Server half now installs to `SPT_Runtime/user/mods/TrashTalk/` — the server path moved in 4.1
- Quieter startup: the console logs a single `Server mod loaded.` line instead of the backend URL, model name and patch count

## [1.0.0] - 2026-07-13
### Added
- Initial release — reply to PMC killer/victim messages and get real, AI-generated responses
- Unlocks the reply box on PMC messages; every bot gets a dynamic, in-character voice via any OpenAI-compatible LLM backend (local Ollama by default)
- Bots answer what you typed, remember the conversation, and know the kill details (weapon, distance, map)
- Randomly rolled per-PMC personality (cocky, bitter, respectful, unhinged, darkly funny, barely bothered), consistent for the whole conversation
- Works with fresh kill messages and pre-existing inbox messages
- Configurable 15–75 second "typing" delay; graceful no-op if the backend is unreachable
