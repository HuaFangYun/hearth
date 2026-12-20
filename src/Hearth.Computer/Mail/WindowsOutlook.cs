using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Hearth.Core.Models;
using Hearth.Core.Services.Mail;

namespace Hearth.Computer.Mail;

/// <summary>
/// Outlook (classic) through its object model (COM, late-bound so no Office assemblies are needed). All calls run on
/// one STA thread that lives while there's work and lets go of Outlook after a short idle time. Hearth only attaches to
/// an Outlook that's already open. It reads, and writes only one thing: a draft in Drafts, when the user approves one.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsOutlook : IOutlookClassic, IDisposable
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(30);
    private readonly object _gate = new();
    private BlockingCollection<Action>? _queue;
    private bool _disposed;
    private Session? _session; // touched only on the Outlook thread

    public string? Problem() => Type.GetTypeFromProgID("Outlook.Application") is null
        ? "Outlook (classic) isn't installed on this computer. The new Outlook for Windows doesn't let other apps read mail; use Microsoft 365 above instead."
        : null;

    public bool IsRunning
    {
        get
        {
            var found = Process.GetProcessesByName("OUTLOOK");
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }
    }

    public Task<T> RunAsync<T>(Func<IOutlookSession, T> work, CancellationToken ct)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() =>
        {
            if (ct.IsCancellationRequested) { done.TrySetCanceled(ct); return; }
            try { done.TrySetResult(work(Connect())); }
            catch (Exception ex) when (Hresult(ex) is { } hr && IsDisconnected(hr))
            {
                // Outlook was closed (or restarted) since the last call: connect again once.
                Disconnect();
                try { done.TrySetResult(work(Connect())); }
                catch (Exception again) { done.TrySetException(Explain(again)); }
            }
            catch (Exception ex) { done.TrySetException(Explain(ex)); }
        });
        return done.Task;
    }

    private void Enqueue(Action action)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_queue is null)
            {
                var queue = _queue = new BlockingCollection<Action>();
                var thread = new Thread(() => Loop(queue)) { IsBackground = true, Name = "Outlook" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            _queue.Add(action);
        }
    }

    private void Loop(BlockingCollection<Action> queue)
    {
        MessageFilter.Register();
        try
        {
            while (true)
            {
                if (queue.TryTake(out var action, Idle)) { action(); continue; }
                lock (_gate)
                {
                    if (queue.Count > 0 && !queue.IsCompleted) continue;
                    _queue = null; // the next piece of work starts a new thread
                    break;
                }
            }
        }
        finally
        {
            Disconnect();
            MessageFilter.Revoke();
        }
    }

    private Session Connect()
    {
        if (_session is not null) return _session;
        // Never start Outlook: creating Outlook.Application when it isn't running would open it hidden (and maybe a
        // profile prompt).
        if (!IsRunning) throw new OutlookUnavailableException("Outlook isn't open. Open Outlook (classic), then try again.");
        // The open Outlook, from the running-object table: attaching can't start anything.
        if (Running("Outlook.Application") is { } running) return _session = new Session(running);
        // Not registered there yet (Outlook still starting): creating the object attaches to the open Outlook.
        var type = Type.GetTypeFromProgID("Outlook.Application") ?? throw new OutlookUnavailableException(Problem()!);
        try { return _session = new Session(Activator.CreateInstance(type)!); }
        catch (Exception ex) when ((uint)ex.HResult == 0x800700C1 && File.Exists(@"C:\Program"))
        {
            // ERROR_BAD_EXE_FORMAT: Outlook is registered as C:\Program Files\…\OUTLOOK.EXE without quotes, so Windows
            // runs the file C:\Program instead.
            throw new OutlookUnavailableException(
                @"Windows can't reach Outlook because of a file named C:\Program, which breaks programs installed under C:\Program Files. Rename or delete that file, then try again.");
        }
    }

    /// <summary>A running COM server registered in the running-object table, or null.</summary>
    private static object? Running(string progId)
    {
        if (CLSIDFromProgID(progId, out var clsid) != 0) return null;
        return GetActiveObject(ref clsid, IntPtr.Zero, out var unknown) == 0 ? unknown : null; // MK_E_UNAVAILABLE: not registered
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID(string progId, out Guid clsid);

    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid clsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object? unknown);

    private void Disconnect()
    {
        var s = _session;
        _session = null;
        s?.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _queue?.CompleteAdding();
        }
    }

    // ------------------------------------------------------------------ errors

    private static int? Hresult(Exception ex) => (ex as COMException ?? ex.InnerException as COMException)?.HResult;

    private static bool IsDisconnected(int hr) => (uint)hr is 0x80010108 /* RPC_E_DISCONNECTED */ or 0x800706BA /* RPC server unavailable */
        or 0x800706BE /* RPC call failed */ or 0x800401FD /* CO_E_OBJNOTCONNECTED */ or 0x80010007 /* RPC_E_SERVER_DIED */
        or 0x80010012 /* RPC_E_SERVER_DIED_DNE */;

    /// <summary>Access refused: E_ABORT (the security prompt was declined) or E_ACCESSDENIED.</summary>
    private static bool IsDenied(int hr) => (uint)hr is 0x80004004 or 0x80070005;

    /// <summary>Outlook's errors, in words a person can act on.</summary>
    private static Exception Explain(Exception ex)
    {
        if (ex is OutlookUnavailableException) return ex;
        if (Hresult(ex) is not { } hr) return ex;
        if (IsDenied(hr))
            return new OutlookUnavailableException(
                "Outlook didn't let Hearth read your mail. If Outlook asked whether to allow access, choose Allow; your organization may also block other programs from reading Outlook.",
                denied: true);
        if (IsDisconnected(hr)) return new OutlookUnavailableException("Outlook was closed while Hearth was reading your mail.");
        return (uint)hr switch
        {
            0x80080005 => new OutlookUnavailableException(
                "Couldn't connect to Outlook. Hearth and Outlook must both run as you, not one of them as administrator."),
            0x80010001 or 0x8001010A => new OutlookUnavailableException("Outlook is busy (a dialog may be open). Try again in a moment."),
            _ => ex,
        };
    }

    private static void Release(object? o)
    {
        if (o is not null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
    }

    // ------------------------------------------------------------------ the object model

    /// <summary>The open Outlook. Every COM object it touches is released as soon as it's done with it.</summary>
    private sealed partial class Session(object app) : IOutlookSession, IDisposable
    {
        // Outlook's OlDefaultFolders values.
        private const int DeletedItems = 3, Outbox = 4, SentMail = 5, Inbox = 6, Calendar = 9, Drafts = 16, Conflicts = 19, SyncIssues = 20,
            LocalFailures = 21, ServerFailures = 22, Junk = 23, RssFeeds = 25;
        private const int MaxFolders = 500;
        private const string PropTag = "http://schemas.microsoft.com/mapi/proptag/";
        private const string InternetHeaders = "http://schemas.microsoft.com/mapi/string/{00020386-0000-0000-C000-000000000046}/";
        private const string SenderSmtp = PropTag + "0x5D01001F";      // PR_SENDER_SMTP_ADDRESS
        private const string RecipientSmtp = PropTag + "0x39FE001F";   // PR_SMTP_ADDRESS
        private const string TransportHeaders = PropTag + "0x007D001F"; // PR_TRANSPORT_MESSAGE_HEADERS

        private object? _ns;
        private dynamic Ns => _ns ??= (object)((dynamic)app).GetNamespace("MAPI");

        public IReadOnlyList<OutlookFolder> Folders(OutlookMailScope scope)
        {
            var list = new List<OutlookFolder>();
            object inboxCom = Ns.GetDefaultFolder(Inbox), sentCom = Ns.GetDefaultFolder(SentMail);
            dynamic inbox = inboxCom, sent = sentCom;
            try
            {
                string storeId = inbox.StoreID;
                string sentId = sent.EntryID;
                if (scope == OutlookMailScope.InboxAndSent)
                {
                    Walk(inboxCom, (string)inbox.Name, storeId, sentId, [], list, 0);
                    list.Add(new OutlookFolder((string)sent.Name, storeId, sentId, Sent: true));
                    return list;
                }
                var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kind in new[] { DeletedItems, Outbox, Drafts, Conflicts, SyncIssues, LocalFailures, ServerFailures, Junk, RssFeeds })
                {
                    object? f = null;
                    try
                    {
                        f = Ns.GetDefaultFolder(kind);
                        skip.Add((string)((dynamic)f).EntryID);
                    }
                    catch (COMException ex) when (!IsDenied(ex.HResult) && !IsDisconnected(ex.HResult)) { /* no such folder here */ }
                    finally { Release(f); }
                }
                object storeCom = inbox.Store;
                object? rootCom = null, childrenCom = null;
                try
                {
                    rootCom = ((dynamic)storeCom).GetRootFolder();
                    childrenCom = ((dynamic)rootCom).Folders;
                    dynamic children = childrenCom;
                    int n = children.Count;
                    for (var i = 1; i <= n && list.Count < MaxFolders; i++)
                    {
                        object child = children.Item(i);
                        try { Walk(child, (string)((dynamic)child).Name, storeId, sentId, skip, list, 0); }
                        finally { Release(child); }
                    }
                }
                finally { Release(childrenCom); Release(rootCom); Release(storeCom); }
                return list;
            }
            finally { Release(inboxCom); Release(sentCom); }
        }

        private static void Walk(object com, string path, string storeId, string sentId, HashSet<string> skip, List<OutlookFolder> list, int depth)
        {
            dynamic folder = com;
            string id = folder.EntryID;
            if (skip.Contains(id) || depth > 12 || list.Count >= MaxFolders) return;
            int itemType = folder.DefaultItemType;
            if (itemType == 0) list.Add(new OutlookFolder(path, storeId, id, Sent: id == sentId)); // 0 = olMailItem
            object subsCom = folder.Folders;
            try
            {
                dynamic subs = subsCom;
                int n = subs.Count;
                for (var i = 1; i <= n && list.Count < MaxFolders; i++)
                {
                    object sub = subs.Item(i);
                    try { Walk(sub, path + "/" + (string)((dynamic)sub).Name, storeId, sentId, skip, list, depth + 1); }
                    finally { Release(sub); }
                }
            }
            finally { Release(subsCom); }
        }

        public IReadOnlyList<OutlookListing> List(OutlookFolder folder, DateTime sinceUtc, int max)
        {
            var list = new List<OutlookListing>();
            object folderCom = Ns.GetFolderFromID(folder.EntryId, folder.StoreId);
            object? tableCom = null, columnsCom = null;
            try
            {
                // A Table reads just these columns without opening each message: fast even for big folders.
                tableCom = ((dynamic)folderCom).GetTable();
                dynamic table = tableCom;
                columnsCom = table.Columns;
                dynamic columns = columnsCom;
                columns.RemoveAll();
                columns.Add("EntryID");
                columns.Add("ReceivedTime");
                columns.Add("LastModificationTime");
                columns.Add("MessageClass");
                var hasUnread = true;
                try { columns.Add("UnRead"); }
                catch (COMException ex) when (!IsDenied(ex.HResult) && !IsDisconnected(ex.HResult)) { hasUnread = false; }
                table.Sort("[ReceivedTime]", true);
                var since = sinceUtc.ToLocalTime();
                while (!(bool)table.EndOfTable && list.Count < max)
                {
                    object row = table.GetNextRow();
                    object[] v;
                    try { v = (object[])((dynamic)row).GetValues(); }
                    finally { Release(row); }
                    if (v[1] is not DateTime received || received.Year > 4000) continue; // 4501-01-01 is Outlook's "none"
                    if (received < since) break;
                    if (!IsEmail(v[3] as string)) continue;
                    var modified = v[2] is DateTime m && m.Year < 4000 ? m : received;
                    list.Add(new OutlookListing((string)v[0], received.ToUniversalTime(), modified.ToUniversalTime(),
                        hasUnread && v.Length > 4 && v[4] is bool u ? u : null));
                }
            }
            finally { Release(columnsCom); Release(tableCom); Release(folderCom); }
            return list;
        }

        public IReadOnlyList<OutlookEvent> Events(DateTime fromUtc, DateTime toUtc, IReadOnlyDictionary<string, DateTime> known, int max)
        {
            fromUtc = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc);
            toUtc = DateTime.SpecifyKind(toUtc, DateTimeKind.Utc);
            var list = new List<OutlookEvent>();
            object folderCom = Ns.GetDefaultFolder(Calendar);
            object? itemsCom = null, foundCom = null, item = null;
            try
            {
                itemsCom = ((dynamic)folderCom).Items;
                dynamic items = itemsCom;
                // Recurring events come out one occurrence at a time only in this order: sort by start, include
                // recurrences, then restrict to a range (without an end, a series' occurrences never stop).
                items.Sort("[Start]");
                items.IncludeRecurrences = true;
                foundCom = Restrict(itemsCom, fromUtc.ToLocalTime(), toUtc.ToLocalTime());
                dynamic found = foundCom;
                item = found.GetFirst();
                for (var seen = 0; item is not null && list.Count < max && seen < max * 4; seen++)
                {
                    var e = ReadEvent(item, known);
                    Release(item);
                    item = null;
                    if (e is not null)
                    {
                        if (e.StartUtc >= toUtc) break; // sorted by start: the rest are later
                        if (e.EndUtc > fromUtc || (e.EndUtc == e.StartUtc && e.StartUtc >= fromUtc)) list.Add(e);
                    }
                    item = found.GetNext();
                }
            }
            finally { Release(item); Release(foundCom); Release(itemsCom); Release(folderCom); }
            return list;
        }

        /// <summary>
        /// The items overlapping a range. Outlook reads the dates in the user's regional format; the US format is the
        /// fallback when it can't.
        /// </summary>
        private static object Restrict(object itemsCom, DateTime fromLocal, DateTime toLocal)
        {
            static string Filter(DateTime from, DateTime to, CultureInfo culture) =>
                $"[Start] < '{to.ToString("g", culture)}' AND [End] > '{from.ToString("g", culture)}'";
            dynamic items = itemsCom;
            try { return items.Restrict(Filter(fromLocal, toLocal, CultureInfo.CurrentCulture)); }
            catch (COMException ex) when (!IsDenied(ex.HResult) && !IsDisconnected(ex.HResult))
            {
                return items.Restrict(Filter(fromLocal, toLocal, CultureInfo.GetCultureInfo("en-US")));
            }
        }

        /// <summary>One appointment or occurrence; just its times when <paramref name="known"/> has it unchanged.</summary>
        private static OutlookEvent? ReadEvent(object com, IReadOnlyDictionary<string, DateTime> known)
        {
            dynamic item = com;
            if (!(Get<string>(() => item.MessageClass) ?? "").StartsWith("IPM.Appointment", StringComparison.OrdinalIgnoreCase)) return null;
            var entryId = Get<string>(() => item.EntryID) ?? "";
            var start = Utc(Get<object>(() => item.StartUTC)) ?? Date(Get<object>(() => item.Start))?.ToUniversalTime();
            var end = Utc(Get<object>(() => item.EndUTC)) ?? Date(Get<object>(() => item.End))?.ToUniversalTime();
            if (entryId.Length == 0 || start is not { } s || end is not { } e) return null;
            var modified = (Date(Get<object>(() => item.LastModificationTime)) ?? DateTime.Now).ToUniversalTime();
            if (known.TryGetValue(OutlookEvent.KeyOf(entryId, s), out var was) && Math.Abs((was - modified).TotalSeconds) <= 1)
                return new OutlookEvent { EntryId = entryId, StartUtc = s, EndUtc = e, ModifiedUtc = modified, Unchanged = true };

            var location = Get<string>(() => item.Location) ?? "";
            var body = Get<string>(() => item.Body) ?? "";
            var status = Get<int?>(() => item.MeetingStatus) ?? 0; // 0 appointment, 1 meeting, 3 received, 5 and 7 canceled
            return new OutlookEvent
            {
                EntryId = entryId,
                StartUtc = s,
                EndUtc = e,
                ModifiedUtc = modified,
                AllDay = Get<bool?>(() => item.AllDayEvent) ?? false,
                Subject = Get<string>(() => item.Subject) ?? "",
                Location = location,
                Organizer = Get<string>(() => item.Organizer) ?? "",
                Required = Get<string>(() => item.RequiredAttendees) ?? "",
                Optional = Get<string>(() => item.OptionalAttendees) ?? "",
                Addresses = status == 0 ? "" : RecipientAddresses(com),
                Body = MailText.Agenda(body),
                Categories = Get<string>(() => item.Categories) ?? "",
                Busy = Get<int?>(() => item.BusyStatus) ?? 2,
                Response = Get<int?>(() => item.ResponseStatus) ?? 0,
                Recurring = Get<bool?>(() => item.IsRecurring) ?? false,
                Meeting = status != 0,
                Cancelled = status is 5 or 7,
                Private = (Get<int?>(() => item.Sensitivity) ?? 0) == 2,
                Online = MailText.IsOnline(location, body),
            };
        }

        private static DateTime? Utc(object? value) => Date(value) is { } d ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;

        /// <summary>Emails and meeting requests; not read receipts, delivery reports or recall notices.</summary>
        private static bool IsEmail(string? messageClass) => messageClass is not null
            && (messageClass.StartsWith("IPM.Note", StringComparison.OrdinalIgnoreCase)
                || messageClass.StartsWith("IPM.Schedule.Meeting", StringComparison.OrdinalIgnoreCase));

        public OutlookMessage? Read(OutlookFolder folder, string entryId)
        {
            object com;
            try { com = Ns.GetItemFromID(entryId, folder.StoreId); }
            catch (COMException ex) when ((uint)ex.HResult == 0x8004010F) { return null; } // MAPI_E_NOT_FOUND: deleted since
            dynamic item = com;
            try
            {
                var messageClass = Get<string>(() => item.MessageClass) ?? "";
                if (!IsEmail(messageClass)) return null;
                // Encrypted (S/MIME): reading the body would decrypt it, which can ask for a smart card PIN.
                var encrypted = messageClass.StartsWith("IPM.Note.SMIME", StringComparison.OrdinalIgnoreCase)
                    && !messageClass.Contains("MultipartSigned", StringComparison.OrdinalIgnoreCase);
                List<string> attachments = encrypted ? [] : AttachmentNames(com);
                // Rights-protected (IRM / Purview encryption): the content travels as message.rpmsg.
                var rightsProtected = attachments.Any(a => a.Equals("message.rpmsg", StringComparison.OrdinalIgnoreCase))
                    || Prop(com, InternetHeaders + "content-class").Contains("rpmsg", StringComparison.OrdinalIgnoreCase);
                var isProtected = encrypted || rightsProtected;
                var received = Date(Get<object>(() => item.ReceivedTime)) ?? Date(Get<object>(() => item.SentOn)) ?? DateTime.Now;
                var modified = Date(Get<object>(() => item.LastModificationTime)) ?? received;
                var fromAddress = Prop(com, SenderSmtp);
                if (fromAddress.Length == 0 && Get<string>(() => item.SenderEmailAddress) is { } raw && raw.Contains('@')) fromAddress = raw;
                return new OutlookMessage
                {
                    EntryId = entryId,
                    ReceivedUtc = received.ToUniversalTime(),
                    ModifiedUtc = modified.ToUniversalTime(),
                    FromName = Get<string>(() => item.SenderName) ?? "",
                    FromAddress = fromAddress,
                    To = Get<string>(() => item.To) ?? "",
                    Cc = Get<string>(() => item.CC) ?? "",
                    RecipientAddresses = RecipientAddresses(com),
                    Subject = Get<string>(() => item.Subject) ?? "",
                    Body = isProtected ? "" : MailText.Clean(Get<string>(() => item.Body)),
                    Protected = isProtected,
                    Attachments = rightsProtected ? [] : attachments,
                    ConversationId = Get<string>(() => item.ConversationID) ?? "",
                    Unread = Get<bool?>(() => item.UnRead) ?? false,
                    Importance = Get<int?>(() => item.Importance) ?? 1,
                    Categories = Get<string>(() => item.Categories) ?? "",
                    Labels = isProtected ? "" : Labels(com),
                };
            }
            finally { Release(com); }
        }

        public OutlookSavedDraft SaveDraft(OutlookDraft draft)
        {
            object? original = null, mailCom = null;
            try
            {
                if (draft.ReplyToEntryId is { Length: > 0 } entryId)
                {
                    try { original = Ns.GetItemFromID(entryId, draft.ReplyToStoreId); }
                    catch (COMException ex) when ((uint)ex.HResult == 0x8004010F)
                    {
                        throw new OutlookDraftException("That email isn't in Outlook any more (deleted or moved). Find it again with mailbox_search.");
                    }
                    dynamic item = original;
                    if (!IsEmail(Get<string>(() => item.MessageClass))) throw new OutlookDraftException("That item isn't an email, so there's nothing to reply to.");
                    // Outlook's own reply: the thread, "RE:" subject, recipients and quoted message, as if the user clicked Reply.
                    mailCom = draft.ReplyAll ? item.ReplyAll() : item.Reply();
                    dynamic reply = mailCom;
                    if (Get<int?>(() => reply.BodyFormat) == 2 && Get<string>(() => reply.HTMLBody) is { } html && BodyTag().Match(html) is { Success: true } tag)
                        reply.HTMLBody = html.Insert(tag.Index + tag.Length, HtmlParagraphs(draft.Body));
                    else
                        reply.Body = draft.Body.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n\r\n" + (Get<string>(() => reply.Body) ?? "");
                }
                else
                {
                    mailCom = ((dynamic)app).CreateItem(0); // olMailItem
                    dynamic mail = mailCom;
                    mail.Subject = draft.Subject ?? "";
                    mail.Body = draft.Body.Replace("\r\n", "\n").Replace("\n", "\r\n");
                }
                dynamic saved = mailCom;
                AddRecipients(mailCom, draft.To, 1); // olTo
                AddRecipients(mailCom, draft.Cc, 2); // olCC
                saved.Save(); // into Drafts; nothing is sent
                return new OutlookSavedDraft(Get<string>(() => saved.Subject) ?? "", Get<string>(() => saved.To) ?? "", Get<string>(() => saved.CC) ?? "");
            }
            finally { Release(mailCom); Release(original); }
        }

        private static void AddRecipients(object mailCom, string? addresses, int type)
        {
            if (string.IsNullOrWhiteSpace(addresses)) return;
            object? all = null;
            try
            {
                all = ((dynamic)mailCom).Recipients;
                foreach (var address in addresses.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    object? r = null;
                    try
                    {
                        r = ((dynamic)all).Add(address);
                        ((dynamic)r).Type = type;
                    }
                    finally { Release(r); }
                }
            }
            finally { Release(all); }
        }

        /// <summary>The bot's text as HTML paragraphs, placed above Outlook's quoted message.</summary>
        private static string HtmlParagraphs(string text)
        {
            var paragraphs = text.Replace("\r\n", "\n").Trim().Split("\n\n")
                .Select(p => "<p style=\"margin:0 0 12px 0\">" + System.Net.WebUtility.HtmlEncode(p.Trim()).Replace("\n", "<br>") + "</p>");
            return "<div>" + string.Concat(paragraphs) + "</div>";
        }

        /// <summary>Attachment file names, without the pictures inside signatures and HTML bodies.</summary>
        private static List<string> AttachmentNames(object com)
        {
            var names = new List<string>();
            object? allCom = Get<object>(() => ((dynamic)com).Attachments);
            if (allCom is null) return names;
            try
            {
                dynamic all = allCom;
                int n = all.Count;
                for (var i = 1; i <= n && names.Count < 50; i++)
                {
                    object a = all.Item(i);
                    try
                    {
                        var name = Get<string>(() => ((dynamic)a).FileName) ?? Get<string>(() => ((dynamic)a).DisplayName) ?? "";
                        if (name.Length > 0 && !InlineImage().IsMatch(name)) names.Add(name);
                    }
                    finally { Release(a); }
                }
            }
            finally { Release(allCom); }
            return names;
        }

        /// <summary>Recipients' SMTP addresses (the first 25; Exchange users' X.500 addresses are left out).</summary>
        private static string RecipientAddresses(object com)
        {
            var addresses = new List<string>();
            object? allCom = Get<object>(() => ((dynamic)com).Recipients);
            if (allCom is null) return "";
            try
            {
                dynamic all = allCom;
                int n = all.Count;
                for (var i = 1; i <= n && i <= 25; i++)
                {
                    object r = all.Item(i);
                    try
                    {
                        var smtp = Prop(r, RecipientSmtp);
                        if (smtp.Length == 0 && Get<string>(() => ((dynamic)r).Address) is { } address && address.Contains('@')) smtp = address;
                        if (smtp.Length > 0) addresses.Add(smtp);
                    }
                    finally { Release(r); }
                }
            }
            finally { Release(allCom); }
            return string.Join(' ', addresses);
        }

        /// <summary>Microsoft Purview sensitivity label names ("…_Name=Confidential;"), from the msip_labels header.</summary>
        private static string Labels(object com)
        {
            var header = Prop(com, InternetHeaders + "msip_labels");
            if (header.Length == 0 && Prop(com, TransportHeaders) is { Length: > 0 } headers && MsipHeader().Match(headers) is { Success: true } m)
                header = m.Groups[1].Value;
            return string.Join(", ", LabelName().Matches(header).Select(x => x.Groups[1].Value.Trim()).Where(x => x.Length > 0).Distinct());
        }

        /// <summary>A MAPI property as text, or "" when the item doesn't have it.</summary>
        private static string Prop(object com, string schemaName)
        {
            object? accessor = null;
            try
            {
                accessor = Get<object>(() => ((dynamic)com).PropertyAccessor);
                return accessor is null ? "" : Get<object>(() => ((dynamic)accessor).GetProperty(schemaName)) as string ?? "";
            }
            finally { Release(accessor); }
        }

        /// <summary>
        /// A property some items don't have (meeting requests, odd messages): null instead of an error. Outlook
        /// refusing access or closing still stops the work.
        /// </summary>
        private static T? Get<T>(Func<T> read)
        {
            try { return read(); }
            catch (COMException ex) when (!IsDenied(ex.HResult) && !IsDisconnected(ex.HResult)) { return default; }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return default; }
        }

        private static DateTime? Date(object? value) => value is DateTime d && d.Year is > 1900 and < 4000 ? d : null;

        public void Dispose()
        {
            Release(_ns);
            Release(app);
            _ns = null;
        }

        [GeneratedRegex(@"^image\d{3}\.(png|jpe?g|gif|bmp)$", RegexOptions.IgnoreCase)] private static partial Regex InlineImage();
        [GeneratedRegex(@"^msip_labels:\s*(.+(?:\r?\n[ \t].+)*)", RegexOptions.IgnoreCase | RegexOptions.Multiline)] private static partial Regex MsipHeader();
        [GeneratedRegex(@"MSIP_Label_[0-9a-fA-F-]+_Name=([^;]+)")] private static partial Regex LabelName();
        [GeneratedRegex(@"<body[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex BodyTag();
    }

    /// <summary>
    /// Retries calls Outlook turns away while it's busy (SERVERCALL_RETRYLATER) for up to 30 seconds instead of failing
    /// at once: the standard OLE message filter for automating Office.
    /// </summary>
    private sealed class MessageFilter : IOleMessageFilter
    {
        [ThreadStatic] private static IOleMessageFilter? _previous;

        public static void Register()
        {
            try { _ = CoRegisterMessageFilter(new MessageFilter(), out _previous); } catch { /* calls just won't be retried */ }
        }

        public static void Revoke()
        {
            try { _ = CoRegisterMessageFilter(_previous, out _); } catch { }
        }

        public int HandleInComingCall(int callType, IntPtr caller, int tickCount, IntPtr interfaceInfo) => 0; // SERVERCALL_ISHANDLED
        public int RetryRejectedCall(IntPtr callee, int tickCount, int rejectType) =>
            rejectType == 2 /* SERVERCALL_RETRYLATER */ && tickCount < 30_000 ? 200 : -1;
        public int MessagePending(IntPtr callee, int tickCount, int pendingType) => 2; // PENDINGMSG_WAITDEFPROCESS

        [DllImport("ole32.dll")]
        private static extern int CoRegisterMessageFilter(IOleMessageFilter? newFilter, out IOleMessageFilter? oldFilter);
    }

    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleMessageFilter
    {
        [PreserveSig] int HandleInComingCall(int callType, IntPtr caller, int tickCount, IntPtr interfaceInfo);
        [PreserveSig] int RetryRejectedCall(IntPtr callee, int tickCount, int rejectType);
        [PreserveSig] int MessagePending(IntPtr callee, int tickCount, int pendingType);
    }
}
