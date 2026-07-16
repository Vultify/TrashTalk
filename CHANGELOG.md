# Changelog

All notable changes to TrashTalk are documented here. Format follows [Keep a Changelog](https://keepachangelog.com/); versions follow [SemVer](https://semver.org/).

## [Unreleased]

## [1.0.0] - 2026-07-13
### Added
- Initial release — reply to PMC killer/victim messages and get real, AI-generated responses
- Unlocks the reply box on PMC messages; every bot gets a dynamic, in-character voice via any OpenAI-compatible LLM backend (local Ollama by default)
- Bots answer what you typed, remember the conversation, and know the kill details (weapon, distance, map)
- Randomly rolled per-PMC personality (cocky, bitter, respectful, unhinged, darkly funny, barely bothered), consistent for the whole conversation
- Works with fresh kill messages and pre-existing inbox messages
- Configurable 15–75 second "typing" delay; graceful no-op if the backend is unreachable
