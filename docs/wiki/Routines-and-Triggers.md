# Routines and triggers

A **routine** is a prompt a bot runs on its own: every morning, when a webhook arrives, when a file appears, when a
new email comes in… The result lands in that bot's chat, marked unread, with whatever triggered it attached.

For a job with several stages (sum up, check, ask you, then send), use a [workflow](Workflows.md): it uses the same
triggers.

![A new routine in the bot editor](images/bot-editor-routines.png)

## Making a routine

**Just ask a bot.** Say what you want and when, and it sets the routine up (for itself or a teammate) once you approve
it:

- *"Every weekday at 8, sum up my new email."* (on a schedule)
- *"Whenever my manager emails me, tell me what she needs."* (new Outlook mail matching a search)
- *"15 minutes before each meeting, prep me from the mail about it."* (an Outlook event is coming up)
- *"When a new release appears in this feed…"*, *"when this page changes…"*, *"every time a PDF lands in my
  Downloads folder…"*, and the same for new Gmail, Google Calendar events, Google Sheets and webhooks.

If something it needs isn't set up (Google, Outlook on this PC, a folder that exists), the bot says so instead. A
webhook's address and secret are shown only under the bot's Routines, never in the chat.

Or set it up yourself:

1. **Bots → (a bot) → Edit → Routines → + Add routine**.
2. Give it a **name**, and leave **On** ticked.
3. Tick **Send to chat apps** if you also want the result in Telegram, Discord, Slack, etc.
4. Pick **When** (the trigger) and fill in its details.
5. Write what to do in the prompt box, for example *Search for news about local LLMs from the last day and
   summarize the top 5*. A prompt can also be just a skill: `/daily-briefing`.
6. The bot saves by itself (a new bot needs **Create bot** first). Then **▶ Test run** (or **Check now**) fires it once
   so you can see the result.

Tools that need your approval are **skipped** when a routine runs, because nobody is there to say yes, unless you set
the routine to ask you (below). Allow them on the [Permissions](Admin-Security-and-Permissions.md) page if a routine
should always do them without asking.

## Quiet runs, approvals and hand-offs

Three options under each routine, below its prompt. You can also ask for them when a bot sets up a routine: *"…and
only tell me if there's something new"*, *"…ask me before you send anything"*, *"…then have Mika write it up"*.

- **Stay quiet when there's nothing new.** A run that finds nothing worth telling posts nothing: no chat message,
  no chat-app message and no notification. Good for watches and checks that usually find nothing. **▶ Test run**
  says *Nothing new, so nothing was posted* when that happens. Any tools it used still appear in the audit log.
- **When a step needs your OK.** *Skip that step* (the default) works as before. *Ask me* sends the request to the
  Inbox, your chat apps and your phone, like any approval, and the routine waits up to 1, 4, 12 or 24 hours. With
  no answer in time, the step isn't run and the report says what still needs your OK. While one run waits, that
  routine's next runs wait their turn; other routines run as usual.
- **Then hand the result to.** Another bot gets the result and carries on in its own chat, with your instructions
  (for example *Turn this into a short post for the team channel*). Its answer is the one you hear about; the first
  bot's result stays in its chat. A hand-off is one step and is never handed on again, so routines can't loop.
  Because the result may contain text from the web or an email, anything the next bot would send or change needs
  your OK (or is skipped, per the setting above). A result from a chat with Outlook content is only handed to a bot
  on a local model while [Outlook content stays on local models](Google-Microsoft-and-Email.md).

## Triggers

