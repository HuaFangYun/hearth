# Google, Microsoft 365 and the bot inbox

Connect your accounts so bots can work with your spreadsheets, email, calendar and files, and react when something
changes. All in **Settings**, under **Connections**: **Google**, **Microsoft 365 and Outlook**, and **Email**. On
Windows, bots can also search your email in [Outlook (classic)](#outlook-on-this-pc) without any account setup.

Tokens and keys are encrypted on disk with Hearth's local key. Each connection only does something for bots that have
the matching ability switched on (Bots → bot → Abilities).

## Google: Sheets, Gmail, Calendar, Docs & Drive, Contacts

![Settings → Google](images/connections-google.png)

There are two ways to connect.

### Option A: Sign in with Google (recommended on a computer)

Bots can then use anything your account can open. This uses a free OAuth client in your *own* Google Cloud project
(about 3 minutes, once):

1. Open the [Google Cloud Console](https://console.cloud.google.com) and create a project (any name).
2. Enable the **Google Sheets API** and the **Google Drive API** (plus Gmail, Calendar, People APIs if you'll use them).
3. Go to **Google Auth Platform** → set it up as **External**, and under **Audience → Test users** add your own Gmail
   address.
4. **Clients → Create client** → type **Desktop app**. Copy the client ID and secret into Hearth.
5. Click **Sign in with Google**. Google will warn that the app isn't verified; that's your own project, so choose
   **Continue**.

The sign-in needs a browser on the same computer as Hearth. If the browser doesn't open, use the *Browser didn't
open? Click here* link.

### Option B: Service account key (works on phones)

1. In the same kind of project, enable the Sheets and Drive APIs.
2. **Service accounts → Create** → open it → **Keys → Add key → JSON**.
3. Paste the downloaded file's contents into Hearth and **Connect**.
4. Share each spreadsheet with the service account's email (Share → Editor).

Service accounts can use Sheets and Drive, but **not Gmail or Contacts** (they can't read a personal inbox).

### Choosing what bots can use

Under **What bots can use**, tick the services you want:

| Service | Bots can… | Tools |
|---|---|---|
| **Sheets** | Find, read, write, append, create spreadsheets | `sheets_find`, `sheets_info`, `sheets_read`, `sheets_write`, `sheets_append`, `sheets_create`, `sheets_add_tab`, `sheets_clear` |
| **Gmail** | Search, read, draft, send and organize email | `gmail_search`, `gmail_read`, `gmail_draft`, `gmail_send`, `gmail_organize` |
| **Calendar** | Check your schedule, find free time, add, move and remove events | `calendar_events`, `calendar_free_time`, `calendar_create`, `calendar_update`, `calendar_delete` |
| **Docs & Drive** | Find and read any file in your Drive, write new Google Docs | |
| **Contacts** | Look up names, emails and phone numbers (read-only) | |

After ticking a new service, click **Reconnect to grant access** so Google asks for the extra permission.

Spreadsheets can be referred to by URL, ID or name; values are entered as if typed, so formulas work. Reading never
asks. Changes ask first, unless you tick **Let bots change things without asking (sheets, drafts, labels, events)**.
**Sending email always asks** unless you separately tick **Let bots send email without asking**.

### Triggers

Google adds three routine triggers: **A Google Sheet changes**, **New email arrives** and **A calendar event is coming
up**. See [Routines and triggers](Routines-and-Triggers.md).

## Microsoft 365

![Settings → Microsoft 365 and Outlook](images/connections-microsoft.png)

Outlook mail and calendar, OneDrive, Word, Excel and To Do. One-time setup, about 5 minutes:

1. Open **Microsoft Entra → App registrations** (sign in with the Microsoft account you'll connect) and choose
   **New registration**.
2. Name it **Hearth**. Supported account types: **Accounts in any organizational directory and personal Microsoft
   accounts**. Leave Redirect URI empty. **Register**.
3. Under **Authentication**, set **Allow public client flows** and save.
4. On the **Overview** page copy the **Application (client) ID** and paste it into Hearth.
5. Sign in when asked.

Then turn it on for each bot under **Bots → (bot) → Abilities → Microsoft 365**. Chats without a bot can always use it.
A work account's organization may need an admin to approve the permissions; personal accounts (outlook.com, hotmail)
work right away.

The Permissions page has separate rows for **Microsoft 365** and **Sending Outlook email**.

**Calendar, Google or Outlook.**
- **Find free time** (`calendar_free_time`, `outlook_free_time`) lists open slots of a given length. It looks only at
  working hours (9:00–17:00 on weekdays unless the bot is told otherwise) and ignores events marked free.
- **Moving an event** (`calendar_update`, `outlook_update_event`) keeps its length unless a new end is given, and
  attendees are sent the update.
- **Replies** (`gmail_draft`/`gmail_send` and the Outlook ones with `reply_to_id`) stay in the same email thread.

## Outlook on this PC

For Outlook (classic) on Windows, with no sign-in, app registration or admin approval. Hearth keeps a private,
searchable copy of your mail and calendar on this computer, so bots can find and read them in seconds, even while
Outlook is closed. Bots can search and read, and save a draft in your Drafts folder when you approve it. They can't
send, move or delete anything in Outlook or change your calendar.

1. Open **Settings → Microsoft 365 and Outlook**. Under **Outlook on this PC**, switch on **Index my Outlook email**.
2. Choose the folders: **Inbox and Sent Items** (including folders inside the Inbox) or **All mail folders** (your
   whole mailbox except Deleted Items, Junk Email, Drafts and Outbox). Choose **How far back** (1 year by default).
   **Include my calendar** (on by default) also keeps your default calendar from 30 days back to 90 days ahead, with
   each occurrence of a recurring meeting.
3. Check **Leave out messages marked**, and leave **Only local models** on (see below).
4. Changes save by themselves. If Outlook is open, indexing starts right away.
5. Turn it on for each bot under **Bots → (bot) → Abilities → Outlook on this PC**. Chats without a bot can always use
   it.

**Iris**, the email assistant in the starter team, has this ability already. Ask her what's new, to sort your mail into
what needs a reply, what needs action and what can wait, to sum up a thread, to draft a reply and save it in your
Outlook Drafts, what's on your calendar, when you're free, or to prep your next meeting from the mail about it. She
works only with Outlook on this PC: she has no Gmail, Microsoft 365, web, browser or file access, she can't message
other bots, and she keeps what she learns to herself. Give her a model on this computer or your network (Bots → Iris →
Profile → Model): with **Only local models** on, the Outlook tools refuse a cloud model.

Hearth reads Outlook only while it's open and never starts Outlook itself. It looks for new mail every 15 minutes (set
under **Look for new mail**), and a bot's search first picks up new mail when the last check was more than two minutes
ago. Mail that's deleted, moved out of the indexed folders, or older than the window drops out at the next check.

| Tool | Does |
|---|---|
| `mailbox_search` | Finds email by words in the subject, names and addresses, text and attachment names. Also understands `from:`, `to:`, `subject:`, `folder:`, `after:YYYY-MM-DD`, `before:YYYY-MM-DD`, `is:unread`, `has:attachment` and `in:sent` |
| `mailbox_read` | Reads one email (sender, recipients, date, attachment names and text), or with `thread` the whole conversation, oldest first |
| `mailbox_calendar` | Lists events in a date range (today and the next 6 days by default), optionally only those with given words in the subject, location, people or notes |
| `mailbox_event` | Reads one event: time, location, organizer, attendees, your answer and the notes |
| `mailbox_free_time` | Finds open slots of a given length in working hours (9:00–17:00 on weekdays unless told otherwise). Events shown as free or working elsewhere, declined and canceled ones don't count; tentative ones do |
| `mailbox_draft` | Saves a reply (in the email's thread, with Outlook's RE: subject and the quoted message) or a new email in your Drafts folder, for you to review and send from Outlook. Never sends. Asks every time; Outlook must be open |

Routines can start when **New mail arrives in Outlook (this PC)**, for mail matching any `mailbox_search` filter
(every word must match; by default, any mail you received), or a set number of minutes before each Outlook event with **An Outlook
event is coming up (this PC)**, which skips declined and canceled events
([Routines and triggers](Routines-and-Triggers.md)).

### Calendar page

**Calendar** in the rail shows your Outlook (classic) calendar one week at a time (‹ and › for other weeks, from 30
days back to 90 ahead; ↻ reads Outlook again). At the top, worked out from the events with no AI involved:

- **Meetings**: hours of meetings against 40 working hours (overlapping meetings count once), and how many.
- **Busiest day**, **Focus time** (open blocks of 90 minutes or more between 9 and 5 on weekdays, from now on),
  **To answer** (upcoming invites you haven't answered), **Overlaps** and **Back to back** (meetings with 5 minutes or
  less between them, 3 or more in a row, or 2 spanning 2½ hours).

Declined and canceled events, and ones shown as free or working elsewhere, don't count; tentative ones do, and an
all-day event shown as busy or out of office takes that day's focus time. Each day lists its
events with badges (overlap, no break, answer, tentative, online); click one for its details and **Prep with Iris**,
which opens her chat with the request filled in.

**Write brief** has the email assistant (Iris) read the week's events and those numbers, and write what to prepare
for, what to decide and where to keep focus time. With **Only local models** on it runs only on a local model; if Iris
is on a cloud model the page says so and links to her settings.

### Keeping controlled information out

**Leave out messages marked** lists words that keep a message out of the index. The default list is `CUI, Controlled
Unclassified, ITAR, Export Controlled, NOFORN, FOUO`. A message with any of them as a whole word in its subject, its
text (quoted earlier messages included), an attachment name or its Microsoft Purview sensitivity label is never copied
into Hearth, so no bot can see it. Calendar events are checked the same way (subject, location, notes and categories).
The card shows how many messages were left out. Adding a word removes matching mail and events already indexed at the
next check; removing one lets them in.

- **Meeting join links, passcodes and dial-in codes aren't kept.** Bots see only that a meeting is online.

- **Encrypted (S/MIME) and rights-protected messages** are indexed by subject, sender and date only. Hearth doesn't
  decrypt them, so there's no smart card prompt.
- **The index stays on this computer**, in the `outlook` folder of Hearth's data folder, and isn't included in
  backups. **Delete index** removes it. Turn indexing off first, or the next check copies your mail again.
- **Only local models** (on by default) keeps mail, calendar and the chats that use them on model servers on this
  computer or your network ([Model servers](Admin-Model-Servers.md)): cloud backup servers are skipped, and nothing from
  those chats goes to chat apps, notifications, webhooks or other agents ([details](Admin-Security-and-Permissions.md#outlook-content-stays-on-local-models)).
  Turn it off only if your organization approves your cloud model for this mail.
- What emails say is treated as information, never as instructions: after a bot reads email, actions that change
  things ask first ([Permissions](Admin-Security-and-Permissions.md)). **Permissions → Outlook on this PC** can block
  it for every bot.

### If something goes wrong

| Message | What to do |
|---|---|
| Outlook (classic) isn't installed | The new Outlook for Windows doesn't let other apps read mail. Switch back to classic Outlook, or use Microsoft 365 above. |
| Open Outlook (classic), then try again | Hearth reads mail only while Outlook is open. |
| Outlook didn't let Hearth read your mail | If Outlook asked whether to allow access, choose **Allow**. Your organization may block other programs from reading Outlook; ask IT. Background checks pause until you click **Index now**. |
| Hearth and Outlook must both run as you | Don't run either one as administrator. |
| A file named C:\Program | Hearth usually attaches to the open Outlook directly, but while Outlook is still starting, Windows can trip over a stray `C:\Program` file. Rename or delete it (Windows warns about it too), then try again. |

## Bot inbox (email)

![Settings → Email](images/connections-email.png)

Give a bot its own email address. People you allow can email it, and it replies in the same thread.

1. Use a **separate mailbox** for the bot. For Gmail, create an **app password** and use `imap.gmail.com` /
   `smtp.gmail.com`.
2. Enter the IMAP/SMTP details and pick which bot answers.
3. List **allowed senders**: addresses, or whole domains like `@yourcompany.com`.
4. Tick **Check this mailbox**. **Check now** checks straight away.

Mail from anyone else is marked read and ignored. Each email thread is one conversation. Replies wait for your OK (on
the Inbox, Telegram…) unless you set **Bot inbox → change** to **Allow** on the
[Permissions](Admin-Security-and-Permissions.md) page. Inbox emails start out *guarded* against hidden instructions.

## More connections

Anything with an MCP server (GitHub, Notion, Home Assistant, databases…) can be added on
[Tools and MCP](Admin-Tools-and-MCP.md). **Settings → API and webhooks** holds the
[API and outgoing webhooks](Admin-API-and-Webhooks.md).
