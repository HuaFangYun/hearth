# Documents and files

## Documents (your library)

![Library → Documents](images/documents.png)

Add PDFs, notes and code so bots can search them. Documents are split into passages and indexed with an embedding
model; the **Search my documents** tool finds the relevant parts. Files and the index stay on the computer running
Hearth; only the passages a model reads are sent to it.

### Set up the embedding model

1. On your model server, get an embedding model. With Ollama: `ollama pull nomic-embed-text`.
2. In **Embedding model (on the active server)** enter its name. It saves by itself.

Changing the model means re-adding documents. If no embedding model answers, documents are still searched by keyword.
Claude can't make embeddings: while a Claude server is active, Hearth uses your first local server for them.

### How search works

Each search looks two ways at once: by meaning (with the embedding model, so *holiday* finds a passage about
*vacation*) and by the words themselves (so names, part numbers and exact terms are found even when meaning search
misses them). The two rankings are merged, and passages near the top of both come first.

### Adding documents

- **+ Add documents** — upload files one at a time. They show under **Library**.
- Attach a big file in a chat — it's added here automatically.
- **Linked folders** — a folder on this computer that stays indexed: new and changed files are picked up within
  seconds, deleted ones drop out. Enter the path (e.g. `/Users/you/Projects/notes`) and **Link folder**. Hidden files
  (`.env`, `.git`), dependencies and build output are skipped. **Sync now** re-indexes.
- **Cloud folders** — a Google Drive or OneDrive folder kept searchable the same way. Changes are picked up about
  every hour. Needs Google (Docs & Drive) or Microsoft 365 connected in
  [Settings → Google or Microsoft 365 and Outlook](Google-Microsoft-and-Email.md).

On a Mac, Hearth needs permission for Documents, Desktop and Downloads (System Settings → Privacy & Security) to link
folders there.

**Recent changes by bots** lists files bots changed in linked folders.

To let a bot search documents, turn on its **Documents** ability. By default it searches your whole library; under
**Documents** in the bot's Abilities you can pick only certain documents and linked folders instead (for example, an HR
bot that searches only HR files).

## Files

![Library → Files](images/files.png)

