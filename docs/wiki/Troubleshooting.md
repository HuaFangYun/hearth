# Troubleshooting

Start with the **Inbox → Overview**: most problems are listed under **Needs you** with a reason. The bell in the top bar
keeps every alert, problems included. The dot at the bottom of the side panel shows whether the model server answers.

## Models

**"… can't be reached (Connection refused)"**
The model server isn't running, or the address is wrong. Start it (`ollama serve`, LM Studio's server…), check the
address in **Settings → Models**, and click **Test connection**. Remove servers you don't use so they stop showing up.
Add a **backup server** so chats keep working when one is down.

**No models in the model picker**
Click ↻ next to the picker. For Ollama, pull one first (`ollama pull qwen3:8b`). For OpenAI-compatible servers, check
the address ends in `/v1`.

**The bot ignores tools / says it can't search**
- Is **Tools** on in the chat (options menu)?
- Does the model support tool calling (🛠 next to its name)? Try `qwen3:8b` or larger.
- Does the bot have the ability on, and is the area not **Blocked** on Permissions?
- Web search needs a SearXNG address.

**Group chats go in circles or the wrong bot answers**
Use a bigger model (`qwen3:8b`+) for coordinators. `@mention` the bot you want. Lower **MaxBotHops** if replies run on.

**Replies stop mid-sentence**
Turn on **Continue replies that hit the length limit**, raise **Max reply tokens**, or the server's context length.

**Claude Code server doesn't work**
Run `claude` once in a terminal and sign in (`/login`). Claude Code needs the desktop app or the web host with local
access. If `claude` isn't on the service's PATH, enter its full path in the server's address field
(`which claude` shows it).

## Phone and network

**Phone can't open Hearth**
- The service listens only on this computer unless installed with `HEARTH_PASSWORD`. Reinstall with a password, or
  use Tailscale (`tailscale serve --bg 5290`).
- Check the computer's firewall allows the port.
- The desktop window alone can't be reached; use the service or Docker.

**Phone app can't reach my model server directly**
Ollama must listen on the network: `OLLAMA_HOST=0.0.0.0 ollama serve`, then use the computer's LAN IP, not
`localhost`. Android emulator: `http://10.0.2.2:11434`.

**Telegram/Discord/Slack bot doesn't answer**
Did you send the pairing code? Only the paired person is answered. Discord needs **Message Content Intent**. Slack
needs both the `xoxb-` and `xapp-` tokens.

**No phone notifications**
In the ntfy app, check you subscribed to the same topic and server; use **Send test** in **Settings → Notifications**.
On iPhone, allow notifications for ntfy. Also check **Quiet hours** and **Daily summary** there: during quiet hours, or
with the daily summary on, alerts don't arrive one by one. The bell in the top bar keeps them all.

## Local tools

**Browser, code, MCP or "other agents" missing on the web host**
Start it with local access: `--Hearth:AllowLocalProcesses=true` (the install scripts do this by default; Docker has it
on).

**"Install browser" / browser won't start**
Click **Install browser** on the Computer page, or choose installed Chrome/Edge. In Docker, make sure `shm_size` is
`1gb`.

**The shortcut to ask about your screen does nothing (Windows)**
Another app may use the same keys. **Settings → Desktop app** says so; choose a different shortcut there. The shortcut
works only while Hearth is running (look for the flame by the clock).

**Windows says Hearth's files are in use (updating or deleting it)**
Closing the window leaves Hearth running. Right-click the flame by the clock and choose **Quit Hearth**, or run
`Hearth.exe --quit`.

**Computer use does nothing on macOS**
Grant **Screen Recording** and **Accessibility** to the app running Hearth (for the service: `dotnet`), then restart
Hearth. Use **📸 Test screenshot**.

**macOS keeps asking for Screen Recording and Accessibility again**
macOS ties the permission to the app's signature. An ad-hoc signed build gets a new one every rebuild: build with
`scripts/build-mac-app.sh`, which signs with your Apple Development certificate so the permission sticks. Also check
which copy of Hearth got your message: the always-on service (`dotnet`) doesn't share the desktop app's permissions.

**Sandbox won't start**
Docker Desktop must be running. The first start builds `hearth-desktop:2`, which takes a few minutes.

**Linked folder in Documents/Desktop/Downloads is empty (macOS)**
Give the app running Hearth access in System Settings → Privacy & Security → Files and Folders (or Full Disk Access).

**Remote computer test fails**
Hearth uses SSH keys only. Check `ssh user@host` works from the same user account without a password prompt.

## Approvals and routines

**A routine ran but skipped a step**
By default, routines don't ask for approval. Set the routine's **When a step needs your OK** to *Ask me*, allow that
area on **Permissions**, or check if **Guard against hidden instructions** blocked it after reading outside content
(the routine's result says so). A routine that asks skips the step when nobody answers in time.

**A routine never posts anything**
Check whether **Stay quiet when there's nothing new** is on: runs that find nothing new post nothing. **▶ Test run**
says so.

**Webhook returns 403**
Wrong or missing `token`. Copy the URL again from the routine, or send `X-Hearth-Token`.

**Webhooks from other machines don't arrive (desktop app)**
The desktop app only accepts webhooks from the same computer. Use the web host.

**Routines didn't run overnight**
The desktop app only runs them while open. Install the background service or Docker.

**A workflow won't run or turn on**
Its **Steps** tab says how many things need fixing and marks each step that has a problem in red: a step without a bot,
an inserted answer from a step that isn't above it, or a skip to a step that isn't later. With an Outlook trigger, every bot and model step must use a local
model, and coding agent steps aren't allowed.

**A workflow run failed or stopped**
Open the run under **Runs**: the failed step shows its error and what it got. Fix the step (it saves by itself), then
**Retry from here**. A run cut off by Hearth closing is marked stopped; retry it the same way.

## Data

**"Couldn't save" in the top bar**
The page says what's wrong, for example a bot with no name, or a workflow turned on with steps to fix. Fix it and it
saves by itself, or click **Try again**.

**I deleted something by mistake**
Restore from a backup (Settings → Backup and restore). Your current data is kept in `hearth-before-restore-…`.
Memories have **Undo** on *What Hearth learned*; skills keep previous versions (↶).

**An update didn't install**
Hearth starts again on the version you had and says why. Common causes: Hearth's folder is read-only (move it to a
folder you own, such as `%LOCALAPPDATA%\Programs\Hearth`), or antivirus held a file (try again). The version before
the update is in `updates\previous` in the data folder.

**Reset Hearth completely**
Stop Hearth and move the [data folder](Admin-Installation-and-Hosting.md#the-data-folder) somewhere else. Hearth
starts fresh with the Welcome wizard.

## Still stuck?

Check the [logs](Admin-Monitoring.md#logs), and click ⏱ under a failing reply to see which step went wrong.

To get help from IT, open **Settings → About and updates → Diagnostics for IT support** and click **Make a report**. It
lists Hearth's version, your system, settings that change how Hearth behaves, model servers and problems from the last
7 days. It leaves out chats, notes, files, memories, passwords and keys, and hides email addresses, file paths, phone
numbers, links, quoted names and key-like text in problem messages. Your account name is taken out of the data folder's
path. Read it, then **Save as a file** or **Copy** it.
