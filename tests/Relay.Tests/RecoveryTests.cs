using System.Buffers.Binary;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Relay;

namespace RelayTests;

[TestClass]
public sealed class RecoveryTests
{
    [TestMethod]
    [DataRow(0, true)]
    [DataRow(1, false)]
    [DataRow(2, false)]
    [DataRow(3, true)]
    public void RestoresVariableLengthFramesEvenWhenParityArrivesFirst(int missing, bool parityFirst)
    {
        var packets = new List<byte[]>();
        var writer = new RecoveryWriter(data => packets.Add(data.ToArray()));
        byte[][] source = [new byte[Audio.Bytes], new byte[3], new byte[93], new byte[479]];
        var random = new Random(217);
        foreach (var audio in source)
        {
            random.NextBytes(audio);
            writer.Write(audio, 4);
        }
        Assert.HasCount(5, packets);
        var q = new Playout();
        var reader = new RecoveryReader(q);
        if (parityFirst) reader.Read(packets[^1]);
        foreach (int i in new[] { 1, 0, 3, 2 })
            if (i != missing) reader.Read(packets[i]);
        if (!parityFirst) reader.Read(packets[^1]);
        Assert.AreEqual(1, q.Recovered);
        var output = new byte[Audio.Bytes];
        foreach (var expected in source)
        {
            Assert.AreEqual(expected.Length, q.Pop(output, 5));
            CollectionAssert.AreEqual(expected, output[..expected.Length]);
        }
    }

    [TestMethod]
    public void AlreadyPlayedMemberIsAvailableButLateRecoveryNeverRewindsTheClock()
    {
        var records = new List<byte[]>();
        var writer = new RecoveryWriter(data => records.Add(data.ToArray()));
        for (int i = 0; i < 8; i++) writer.Write([(byte)i], 2);
        var queue = new Playout();
        var reader = new RecoveryReader(queue);
        var output = new byte[Audio.Bytes];
        reader.Read(records[0]);
        Assert.AreEqual(1, queue.Pop(output, 5));
        reader.Read(records[2]);
        Assert.AreEqual(1, queue.Pop(output, 5));
        Assert.AreEqual(1, output[0]);
        reader.Read(records[4]);
        Assert.AreEqual(0, queue.Pop(output, 5));
        reader.Read(records[5]);
        Assert.AreEqual(1, queue.Pop(output, 5));
        Assert.AreEqual(3, output[0]);
        Assert.AreEqual(1L, queue.Recovered);
        // Two losses in a block and malformed lengths must leave holes, never synthesize rubbish.
        reader.Read(records[8]);
        reader.Read(records[9]);
        var bad = records[11];
        BinaryPrimitives.WriteUInt16LittleEndian(bad.AsSpan(9), 60000);
        reader.Read(bad);
        Assert.AreEqual(1L, queue.Recovered);
        Assert.AreEqual(3, queue.QueuedMs / 5);
        Assert.IsFalse(reader.Read([]));
        Assert.IsFalse(reader.Read(new byte[Recovery.Capacity + 1]));
    }

    [TestMethod]
    public void CongestionSuppressesRepairAndPlayoutBudgetCapsGroupSize()
    {
        var policy = new RecoveryPolicy(RepairMode.Auto, 5);
        long good = PathFeedback.Pack(140, 0, 25), bad = PathFeedback.Pack(140, 2, 25);
        Assert.AreEqual(0, policy.Observe(good, 12));
        Assert.AreEqual(0, policy.Observe(PathFeedback.Pack(140, 1, 25), 14));
        Assert.AreEqual(5, policy.Observe(bad, 16));
        Assert.AreEqual(2, policy.Observe(PathFeedback.Pack(140, 2, 10), 16));
        Assert.AreEqual(0, policy.Observe(PathFeedback.Pack(140, 4, 5), 16));
        Assert.AreEqual(0, policy.Observe(bad, 105));
        Assert.IsTrue(policy.Congested);
        for (int i = 0; i < 2; i++) Assert.AreEqual(0, policy.Observe(bad, 13));
        Assert.AreEqual(5, policy.Observe(bad, 14));
        Assert.IsFalse(policy.Congested);
        for (int i = 0; i < 6; i++) policy.Observe(good, 12);
        Assert.AreEqual(0, policy.Observe(good, 12));
        Assert.AreEqual(0, new RecoveryPolicy(RepairMode.Off, 5).Observe(bad, 13));
        Assert.AreEqual(0, new RecoveryPolicy(RepairMode.On, 5).Observe(-1, 13));
    }

    [TestMethod]
    public void DeterministicImpairmentsShowRecoveryWithoutExtraPlayoutOrAllocations()
    {
        // Identical 5 ms, 10 ms playout, two isolated losses and one two-packet
        // burst per 700 ms. Feed back the same RTT ramp to both senders.
        static (long Missed, long Restored, int Parity, long Allocated) Run(RepairMode mode, int buffer = 10)
        {
            var meter = new Meter();
            var queue = meter.Queue;
            var feedback = new PathFeedback(meter);
            var reader = new RecoveryReader(queue, feedback);
            var policy = new RecoveryPolicy(mode, 5);
            int parity = 0;
            var writer = new RecoveryWriter(frame =>
            {
                long seq = BinaryPrimitives.ReadInt64LittleEndian(frame);
                if (seq < 0) parity++;
                else if (seq % 140 is 20 or 65 or 100 or 101) return;
                reader.Read(frame);
            });
            var samples = new byte[Audio.Bytes];
            var scratch = new byte[Audio.Bytes];
            int group = 0;
            long before = 0;
            for (int i = 0; i < 14000; i++)
            {
                if (i == 1400) before = GC.GetAllocatedBytesForCurrentThread();
                if (i % 140 == 0)
                    group = policy.Observe(feedback.Sample(), i is >= 4200 and < 4900 ? 100 : 12);
                BinaryPrimitives.WriteInt32LittleEndian(samples, i);
                writer.Write(samples, group, policy.Interleave);
                if (queue.Pop(scratch, buffer) > 0 && BinaryPrimitives.ReadInt32LittleEndian(scratch) < i - buffer / 5 - 2)
                    Assert.Fail("Reordered playback");
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(buffer, queue.TargetMs);
            return (queue.Missing, queue.Recovered, parity, allocated);
        }
        var off = Run(RepairMode.Off);
        var adaptive = Run(RepairMode.Auto);
        var striped = Run(RepairMode.Auto, 25);
        Console.WriteLine($"off={off} auto={adaptive} striped={striped}");
        Assert.AreEqual(off.Missed, striped.Missed + striped.Restored);
        Assert.IsTrue(striped.Missed < 60);
        Assert.IsTrue(striped.Parity < adaptive.Parity);
        Assert.AreEqual(0L, striped.Allocated);
        Assert.AreEqual(400L, off.Missed);
        Assert.AreEqual(off.Missed, adaptive.Missed + adaptive.Restored);
        Assert.IsTrue(adaptive.Restored > 160 && adaptive.Missed >= 200);
        Assert.IsTrue(adaptive.Parity is > 0 and < 6900);
        Assert.AreEqual(0L, adaptive.Allocated);
    }
}