**Library → Files** collects everything bots made: files in the workspace folder and images from chats. Filter them
(by name or folder), preview them, **Download**, **Delete**, or **Open chat** to see where a file came from. **Company
templates** at the top sets the Word and PowerPoint templates bots' files start from (see [Company
templates](#company-templates)).

Word (`.docx`) files preview with their headings, lists, bold and italic, and tables. Excel (`.xlsx`) files show each
sheet's first 200 rows. PowerPoint (`.pptx`) files show each slide's title, text, tables and speaker notes. PDFs show
their text. Previews are read-only and leave out pictures, charts and formatting.

The **workspace folder** is a sandbox bots can read and write with the **Files** ability (`list_files`, `read_file`,
`write_file`, `make_document`, `edit_document`). Browser downloads land in `workspace/downloads`. It's inside Hearth's
data folder.

## Word, Excel, PowerPoint and PDF files

Bots with the **Files** ability make and change real Office files and PDFs on this computer. Nothing is sent to
Microsoft or anywhere else, and no Office license is needed. Ask in plain words, for example:

- "Make a two-page Word memo on the site readiness review, with a cost table."
- "Turn these numbers into an Excel workbook with a total row."
- "Build a 6-slide PowerPoint deck from this report, with speaker notes."
- "Make a PDF of `reports/q3-review.docx`."
- "In the attached deck, change *FY2026* to *FY2027* and delete slide 4."

| Kind | What a bot can make | What a bot can change |
|---|---|---|
| Word (`.docx`) | Headings, paragraphs, **bold**/*italic*, links, bullet, numbered and check lists, quotes, code, tables with a repeating header row, pictures, page breaks. Letter size, 1" margins, page numbers. | Replace text (including headers and footers); add content at the end in the file's own styles. |
| Excel (`.xlsx`) | A sheet per table. Numbers, dollar amounts, percents, dates and TRUE/FALSE become real values; `=SUM(B2:B9)` becomes a formula; codes with leading zeros stay as typed. Bold, frozen header row with filters; *Total* rows are bold. | Write cells from a starting cell; add rows under the last row; add a sheet; replace text. |
| PowerPoint (`.pptx`) | 16:9 slides: a title slide, a slide per heading, bullets, tables, pictures, speaker notes (lines after *Notes:*). Long text and tables continue on extra slides. | Replace text (slides and notes); add slides in the deck's own layouts; delete a slide. |
| PDF | The same content as Word, with bookmarks for headings and clickable links. A table wider than 6 columns turns the pages sideways (landscape). | Add pages at the end. To change text, convert it to Word, edit, then make the PDF again. |

Good to know:

- **Where files go.** Files are saved in the workspace and show under the bot's reply with **Preview** (opens Library → Files)
  and **Download**. In chat apps (Telegram, Discord, Slack, Signal, iMessage) the file comes back as an attachment, up to 20 MB.
- **Converting.** A bot can make one kind from another: a deck to a Word handout, a PDF's text to Word, a CSV to a
  workbook, a workbook to a PDF. Pictures aren't carried over from Word or PowerPoint files, and a PDF's layout isn't kept.
- **Pictures** must be PNG or JPEG files in the workspace (for example a chart a bot made with Python). Pictures from the
  web aren't fetched.
- **Attachments.** Attach a `.docx`, `.xlsx`, `.pptx` or `.pdf` file in a chat (or send one in a chat app) and a copy is kept
  in `workspace/attachments` so the bot can edit it. Temporary chats don't keep copies.
- **Undo.** **Undo** on the reply puts back the file as it was (or removes a new one), unless it changed again since.
- **Marking.** If a marking banner such as CUI is set (Settings or `HEARTH_MARKING`), it's printed at the top and bottom of
  every page, slide and printed sheet. Marking a file doesn't make it safe to share; follow your organization's rules.
- **Fonts.** Files made without a template use Calibri; PDFs use Helvetica, so a few symbols are swapped for plain text
  (→ becomes ->).
- **Reviewing changes.** With **Review changes to files** on (Settings → Permissions), you see what will change in a file
  before it's saved (see [Review changes to files](Admin-Security-and-Permissions.md#review-changes-to-files)).
- **Not included:** charts drawn inside Excel or PowerPoint, tracked changes, comments, and editing existing slide layouts.

## Company templates

Word and PowerPoint files can start from your organization's template, so they carry its letterhead, styles, fonts,
headers, footers, logo and slide layouts.

- **Add one:** in **Library → Files**, click **Add a template…** under **Company templates** and pick a Word template or
  document (`.dotx`, `.docx`) or a PowerPoint template or deck (`.potx`, `.pptx`), up to 30 MB. It's saved in the
  workspace's `templates` folder and becomes the default for its kind. Hearth makes a short sample from it first, so a
  file that won't work is refused right away.
- **Use a file already in the workspace:** select it and click **Use as the company Word template** (or PowerPoint).
- **Clear** goes back to Hearth's own look.

Which template a new file uses (the first that applies):

1. The one asked for in the chat, for example "use the proposal template". It's looked up in the workspace and its
   `templates` folder. Asking for "none" gives Hearth's own look.
2. The template of the chat's [program workspace](Chatting.md#program-workspaces).
3. The company default.
4. Hearth's own look.

**Word templates.** The content goes where the template has a paragraph that says only `{{content}}`. Without one, the
template's body text is replaced and its headers, footers, styles and page setup are kept; to keep a cover page, put
`{{content}}` after it. `{{title}}`, `{{date}}` (for example December 20, 2026) and `{{marking}}` are filled in anywhere,
headers and footers included. If a marking is set, it's added to the top of each header and the bottom of each footer
that doesn't already show it.

**PowerPoint templates.** The template's slide master, theme and logo are used, with its Title Slide, Title and Content,
Section Header and Title Only layouts. The template's own sample slides are left out.

Good to know:

- Templates with macros (`.dotm`, `.docm`, `.potm`, `.pptm`) and slide shows (`.ppsx`) aren't used.
- The link from a Word file to the template it came from is removed, so Word doesn't reach for that path when the file opens.
- Excel and PDF files don't use templates.
- If a template file is deleted or moved, Hearth's own look is used and the bot says so.
