using System.Buffers.Binary;
using System.Numerics.Tensors;

namespace Relay;

public enum RepairMode { Auto, Off, On }

// Report the wire before concealment. Finalize only after 16 subsequent
// indexes so reordering (including parity overtaking data) cannot sustain
// redundant traffic on an otherwise clean path. One receiver, one sampler.
internal sealed class PathFeedback(Meter meter)
{
    long first, lastSample, totalLoss;
    uint arrived;
    int bursts, previousBursts;
    bool lastMissing;

    public void Arrived(long index)
    {
        if (index < first) return;
        if (index - first >= 16)
        {
            long advance = index - first - 15;
            long missing = Math.Max(0, advance - 16);
            int steps = (int)Math.Min(advance, 16);
            for (int i = 0; i < steps; i++)
            {
                bool lost = (arrived & 1) == 0;
                if (lost)
                {
                    if (lastMissing) bursts++;
                    missing++;
                }
                lastMissing = lost;
                arrived >>= 1;
            }
            first += advance;
            if (missing != 0) meter.WireLoss += missing;
            // Single atomic snapshot, including across 32-bit counter wrap.
            Volatile.Write(ref totalLoss, (first << 32) | (uint)meter.WireLoss);
        }
        arrived |= 1u << (int)(index - first);
    }

    public long Sample()
    {
        long current = Volatile.Read(ref totalLoss);
        uint total = (uint)(current >> 32) - (uint)(lastSample >> 32);
        uint dropped = (uint)current - (uint)lastSample;
        int now = Volatile.Read(ref bursts);
        bool consecutive = previousBursts != now;
        previousBursts = now;
        lastSample = current;
        return Pack((int)Math.Min(total, 65535), (int)Math.Min(dropped, 65535),
            Math.Clamp(meter.Queue.TargetMs, 0, 200), consecutive);
    }

    internal static long Pack(int total, int lost, int budget, bool consecutive = false) =>
        (consecutive ? 1L << 40 : 0L) | ((long)budget << 32) | ((long)lost << 16) | (uint)total;
}

// A short loss burst and a growing bottleneck need different responses. Take
// 700 ms samples on the control channel, track a slowly rising RTT floor and
// suppress redundancy immediately under queue pressure. Never grow playout
// just to fit a repair block, or wait for a repair on the audio thread.
internal sealed class RecoveryPolicy(RepairMode mode, int period)
{
    int floor, pressure, hold, desired, losses, burstHold;
    public bool Interleave { get; private set; }
    public bool Congested => pressure != 0;
    public int Observe(long report, int rtt)
    {
        Interleave = false;
        int total = (ushort)report, lost = (ushort)(report >> 16), budget = (byte)(report >> 32);
        if ((ulong)report >> 41 != 0) return 0;
        if (budget is < 0 or > 200 || lost > total || total > 2048) return 0;
        if (rtt > 0)
        {
            if (floor == 0 || rtt < floor) floor = rtt;
            int excess = rtt - floor;
            if (excess > Math.Max(18, floor / 2)) pressure = 3;
            else if (pressure > 0) pressure--;
            if (excess > 0) floor++;
        }
        if (mode == RepairMode.Off || pressure > 0 || total == 0)
        {
            losses = hold = desired = burstHold = 0;
            return 0;
        }
        if (mode == RepairMode.On) desired = 3;
        else if (lost > 0)
        {
            // Ignore one isolated drop. Persist through a few clean samples so
            // alternating good/bad windows do not toggle the sender constantly.
            losses = Math.Min(6, losses + lost);
            if (losses >= 2)
            {
                desired = lost * 100 >= total * 4 ? 3 : 6;
                hold = 5;
            }
        }
        else
        {
            losses = Math.Max(0, losses - 1);
            if (hold > 0) hold--;
            if (hold == 0) desired = 0;
        }
        int room = budget / period;
        if ((report >> 40) != 0) burstHold = 4;
        else if (burstHold > 0) burstHold--;
        // Stripe adjacent packets into two independent blocks. The first
        // packet must still fit within the receiver's existing target.
        Interleave = burstHold > 0 && desired > 0 && room >= 3;
        if (Interleave) room = (room + 1) / 2;
        return room < 2 ? 0 : Math.Min(room, desired);
    }
}

// Negotiated over TLS. One authenticated record per UDP datagram. Positive
// audio index + audio, or complemented first index + count + XOR of lengths
// + XOR of zero-padded encoded frames. Each record, including parity, goes
// through the ordinary transport sequence. No retransmit or extra jitter buffer.
internal static class Recovery
{
    public const int Header = 8, ParityHeader = Header + 3, MaxGroup = 8;
    public const int Capacity = ParityHeader + Audio.Bytes;

