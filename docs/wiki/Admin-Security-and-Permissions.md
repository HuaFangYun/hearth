# Security, accounts and permissions

Hearth can send email, change files, run code and drive a browser. This page covers who can sign in, what bots may do
without asking, and how secrets are protected.

## Who can reach Hearth

| Setup | Who can connect |
|---|---|
| Service installed **without** a password | Only this computer (listens on 127.0.0.1) |
| Service installed **with** `HEARTH_PASSWORD` | Any device on your network, after signing in (listens on 0.0.0.0) |
| Docker | Anyone who can reach port 8080; **always set `HEARTH_PASSWORD`** |
| Tailscale (`tailscale serve`) | Only your own devices on your tailnet, over HTTPS |

**Settings → Phone and remote access** warns in red if Hearth is reachable from your network without a password.

### No sign-in on the server's own computer

When sign-in is set up (any of the ways below), a browser on the computer running Hearth goes straight in, as the owner
when there are separate accounts. Phones and other computers still sign in. `/login` on that computer says so and links
back to Hearth; anyone can still sign in there as someone else.

A request counts as coming from that computer only when all of these hold:

- It comes from the computer's own address (`127.0.0.1` or `::1`), at `http://localhost:…` or `http://127.0.0.1:…`.
- It didn't come through a proxy or tunnel on that computer. Cloudflare, Tailscale, nginx and Caddy add headers such as
  `X-Forwarded-For`, and anything with them signs in.
- It isn't another website, open in that computer's browser, reaching in.

In Docker, requests come from the Docker network rather than the computer's own address, so everyone signs in.

To ask for sign-in on that computer too (for example a server several people log on to), set
`Hearth:SignInOnThisComputer` to `true` (env `Hearth__SignInOnThisComputer=true`) and restart Hearth.

### Behind a reverse proxy

A reverse proxy (Caddy, nginx, IIS) adds HTTPS and tells Hearth who is connecting and how. Hearth believes a proxy on
its own computer. For one anywhere else, list its address in `Hearth:TrustedProxies` (env `Hearth__TrustedProxies`):
addresses or networks, separated by commas, for example `10.0.0.5, 10.0.8.0/24`. In a container, `docker` means the
container's own networks, which `docker-compose.https.yml` sets for you.

List only proxies you run: Hearth takes a listed one's word for each visitor's address and for HTTPS. If they aren't listed,
sign-in cookies aren't marked HTTPS-only. A value Hearth can't read stops it from starting, rather than being ignored.

### Single password

Set `Hearth:Password` (env `Hearth__Password`, or `HEARTH_PASSWORD` for the install scripts and Docker). Everyone signs
in with the same password at `/login`; `/signout` signs out. Two endpoints stay open on purpose:

- `GET /health` — status for uptime monitors (no chat data).
- `POST /hooks/{id}` — webhook triggers, each protected by its own secret.

### Separate accounts (households)

![Settings → Accounts](images/settings-accounts.png)

