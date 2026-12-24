# Tour of the interface

Hearth looks the same in a browser, the desktop window and the phone apps.

![The main window: rail, side panel and chat](images/chat-group.png)

## The three columns

1. **The rail** (far left): the places in Hearth. The red badge on **Inbox** means something is waiting for you.
2. **The side panel**: what's in the place you're in, for example your list of chats, your bots, or the list of
   settings. In **Chats** it lists your bots by name above your chats; click one to chat with it.
3. **The main area**: the page itself, with the [top bar](#the-top-bar) above it.

To give the page more room, click the panel button at the top of the rail, under the flame, to hide the side panel.
Click it again to bring it back. Each device remembers your choice.

At the bottom of the side panel, a dot shows the active model server: **green** when it answers, **red** when it
can't be reached. Click it to open the model settings.

## The top bar

Every page has a bar across the top. On the left are the page's title and its own buttons. On the right:

- **Saving…**, **Saved** or **Couldn't save**: settings, bots and workflows save by themselves (see
  [Changes save themselves](#changes-save-themselves)). **Try again** saves again after a problem.
- **Search** (**Ctrl+K**, **⌘K** on a Mac): see [Search everything](#search-everything).
- **N running**, only while something runs: chat replies, workflow runs, the task being worked on, and coding agents.
  Each has **Stop** (**Pause** for a task) and a link to open it.
- **Update**, when a new Hearth release is ready. It opens **Settings → About and updates**.

### Search everything

Press **Ctrl+K** (**⌘K** on a Mac) or click **Search**. It finds pages, settings, chats (by title and by what was
said), bots, workflows, skills, saved prompts, documents, and file names in the bot workspace. It also runs actions:
**New chat**, **New temporary chat**, **New bot**, **New workflow**, **Start a task** and **Keyboard shortcuts**.
With nothing typed, it shows the actions and your recent chats.

**↑ ↓** move, **Enter** opens, **Esc** closes. The **Search chats** box at the top of the chat list still searches only
your chats.

### Changes save themselves

Settings, bots and workflows save a moment after you change something, and the top bar shows the status. Leaving a
page saves anything that's left. A new bot has a **Create bot** button and a new workflow has **Create workflow**;
after that they save by themselves. Where a form still has its own **Save** button, use it: for example saved
prompts, skills, saved logins, memory edits and the memory profile.

## The places

| Rail icon | Place | What's there |
|---|---|---|
| 💬 | **Chats** | New chat, search, your chats grouped by time, person or topic; your bots as avatars for a quick 1:1 chat |
| `>_` | **Code** | Coding sessions in a project folder ([Code sessions](Code-Sessions.md)) |
| 🤖 | **Bots** | Your bots, groups, and **Other agents** like Claude Code or Codex ([Bots](Bots.md), [Other agents](Other-Agents.md)) |
| 🔀 | **Workflows** | Steps that run in order, and the **Schedule** of what ran and what's planned ([Workflows](Workflows.md)) |
| 📅 | **Calendar** | Your Outlook (classic) calendar by week, with insights and an AI brief ([Outlook on this PC](Google-Microsoft-and-Email.md#calendar-page)). Shown in the Windows desktop app where Outlook (classic) is installed |
| 🎙️ | **Meetings** | Record a meeting, and every meeting's notes and transcript ([Notes and meetings](Notes-and-Meetings.md)). Shown where this computer can record, or once there are meetings |
| 📥 | **Inbox** | **Overview** (what needs you today, and the **Get started** checklist), **Dashboards** and **Tasks** ([Inbox and tasks](Inbox-and-Tasks.md)) |
| 📚 | **Library** | **Skills**, **Saved prompts**, **Files**, **Documents**, **Memory**, **Teach Hearth** |
| ⚙️ | **Settings** | Every setting in one list (below) |

## Settings

In **Settings**, the side panel lists every group under a few headings:

| Heading | Groups |
|---|---|
| **Models and tools** | Models, Web and images, Tools and MCP, Permissions, Computer |
| **Connections** | Phone and remote access, Chat apps, Google, Microsoft 365 and Outlook, Email, API and webhooks |
| **Everyday** | Notifications, Daily, Voice, Notes and meetings, Appearance, Desktop app (desktop app only) |
| **Data and account** | Data, Backup and restore, Usage and cost, Accounts (web host only), About and updates |
| **Help** | Keyboard shortcuts |

**Search settings**, at the top of Settings, finds a setting by name.

**Settings → Appearance** sets the look on every device: **Mode** (light, dark or the device's setting), a **Color
theme** (the default **Hearth** follows the flame icon: deep orange on warm charcoal; also Indigo, Ocean, Forest, Ember,
Rose, Grape, Graphite, Paper and High contrast) and an **Accent color**. **Make your own theme** changes any color
(background, panels, lines, text, buttons, links) for dark and light, warns when text gets hard to read, and **Copy
theme** / **Paste a theme** share it.

**Text and reading** (also in Appearance) makes everything easier to read: **Text size** (Small to Largest; menus and
settings grow too), **Line spacing** (Roomy adds space in chats), **Font** (Standard, Legible with letters that are
hard to mix up, or Serif) and **Underline links**. **Back to standard** undoes all four.

**Marking banner** (also in Appearance) shows a marking, for example *CUI*, across the top of every page, in green,
purple, blue, red, orange or yellow. Chats copied with **Copy chat as Markdown** get the marking at the top and
bottom. If your IT team set it, it can't be changed here (see
[Marking banner](Admin-Security-and-Permissions.md#marking-banner)).

## On a phone

![Hearth on a phone](images/mobile-chat.png)

On a narrow screen the rail moves to a bar at the bottom: **Chats**, **Bots**, **Workflows**, **Inbox** and **More**.
**More** opens the rest: Code, Calendar, Meetings, Library and Settings, whichever are available. The side panel opens
from the panel button at the top left. Everything else works the same. See
[Phone and notifications](Phone-and-Notifications.md) to install it as an app.

## The chat header

In the top bar of a chat:

- **Model picker** (e.g. *sonnet*): the model for this chat. The small icons next to it show what the model can do:
  🛠 tool calling, 👁 images, 💡 reasoning. The ↻ button refreshes the list from the server.
- **Who's in the chat**: the bot, or the bots in a group (e.g. *2 bots*). To bring another bot in, just `@mention` it
  in your message.
- **Compare**: answer each message with a second model, side by side (see
  [Chatting](Chatting.md#compare-two-models)).
- **Temporary** (on a new chat): a chat that isn't saved or learned from (see
  [Chatting](Chatting.md#temporary-chats)).
- **Copy chat as Markdown** (the copy icon) and **New chat**.

## The flame by the clock (Windows desktop app)

Closing the window leaves Hearth running, so routines, replies and chat apps carry on. Click the flame by the clock, or
start Hearth again, to bring the window back. Right-click it to [ask about your screen](Chatting.md#ask-about-your-screen)
or to **quit**. If you don't see the flame, it's behind the **^** arrow; drag it out to keep it in view.

To have closing the window quit Hearth, turn off **Settings → Desktop app → Keep running when the window is closed**.
On macOS and Linux, closing the window always quits.

While the window is closed or behind other apps, the flame shows **alerts**: approvals waiting for you, problems,
task updates and bots following up. Click one to open its chat. Alerts from chats with Outlook content or a picture of
the screen say only *Open Hearth to see more*. Turn them off with **Show alerts by the clock**.
[Quiet hours and the daily summary](Phone-and-Notifications.md#quiet-hours-and-daily-summary) apply to these alerts
too.

**Start Hearth when you sign in to Windows** starts it behind the flame, without opening the window, so routines run
from the moment you sign in.

## The dock at the top of the screen (Windows desktop app)

Turn it on in **Settings → Desktop app → Show the dock**. A small bar sits at the top middle of your main screen, above
other apps, and says what's going on: *All quiet*, *Rhea is working*, *1 needs your OK*, next to the tokens used today. Click it to:

- **answer approvals**, seeing exactly what the bot wants to do. File changes and private chats say **Review**, which
  opens them in Hearth;
- **see each bot's status**, and click one to chat with it. It's the same chat as in Hearth, showing the latest 20
  messages;
- **see your usage**: tokens and estimated cost for today, 7 days and 30 days. Click it for the full **Usage** page;
- **catch up on notifications**. Click one to open it in Hearth.

The dock folds up when you click another app or press **Esc**; the pin keeps it open. With nothing waiting, it tucks
into a thin strip until you point at it (turn that off with **Tuck it away when nothing needs you**, or pick the strip's color under it, for example black). It hides while an
app or a presentation fills the screen. Notifications from chats with Outlook content or a picture of the screen say only
*Open Hearth to see more*.

## Keyboard

| Keys | Does |
|---|---|
| Enter | Send (while a reply runs: queue it) |
| Shift+Enter | New line |
| Esc | Stop the reply (in the message box) |
| `/` at the start | Pick a saved prompt or skill (`/summarize`, `/imagine`…); ↑ ↓, then Enter or Tab |
| Tab | Next `{{blank}}` in a saved prompt; in an empty box, use the suggested next message |
| `@` | Mention a bot (`@Writer`, `@everyone`) |
| `/` (not typing) | Go to the message box |
| Ctrl+K | [Search everything](#search-everything) |
| Ctrl+Shift+O | New chat |
| Ctrl+Shift+S | Show or hide the side panel |
| Ctrl+Shift+; | Copy the last code block |
| Ctrl+/ | Show these shortcuts (also **Settings → Keyboard shortcuts**) |
| Alt+Shift+H | [Ask about your screen](Chatting.md#ask-about-your-screen), from any app (Windows desktop app) |

On a Mac, use ⌘ instead of Ctrl.
