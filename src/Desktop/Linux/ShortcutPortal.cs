using Tmds.DBus.Protocol;

namespace Relay;

// Each binding owns one session-bus connection. The compositor owns the
// actual trigger. Never subscribe to keyboard/input events outside the app.
internal sealed class ShortcutPortal : IShortcutPortal
{
    const string Desktop = "org.freedesktop.portal.Desktop";
    const string Path = "/org/freedesktop/portal/desktop";
    const string Interface = "org.freedesktop.portal.GlobalShortcuts";
    const string Id = "microphone";
    const string ApplicationId = "AudioRelaySharp"; // scripts/AudioRelaySharp.desktop
    public const string Global = ApplicationId + ":" + Id;

    readonly CancellationTokenSource stop = new();
    readonly MicGesture gesture;
    readonly string description;
    readonly Action<bool> press;
    readonly Action<ShortcutState> change;
    DBusConnection bus = null!;
    string sender = "", session = "";
    uint version;
    volatile bool active;

    public ShortcutPortal(MicGesture key, bool english, bool interactive, Action<bool> press, Action<ShortcutState> change)
    {
        gesture = key;
        description = english ? "Microphone mute / push to talk" : "麦克风静音 / 按住说话";
        this.press = press;
        this.change = change;
        _ = Task.Run(() => RunAsync(interactive));
    }

    public void Dispose() => stop.Cancel();

    public void Configure() => _ = ConfigureAsync();

    async Task ConfigureAsync()
    {
        if (!active || version < 2 || stop.IsCancellationRequested) return;
        try { await bus.CallMethodAsync(ConfigureMessage()).WaitAsync(TimeSpan.FromSeconds(5), stop.Token); }
        catch (Exception) when (stop.IsCancellationRequested) { }
        catch (Exception) { change(new(ShortcutScope.Lost)); stop.Cancel(); }
    }