**Settings → Accounts** (web host only) gives each person their own Hearth: their own bots, chats, memories,
documents, people notes, Google/Microsoft connections, routines and Telegram, all separate. Everyone signs in with
their name and password, or with Microsoft when [Microsoft sign-in](#sign-in-with-microsoft-entra-id) is set up.

1. Enter **your name** and a **password** (8+ characters) and click **Turn on separate accounts**. Everything that's in
   Hearth now becomes *your* account.
2. **Add someone** → name and password → **Add account**. They start with the default team of bots and the starter
   skills, and connect their own Google, Microsoft and chat apps. Use a different Telegram bot for each person. With
   Microsoft sign-in set up, you can give a Microsoft sign-in address instead of (or as well as) a password.
3. Manage accounts here: **Change password**, **Microsoft sign-in** (link or change the address), **Can use this
   computer**, and the bin to remove an account.

**Model servers are shared**: they're set up once, in your account, and everyone uses them.

**Turn off separate accounts** returns to a single Hearth: everyone else loses access until accounts are turned on
again (their data is kept, and they keep their passwords).

### Sign in with Microsoft (Entra ID)

![The sign-in page with Microsoft sign-in set up](images/sign-in.png)

For a Hearth web server shared at work, people can sign in with their Microsoft work account. It works with separate
accounts or a single Hearth, alongside Hearth's own passwords or instead of them. Web host only.

1. In the [Microsoft Entra admin center](https://entra.microsoft.com), open **App registrations → New registration**.
   Name it *Hearth*, choose **Accounts in this organizational directory only**, and add a **Web** redirect URI:
   `https://<your Hearth address>/signin-oidc`.
2. Under **Certificates & secrets**, add a **client secret** and copy its value.
3. Give Hearth these settings (in `appsettings.json` under `Hearth:Microsoft`, or as environment variables such as
   `Hearth__Microsoft__TenantId`), then restart it:

| Setting | Value |
|---|---|
| `Hearth:Microsoft:TenantId` | Your directory (tenant) ID or primary domain. `common`, `organizations` and `consumers` are refused, so only your organization can sign in. |
| `Hearth:Microsoft:ClientId` | The registration's **Application (client) ID** |
| `Hearth:Microsoft:ClientSecret` | The client secret |
| `Hearth:Microsoft:AllowedUsers` | Separate accounts off only: the sign-in addresses let in, separated by commas |
| `Hearth:Microsoft:PasswordSignIn` | `false` turns Hearth's own passwords off, so Microsoft is the only way in |

The sign-in page then shows **Sign in with Microsoft**. Who gets in:

- **Separate accounts on**: link each account to its sign-in address with **Microsoft sign-in** on its row in
  **Settings → Accounts**. The first sign-in ties the account to that Microsoft account, so renaming someone in your
  directory doesn't hand their Hearth to someone else. Changing the address in Hearth undoes the tie.
- **Separate accounts off**: only the addresses in `AllowedUsers`. While it's empty, nobody can sign in with Microsoft
  (Hearth logs a warning). For more than a few people, turn on separate accounts instead.
- Access is checked again on every request, so removing an account or an address takes effect at once.

Good to know:

- A Microsoft sign-in lasts 12 hours. **Sign out** ends the Hearth session, not the Microsoft one.
- Hearth asks Microsoft only for the person's name and sign-in address (`openid` and `profile`), not for mail or
  files. Connecting Microsoft 365 for bots is separate (**Settings → Microsoft 365 and Outlook**).
- Microsoft accepts plain `http` redirect addresses only for `localhost`, so serve Hearth over HTTPS. Run the HTTPS
  proxy on the same computer (for example `tailscale serve`): Hearth trusts forwarded headers from this computer, and from [proxies you list](#behind-a-reverse-proxy).
- A setup that can't work (a missing value, `common`, or a malformed tenant) stops Hearth from starting, so the server
  is never left open by mistake.
- Before setting `PasswordSignIn` to `false`, link the owner's Microsoft address, or the owner can't sign in (Hearth
  logs a warning).
- `/health` and the `/hooks/…` webhooks stay open, as with passwords.

### Single sign-on with other providers

Hearth can send people to your company's identity provider (Keycloak, Okta, Authentik…) instead of asking for a
password. For Microsoft Entra ID, use [Sign in with Microsoft](#sign-in-with-microsoft-entra-id) instead: it accepts
only your organization's accounts, and you choose which address each account uses.

Register a client with the redirect URI `https://<hearth>/login/sso/callback`, then set:

```bash
Hearth__Oidc__Authority=https://idp.example.com/realms/company
Hearth__Oidc__ClientId=hearth
Hearth__Oidc__ClientSecret=…            # for a confidential client
Hearth__Oidc__OwnerUser=alice           # the provider user name of Hearth's owner
Hearth__Oidc__DisplayName="Company sign-in"
Hearth__Oidc__AutoCreateAccounts=true   # false: only people the owner added may sign in
```

The sign-in page then shows **Sign in with Company sign-in**. Each person gets their own Hearth account (as in
*Separate accounts*), linked to their identity, so they see only their own bots, chats and memories. With single sign-on
alone, nobody can use Hearth until the owner has signed in; the owner's first sign-in turns accounts on and keeps the existing data as theirs. People
added this way have no Hearth password (the owner can set one) and no computer access unless the owner allows it. An
existing account with the same name is linked on its first single sign-on.

Good to know:

- A single sign-on lasts 30 days. **Sign out** ends the Hearth session, not the provider's.
- The first single sign-on links an existing account with the same name, and with `AutoCreateAccounts` on (the
  default) anyone your provider lets in gets an account. Set `AutoCreateAccounts=false` unless every person the
  provider admits should use Hearth, and make sure people can't choose their own provider user name.
- It works alongside Microsoft sign-in and Hearth's own passwords. With both sign-ins set up, turn on separate
  accounts first.

## Permissions (what bots may do)

![Settings → Permissions](images/permissions.png)

**Settings → Permissions** is one page that decides what every bot may do, per area, separately for **Reading** and
**Changing things**:

| Choice | Meaning |
|---|---|
| **Default** | Each feature's own setting: reading runs, changes ask. Each bot's ability switches still apply on top. |
| **Allow** | Runs without asking. |
| **Ask** | Waits for your OK: in the chat, on the Inbox, or in a chat app. |
| **Block** | The tool is hidden from bots entirely. |

Areas include: Web, Browser, Your computer, Workspace files, Code, Google Sheets, Gmail, Sending email, Calendar,
Microsoft 365, Sending Outlook email, Outlook on this PC, Google Docs & Drive, Contacts, Documents, Obsidian, Meeting
recording, Memory, Teamwork, Skills, Remote computers, Bot inbox, and one row per MCP server.

Buttons at the bottom:

- **Careful preset: ask before every change** — sets everything that changes things to Ask.
- **Reset all to Default**.

### Always allowed

When you click **Always allow** on an approval, it's listed here ("*bot* may run *tool* without asking"). **Ask again**
takes it back. Phone calls and saving drafts in Outlook on this PC never offer **Always allow** or **Allow for this
request**; set the area itself to Allow above if a routine needs it.

**Allow for this request** is the narrower choice: the tool runs without asking only until the current reply ends. It
doesn't cover a call held because the bot read untrusted content (web pages, email) after you said yes. Every call it
lets through is written to the activity log ("Allowed earlier for this request").

### Outlook content stays on local models

With **Only local models** on (Settings → Microsoft 365 and Outlook → Outlook on this PC, the default), a chat that
has used mail or calendar from Outlook on this PC is marked 🔒 and:

- uses only model servers on this computer or your network, for every reply, title, summary and check (cloud backup
  servers are skipped; if none is local, the reply stops with an explanation);
- passes the mark on to any bot it messages, helper it starts or task it creates, and back to a bot that asked it;
- doesn't hand work to [other agents](Other-Agents.md) (Claude Code, Copilot and the rest run on their own vendors'
  models) or send them follow-ups;
- isn't sent to chat apps, phone notifications or webhooks (they get a note to open Hearth instead), including the
  details of approvals it asks for, and stays out of chat search;
- teaches Hearth nothing automatically (memories, people notes, skills), and facts saved in it stay with the bot.

The Outlook tools refuse a bot on a cloud model, routines and [workflows](Workflows.md) with Outlook triggers fail with
a clear message (a workflow can't be turned on while a step would send Outlook content to a cloud model or an agent),
and the tools can't be called from scripts (the sandbox can reach the internet). A mark stays on the chat; start a new chat
to leave it behind.

Not covered: what a local model chooses to send through other tools it has (web search, browser, MCP servers, other
AI agents), and
backups to a folder you choose (chats are included; the Outlook index isn't). Turn off abilities an email bot doesn't
need; Iris has none of them.

### Pictures of your screen stay on local models

With **Only local models** on (Settings → Desktop app, the default), a chat with a picture taken by
[Ask about your screen](Chatting.md#ask-about-your-screen) is marked 🔒 and follows the same rules: local model servers
only, nothing sent to other agents, chat apps, notifications or webhooks, no chat search, and nothing learned
automatically. Other chats can't read it, and routines and other bots' messages never land in it. The same limits apply:
a local model's other tools, and backups to a folder you choose, aren't covered.

Hearth doesn't check the picture for CUI, ITAR or other markings. Turn this off only if your screen never shows
controlled information, or your cloud service is approved for it.

### What bots did (audit log)

Every tool call is logged. Filter by bot (or *Hearth (no bot)*), by text, and by **Today / 7 days / 30 days**.

### Routines and tasks

Routines and tasks run with nobody watching, so anything set to Ask is **skipped** (and they say so). A routine can
instead ask you and wait up to a day (**When a step needs your OK**); without an answer in time, the step is skipped.
Allow an area explicitly if a routine must always do it.

## Guard against hidden instructions

**On by default.** Web pages, emails, shared files and other bots' replies can contain text written to steer an AI
("prompt injection"). Hearth labels that content as information, not instructions. Once a run has read such content,
anything that changes things (sending, writing, running code or remote commands, saving memories or skills) **asks you
first, with the reason shown**, even where it normally wouldn't.

- Areas you set to **Allow** still run.
- Routines and tasks with no one to ask skip those actions.
- Inbox emails and event-triggered routines start out guarded.

## Review changes to files

**Off by default.** Turn on **Review changes to files** (Settings → Permissions) and, before a bot in a chat changes a
file that's already in the workspace, Hearth shows what will change and waits for you, even where files may change
without asking. It covers text files (`write_file`) and Word, Excel, PowerPoint and PDF files (`edit_document`, and
`make_document` over an existing file).

- The approval card shows each change: the lines removed, the lines added and a little of the text around them. Screen
  readers hear "Removed" and "Added" before each line.
- **Text files:** clear a change to leave it out; **Allow 3 of 5 changes** saves only the ones kept. If the file changed
  after you looked, nothing is saved and the bot is told to read it again.
- **Word, Excel, PowerPoint and PDF files:** the change is shown as the file's text before and after, and you allow or
  deny it as a whole.
- The same review shows on the **Inbox**. Chat apps (Telegram, Discord, Slack) get a short summary; picking single
  changes is done in Hearth.
- Routines and tasks aren't held up by it. When a card shows only because of this setting, **Always allow** and
  **Allow for this request** aren't offered.
- Even with this off, any approval card for these tools shows the changes.

## Marking banner

**Settings → Appearance → Marking banner** shows a marking, for example *CUI*, in a colored bar across the top of every
page: green, purple, blue, red, orange or yellow. Chats copied with **Copy chat as Markdown** get the marking at the top
and bottom. Leave the text empty for no banner.

IT can set the banner with environment variables on the computer or server that runs Hearth. Then it can't be changed
in the app.

| Variable | Meaning |
|---|---|
| `HEARTH_MARKING` | The banner text, for example `CUI` |
| `HEARTH_MARKING_COLOR` | `green` (the default), `purple`, `blue`, `red`, `orange` or `yellow` |

The banner is a label only: it doesn't check content or limit where content goes. For that, use
[Permissions](#permissions-what-bots-may-do) and the local-model rules for
[Outlook](#outlook-content-stays-on-local-models) and
[pictures of your screen](#pictures-of-your-screen-stay-on-local-models).

## Secrets

- **Encrypted at rest** with a local key (`vault.key` in the data folder, owner-only permissions): model-server API
  keys, MCP environment values and headers in `settings.json`, chat-app tokens, Google and Microsoft credentials, the
  ntfy token, and saved logins.
- **Saved logins** (Computer page): bots sign in with `browser_fill_login` or `desktop_type_login` without the
  password ever reaching the model or the chat. Encrypted with AES-GCM. This keeps them out of chats and logs, but
  doesn't protect them from someone who can read your user account's files.
- **Backups contain your keys**. Store them somewhere private.
- The bot browser can type into password fields. Turn on **Protect password and payment fields** to block that.

## Other safety rails

- Bots can't loop forever: at most 8 bot replies per message (`MaxBotHops`), two per bot; tasks have a cycle budget;
  code sessions max 60 tool rounds per reply.
- File tools are sandboxed to the workspace or project folder (symbolic links can't escape).
- Model output: raw HTML and non-web links are not rendered; `html`/`svg` previews run sandboxed.
- Skill imports are scanned for risky content and wait for review.
- Computer use has a fail-safe: move the mouse to the top-left corner and the next action is refused.
- Phone calls only from numbers you list.
- Chat apps only answer paired chats.

## Checklist for a new install

1. Set a password, or use Tailscale, before exposing Hearth beyond this computer.
2. Review **Permissions**; consider the **Careful** preset at first.
3. Leave **Guard against hidden instructions** on.
4. Turn off bot abilities you don't need.
5. Set up a [daily backup](Admin-Backup-and-Restore.md) and keep it private.
6. Turn on [phone notifications](Phone-and-Notifications.md#phone-notifications-ntfy) so approvals reach you.
