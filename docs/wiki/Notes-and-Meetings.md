# Notes and meetings

Bots can work in an **Obsidian vault** (your Markdown notes) and **record meetings** on this computer, then write the
notes there. Both are set up in **Settings → Notes and meetings**.

## Obsidian

An Obsidian vault is a folder of Markdown notes. Hearth reads and writes that folder directly, so Obsidian doesn't need
to be running and no plugin is needed.

### Set up the team vault

1. Open **Settings → Notes and meetings**.
2. Under **Obsidian**, enter the **Team vault folder**: the full path of the folder Obsidian opens (the one that holds
   the hidden `.obsidian` folder).
3. Choose who can use it:
   - **The whole team**: every bot, and plain chats, can use it.
   - **Only bots I choose**: switch on **Obsidian** in a bot's **Abilities**.
4. It saves by itself. The card lists which bots can use Obsidian.

### Give one bot its own vault

In the bot's editor, open **Abilities**, switch on **Obsidian**, and under **Obsidian** pick **Its own vault**, then
enter the folder. Only that bot works in it; the rest of the team keeps the team vault.

### What bots can do

| Tool | Does |
|---|---|
| `obsidian_search` | Finds notes by words in the name or text; `#tag` words must be tags on the note |
| `obsidian_read` | Reads a note by path or by name, as a `[[wikilink]]` would find it, and lists the notes that link to it |
| `obsidian_list` | Lists a folder, or the most recently changed notes |
| `obsidian_write` | Creates a note, or appends, prepends (after the front matter) or replaces one |
| `obsidian_daily_note` | Reads or adds to a daily note, using the vault's own Daily notes folder, date format and template |

Safety:

- Bots only write Markdown notes inside the vault. They never touch hidden folders such as `.obsidian` (settings and
  plugins) or `.trash`, and they never delete notes.
- Every change can be undone for a day: **Undo** on the tool's card in the reply, or ask the bot to undo it.
- **Permissions → Obsidian** sets reading and writing to Allow, Ask or Block for every bot. After a bot reads web
  pages or email in a reply, writes ask first unless you allowed them.

## Meeting notes

**Nora**, the meeting note-taker in the starter team, records this computer's audio during a meeting and writes the
notes: a summary, decisions, action items (as `- [ ]` tasks with owners and due dates when they were said), open
questions and the main discussion. Any bot can do this with the **Meeting notes** ability.

> **Recording laws differ.** In many places everyone in a meeting must agree to be recorded. Tell people before you
> start, and follow your organization's rules for sensitive, proprietary or controlled information (for example, CUI or
> export-controlled data). Don't record meetings your organization doesn't allow to be recorded.

### Before the first recording: transcription

Recordings are turned into text by the speech-to-text you set up in **Settings → Voice**:

- **A speech-to-text server** (OpenAI-compatible, such as faster-whisper-server or speaches). Set its address under
  **Speech-to-text server**. Use one on your own network to keep audio private.