    async Task RunAsync(bool interactive)
    {
        var failure = ShortcutScope.Local;
        try
        {
            using var connection = bus = new DBusConnection(DBusAddress.Session ?? throw new IOException());
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(6));
            var token = deadline.Token;
            await bus.ConnectAsync().AsTask().WaitAsync(token);
            // Register the installed .desktop identity before any other portal
            // call. Older portals and portable installations may lack Registry.
            try { await bus.CallMethodAsync(RegisterMessage()).WaitAsync(token); }
            catch (DBusErrorReplyException) { }
            version = await bus.CallMethodAsync(VersionMessage(),
                static (m, _) => m.GetBodyReader().ReadVariantValue().GetUInt32()).WaitAsync(token);
            if (version < 1) return;
            using var watch = await bus.WatchNameOwnerAsync(Desktop).WaitAsync(token);
            var owner = await watch.WaitForOwnerAsync(token);
            sender = NameOwnerWatcher.GetOwnerBusName(owner);
            using var lost = watch.GetOwnerChangedCancellationToken(owner).Register(deadline.Cancel);
            var created = await Request("CreateSession", token);
            session = created["session_handle"].GetString();
            if (!session.StartsWith(Path + "/session/" + Client + "/", StringComparison.Ordinal))
                throw new InvalidDataException();
            using var closed = await bus.AddMatchAsync(new MatchRule
            {
                Type = MessageType.Signal, Sender = sender, Path = session,
                Interface = "org.freedesktop.portal.Session", Member = "Closed"
            }, static (m, _) => m.SenderAsString, n =>
            {
                if (!n.IsCompletion && n.Value == sender) deadline.Cancel();
            }).AsTask().WaitAsync(token);
            using var keys = await bus.AddMatchAsync(new MatchRule
            {
                Type = MessageType.Signal, Sender = sender, Path = Path, Interface = Interface
            }, ReadSignal, n =>
            {
                if (n.IsCompletion || !active || token.IsCancellationRequested) return;
                var e = n.Value;
                if (e.Down is bool down) press(down);
                else if (e.Trigger != null) Report(e.Trigger);
            }).AsTask().WaitAsync(token);

            string? trigger = null;
            if (!interactive)
            {
                // Re-use a system mapping on relaunch without reopening the
                // permission dialog. Some compositors only implement Bind.
                try { trigger = ReadTrigger(await Request("ListShortcuts", token)); }
                catch (DBusErrorReplyException) { }
            }
            if (trigger == null)
            {
                deadline.CancelAfter(TimeSpan.FromMinutes(2));
                trigger = ReadTrigger(await Request("BindShortcuts", token));
            }
            if (trigger == null) { failure = ShortcutScope.Rejected; return; }
            deadline.CancelAfter(Timeout.Infinite);
            failure = ShortcutScope.Lost;
            active = true;
            Report(trigger);
            await Task.Delay(Timeout.Infinite, token);
        }
        catch (UnauthorizedAccessException) { failure = ShortcutScope.Rejected; }
        catch (DBusErrorReplyException e) when (e.ErrorName.EndsWith(".NotAllowed", StringComparison.Ordinal))
        {
            failure = ShortcutScope.Rejected;
        }
        catch (Exception)
        {
            // A missing portal, a closed session or an unsupported protocol
            // must leave a usable local shortcut and never an open mic.
        }
        finally
        {
            active = false;
            if (!stop.IsCancellationRequested) change(new(failure));
        }
    }

    void Report(string trigger) => change(string.IsNullOrWhiteSpace(trigger)
        ? new(ShortcutScope.Unassigned, null, version >= 2)
        : new(ShortcutScope.Global, trigger, version >= 2));

    string Client => bus.UniqueName![1..].Replace('.', '_');

    async Task<Dictionary<string, VariantValue>> Request(string method, CancellationToken token)
    {
        string handle = "ars" + Guid.NewGuid().ToString("N");
        string path = Path + "/request/" + Client + "/" + handle;
        var done = new TaskCompletionSource<Dictionary<string, VariantValue>>(TaskCreationOptions.RunContinuationsAsynchronously);
        // A fast portal can signal Response before the method reply arrives.
        using var subscription = await bus.AddMatchAsync(new MatchRule
        {
            Type = MessageType.Signal, Sender = sender, Path = path,
            Interface = "org.freedesktop.portal.Request", Member = "Response"
        }, static (m, _) =>
        {
            var reader = m.GetBodyReader();
            return (m.SenderAsString, Code: reader.ReadUInt32(), Data: reader.ReadDictionaryOfStringToVariantValue());
        }, n =>
        {
            if (n.IsCompletion || n.Value.SenderAsString != sender) return;
            if (n.Value.Code != 0) done.TrySetException(new UnauthorizedAccessException());
            else done.TrySetResult(n.Value.Data);
        }).AsTask().WaitAsync(token);
        string reply = await bus.CallMethodAsync(RequestMessage(method, handle),
            static (m, _) => m.GetBodyReader().ReadObjectPathAsString()).WaitAsync(token);
        if (reply != path) throw new InvalidDataException();
        return await done.Task.WaitAsync(token);
    }

    static string? ReadTrigger(Dictionary<string, VariantValue> response)
    {
        if (!response.TryGetValue("shortcuts", out var array)) return null;
        for (int i = 0; i < array.Count; ++i)
        {
            var item = array.GetItem(i);
            if (item.GetItem(0).GetString() != Id) continue;
            var dict = item.GetItem(1);
            for (int j = 0; j < dict.Count; ++j)
            {
                var entry = dict.GetDictionaryEntry(j);
                if (entry.Key.GetString() == "trigger_description")
                    return entry.Value.GetString();
            }
            return "";
        }
        return null;
    }

    (bool? Down, string? Trigger) ReadSignal(Message message, object? _)
    {
        if (message.SenderAsString != sender) return default;
        var reader = message.GetBodyReader();
        switch (message.MemberAsString)
        {
            case "Activated" or "Deactivated" when message.SignatureAsString == "osta{sv}":
                if (reader.ReadObjectPathAsString() == session && reader.ReadString() == Id)
                    return (message.MemberAsString == "Activated", null);
                break;
            case "ShortcutsChanged" when message.SignatureAsString == "oa(sa{sv})":
                if (reader.ReadObjectPathAsString() != session) break;
                var array = reader.ReadArrayStart(DBusType.Struct);
                while (reader.HasNext(array))
                {
                    reader.AlignStruct();
                    string key = reader.ReadString();
                    var options = reader.ReadDictionaryOfStringToVariantValue();
                    if (key == Id && options.TryGetValue("trigger_description", out var trigger))
                        return (null, trigger.GetString());
                }
                return (null, "");
        }
        return default;
    }

    MessageBuffer RegisterMessage()
    {
        using var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader(Desktop, Path, "org.freedesktop.host.portal.Registry", "Register", "sa{sv}");
        w.WriteString(ApplicationId);
        w.WriteDictionaryEnd(w.WriteDictionaryStart());
        return w.CreateMessage();
    }

    MessageBuffer VersionMessage()
    {
        using var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader(Desktop, Path, "org.freedesktop.DBus.Properties", "Get", "ss");
        w.WriteString(Interface);
        w.WriteString("version");
        return w.CreateMessage();
    }

    MessageBuffer ConfigureMessage()
    {
        using var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader(sender, Path, Interface, "ConfigureShortcuts", "osa{sv}");
        w.WriteObjectPath(session);
        w.WriteString("");
        w.WriteDictionaryEnd(w.WriteDictionaryStart());
        return w.CreateMessage();
    }

    MessageBuffer RequestMessage(string method, string handle)
    {
        using var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader(sender, Path, Interface, method, method switch
        {
            "CreateSession" => "a{sv}", "BindShortcuts" => "oa(sa{sv})sa{sv}", _ => "oa{sv}"
        });
        if (method != "CreateSession") w.WriteObjectPath(session);
        if (method == "BindShortcuts")
        {
            var array = w.WriteArrayStart(DBusType.Struct);
            w.WriteStructureStart();
            w.WriteString(Id);
            w.WriteDictionary(new Dictionary<string, VariantValue>
            {
                ["description"] = description, ["preferred_trigger"] = gesture.Portal
            });
            w.WriteArrayEnd(array);
            w.WriteString("");
        }
        var options = new Dictionary<string, VariantValue> { ["handle_token"] = handle };
        if (method == "CreateSession") options.Add("session_handle_token", handle);
        w.WriteDictionary(options);
        return w.CreateMessage();
    }
}
