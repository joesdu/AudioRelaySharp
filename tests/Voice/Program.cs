using System.Diagnostics;
using System.Runtime.InteropServices;
using Relay;
using Relay.Voice;

string folder = args.Single();
ReadOnlySpan<float> Reference(string name) =>
    MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(Path.Combine(folder, name + ".ref")));

static float Difference(ReadOnlySpan<float> expected, ReadOnlySpan<float> output)
{
    float delta = 0;
    for (int i = 0; i < output.Length; i++)
        delta = Math.Max(delta, Math.Abs(output[i] - expected[i]));
    return delta;
}

void CheckStream(string name, SpectralFilter filter)
{
    var source = Path.Combine(folder, "input.raw");
    if (!File.Exists(source)) return;
    var data = File.ReadAllBytes(source);
    var samples = MemoryMarshal.Cast<byte, float>(data.AsSpan());
    var start = Stopwatch.GetTimestamp();
    for (int i = 0; i < samples.Length; i += 240)
        filter.Process(samples.Slice(i, Math.Min(240, samples.Length - i)));
    var elapsed = Stopwatch.GetElapsedTime(start);
    Console.WriteLine($"{name} RTF {elapsed.TotalSeconds * 48000 / samples.Length:F4}");
    foreach (float v in samples) if (!float.IsFinite(v)) throw new InvalidDataException();
    File.WriteAllBytes(Path.Combine(folder, name + ".raw"), data);
    filter.Reset();
    samples.Clear();
    filter.Process(samples[..4800]);
    foreach (float v in samples[..4800]) if (v != 0) throw new InvalidDataException("State leaked after reset");
}

var temp = Directory.CreateTempSubdirectory();
try
{
    var store = new VoiceModels(temp.FullName);
    foreach (var item in VoiceModel.All)
    {
        using var input = File.OpenRead(Path.Combine(folder, item.File));
        if (store.ImportAsync(input, CancellationToken.None).GetAwaiter().GetResult() != item.Id ||
            store.Load(item.Id) == null) throw new InvalidDataException(item.File);
    }
}
finally { temp.Delete(true); }

int failures = 0;
foreach (int version in new[] { 2, 3 })
{
    var file = Path.Combine(folder, $"DeepFilterNet{version}_onnx.tar.gz");
    var net = new DeepFilterNet(Weights.Archive(File.ReadAllBytes(file)), version == 3);
    CheckStream("df" + version, new WidebandFilter(net));
    var model = new DeepFilterNet.State(net);
    var reference = Reference("df" + version);
    var output = new float[32 + 960];
    float error = 0;
    long start = 0, allocated = 0;
    for (int pass = 0; pass < 12; pass++)
    {
        if (pass == 4)
        {
            start = Stopwatch.GetTimestamp();
            allocated = GC.GetAllocatedBytesForCurrentThread();
        }
        model.Reset();
        for (int t = 0; t < 32; t++)
        {
            var row = reference[(t * 1216)..];
            model.Predict(row[..32], row[32..224], output.AsSpan(0, 32), output.AsSpan(32));
            error = Math.Max(error, Difference(row[224..], output));
        }
    }
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 256;
    Console.WriteLine($"DF{version} max absolute error {error:G4}, {ms:F3} ms per hop, {allocated} bytes");
    if (!(error < 0.0002f) || allocated != 0) failures++;
}
{
    var net = new Gtcrn(new Weights(File.ReadAllBytes(Path.Combine(folder, "gtcrn.onnx"))));
    CheckStream("gtcrn", new SpeechFilter(net));
    var model = new Gtcrn.State(net);
    var reference = Reference("gtcrn");
    var output = new float[514];
    float error = 0;
    long start = 0, allocated = 0;
    for (int pass = 0; pass < 12; pass++)
    {
        if (pass == 4)
        {
            start = Stopwatch.GetTimestamp();
            allocated = GC.GetAllocatedBytesForCurrentThread();
        }
        model.Reset();
        for (int t = 0; t < 32; t++)
        {
            var row = reference[(t * 1028)..];
            model.Predict(row[..514], output);
            error = Math.Max(error, Difference(row[514..], output));
        }
    }
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 256;
    Console.WriteLine($"GTCRN max absolute error {error:G4}, {ms:F3} ms per hop, {allocated} bytes");
    if (!(error < 0.0002f) || allocated != 0) failures++;
}
return failures;