| Trigger | Fires when | Settings | Where it works |
|---|---|---|---|
| ⏰ **On a schedule** | A time comes round | *Every day at*, *Weekdays at*, *Every week on*, *Every … minutes* | Everywhere |
| 🪝 **Webhook** | Something POSTs to the routine's URL | URL + secret (shown once the bot is saved) | Web host; desktop only from the same computer |
| 📁 **Folder** | A file matching a pattern is added or changed | Folder, pattern | Desktop / web host with local access |
| 📰 **Feed** | A new item appears in an RSS/Atom feed | Feed URL, *check every N min* | Everywhere |
| 🌐 **Page change** | A web page's readable text changes | Page URL, *check every N min* | Everywhere |
| 📊 **A Google Sheet changes** | Rows are added or edited | Spreadsheet, optional range, interval | Needs [Google](Google-Microsoft-and-Email.md) |
| 📧 **New email arrives** | New Gmail messages match a search | Gmail search (e.g. `from:boss is:unread`) | Needs Gmail |
| 📅 **A calendar event is coming up** | N minutes before each event | Minutes before, interval | Needs Calendar |
| 📬 **New mail arrives in Outlook (this PC)** | New mail matching a search (every word must match; default: mail you received) | Search with `mailbox_search` filters, *check every N min* | Windows desktop app, with [Outlook on this PC](Google-Microsoft-and-Email.md#outlook-on-this-pc) on |
| 📅 **An Outlook event is coming up (this PC)** | N minutes before each event in Outlook (classic); declined and canceled ones are skipped | Minutes before, interval | Windows desktop app, with [Outlook on this PC](Google-Microsoft-and-Email.md#outlook-on-this-pc) and its calendar on |

What the bot receives with each trigger:

- **Webhook**: the request body (JSON, text or form).
- **Folder**: new and changed files; PDF, text and code are read and passed along.
- **Feed / Page change**: the new items, or a diff of what changed. The first check only records a baseline, so you
  only hear about *new* things.
- **Sheet**: new and edited rows, with the header row. Example: *"For each new lead, research the company and fill in
  column F."*
- **Email**: sender, subject and text. The first check only notes what's already there.
- **Outlook mail**: up to five new matching emails in full, from the last 3 days, plus a line for each other one. The
  first check only notes what's already there. With **Only local models** on, Outlook triggers run only for a bot on a
  local model, and their results aren't sent to chat apps.
- **Calendar**: the event's title, time, attendees and notes — good for meeting prep.

## Webhooks in detail

After saving, the routine shows its URL with **Copy** and **New secret** buttons. Call it like this:

```bash
curl -X POST "http://your-hearth:5290/hooks/ROUTINE_ID?token=SECRET" \
     -H "Content-Type: application/json" \
     -d '{"event":"deploy finished","status":"ok"}'
```

or send the secret in a header instead of the URL: `X-Hearth-Token: SECRET`. A wrong or missing secret gets
**403**. Webhooks are not behind the web password, so the secret is what protects them; use **New secret** if one
leaks.

Works with GitHub webhooks, Home Assistant automations, IFTTT/Zapier, cron jobs and scripts. The desktop app only
accepts webhooks from the same computer; to receive them from other machines, run the
[web host](Admin-Installation-and-Hosting.md).

## When routines run

Triggers run while Hearth is running. The web host and the background service run them whenever the server is up;
the desktop app only while it's running. On Windows it
[keeps running when you close the window](Tour-of-the-Interface.md#the-flame-by-the-clock-windows-desktop-app), until you
quit it or sign out; on macOS and Linux, closing the window quits. For dependable routines, install Hearth
[as a service or in Docker](Admin-Installation-and-Hosting.md).

Failed routines and triggers show under **Needs you** on the [Inbox overview](Inbox-and-Tasks.md).

## The schedule

**Workflows → Schedule** shows a week at a time: what ran (✓ or ✗; click to open the result) and what's planned, for
every bot's routines and every workflow. Routines that run every few minutes show once a day at the top. Ones that
run when something happens (a webhook, a new file, new mail) are listed under the calendar, and show on it once they
run. Planned times assume Hearth is running then.

## Related

- [Daily](Daily.md): the built-in morning brief, check-ins and heartbeat, which are ready-made routines.
- [Tasks](Inbox-and-Tasks.md#tasks): for long jobs that take many steps, rather than one prompt.
