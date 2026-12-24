# Hearth — a private, local-LLM chat assistant

A Grok-style assistant (witty personas, Think mode, DeepSearch, **teams of bots that talk to each other**,
tools, MCP, memory, documents, image generation, voice) that runs on **your own models** via Ollama,
LM Studio, llama.cpp, vLLM, Jan, LocalAI — or on **Claude** (through Claude Code or the Anthropic API) and any
OpenAI-compatible endpoint (OpenAI, OpenRouter, Groq…). Written in C# / Blazor with one shared UI across every platform.

📖 **[Read the docs](https://finepointcgi.github.io/hearth/)** ([also in this repo](docs/wiki/Home.md)): a full user guide and admin guide with screenshots, from first install to
permissions, hosting, backups and troubleshooting.

![A chat in Hearth with a finished reply](docs/wiki/images/chat-solo.png)

| Platform | Project | Tech |
|---|---|---|
| Windows, macOS, iOS, Android | `src/Hearth.App` | .NET MAUI Blazor Hybrid |
| Linux (also Win/Mac) | `src/Hearth.Desktop` | Photino.Blazor native window |
| Any browser / home server | `src/Hearth.Web` | Blazor Server (self-hosted) |

```
src/Hearth.Core     LLM clients (Ollama, OpenAI-compatible, Claude API, Claude Code), agent/tool loop, tools, MCP, RAG, storage
src/Hearth.UI       Shared Razor components, CSS, JS — every host renders this
src/Hearth.Computer The bots' browser (Playwright) — desktop and web hosts only
tests/             Unit tests
```

## Quick start
One command sets everything up: it installs .NET 10 if needed, finds a model server or installs Ollama and picks a
model that fits your computer's memory, asks whether Hearth should run always on, just now, or in Docker, sets a
password if your phone should reach it, installs the bots' browser, then opens the Welcome page.
```bash
./setup.sh                 # macOS / Linux   (--yes: recommended answers, --dry-run: show only, --uninstall)
```
```powershell
powershell -ExecutionPolicy Bypass -File setup.ps1    # Windows   (-Yes, -DryRun, -Uninstall)
```
Run it again any time to update after pulling new code or to change how Hearth runs. The manual steps are under
[Run a model server](#1-run-a-model-server) and [Run the app](#2-run-the-app).

**Just want the desktop app?** Download it for Windows, macOS or Linux from
[Releases](https://github.com/finepointcgi/hearth/releases/latest). It needs no .NET install.

Maintainers: to publish a release, set `<VersionPrefix>` in `Directory.Build.props` to `X.Y.Z`, add
`docs/release-notes/vX.Y.Z.md`, then push the tag `vX.Y.Z` (`.github/workflows/release.yml` checks they match, then
builds and publishes it).

## Features
- **One top bar on every page**: the page's title and buttons, **Search** (Ctrl+K: pages, settings, chats and what
  was said in them, bots, workflows, documents, files and actions), and what's **running now** with Stop buttons
- **Quiet hours** and a **daily summary** for phone and desktop alerts (Settings → Notifications)
- **A dock at the top of the screen** (Windows, optional): bot status, quick chats, approvals, usage and notifications without
  opening Hearth (Settings → Desktop app)
- Settings, bots and workflows **save themselves**; the top bar says Saving…, Saved or Couldn't save
- Optional **marking banner** such as CUI across every page and on chats copied as Markdown (Settings → Appearance,
  or `HEARTH_MARKING` set by IT)
- Streaming replies with tokens/sec stats, stop (Esc), regenerate, edit-and-resend; earlier answers and edits are
  kept as versions (‹ 1 / 2 ›)
- Type while it answers: the next message waits and sends itself when the reply finishes
- **Compare** two models side by side and keep the better answer
- **Temporary chats**: not saved, not searchable, nothing learned
- **Branch from here**: continue any reply in a new chat without changing the original
- **Suggested next message**: the model guesses your next question; Tab takes it
- **Ask about your screen** (Windows desktop app): press Alt+Shift+H in any app, drag over part of the screen and ask.
  These chats use only local models by default ([guide](docs/wiki/Chatting.md#ask-about-your-screen))
- **Hide parts of a picture** before sending: drag over anything private and it's covered in black, in the picture and
  in the text read from it
- **Allow for this request** on approvals: a tool runs without asking again until the reply is finished
- **Diagnostics for IT support**: a report without chats, files or keys, with email addresses and paths in problem
  messages hidden, shown in full before you save it
- **Saved prompts** on `/` with `{{blanks}}` (Tab to the next) and `{{date}}`-style fill-ins; keyboard shortcuts
  (Ctrl+/ lists them)
- **Think** toggle: native Ollama `think` + `<think>` tag / `reasoning_content` parsing, collapsible thought process
- **DeepSearch**: optional, via your own SearXNG instance, with cited source chips
- **Personas**: Regular, Fun (sarcastic/irreverent), Concise, Coder, Tutor + custom instructions
- Image attachments for vision models (llava, gemma3, qwen2.5vl, llama3.2-vision…), downscaled on device
- Chat history saved as JSON on the device, search, pin, rename, folders (drag and drop), auto-titles, copy chat as
  Markdown
- **Program workspaces**: a chat folder can have its own instructions, default bot, files folder, document templates and
  document marking, used by every chat in it
- Document search by meaning and by keyword together; each bot can be limited to the documents you pick
- Download Ollama models from inside Hearth (Settings, or the start page when there are none)
- Multiple server profiles (switch between your PC's Ollama, a GPU box's vLLM, etc.)
- Markdown with tables, math (KaTeX) and Mermaid diagrams, and code blocks with copy buttons; model HTML and
  non-http links are blocked
- Dark/light themes (default: the flame icon's orange on warm charcoal), built-in color themes, your own theme
  (Settings → Appearance, with copy and paste to share it); text size, line spacing, a legible font and underlined
  links for easier reading; mobile drawer layout, safe-area aware

## Bots (AI teammates)
Inspired by xAI's Grok Bot, rebuilt for local models. Open **Bots** in the left rail (or **Add starter team** there).

The starter team: **Mai** (chief of staff and coordinator), **Rhea** (researcher), **Theo** (software engineer),
**Mika** (writer), **Vera** (reviewer), **Nora** (meeting note-taker) and **Iris** (email assistant for Outlook on this
PC). **Paige** (planner) and **Jules** (comedian) are templates. A team set up before the bots had people's names keeps its bots and isn't given duplicates.

- **A bot** has a name, emoji avatar and color, a role, its own instructions, an optional model override,
  which tools it may use, its own memory, and routines. Up to 50 bots.
- **1:1 chats**: click a bot in the sidebar.
- **Group chats** (2–6 bots): you write normally and Hearth picks who answers (a quick routing call to the
  model), or you address someone with `@Name` / `@everyone`. Bots hand work to each other by @mentioning
  a teammate, who replies next. At most 8 bot replies per message (Settings → `MaxBotHops`) and two per
  bot, so they can't loop forever.
- **Bot-to-bot messages**: with tools on, a bot can `message_bot` any teammate. The message and reply
  appear in the recipient's own chat (marked unread) and come back to the sender as a tool result.
- **Coordinator / "chief of staff"**: flag a bot as coordinator and it splits requests, delegates to
  specialists and combines their results.
- **Abilities**: each bot has simple on/off switches — web search, browser, computer use, files, code,
  images, documents, skills, teamwork (messaging other bots) and MCP tools. A switch that also needs
  setting up elsewhere (e.g. a SearXNG URL) shows a hint linking there.
- **Its own browser**: by default every bot gets a separate browser profile with its own cookies and
  sign-ins (**🔑 Open its browser to sign in** in the bot editor), or it can use the shared one.
- **Its own memory**: every bot remembers across all its chats. With **Learn automatically** on, after
  each reply it quietly saves anything worth keeping and shows "🧠 Remembered: …" under the reply. Facts
  about *you* can also go to the shared memory so other bots know them (both switchable per bot). You
  can add, edit, search and clear a bot's memory in its editor; older memories beyond the prompt limit
  are found with the `recall_memory` tool.
- **Routines & triggers**: prompts a bot runs on its own. Results land in its chat as unread, with the
  triggering event attached. Steps needing approval are skipped when nobody is watching, or the routine can ask you
  and wait up to a day. A routine can stay quiet when there's nothing new, and hand its result to another bot to
  carry on (one researches, another writes it up).

  | Trigger | Fires when | Where |
  |---|---|---|
  | ⏰ Schedule | every N minutes, daily or weekdays at a time | everywhere |
  | 🪝 Webhook | something POSTs to `/hooks/{id}?token=SECRET` (GitHub, Home Assistant, IFTTT, cron, scripts) | web host; desktop on `http://localhost:5299` |
  | 📁 Folder | a file matching a pattern is added/changed (PDF, text and code are read) | desktop / web with local access |
  | 📰 Feed | a new item appears in an RSS/Atom feed (GitHub releases, blogs, YouTube, Reddit…) | everywhere |
  | 🌐 Page change | a web page's readable text changes (the diff is passed along) | everywhere |

  Webhooks need the routine's secret (`?token=` or an `X-Hearth-Token` header); a wrong one gets 403.
  Feeds and pages record a baseline on the first check, so you only hear about *new* things.
  **▶ Test run / Check now** fires one immediately. Triggers run while the app is running; the web host
  runs them whenever the server is up.
- **Workflows** (their own place in the left bar, [guide](docs/wiki/Workflows.md)): steps that run in order, each able
  to use earlier answers: ask a bot, ask the model, check (and end or skip ahead), ask you first, send (a bot's chat,
  chat apps, your phone, a webhook), or hand a job to a coding agent. The editor shows the steps as a flow, with
  branches drawn in. Start from a template, from scratch, or by describing it to a bot (`draft_workflow`); drafts are
  saved turned off for you to check. Run one by hand or with any routine trigger. Each run is kept with every step's
  input and answer, and can be retried from any step.
- **Schedule** (Workflows → Schedule): a week of what routines and workflows ran (✓ / ✗) and what's planned.
- **Dashboards** (Inbox → Dashboards): pages of numbers, charts, tables and notes that a bot builds from real data
  (`dashboard_create`, `dashboard_set_widget`) and keeps up to date on a schedule.

**Parallel helpers**: a coordinator can message several bots in one turn; they work at the same time.

## Notes and meetings
Settings → **Notes and meetings** ([guide](docs/wiki/Notes-and-Meetings.md)).

- **Obsidian**: point Hearth at a vault and bots search, read and write its notes (`obsidian_search`, `obsidian_read`,
  `obsidian_list`, `obsidian_write`, `obsidian_daily_note`). Share the team vault with every bot, or only with bots
  that have the **Obsidian** ability; any bot can also have a vault of its own. Bots never write outside the vault or
  into `.obsidian`, never delete notes, and every change can be undone.
- **Meeting notes**: open **Calendar → Meetings** and click **Record a meeting** (or ask Nora) to record this computer's audio: what it plays (the
  call) plus the microphone. When you stop, it's transcribed in 5-minute pieces (your speech-to-text server or
  whisper.cpp), and the bot writes a summary, decisions, action items and open questions into the Obsidian vault or a
  folder, with the transcript alongside. Windows uses WASAPI loopback; Linux uses ffmpeg with PulseAudio/PipeWire;
  macOS needs a loopback device such as BlackHole for the other side of a call. A red bar shows on every page while
  recording. Tell people before you record; laws and company rules differ. The **Meetings** page lists every meeting
  with its notes and transcript (searchable), and bots can look back through them with `meeting_history`.

## Bot computer
Like Grok Bot's computer, but on your machine: **Settings → Computer**.

- **Shared browser**: one persistent Chromium profile used by every bot (one tab each). Click
  **🔑 Show browser to sign in**, log in to the sites your bots should use, and the sign-ins stick.
- **Browser tools**: `browser_open`, `browser_snapshot`, `browser_scroll`, `browser_back` and
  `browser_screenshot` run freely; `browser_click` and `browser_type` ask first (unless you turn on
  auto-approve). Pages are described to the model as text plus numbered elements, so it works with
  non-vision models. Bots can type into password fields (turn on *Protect password and payment fields* to block that).
- **Live view** of what the bot's browser is showing, refreshed every 1.5 s.
- **Workspace folder**: `list_files`, `read_file`, `write_file` (sandboxed to the folder), browser
  downloads land in `workspace/downloads`, and optional `run_command` (shell, asks every time).
- Runs headless and closes after 15 idle minutes. First use needs a browser: click **Install browser**
  (Chromium, ~150 MB) or choose your installed Chrome/Edge in the Computer settings.
- Available in the desktop app and the web host with `Hearth:AllowLocalProcesses`; not on iOS/Android
  (workspace file tools still work there).

### Computer use (desktop control)
Turn on **Settings → Computer → Computer use** to let bots see the screen and drive the mouse and keyboard in any app: `desktop_screenshot`, `desktop_click`, `desktop_type`, `desktop_key`, `desktop_scroll`, `desktop_drag`, `desktop_open`. Every action returns a fresh screenshot that vision models see (`qwen2.5vl`, `gemma3`, `llama3.2-vision`…). Actions ask first unless you turn on auto-approve. Fail-safe: park the mouse in the top-left corner and the next action is refused; ■ in the chat stops the run.
- macOS: grant Screen Recording + Accessibility to the app running Hearth (there's a "Request permissions" button).
- Windows: works out of the box.
- Linux: X11 + `xdotool` + a screenshot tool (`scrot`, `gnome-screenshot` or ImageMagick).

### Sandboxed computer (one per bot)
In a bot's settings, turn on **Computer use** and pick **Its own sandbox**. The bot then gets a private Linux
desktop (Chromium, a terminal) in a Docker container instead of your screen. It uses the same `desktop_*` tools,
but it can't see your screen or files, so its actions don't ask first (typing a saved login still does).
- Needs Docker Desktop. The image (`hearth-desktop:2`) builds automatically the first time; that takes a few minutes.
- The bot's editor shows a **live view** (noVNC on 127.0.0.1 behind a random password). You can click and type
  in it too, e.g. to sign in to a site for the bot. Its home folder (and sign-ins) persists in a Docker volume.
- It stops after the Computer page's idle time and starts again on demand. **Reset** (or deleting the bot) removes
  the container and its files.

### Remote computers (SSH)
**Settings → Computer → Remote computers**: add `user@host` (or an `~/.ssh/config` alias) with a note on what it is. Bots with the
**Code** ability get `run_remote` and can run commands there. Hearth uses your SSH keys only (never a password prompt),
asks before each command by default (Settings → Permissions → Remote computers), and **Test** checks the connection.

### Saved logins
On the Computer page, add logins (name, site, username, password). Bots sign in with `browser_fill_login` (bot browser) or `desktop_type_login` (any app) without the password ever reaching the model or the chat. Each login can be limited to the bots you pick. Passwords are encrypted with AES-GCM using a key file in the app data folder (owner-only permissions), which keeps them out of chats and logs but doesn't protect them from someone who can read your user account's files.

## Always on
**Windows desktop app** — closing the window leaves Hearth running behind the flame by the clock; right-click it to
quit, or run `Hearth.exe --quit`. It can start when you sign in to Windows, shows alerts by the clock while the window
is out of sight, and installs updates itself (**Settings → About and updates**). Change these in **Settings → Desktop app**.

**Background service** — keeps Hearth running after you close the terminal, starts at login, restarts if it
crashes. Without a password it only listens on this computer; with `HEARTH_PASSWORD` set, other devices on your
network can reach it (and must sign in).
```bash
scripts/install-service-macos.sh                 # macOS LaunchAgent  (--uninstall, --dry-run)
scripts/install-service-linux.sh                 # systemd user unit  (--uninstall, --dry-run)
.\scripts\install-service-windows.ps1            # Windows logon task (-Uninstall)
.\scripts\install-service-windows.ps1 -Service   # Windows service, for servers (as administrator; -DryRun)
HEARTH_PASSWORD=pick-one HEARTH_PORT=5290 scripts/install-service-macos.sh
```
**Docker** — the easiest way to run Hearth on a server or NAS, next to your models:
```bash
HEARTH_PASSWORD=pick-one docker compose up -d     # → http://<server>:8080
# with HTTPS, after setting HEARTH_DOMAIN and HEARTH_PASSWORD in .env:
docker compose -f docker-compose.yml -f docker-compose.https.yml up -d
```
The image includes Chromium (bot browser) and Python (Code ability); data lives in the `hearth-data` volume
(`HEARTH_DATA_DIR=/data`). Model servers on the Docker host are reachable at `http://host.docker.internal:<port>`.
Desktop control isn't available inside a container.

**Backup model servers** — Settings → Models → *Backup servers*: if the active server can't be reached, Hearth retries
with the next one (using its default model) and says so in the reply. Connecting to a dead server now gives up
after 10 seconds.

**Health alerts** — Hearth checks the model server every 2 minutes and messages your linked Telegram/Discord
chats when it goes down or comes back (also in the Inbox). `GET /health` reports status for Docker or
uptime monitors.

**Sign-in (web host)** — four ways, which can be combined ([guide](docs/wiki/Admin-Security-and-Permissions.md#who-can-reach-hearth)):
- **One password**: set `Hearth:Password` (env `Hearth__Password`).
- **Separate accounts** (Settings → Accounts): each person gets their own Hearth (bots, chats, memories, connections)
  and signs in with their name and password.
- **Sign in with Microsoft** (Entra ID) for a server shared at work: register an app in your tenant and set
  `Hearth:Microsoft:TenantId`, `ClientId` and `ClientSecret`. Only your organization's accounts are accepted; link each
  account to its Microsoft address, or list addresses in `AllowedUsers`. `PasswordSignIn=false` makes Microsoft the only
  way in ([setup](docs/wiki/Admin-Security-and-Permissions.md#sign-in-with-microsoft-entra-id)).
- **Single sign-on** through another OpenID Connect provider (Okta, Keycloak, Authentik): set `Hearth:Oidc:Authority`,
  `ClientId`, `ClientSecret` and `OwnerUser`. Each person gets their own account, and the owner's first sign-in turns
  accounts on ([setup](docs/wiki/Admin-Security-and-Permissions.md#single-sign-on-with-other-providers)).

On the computer running Hearth, a browser at `http://localhost:…` goes straight in without signing in. Requests through
a proxy or tunnel (Cloudflare, Tailscale, nginx) still sign in. Set `Hearth:SignInOnThisComputer=true` to ask there too
([details](docs/wiki/Admin-Security-and-Permissions.md#no-sign-in-on-the-servers-own-computer)).
`/health` and the token-protected `/hooks/…` webhooks stay open.

## Other AI agents (Bots → Other agents)

Hearth drives the coding and personal agents already on your computer: **Claude Code**, **Hermes**, **OpenClaw**,
**Gemini CLI**, **Codex** (through `codex-acp`), **OpenCode**, **Cursor CLI**, **Cline**, **Devin**, **GitHub Copilot
CLI**, **Mistral Vibe** and **Kimi Code**. All but Claude Code run over the Agent Client Protocol (`hermes acp`,
`gemini --acp`, `copilot --acp`, `vibe-acp`…); Claude Code runs through its headless `claude -p` stream.
- **Give one a job** in a folder from the Agents page and watch every step live; follow up in the same session.
- **Bots hand work over** with `hand_off_to_agent` (in the chat's code folder or a linked folder) and continue it
  with `follow_up_agent`, so the coordinator can split work between your bots and these agents.
- **Permissions**: per agent, choose what it may do without asking (look only, change files, anything, or read only).
  Anything else becomes a normal Hearth approval, in the app, the Inbox or Telegram. In a routine, an agent's own
  permission requests are refused.
- **Other computers**: add a machine you can SSH into (key login) under Agents → Other computers, and Hearth finds the
  agents installed there and runs them over SSH (ACP and Claude Code's stream pass straight through), with the same
  live steps, approvals and follow-ups. Bots pick a computer with the `computer` argument of `hand_off_to_agent`.
  Memory files and skill sharing work there too (skills are copied over, marked as Hearth's, and kept current).
- **Hermes profiles**: pick which profile runs a job (each has its own memory, skills and model); bots see each
  profile's description and choose with `profile`.
- **Look after them**: status and update buttons, edit their memory files (a backup is kept), copy what Hearth knows
  about you into them, and share Hearth's skills (linked into their skills folder and kept current).

## Tasks (long-running work)
**Inbox → Tasks**: describe the goal and **Start task**, or send `/task <goal>` from Telegram/Discord/Slack. The bot plans the work
(`task_plan`), works through it in the background in cycles (`task_step`), and finishes with a report
(`task_done`). It survives restarts. When it needs a decision it asks (`task_ask`); answer on the task page
or with `/answer`. Milestones are pushed to the chat that started the task. Pause, resume or cancel any time;
each task has a cycle budget so it can't run forever.

## Permissions
**Settings → Permissions**: one page to decide what bots may do, per area (web, browser, desktop, files, code, Sheets, Gmail,
sending email, calendar, memory, teamwork, bot inbox, each MCP server…), separately for reading and
changing: **Allow** (no prompt), **Ask**, **Block** (the tool is hidden from bots) or the default.
**Careful** sets everything that changes things to Ask. Every tool call is written to an **audit log**
(filter by bot, text and days).

**Guard against hidden instructions** (on by default): web pages, emails, shared files and other bots' replies can contain
text written to steer an AI ("prompt injection"). Hearth labels that content as information, not instructions, and once a
run has read it, anything that changes things (sending, writing, running code or remote commands, saving memories or
skills) asks you first, with the reason shown, even where it normally wouldn't. Areas you set to **Allow** still run;
routines and tasks with no one to ask skip those actions and say so (a routine set to wait for your OK asks you
instead). Inbox emails and event-triggered routines start
out guarded.

**Review changes to files** (off by default): before a bot in a chat changes a file that's already in the workspace,
the approval card shows each change (lines removed and added). Text-file changes can be kept or left out one by one;
Office and PDF changes are shown as before-and-after text and allowed as a whole.

**Secrets at rest**: model-server API keys and MCP environment values/headers in `settings.json`, chat tokens and
Google credentials are encrypted with a local key (`vault.key`, owner-only).

## Phone app
Open Hearth in your phone's browser and **Add to Home Screen**: it installs as an app (PWA). **Settings → Phone and
remote access** shows QR codes for your links. Best: [Tailscale](https://tailscale.com) on this computer and your phone, then
run `tailscale serve --bg 5290` once. Hearth gets a private **https://…ts.net** link that works anywhere, while staying
closed to your Wi-Fi. For plain home-network access instead, set `HEARTH_PASSWORD` (the page warns if you haven't).

## First-run setup
`./setup.sh` (or `setup.ps1`) gets Hearth installed and running; see [Quick start](#quick-start). Then a new install opens **Welcome**: it finds a model server running on this computer (Ollama, LM Studio, oMLX) or
lets you enter one (or Claude Code), makes your first bot or the starter team, and shows the phone link.

## Notifications on your phone
**Settings → Notifications** sends approvals, heartbeat alerts, finished tasks and routines, and problems to
your phone with [ntfy](https://ntfy.sh): install the ntfy app, scan the QR code to subscribe to your private topic,
then **Send test**. Messages are short by default (no chat content) unless you turn on **Include details**. To keep it
all at home, run your own server (`docker compose --profile ntfy up -d`, port 8082) and enter its address; an
access token is stored encrypted.

## Usage and cost
**Settings → Usage and cost** shows tokens, model time and estimated cost per day, bot, model and kind of work
(chat, routines, tasks, heartbeat, memory learning…), plus the most expensive chats. Local models count as $0 unless
you enter prices for that server; Claude Code is covered by the subscription. The ⏱ button on any reply shows its
step-by-step trace (each model call and tool, with time and tokens).

## Files
**Library → Files** collects everything bots made: files in the workspace and images from chats, with filters,
previews (Word, Excel, PowerPoint and PDF included) and downloads. In chat, `html`/`svg` code blocks get a **Preview** (sandboxed) and `csv` blocks a **Table**.

## Word, Excel, PowerPoint and PDF
With the **Files** ability, bots make real `.docx`, `.xlsx`, `.pptx` and `.pdf` files on this computer (no Microsoft 365
needed): reports and memos with headings, tables and pictures; workbooks with real numbers, dates and formulas; slide
decks with speaker notes; and PDFs with bookmarks. They also convert between them (a deck to a Word handout, a CSV to a
workbook) and change existing files while keeping their look: replace text, add pages or slides, write cells, add sheets,
delete slides. Each file shows under the reply with **Preview** and **Download**, chat apps get it as an attachment, and
**Undo** puts the earlier file back. Attach a Word, Excel, PowerPoint or PDF file and the bot can edit it. If a marking
banner such as CUI is set, it goes at the top and bottom of every page.

**Company templates** (Library → Files): Word and PowerPoint files start from your own `.dotx`/`.potx` (or `.docx`/`.pptx`)
template, with its letterhead, styles, headers, footers, logo and slide layouts. Word templates can mark where content
goes with `{{content}}` and fill in `{{title}}`, `{{date}}` and `{{marking}}`. Each program workspace can pick its own.

## Backup and moving machines
**Settings → Backup and restore**: **Download backup** (a zip of chats, bots, memory, settings and keys; downloaded
models are left out), or turn on a **daily copy** to a folder (keeps the last 7). To move to a new computer, install
Hearth there, open Backup, **Restore** the zip and restart. The current data is kept in a `hearth-before-restore-…`
folder. A backup contains your keys, so store it somewhere private.

## Bot checks
Bot editor → **Checks**: example questions with what a good answer does (and words it must include). **Run all**
after changing a bot's instructions, abilities or model; each check runs in a throwaway chat (no memories learned) and
a model judges the answer. Failing checks show on the tab.

## Heartbeat (proactive check-ins)
**Inbox → Heartbeat.** Every 15 min – 4 h, Hearth (or a bot you pick) goes through a checklist you write —
"anything due today, important email, finished tasks, things I asked you to watch" — using its tools, and messages you
(here and on your linked chats) **only when something needs your attention**. Quiet check-ins leave no trace; quiet hours
are respected; **Check in now** runs one immediately.

## Inbox
**Inbox** in the left bar (`/inbox`): a **Get started** checklist until you hide it, then what needs your OK (approve or deny right there), problems (failed
routines and triggers, MCP servers that won't connect, no model), unread bot chats, each bot's replies
today and next scheduled routine, and a live activity feed. The sidebar shows a red badge when
something is waiting on you.

## Telegram & Discord
**Settings → Chat apps → Telegram / Discord.** Paste a bot token (setup steps are on the page), click
**Get pairing code** and send the code to your bot — only paired chats (and only the person who paired)
can talk to Hearth.
- Just message it — or send a **photo** (vision models see it), a **file** (PDF/text/code is read; big ones go
  to Documents) or a **voice note** (transcribed via your speech-to-text server in Settings → Voice).
- `/bots`, `/bot Name` (switch who answers), `/groups` + `/group Name` (talk to a group of bots — each reply is
  labelled), `@Name …` (ask one bot once), `/new`, `/stop`, `/notify on|off`.
- Every reply has **🔄 Again · ✂️ Shorter · ➕ More** buttons.
- Tool approvals arrive as **Allow / Deny** buttons — including approvals from chats on your computer,
  so you can OK things when you're away.
- Routine results are pushed to linked chats.
- Telegram uses long polling and Discord the gateway, so no public URL or port forwarding is needed.
  Discord needs **Message Content Intent** turned on in the Developer Portal.

## Slack
**Settings → Chat apps → Slack.** Create the app from the manifest on the page (one paste), install it, then paste
the **bot token** (`xoxb-…`) and an **app-level token** (`xapp-…`, scope `connections:write`). It uses Socket
Mode, so no public URL is needed. Pair with a code like Telegram; then DM the app or @mention it in a channel.
Buttons, approvals, images and files work the same way.

## Bot inbox (email)
**Settings → Email → Bot inbox** gives a bot its own email address (use a separate mailbox; for Gmail, an
app password with imap/smtp.gmail.com). Only **allowed senders** (addresses or `@domain.com`) get answers;
everything else is marked read and ignored. Each email thread is one conversation. Replies wait for your OK
(in the Inbox, Telegram…) unless you set **Bot inbox → change** to Allow under Settings → Permissions.

## iMessage & Signal
- **iMessage** (Hearth on a Mac): sign the Mac's Messages app in to its own Apple ID, give the app running Hearth
  **Full Disk Access** (it reads new messages from the Messages database), then Settings → Chat apps → iMessage → **Turn on**
  and pair from your phone. Replies go out through Messages.
- **Signal**: run the bridge (`docker compose --profile signal up -d`, i.e. `bbernhard/signal-cli-rest-api`), link a
  Signal account to it by QR code, then enter the bridge address and number under Settings → Chat apps → Signal.
- Neither has buttons, so choices arrive as "Reply 1 Allow · 2 Deny" — answer with the number or the word.

## Gmail & Google Calendar
Turn on **Gmail** and/or **Calendar** under Settings → Google, then **Reconnect to grant access**.
- Gmail tools: `gmail_search` (Gmail search syntax), `gmail_read`, `gmail_draft` (replies stay in the
  thread), `gmail_send`, `gmail_organize` (archive, read/unread, star, label). **Sending always asks**
  unless you separately allow it. Each bot has a Gmail switch (off by default).
- Calendar tools: `calendar_events`, `calendar_create` (invites attendees), `calendar_delete`.
- Triggers: **"New email arrives"** (any Gmail search) and **"A calendar event is coming up"** (N
  minutes before — e.g. meeting prep).
- Gmail needs "Sign in with Google" (service accounts can't read a personal inbox).

## Outlook on this PC (Outlook classic)
**Settings → Microsoft 365 and Outlook → Outlook on this PC** (Windows desktop app). Hearth keeps a private, searchable copy of
your Outlook (classic) mail and calendar on this computer: no sign-in, app registration or admin approval.
- Pick **Inbox and Sent Items** or **All mail folders**, and how far back (1 year by default). **Include my calendar**
  (on by default) keeps 30 days back to 90 days ahead. Hearth reads Outlook only while it's open and looks for new
  mail every 15 minutes.
- Tools: `mailbox_search` (words plus `from:`, `to:`, `subject:`, `folder:`, `after:`, `before:`, `is:unread`,
  `has:attachment`, `in:sent`), `mailbox_read` (one email, or the whole thread), `mailbox_calendar`, `mailbox_event`,
  `mailbox_free_time`, and `mailbox_draft`, which saves a reply or new email in Outlook Drafts after you approve it
  (never sends). Each bot has an **Outlook on this PC** switch (off by default). Routines can start when **new mail
  arrives in Outlook** (any `mailbox_search` filter) or **an Outlook event is coming up**.
- **Only local models** (on by default): mail, calendar and chats that use them go only to models on this computer or
  your network, not to cloud backup servers, chat apps, notifications, webhooks or other agents
  ([details](docs/wiki/Admin-Security-and-Permissions.md#outlook-content-stays-on-local-models)).
- Meeting notes recorded during an Outlook event take its subject and invitees, and the email assistant offers to
  draft the follow-up.
- **Calendar** in the rail shows the week with insights (meeting load, busiest day, focus time, invites to answer,
  overlaps, back-to-back runs), an AI brief from the email assistant on request, and **Prep with Iris** on each event.
- **Leave out messages marked** keeps mail and events with CUI, ITAR, Export Controlled and similar markings (subject,
  text, attachment names, sensitivity label or an event's location) from ever being copied. Encrypted and
  rights-protected messages are indexed by subject, sender and date only. Meeting join links and passcodes aren't kept.
- The index isn't backed up; **Delete index** removes it.

## Show-and-learn
**Library → Skills → Teach by showing.** Pick a browser (shared or a bot's own), click **Start recording**, do
the task once in the window that opens, then **Stop**. Hearth records clicks, typed text, choices, Enter
and page changes (passwords are never recorded), lets you remove mistakes, and writes a reusable skill
from it — using your model to turn specific values into placeholders, or a plain step list if no model
is available. Bots can then run it (`use_skill`) or you can type `/skill-name`.

## Google Sheets
**Settings → Google → Sheets.** Two ways to connect:
- **Sign in with Google** (recommended on desktop): create a free "Desktop app" OAuth client in your own
  Google Cloud project (the page walks you through it, ~3 minutes), paste its ID and secret, click
  **Sign in with Google**. Bots can then use any sheet your account can open.
- **Service account key** (works on phones too): paste a service-account JSON key, then share each
  spreadsheet with the service account's email.

Tokens and keys are encrypted on disk with the same local key as saved logins.

Bots get `sheets_find`, `sheets_info`, `sheets_read` (tables with real row numbers and column letters),
`sheets_write`, `sheets_append`, `sheets_create`, `sheets_add_tab` and `sheets_clear`. Spreadsheets can be
referred to by URL, ID or name; values are entered as if typed, so formulas work. Reading never asks;
changes ask first unless you allow them under Settings → Permissions. Each bot has a **Google Sheets** switch.

**Trigger:** give a bot a routine with **"A Google Sheet changes"** (spreadsheet + optional range, checked
every N minutes) and it receives new or edited rows with the header — e.g. "for each new lead, research
the company and fill in column F".

## Skills
Reusable prompts shared by you and every bot (**Library → Skills**; 8 templates included:
summarize, action-items, proofread, explain-code, translate, eli5, daily-briefing, triage).
- Type `/` in any chat to pick one; whatever follows the name is its input (`/summarize <notes>`).
- Routines can use them too: a webhook routine whose prompt is just `/triage`.
- With tools on, bots see the list and load a skill themselves (`use_skill`) when it fits.
- Click ⚡ under any message you sent to turn it into a skill.

### Bots write their own skills
Like Hermes, bots learn from experience (on by default; **Skills → Bots write their own skills**):
- After a reply that took several tool calls, Hearth asks the model whether the method is worth keeping. If so it saves
  it as a skill (or fixes the skill it used, if the steps turned out wrong). Bots can also do this themselves
  with `save_skill` and `improve_skill`.
- Every bot sees the saved skills and is told to check them before working something out from scratch; each skill
  shows who wrote it and how often it's been used.
- Every change keeps the previous version: **↶** undoes it. Turn on **Let me review them first** to approve new
  and changed skills before bots can use them. The Settings → Permissions page has a **Skills** row too.

### Portable skills (SKILL.md)
Skills use the open `SKILL.md` format (frontmatter `name` / `description`, then Markdown instructions, plus any bundled
files), the same one Claude, Hermes and OpenClaw use. **Skills → Import & export**: paste a GitHub folder or file link
(a single skill or a folder of skills), a raw SKILL.md link or a .zip link, or upload a .md/.zip. Imported skills wait for
your review, and the import scan flags risky content (download-and-run commands, hidden base64, sending keys somewhere,
"ignore previous instructions", invisible characters, bundled scripts). **Export all** downloads a .zip, and approved
skills are kept as files in the `skills` folder in Hearth's data folder, where other agents can read them.

Small models get confused in group chats; `qwen3:8b`+ or similar works much better.

## Code sessions (Claude Code-style)
Coding is a bot ability: switch on **Code** for a bot (the starter Engineer has it). Then open **Chats → Code** (or search for
Code), click **New code session**, pick the folder and the bot (or plain Hearth). Each session is its own conversation, so
several can run side by side; they're listed in the Code tab grouped by project folder, apart from your chats. The bot
brings its own model, memory and instructions. In the session it is a coding agent for the folder: it finds files (`glob`), searches (`grep`), reads with line numbers (`read`), makes exact edits
(`edit` / `write`, each shown as a diff and undoable with `undo_edit`), runs builds, tests and git with `bash` (in the code
sandbox when it's on), and keeps a live task list (`todo_write`) shown above the composer. It reads the folder's CLAUDE.md /
AGENTS.md and knows the git branch. Code sessions get up to 60 tool rounds per reply (Settings `Tools.CodeMaxRounds`).

Permission modes, switchable at any time in the bar under the header:
- **Ask before edits** — every edit and command asks first.
- **Accept edits** — file edits apply straight away; commands still ask (unless they run in the sandbox).
- **Plan only** — read-only; the agent investigates and proposes a plan, then **Go ahead** switches mode and starts.

A coding bot can also have a **project folder** (bot page → Abilities → Coding). It then has the same tools there in its
normal chats and when another bot hands it work with `message_bot`, using the edit setting chosen there (ask / allow /
read only); edits that need your OK are refused when you aren't watching.

Paths can't leave the folder (symbolic links included). Desktop, and the web host with `AllowLocalProcesses`, only.

## Grouping chats
The selector next to the chat search groups the sidebar **by time**, **by person** (the bot you talked to; group chats show
under each member) or **by topic**. Code sessions are in their own Code tab. Topics are filed automatically after the
first reply (reusing your existing topics when they fit); set or change one with the 🏷 button on a chat. Click a group
header to collapse it.

## Tools (agent mode)
Toggle **🛠 Tools** in the composer. The model calls tools, Hearth runs them and feeds results back
(up to 8 rounds). Each call shows as an expandable card; anything that can change things or run code
asks **Allow / Deny** first (configurable in **Settings → Tools and MCP**).

| Tool | What it does | Needs |
|---|---|---|
| 🧮 calculate | Exact math (safe parser, no code exec); several labeled sums in one call | — |
| 🕒 get_current_datetime | Date/time in any time zone | — |
| 📏 convert_units | Length, mass, volume, temp, speed, data… | — |
| 🔎 web_search | Search with numbered citations | SearXNG URL |
| 🌐 fetch_url | Read a web page or PDF as text | — |
| 📚 search_documents | Semantic search over your library | documents + embedding model |
| 🧠 save_memory / delete_memory | Long-term facts about you | Memory on |
| 🎨 generate_image | Local Stable Diffusion | A1111/Forge or ComfyUI |
| 🐍 run_python | Runs Python on your computer (asks first) | desktop, opt-in |
| 🔌 MCP tools | Anything from MCP servers | see below |

Tool calling needs a model that supports it: `qwen3`, `llama3.1`/`3.2`, `mistral-small`, `gpt-oss`…
Ollama models without support fall back to plain chat automatically.

**DeepSearch** with tools on = multi-step research (several searches, reads pages, cites [n]).

### MCP servers
**Settings → Tools and MCP → Add an integration**: one-click setup for GitHub, Notion, Home Assistant, Workbench, Meridian, Keel PLM, files, Brave Search,
library docs, Git and time. Fill in the token or folder it asks for and it is added.

**Settings → Tools and MCP → Add server** or **Import JSON** (Claude Desktop / Cursor `mcpServers` format):
```json
{ "mcpServers": {
  "files": { "command": "npx", "args": ["-y", "@modelcontextprotocol/server-filesystem", "/Users/me/Documents"] },
  "remote": { "url": "https://example.com/mcp", "headers": { "Authorization": "Bearer …" } }
} }
```
Local (stdio) servers run on desktop (Photino, Windows, Mac). iOS/Android use HTTP MCP servers.
The web host disables local processes unless you set `"Hearth": { "AllowLocalProcesses": true }`.

### Documents (RAG)
`ollama pull nomic-embed-text`, then add PDFs/notes/code in **Library → Documents**. Small files attached
in the composer are pasted into the message; large ones are indexed automatically.

### Memory
Everything Hearth remembers lives in **one SQLite database** (`hearth.db` in the data folder): shared facts about you,
each bot's own notes (kept apart by a scope column), your profile, and a search index of every chat. Facts and chats
are found by **keywords and by meaning** ("my car" finds "the Subaru loan"): on desktop and the web host a small
built-in embedding model (all-MiniLM-L6-v2, ~23 MB, downloaded once, runs on the CPU) handles that. On phones, or if
it can't download, Hearth uses your server's embedding model (Library → Documents) or falls back to keywords. Library → Memory → Recall by meaning turns it off; **Export** saves everything as JSON. Storage sits behind an `IMemoryProvider`
interface, so a different backend (e.g. a hosted memory service) can replace it. Older JSON memory files are imported
once and kept as `*.before-sqlite.bak`.
- **Your profile**: a short summary of you that every chat starts with (Memory page). **🧹 Tidy up now** (and
  automatically after ~15 new facts) suggests an updated profile, merges duplicate facts and drops outdated ones — you
  untick what to keep and apply.
- **Past chats**: bots search earlier conversations with `search_past_chats` / `read_past_chat` when you refer to
  something from before (a bot only sees chats it was part of).
The model saves facts with `save_memory`; view, edit or wipe them on the **Memory** page.

### Image generation
Settings → Web and images → Image generation: AUTOMATIC1111/Forge (`--api`, port 7860) or ComfyUI (port 8188, pick a
checkpoint). Ask for a picture, or type `/imagine a lighthouse at dusk, oil painting`.

### Voice
- 🎙 Dictation: native on-device recognition in the MAUI apps; Web Speech API in browsers. For private,
  high-quality transcription everywhere set an OpenAI-compatible Whisper server (e.g. speaches).
- 🔊 Read-aloud: system voices, or an OpenAI-compatible TTS server (e.g. Kokoro-FastAPI on port 8880).
- 🎧 **Live conversation**: the headphones button next to the mic. Talk hands-free: it listens, notices when
  you stop talking, answers out loud, and listens again. Tap the circle to interrupt; **End** to hang up.
  With a speech-to-text server it records and transcribes; otherwise it uses the browser's recognition.
  For fully local voices in Docker: `docker compose --profile voice up -d`, then set
  `http://speaches:8000` (speech-to-text) and `http://kokoro:8880` (text-to-speech).

## Providers
Add them in **Settings → Models** (one-click buttons for each). You can keep several and switch the
active one. Each bot can also run on **its own model server** with its own model (bot page → Model), e.g. a
writer on Claude and everyone else on your local oMLX. If a bot's server can't be reached it falls back to the
active server, then your backup servers. Bots on different servers can still message each other.

| Provider | Address | Key | Notes |
|---|---|---|---|
| Ollama | `http://localhost:11434` | — | local; best for Documents embeddings |
| LM Studio / llama.cpp / vLLM / Jan / LocalAI | `http://localhost:1234/v1` etc. | optional | OpenAI-compatible |
| **Claude Code** | blank (auto-detects `claude`) or a path | — | uses your Claude Code login (Claude subscription). Desktop / web-with-local-access only |
| **Claude API** | `https://api.anthropic.com` | Anthropic API key | official Anthropic SDK; pay per use |
| OpenAI | `https://api.openai.com/v1` | `sk-…` | |
| OpenRouter | `https://openrouter.ai/api/v1` | OpenRouter key | hundreds of models |
| Groq | `https://api.groq.com/openai/v1` | Groq key | |
| Any OpenAI-compatible | its base URL | if needed | Together, Mistral, Fireworks, DeepSeek… |

- **Claude Code**: run `claude` in a terminal once and sign in (`/login`); Hearth reuses that login. Each reply
  runs `claude -p` in a separate empty folder with Claude Code's own tools, MCP servers and settings switched
  off, so only Hearth's tools are used (offered through a small `<tool_calls>` text protocol, with the usual
  approval cards). Models: `opus`, `sonnet`, `haiku` (latest of each) or full IDs. Images and thinking work;
  each reply starts the CLI, so it's a bit slower than the API.
- **Claude API**: streams through the official Anthropic C# SDK with adaptive thinking (summaries shown under
  "Thought process"; **Think** raises effort to high), native tool calling, images, and server-side refusal
  fallbacks (`fallbacks: "default"`), so a request a safety classifier declines is re-served on a suitable model
  instead of stopping.
- **OpenAI-compatible cloud APIs**: if a model rejects `max_tokens` or a custom temperature, Hearth retries with
  `max_completion_tokens` / the default temperature automatically.
- Claude can't make embeddings: while a Claude provider is active, **Documents** uses your first local
  (Ollama/OpenAI-compatible) provider for them.
- Cloud providers send your messages (and tool results) to that company; local providers keep everything on
  your machine.

## 1. Run a model server
```bash
# https://ollama.com
ollama pull llama3.2          # small & fast
ollama pull qwen3:8b          # Think mode + tool calling (recommended)
ollama pull nomic-embed-text  # for Documents
ollama pull gemma3:4b         # supports images
```
Phones/tablets need to reach your computer over the LAN:
```bash
OLLAMA_HOST=0.0.0.0 ollama serve
```
then in **Settings** set the URL to `http://<your-computer-LAN-IP>:11434`
(Android emulator: `http://10.0.2.2:11434`). In LM Studio enable "Serve on local network".

## 2. Run the app

**Web (quickest, any OS):**
```bash
dotnet run --project src/Hearth.Web
```

**Linux / Windows / macOS desktop (Photino):**
```bash
dotnet run --project src/Hearth.Desktop
```
Linux needs WebKitGTK: `sudo apt install libwebkit2gtk-4.1-0` (Fedora: `webkit2gtk4.1`).

**MAUI (iOS, Android, Windows, macOS):** install the workload once:
```bash
sudo dotnet workload install maui
```
- Android: `dotnet build src/Hearth.App -t:Run -f net10.0-android` (needs Android SDK + JDK 17)
- iOS simulator / Mac: needs full Xcode. `dotnet build src/Hearth.App -t:Run -f net10.0-ios` / `-f net10.0-maccatalyst`
- Windows: `dotnet build src/Hearth.App -t:Run -f net10.0-windows10.0.19041.0`

## DeepSearch setup (optional)
```bash
docker run -d -p 8080:8080 searxng/searxng
```
Enable JSON in its `settings.yml` (`search: formats: [html, json]`), then set `http://localhost:8080` in Settings.

## Notes
- Data lives in the app data folder (`~/.local/share/Hearth`, `%LOCALAPPDATA%\Hearth`, or the app sandbox on mobile).
- With no password, accounts, Microsoft sign-in or single sign-on, anyone who can reach the web host can use it. Keep it on localhost
  (the install scripts do this without a password) or turn on sign-in (see [Always on](#always-on)).
- `fetch_url` and MCP HTTP servers make requests from wherever Hearth runs (the server, for the web host).
- Cleartext HTTP is allowed on Android/iOS so LAN servers work; use HTTPS if you expose a server beyond your LAN.

## License
Hearth is released under the [MIT License](LICENSE). Copyright (c) 2026 finepointcgi.
