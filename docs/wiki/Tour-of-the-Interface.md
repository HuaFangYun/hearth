# Tour of the interface

Hearth looks the same in a browser, the desktop window and the phone apps.

![The main window: rail, side panel and chat](images/chat-group.png)

## The three columns

1. **The rail** (far left): the places in Hearth. The red badge on **Inbox** means something is waiting for you.
2. **The side panel**: what's in the place you're in, for example your list of chats, your bots, or the settings
   pages. In **Chats** it lists your bots by name above your chats; click one to chat with it.
3. **The main area**: the page itself.

To give the page more room, click the panel button at the top of the rail, under the flame, to hide the side panel.
Click it again to bring it back. Each device remembers your choice.

At the bottom of the side panel, a dot shows the active model server: **green** when it answers, **red** when it
can't be reached. Click it to open the model settings.

## The places

| Rail icon | Place | What's there |
|---|---|---|
| 💬 | **Chats** | New chat, search, your chats grouped by time, person or topic; your bots as avatars for a quick 1:1 chat |
| `>_` | **Code** | Coding sessions in a project folder ([Code sessions](Code-Sessions.md)) |
| 🤖 | **Bots** | Your bots, groups, and **Other agents** like Claude Code or Codex ([Bots](Bots.md), [Other agents](Other-Agents.md)) |
| 📅 | **Calendar** | Your Outlook (classic) calendar by week, with insights and an AI brief ([Outlook on this PC](Google-Microsoft-and-Email.md#calendar-page)). Shown in the Windows desktop app where Outlook (classic) is installed |
| 🎙️ | **Meetings** | Record a meeting, and every meeting's notes and transcript ([Notes and meetings](Notes-and-Meetings.md)). Shown where this computer can record, or once there are meetings |
| 📥 | **Inbox** | **Overview** (what needs you today), **Tasks**, and **Usage and cost** ([Inbox and tasks](Inbox-and-Tasks.md)) |
| 📚 | **Library** | **Skills**, **Files**, **Documents**, **Memory**, **Teach Hearth** |
| ⚙️ | **Settings** | **General and models**, **Connections**, **Permissions**, **Tools and MCP**, **Backup and restore**, **Computer** |

**Settings → Appearance** sets the look on every device: **Mode** (light, dark or the device's setting), a **Colour
theme** (the default **Hearth** follows the flame icon: deep orange on warm charcoal; also Indigo, Ocean, Forest, Ember,
Rose, Grape, Graphite, Paper and High contrast) and an **Accent colour**. **Make your own theme** changes any colour
(background, panels, lines, text, buttons, links) for dark and light, warns when text gets hard to read, and **Copy
theme** / **Paste a theme** share it.

## On a phone

![Hearth on a phone](images/mobile-chat.png)

On a narrow screen the rail moves to a tab bar at the bottom (**Chats, Code, Bots, Calendar, Meetings, Inbox, Library, Settings**), and
the side panel opens from the ☰ button at the top left. Everything else works the same. See
[Phone and notifications](Phone-and-Notifications.md) to install it as an app.

## The chat header

Along the top of a chat:

- **Model picker** (e.g. *sonnet*): the model for this chat. The small icons next to it show what the model can do:
  🛠 tool calling, 👁 images, 💡 reasoning. The ↻ button refreshes the list from the server.
- **Who's in the chat** (top right): the bot, or the bots in a group (e.g. *2 bots*). To bring another bot in, just
  `@mention` it in your message.
- **Compare**: answer each message with a second model, side by side (see
  [Chatting](Chatting.md#compare-two-models)).
- **Temporary** (on a new chat): a chat that isn't saved or learned from (see
  [Chatting](Chatting.md#temporary-chats)).
- **Copy chat as Markdown** (the download icon) and **New chat**.

## The flame by the clock (Windows desktop app)

Closing the window leaves Hearth running, so routines, replies and chat apps carry on. Click the flame by the clock, or
start Hearth again, to bring the window back. Right-click it to [ask about your screen](Chatting.md#ask-about-your-screen)
or to **quit**. If you don't see the flame, it's behind the **^** arrow; drag it out to keep it in view.

To have closing the window quit Hearth, turn off **Settings → Desktop app → Keep running when the window is closed**.
On macOS and Linux, closing the window always quits.

## Keyboard

| Keys | Does |
|---|---|
| Enter | Send (while a reply runs: queue it) |
| Shift+Enter | New line |
| Esc | Stop the reply (in the message box) |
| `/` at the start | Pick a saved prompt or skill (`/summarize`, `/imagine`…); ↑ ↓, then Enter or Tab |
| Tab | Next `{{blank}}` in a saved prompt |
| `@` | Mention a bot (`@Writer`, `@everyone`) |
| `/` (not typing) | Go to the message box |
| Ctrl+K | Search chats |
| Ctrl+Shift+O | New chat |
| Ctrl+Shift+S | Show or hide the side panel |
| Ctrl+Shift+; | Copy the last code block |
| Ctrl+/ | Show these shortcuts (also **Settings → Keyboard shortcuts**) |
| Alt+Shift+H | [Ask about your screen](Chatting.md#ask-about-your-screen), from any app (Windows desktop app) |

On a Mac, use ⌘ instead of Ctrl.
