# Workflows

A **workflow** runs steps in order, top to bottom, and each step can use what came before. Use one when a job has
stages: sum up new mail, check whether it's urgent, ask you, then post it. For a single prompt on a schedule, a
[routine](Routines-and-Triggers.md) is simpler.

**Workflows** has its own place in the left bar. A workflow doesn't belong to a bot: you pick a bot for each step that
needs one, so one workflow can use several bots, or none.

## Making a workflow

Click **＋ New workflow**, then pick how to start:

- **Describe it, and a bot drafts it.** For example: *"Every weekday at 8, sum up new items in my news feed and post
  the important ones in Writer's chat."* Hearth opens the bot's chat with your request ready to send. The bot saves
  the workflow **turned off** and marks it as its draft. A draft with problems isn't saved; the bot gets the list and
  tries again.
- **A template**: Sort and share, Morning brief, Draft a reply, Research then write, or Fix it with a coding agent
  (where coding agents are available). Templates are saved turned off.
- **Start from scratch**: an empty workflow with one step.

Then:

1. Give it a **name**.
2. Click the **Starts** card to choose when it runs: when you click **Run now**, or any routine trigger (schedule,
   webhook, folder, feed, page change, Google Sheet, Gmail, Google Calendar, or Outlook mail and events on this PC).
3. Click a step to edit it, and **Done** to close it. Use the **＋** between steps to add one there, or **Add a step**
   at the end. **Up**, **Down** and **Remove** are at the bottom of an open step.
4. A workflow started from scratch needs **Create workflow** once. After that, and for templates and drafts, changes
   save by themselves; the top bar shows *Saving…* and *Saved*. The top of the page says how many things need fixing,
   and each step with a problem is marked in red. It can't run or be turned on until they're fixed.
5. Try it with **Run now** (the main button at the top), then turn it **On** so its trigger starts it. A workflow that
   runs only by hand has no switch.

## Steps

The editor shows the steps top to bottom, from **Starts** to **Finished**. Each card says in one line what the step
does. Checks and **Ask me first** steps also show what happens on yes and on no, and a step that can be skipped to says
which step skips there.

| Step | What it does | Its answer |
|---|---|---|
| 🤖 Ask a bot | A bot does the step with its own tools, skills and memory. | The bot's reply |
| ✨ Ask the model | A quick answer from your main model, with no tools. Good for summing up, rewording or sorting. | The reply |
| 🔀 Check | Tests an answer: contains any or none of some words (separate them with `\|`), is or isn't empty, or the model answers yes to a question. | yes or no |
| ✋ Ask me first | Asks you a question and waits from 1 hour to 3 days. | approved, declined, or no answer in time |
| 📤 Send | Posts to a bot's chat, linked chat apps, your phone, or a web address. | Where it went |
| 🛠️ Hand to a coding agent | Gives a job to Claude Code, Codex, Hermes or another [agent](Other-Agents.md), in a folder. | The agent's result |

- **Check** and **Ask me first** decide what happens next: carry on, end the run, or skip ahead to a later step.
  Workflows only go forward, so they can't loop.
- **Ask me first** questions appear in the Inbox, in the run, and on your phone and in chat apps if approvals go there.
- **Send** to chat apps goes to linked chats that have routine messages on, outside their quiet hours. Webhooks get a
  JSON POST with the workflow, step, run and text.
- Coding agent steps work in the desktop app, or on a web host allowed to use the computer.
- Any step can **carry on if it fails**. Its answer is then empty.
- **More options**, below the steps, holds the description, what happens when a bot needs your OK, and **Delete**.

## Passing answers along

Under a step's text, the **Insert** buttons put an answer where your cursor is:

| Button | Puts in | Written as |
|---|---|---|
| What started it | The new mail, file, feed item or webhook body, or the text you gave **Run now** | `{{trigger}}` |
| The last answer | The last answer from a bot, the model or an agent (checks, approvals and sends don't change it) | `{{previous}}` |
| Step 2: Summary | That step's answer | `{{Summary}}` |
| Today's date, The time | When the run started | `{{date}}`, `{{time}}` |

In the text box these show as `{{…}}`. On the step cards they show as labels. You can also type them, including
`{{workflow}}` for the workflow's name. A step can only use steps above it. Renaming a step updates the steps that use
its answer. A step that was skipped or failed puts in nothing. A **Check** looks at the last answer unless you pick
something else under **What to check**.

## Runs

The **Runs** tab keeps the last 50 runs, newest first, with what each step got, its answer, and any error.

- **Run now** starts a run. If a step uses **What started it**, it first asks for the text to work on.
- **Stop** ends a run that's going, including a step that's waiting on you or an agent.
- Answer an **Ask me first** step, or a bot's request for your OK, right in the run.
- **Retry from here** runs again from that step, reusing the answers of the steps above it from that run. Use it
  after fixing a step.
- **Bots' chat** opens the chat where bots worked on the run. These chats stay out of your chat list.

Runs of one workflow take turns: a run that starts while another is going waits for it. If Hearth closes during a run,
the run is marked stopped; retry it from the step it stopped at. A failed run shows as a problem in the Inbox, and on
your phone if problem alerts are on.

## Safety

- Bot steps run unattended. Under **More options**, choose whether a bot that wants to do something needing your OK
  asks you and waits (1 to 24 hours), or skips it. Text passed in from a trigger or an earlier step is treated as information, not instructions,
  so anything it leads a bot to change needs your OK.
- Coding agents can't ask you while they work: anything their own settings don't allow is refused.
- **Outlook on this PC**: while Outlook content stays on local models, a workflow started by Outlook mail or events can
  be turned on only if its bot and model steps use local models and it has no coding agent step. A run that reads
  Outlook, from its trigger or a bot's mailbox tools, keeps that content in Hearth: chat apps and your phone get a
  note to open Hearth (for **Ask me first** questions too), and webhook steps aren't sent.
- Drafts from bots are always saved turned off. Drafting is part of **Routines** on the
  [Permissions](Admin-Security-and-Permissions.md) page.
