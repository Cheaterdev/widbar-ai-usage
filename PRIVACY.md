# Privacy policy

**AI Usage for WidBar**, formerly Claude Usage for WidBar (the "widget"), is an unofficial, independent project. It is not made, endorsed or supported by Anthropic or OpenAI. "Claude" and "Claude Code" are trademarks of Anthropic, PBC. "OpenAI" and "Codex" are trademarks of OpenAI. They are used here only to say what the widget works with.

Last updated: 29 December 2026

## Short version

The widget runs on your computer. Its author receives nothing: there is no server, no analytics and no telemetry. The only network requests go to Anthropic (the company behind Claude) and, when OpenAI is in use, to GitHub for a public price list and, through Codex, to OpenAI (the price list is also fetched when a shared folder is set and you use Codex), exactly as listed under "What the widget sends over the internet" below. No other third party is contacted, and no data is sold or shared with anyone.

"OpenAI is in use" below means that OpenAI is selected in Settings or for a tile, or that a **Claude and Codex** tile is on your desktop or widget board (or previewed in WidBar's list). That tile shows both services, so it uses both, whichever one is selected.

## What the widget reads on your computer

- **Claude Code's usage records** (`.claude\projects`, session log files). They are used to count tokens and estimate cost. They are read locally and never uploaded.
- **Your Claude Code sign-in** (`.claude\.credentials.json`). Only the short-lived access token is used, to ask Claude for your plan limits (see below). It is never written to a file, logged or shown.
- **Your account name, email and plan** from Claude Code's local files, to show which account is signed in in Settings. They stay on your computer.
- **When OpenAI is in use: Codex's usage records** (`.codex\sessions` and `.codex\archived_sessions`, session log files). They are used to count tokens and estimate cost. They are read locally and never uploaded. The widget never reads Codex's sign-in (`auth.json`).

## What the widget sends over the internet

1. **To Anthropic (`api.anthropic.com`)**: your sign-in token, to get your real 5-hour and weekly limits (and any per-model limits and extra usage credits). This is the service that issued the token. Nothing else about you is sent.
2. **To Anthropic, only when your sign-in token has expired**: the widget asks Claude Code to send one tiny message ("Reply with one word: ok") so that Claude Code can renew your sign-in. The reply is discarded. This counts as a very small amount of normal Claude usage and may appear in your Claude Code history.
3. **To Anthropic's public pricing page (`platform.claude.com`)**: a plain download of the public prices, about once a day, to keep cost estimates accurate. It sends nothing about you.
4. **Only when OpenAI is in use, or a shared folder is set and the computer has Codex records, to GitHub (`raw.githubusercontent.com`)**: a plain download of LiteLLM's public price list, about once a day, for OpenAI cost estimates. It sends nothing about you.
5. **Only when OpenAI is in use, through Codex**: the widget starts the Codex program on your computer (`codex app-server`) and asks it for your plan limits, account email and plan. Codex gets them from OpenAI using its own sign-in; the widget handles no token. **Sign in** opens Codex's own sign-in page in your browser.

The widget does not contact any server run by its author.

## Optional shared folder

If you set a **Shared folder** in Settings, the widget writes one small file there for each service that has usage records on the computer, whichever one is on screen (`usage-<computer>.json` for Claude, `openai-usage-<computer>.json` for OpenAI), with token counts per model per 15 minutes, and the computer's name. It contains no prompts, no code, no file names and no account details. Where that folder goes (OneDrive, a network share, Syncthing, ...) and who can read it is up to you.

## What is stored on your computer

- The widget's settings.
- A cache of the public prices (Anthropic's, and OpenAI's from LiteLLM) and the last plan-limits answer (percentages and limits only, no token), in `%LOCALAPPDATA%\ClaudeUsageWidget`.

Uninstalling the widget removes its settings. You can delete the folder above at any time.

## Children

The widget is not directed at children and collects no personal information from anyone.

## Changes

If this policy changes, the new version will be published at this address with a new date.

## Contact

Questions or concerns: open an issue at <https://github.com/Cheaterdev/widbar-claude-usage/issues>.