    public static void Xor(Span<byte> output, ReadOnlySpan<byte> data) =>
        TensorPrimitives.Xor(output[..data.Length], data, output);
}

internal sealed class RecoveryWriter(SendAudio send)
{
    readonly byte[] frame = new byte[Recovery.Capacity];
    readonly Block even = new(), odd = new();
    long index;
    int width;
    bool striped;

    public bool Write(ReadOnlySpan<byte> audio, int group, bool interleave = false)
    {
        long current = index++;
        BinaryPrimitives.WriteInt64LittleEndian(frame, current);
        audio.CopyTo(frame.AsSpan(Recovery.Header));
        send(frame.AsSpan(0, Recovery.Header + audio.Length));
        if (group != width || interleave != striped)
        {
            even.Count = odd.Count = 0;
            width = group;
            striped = interleave;
        }
        if (group is < 2 or > Recovery.MaxGroup) return false;
        var block = striped && (current & 1) != 0 ? odd : even;
        return block.Append(current, audio, group, striped, send);
    }

    sealed class Block
    {
        public int Count;
        readonly byte[] bytes = new byte[Recovery.Capacity];
        int size, length;

        public bool Append(long current, ReadOnlySpan<byte> audio, int group, bool striped, SendAudio send)
        {
            var parity = bytes.AsSpan(Recovery.ParityHeader);
            if (Count == 0)
            {
                BinaryPrimitives.WriteInt64LittleEndian(bytes, ~current);
                audio.CopyTo(parity);
                size = length = audio.Length;
            }
            else
            {
                int common = Math.Min(size, audio.Length);
                Recovery.Xor(parity, audio[..common]);
                audio[common..].CopyTo(parity[common..]);
                size = Math.Max(size, audio.Length);
                length ^= audio.Length;
            }
            if (++Count < group) return false;
            bytes[Recovery.Header] = (byte)(Count | (striped ? 128 : 0));
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(Recovery.Header + 1), (ushort)length);
            send(bytes.AsSpan(0, Recovery.ParityHeader + size));
            Count = 0;
            return true;
        }
    }
}

internal enum RepairResult { Complete, Waiting, Expired }

internal sealed class RecoveryReader(Playout queue, PathFeedback? feedback = null)
{
    // Parity can overtake its data. Keep at most four unresolved blocks and
    // retry only when a member arrives. Reuse Playout's 64-slot packet store.
    readonly byte[] pending = new byte[4 * Recovery.Capacity];
    readonly int[] sizes = new int[4];
    int cursor, active;

    public bool Read(ReadOnlySpan<byte> data)
    {
        if (data.Length is <= Recovery.Header or > Recovery.Capacity) return false;
        long index = BinaryPrimitives.ReadInt64LittleEndian(data);
        if (index >= 0)
        {
            if (index > long.MaxValue / 2 || data.Length > Audio.Bytes + Recovery.Header) return false;
            feedback?.Arrived(index);
            queue.Push(index, data[Recovery.Header..]);
            if (active > 0) Revisit(index);
            return true;
        }
        if (data.Length <= Recovery.ParityHeader || ~index > long.MaxValue / 2 - 2 * Recovery.MaxGroup ||
            (data[Recovery.Header] & 127) is < 2 or > Recovery.MaxGroup) return false;
        if (Apply(~index, data) == RepairResult.Waiting)
        {
            int slot = cursor++ & 3;
            if (sizes[slot] == 0) active++;
            sizes[slot] = data.Length;
            data.CopyTo(pending.AsSpan(slot * Recovery.Capacity));
        }
        return false;
    }

    void Revisit(long index)
    {
        for (int i = 0; i < sizes.Length; i++)
        {
            if (sizes[i] == 0) continue;
            var block = pending.AsSpan(i * Recovery.Capacity, sizes[i]);
            long start = ~BinaryPrimitives.ReadInt64LittleEndian(block);
            if (index < start) continue;
            if (index < start + (block[Recovery.Header] & 127) * (1 + (block[Recovery.Header] >> 7)))
            {
                if (Apply(start, block) == RepairResult.Waiting) continue;
            }
            else if (index - start < 64) continue;
            sizes[i] = 0;
            active--;
        }
    }

    RepairResult Apply(long start, ReadOnlySpan<byte> block) =>
        queue.Repair(start, block[Recovery.Header] & 127, 1 + (block[Recovery.Header] >> 7),
            BinaryPrimitives.ReadUInt16LittleEndian(block[(Recovery.Header + 1)..]),
            block[Recovery.ParityHeader..]);
}
