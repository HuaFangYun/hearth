# Inbox: overview, heartbeat, tasks and dashboards

The **Inbox** (📥 in the rail) is where you see what's going on and what's waiting for you. A red badge on the rail
icon means something needs you. Its address is `/inbox` (the old `/dashboard` still works).

## Overview

![Inbox overview](images/dashboard.png)

- **Get started** — a checklist for new installs: **Connect a model**, **Make a bot**, **Automate something** and **Get
  alerts on your phone**. Each step is ticked when it's done; **×** hides the list.
- **Needs you** — approvals waiting for your OK (approve or deny right here), and problems: a model server that can't
  be reached, failed routines and triggers, MCP servers that won't connect. In the screenshot, Hearth points out that
  a configured Ollama server isn't running.
- **Today** — a live activity feed: replies, routine runs, connection changes.
- **Heartbeat** — proactive check-ins (below).
- **Your bots** — how many replies each bot gave today and its next scheduled routine.
- Unread bot chats (results of routines and bot-to-bot messages).

### Approvals

When a bot wants to do something that changes things (send an email, edit a file, run a command, click in a browser),
Hearth asks first. You can answer:

- in the chat where it happened,
- on the Inbox overview: **Allow**, **Deny**, **For this request** or **Always allow**,
- from the [bell](Phone-and-Notifications.md#the-bell) in the top bar: **Approve** or **Deny**,
- in Telegram, Discord, Slack (buttons) or Signal/iMessage (reply with the number shown, such as *1* to allow),
- from a phone notification (ntfy).

**Allow for this request** (**For this request** on the Inbox, tasks and workflows) lets that tool run without asking
again until the current reply is finished. The next message asks again. Actions Hearth holds after a bot reads a web
page or email still ask, unless you said yes after that reading. Each run it skipped asking for is logged on the Inbox.

**Always allow** adds that tool to the **Always allowed** list on the
[Permissions](Admin-Security-and-Permissions.md) page, where you can take it back with **Ask again**.

## Heartbeat

The **Heartbeat** card turns on proactive check-ins. Every 15 minutes to 4 hours, Hearth (or a bot you pick) goes
through a checklist you write, for example:

> Anything due today, important email, finished tasks, things I asked you to watch.

It uses its tools to look, and messages you (here and on your linked chat apps) **only when something needs your
attention**. Quiet check-ins leave no trace. **Message me about → Only urgent things** narrows it to what needs you
within a few hours (due today, something broke, someone waiting on you); findings that can wait are kept in the
Heartbeat chat without a notification, so you can read them later and they aren't repeated. Set **Quiet from … until …** for the night. **Check in now** runs one
straight away.

Each check-in is a model call; on a paid cloud model, pick a longer interval.

## Tasks

![Tasks](images/tasks.png)

Tasks are for long jobs that need many steps, such as *"research the five best e-bikes under $2,000 and write a
comparison"*.

1. **Inbox → Tasks**, write the goal, pick who works on it (a bot or 💬 Hearth), **Start task**.
   Or from a chat app: `/task <goal>`.
2. The bot writes a plan (`task_plan`), then works through it in the background in cycles (`task_step`), and finishes
   with a report (`task_done`).
3. When it needs a decision it asks you (`task_ask`). Answer on the task page, or with `/answer` in a chat app.
4. When the next step depends on time passing (replies to emails, a price, a date), it sets the task aside
   (`task_wait`, from six minutes up to a month) and picks it up again on its own, even while you're away. The task
   shows **⏰ Waiting until…** with the reason; **Continue now** wakes it early. One goal can run for days or weeks.
5. You hear about the plan, questions, the result, and progress the bot marks as news for you. Routine steps and
   waiting stay on the task page.

When something goes wrong:

- **Temporary problems** (the model server is down or busy, a timeout) don't stop the task: it tries again after 1,
  5 and 15 minutes, quietly. If the problem is still there, it asks you, with the error and what to check.
- **The same error three times in a row**, or a deleted work chat, stops it. The message says which step it was on,
  the last error, and what to do next; **Resume** carries on from there.
- **A step that drags on**: after 4 work cycles on one step without finishing it, the task asks whether to keep at it,
  skip it or try another way. On the task page, **When one step takes too long → Skip it and move on** skips instead.
- **Only talking** (no tools, no finished step) twice in a row: it asks you how to get past the current step.
- Re-planning keeps the steps already finished, and is capped at three times in a row.
- Bots keep key findings on the task's **Notes** (`task_note`), which they see every cycle, even after waiting for days.
  After a wait they first check whether what they waited for happened (`done_when`), instead of carrying on blindly.

On the task page:

- **Retry from here** (hover a step, while the task isn't working): that step and the ones after it start again.
  Finished steps and notes stay; the error, question and counters are cleared, and the bot is told you asked to redo
  from there.
- **Timeline**: one line per work cycle: what it did (made a plan, worked, finished a step, set aside, asked you,
  stopped to ask, problem and retry, error, stopped), which step it was on, how long it took and how many tools it
  used. Handy for a run that has gone on for days.

You can **pause**, **resume** or **cancel** a task at any time. Each task has a budget of work cycles: it asks
"keep going?" when it runs out, each wake-up adds 10 more, and no task goes past 200 without asking. Tasks survive
restarts.

**Follow-ups** (on the same page) are times a bot scheduled to come back to a chat on its own, for example *"check
whether the package shipped tomorrow"*. They post only when there's something new. **Open chat** or **Run now**.

## Dashboards

**Inbox → Dashboards** holds pages of numbers, charts, tables, lists and notes that bots build. Ask for one in a
chat, for example *"Build me a dashboard that tracks open issues in my GitHub repo by label, updated daily"*. The bot
creates it (`dashboard_create`) and fills its tiles with real figures from its tools (`dashboard_set_widget`).

On a dashboard:

- **Update now** has its bot bring it up to date. Under **Keeping it up to date**, choose the bot, how often (every
  hour, 4 hours, day or week, or only when you click), and what it does (**Update with**). Updates run in the
  background without asking questions, follow the bot's permissions, and skip tools that would need your OK.
- **Table** on a chart shows its values; hover a chart for a category's figures. **✕** removes a tile.
- **How it was updated** opens the behind-the-scenes chat of the last update.

A dashboard built from Outlook content or a picture of your screen keeps its updates on local models, and chats on
cloud models can't read it.

## Usage and cost

**Usage and cost** moved to **Settings → Usage and cost**. See
[Monitoring, usage and cost](Admin-Monitoring.md#usage-and-cost). To see one reply's cost and steps, click ⏱ under it.
