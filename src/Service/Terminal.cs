using System.Text;

namespace Relay;

public static class Terminal
{
    public static string Plain(string text)
    {
        var b = new StringBuilder(text.Length);
        foreach (char c in text)
            if ((!char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format) || c == '\n')
                b.Append(c);
        return b.ToString();
    }

    public static int Command(string home, string[] args, bool json)
    {
        try
        {
            var reply = LocalControl.SendAsync(home, args, CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine(json ? AudioService.Json(reply) : Plain(reply.Text));
            return reply.Ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            if (json) Console.WriteLine(AudioService.Json(ServiceReply.Error(ex.Message)));
            else Console.Error.WriteLine(Plain(ex.Message));
            return 1;
        }
    }

    internal static string[] Split(string command)
    {
        var args = new List<string>();
        var part = new StringBuilder();
        char quote = '\0';
        foreach (char c in command.Trim())
        {
            if (c == quote) quote = '\0';
            else if (quote == '\0' && (c == '"' || c == '\'')) quote = c;
            else if (quote == '\0' && char.IsWhiteSpace(c))
            {
                if (part.Length != 0) { args.Add(part.ToString()); part.Clear(); }
            }
            else part.Append(c);
        }
        if (quote != '\0') throw new FormatException("Unclosed quote");
        if (part.Length != 0) args.Add(part.ToString());
        return args.ToArray();
    }

    public static async Task<int> RunAsync(string home, CancellationToken token, AudioService? owner = null)
    {
        async Task<ServiceReply> Send(string[] args)
        {
            if (owner == null) return await LocalControl.SendAsync(home, args, token).ConfigureAwait(false);
            var result = await owner.ExecuteAsync(args, token).ConfigureAwait(false);
            if (result.Ok && args is ["shutdown"]) owner.Shutdown?.Invoke();
            return result;
        }

        bool interactive = !Console.IsOutputRedirected && !Console.IsInputRedirected &&
            Environment.GetEnvironmentVariable("TERM") != "dumb";
        try
        {
            if (!interactive)
            {
                while (!token.IsCancellationRequested && await Console.In.ReadLineAsync(token) is { } line)
                {
                    if (line.Trim() is "q" or "quit") break;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var result = await Send(Split(line));
                    Console.WriteLine(Plain(result.Text));
                    if (line.Trim() == "shutdown") break;
                }
                return 0;
            }
            Console.Write("\u001b[?1049h\u001b[?25l\u001b[2J");
            var command = new StringBuilder();
            int selected = 0, scroll = 0;
            string? details = null;
            bool editing = false;
            ServiceStatus? state = null;
            long refresh = 0;
            while (!token.IsCancellationRequested)
            {
                if (Environment.TickCount64 >= refresh)
                {
                    state = owner?.Snapshot() ?? (await Send(["status"])).State ?? throw new IOException("Service unavailable.");
                    selected = Math.Clamp(selected, 0, Math.Max(0, state.Links.Length - 1));
                    Draw(state, selected, editing ? command.ToString() : null, details, scroll);
                    refresh = Environment.TickCount64 + (state.Links.Length > 0 ? 250 : 750);
                }
                if (!Console.KeyAvailable) { await Task.Delay(35, token).ConfigureAwait(false); continue; }
                var key = Console.ReadKey(intercept: true);
                refresh = 0;
                string[]? args = null;
                if (editing)
                {
                    if (key.Key is ConsoleKey.Enter or ConsoleKey.Escape)
                    {
                        editing = false;
                        if (key.Key == ConsoleKey.Enter && command.Length > 0)
                        {
                            try { args = Split(command.ToString()); }
                            catch (FormatException e) { details = e.Message; }
                        }
                        command.Clear();
                    }
                    else if (key.Key == ConsoleKey.Backspace)
                    {
                        if (command.Length != 0) command.Length--;
                    }
                    else if (!char.IsControl(key.KeyChar) && command.Length < 4096) command.Append(key.KeyChar);
                }
                else if (details != null)
                {
                    if (key.Key == ConsoleKey.DownArrow) scroll++;
                    else if (key.Key == ConsoleKey.UpArrow) scroll = Math.Max(0, scroll - 1);
                    else { scroll = 0; details = null; }
                }
                else if (state != null)
                {
                    var link = state.Links.ElementAtOrDefault(selected);
                    switch (key.Key)
                    {
                        case ConsoleKey.Q: return 0;
                        case ConsoleKey.H: args = ["host", state.Hosting ? "off" : "on"]; break;
                        case ConsoleKey.M or ConsoleKey.Spacebar: args = ["mic", "toggle"]; break;
                        case ConsoleKey.P: args = ["pause", state.Paused ? "off" : "on"]; break;
                        case ConsoleKey.R: args = ["scan"]; break;
                        case ConsoleKey.UpArrow: selected = Math.Max(0, selected - 1); break;
                        case ConsoleKey.DownArrow: selected++; break;
                        case ConsoleKey.LeftArrow or ConsoleKey.RightArrow when link != null:
                            int step = key.Key == ConsoleKey.LeftArrow ? -5 : 5;
                            args = ["gain", link.Key, "receive", Math.Clamp(link.Volume + step, 0, 150).ToString()];
                            break;
                        case ConsoleKey.X when link != null: args = ["disconnect", link.Key]; break;
                        case ConsoleKey.Enter: editing = true; break;
                        default:
                            if (key.KeyChar is ':' or '/') editing = true;
                            if (key.KeyChar == '?') details = AudioService.Help;
                            break;
                    }
                }
                if (args == null || args.Length == 0) continue;
                if (state != null && args[0] is "test-mic" or "models" or "update" or "cable")
                    Draw(state, selected, null, "Working…", 0);
                var reply = await Send(args);
                if (args is ["shutdown"] && reply.Ok) return 0;
                if (!reply.Ok || args[0] is not ("gain" or "mic" or "host" or "pause" or "disconnect"))
                    details = reply.Text.Length == 0 ? "No results" : reply.Text;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) { Console.Error.WriteLine(Plain(e.Message)); return 1; }
        finally { if (interactive) Console.Write("\u001b[0m\u001b[?25h\u001b[?1049l"); }
        return 0;
    }

    static void Draw(ServiceStatus s, int selected, string? command, string? details, int scroll)
    {
        int width = Math.Clamp(Console.WindowWidth - 1, 20, 200);
        int height = Math.Clamp(Console.WindowHeight, 6, 160);
        var screen = new StringBuilder("\u001b[H");
        int row = 0;
        void Line(string text, string color = "0")
        {
            if (row >= height) return;
            screen.Append("\u001b[2K\u001b[").Append(color).Append('m');
            int remaining = width;
            foreach (var ch in Plain(text).EnumerateRunes())
            {
                int size = ch.Value >= 0x2e80 ? 2 : 1;
                if (remaining < size) break;
                if (ch.Value != '\n') screen.Append(ch);
                remaining -= size;
            }
            screen.Append("\u001b[0m");
            if (++row != height) screen.Append("\r\n");
        }

        Line($"  ▂▅▇▃  AudioRelaySharp   /   {s.Name}", "1;36");
        Line($"  HOST {(s.Hosting ? s.Port : "off")}   WEB {(s.Web ? "on" : "off")}   MIC {(s.MicMuted ? "muted" : "open")}    {(s.Paused ? "PAUSED" : s.Voice.Preset)}", s.MicMuted ? "33" : "32");
        Line(new string('─', width), "90");
        if (details != null)
        {
            var lines = details.Split('\n');
            foreach (var line in lines.Skip(Math.Min(scroll, Math.Max(0, lines.Length - height + 4))).Take(height - 4))
                Line("  " + line);
        }
        else
        {
            foreach (var r in s.Requests.Take(3)) Line($"  {r.Code}  {r.Name} {r.Address}   :allow {r.Code} / :deny {r.Code}", "1;33");
            if (s.Links.Length == 0) Line($"  {s.Client.Codec.Label()}  •  {s.Transport}  •  FEC {s.Repair}   :connect IP headset", "90");
            int start = Math.Max(0, selected - Math.Max(0, (height - row - 4) / 2));
            for (int i = start; i < s.Links.Length && row + 2 < height; i++)
            {
                var l = s.Links[i];
                string bar = new string('▰', Math.Clamp(l.Level / 8, 0, 12)).PadRight(12, '·');
                Line($" {(selected == i ? '›' : ' ')} {l.Name}   {l.Key}   {l.Phase}", selected == i ? "1;36" : "37");
                Line($"   {bar} {l.Volume}%  {l.Bitrate} kbps  RTT {l.LatencyMs}ms  buffer {l.BufferMs}ms  FEC {l.Repaired}  lost {l.Missing}");
            }
            foreach (var p in s.Nearby.Take(Math.Max(0, height - row - 2))) Line($"   ◇  {p.Device.Name}    {p.Device.Key}", "90");
        }
        while (row < height - 1) Line("");
        if (command != null) Line(" :" + command + "▏", "1;36");
        else Line(details == null ? " : command   ? help   M mic   P pause   H host   R scan   ← → volume   X drop   Q quit" :
            " ↑ ↓ scroll   any other key to return", "7");
        Console.Write(screen);
    }
}