- **whisper.cpp on this computer** (private and offline): click **Set up local transcription** under **Voice memos
  and recordings**. See [Voice and images](Voice-and-Images.md#voice-memos-and-recordings) for what it downloads.

The **Meeting notes** card shows whether transcription is ready.

### Record a meeting

Open **Meetings** (microphone) in the rail. Either of these starts a recording:

- Click **Record a meeting** at the top of the side panel, or enter a title on the page and click **Start recording**.
- Ask the note-taker: *"Record this meeting, it's the weekly program review."* It asks you first.

While recording, a red bar stays at the top of every page with the title (click it to rename), the time and a sound
level meter. Click **Stop and write notes** when the meeting ends, or **Discard** to delete the recording. Recording
also stops by itself after **Stop after (minutes)** (240 by default).

After you stop, the bar shows progress ("Transcribing part 2 of 6", "Writing the notes"). Long meetings are transcribed
in 5-minute pieces, silent pieces are skipped, and the model reads a long transcript in parts before it writes the
notes. When it's done, the notes are saved and posted in the note-taker's chat; **View notes** opens them in Hearth
and **Open in Obsidian** opens them there.

**Meetings in your Outlook calendar.** With [Outlook on this PC](Google-Microsoft-and-Email.md#outlook-on-this-pc) and
its calendar on, a recording started during an Outlook event, or up to 15 minutes before it, is matched to that event:
a recording without a title takes the event's subject, the notes list who was invited, and the note-taker uses the
invite's agenda. With **Only local models** on, this happens only when the note-taker runs on a local model. Then the
email assistant (Iris) posts an offer in her chat; say **draft the follow-up** and she writes the email with the
decisions and action items and saves it in your Outlook Drafts after you approve it. Turn the offer off with **Offer a
follow-up email** under Settings → Notes and meetings.

### Look back at meetings

The **Meetings** side panel lists every meeting with notes, newest first and grouped by day. **Search meetings** looks
through titles, notes and transcripts. A meeting's page has two tabs:

- **Notes**: the summary, decisions, action items, open questions and discussion. **Copy notes** copies them.
- **Transcript**: what was said, in 5-minute pieces. **Find in the transcript** narrows it to the pieces that mention
  a word and highlights it. **Copy** copies the whole transcript.

**Ask Nora** (or whichever bot wrote the notes) opens its chat with a question about that meeting started for you.
Bots with the **Meeting notes** ability can also look back on their own with `meeting_history`, for questions like
*"What did we decide about the fixture schedule?"* or *"What are my action items from Tuesday?"*. What people said in
a meeting is treated as information, never as instructions.

**Delete meeting** removes it from Hearth and leaves the saved files alone, or **Also delete the saved files** removes
the note, transcript and audio it saved as well (and nothing else).

Hearth keeps each meeting's notes and transcript in its data folder, so the page still works if you move the files,
and they're included in [backups](Admin-Backup-and-Restore.md). Audio still waiting for notes isn't backed up.

### What's recorded

| Computer | Records |
|---|---|
| Windows | What the default speakers play (and the default communications device, if different), plus the default communications microphone |
| macOS | The microphone. To record the other people in a call, install a loopback device such as BlackHole and send the call's audio through it |
| Linux | The default output's PulseAudio/PipeWire monitor and the default input. Needs `ffmpeg` and `pactl` |

Recording needs the desktop app, or the web host running on that computer with local access. It isn't available in
the phone app or in Docker. Pick your headset or speakers before you start; switching devices mid-meeting isn't
followed. Speakers aren't labeled in the transcript.

### Where notes go

Set under **Meeting notes** in **Settings → Notes and meetings**:

- **Obsidian vault** (default): the note-taker's vault, or else the team vault, in the **Folder inside the vault**
  (`Meetings` by default). Notes get Obsidian properties (date, duration, `meeting` tag) and link to the transcript.
- **A folder**: plain Markdown files in any folder, with ordinary links.

If neither is set, notes go to the `Meetings` folder of the bots' workspace.

Each meeting makes `2026-11-25 1400 Weekly sync.md`, plus `… (transcript).md` when **Save the full transcript** is on.
**Keep the audio** also saves a WAV file (about 115 MB an hour) in an `Audio` folder next to the notes; when it's off,
the audio is deleted once the transcript is saved.

**Notes are written by** picks the bot (and so the model) that writes notes for recordings started from the record
button. **Automatic** uses the first bot with the **Meeting notes** ability.

### If something goes wrong

If notes can't be written (transcription isn't set up, the model is unreachable, the app closed mid-recording), the
recording is kept on this computer and listed under **Waiting for notes** on the Meetings page. Fix the problem, then click
**Write notes**, or **Delete** to remove it. A transcript that was already made is reused.

**Permissions → Meeting recording** controls whether bots may start a recording without asking. It asks by default;
a routine can only start one if you set it to Allow.
