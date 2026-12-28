using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Relay.Voice;

// Only reads FP32 initializers and constants from the exact hash-pinned
// exports in VoiceModels. No arbitrary graphs, external files or executable
// model code. Decoding is done once, off the media thread.
internal sealed class Weights
{
    readonly Dictionary<string, float[]> values = new(StringComparer.Ordinal);

    public float[] Get(string key, int count)
    {
        if (!values.TryGetValue(key, out var value) || value.Length != count)
            throw new InvalidDataException($"Unexpected shape for {key}");
        return value;
    }

    public Weights(ReadOnlySpan<byte> model)
    {
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException();
        var graph = new Fields(Field(model, 7));
        while (graph.Next(out int field, out var item))
        {
            if (field == 5) ReadTensor(item);
            else if (field == 1 && Field(item, 4).SequenceEqual("Constant"u8))
                ReadTensor(Field(Field(item, 5), 5), Field(item, 2));
        }
    }

    public static Dictionary<string, Weights> Archive(byte[] data)
    {
        using var file = new MemoryStream(data, writable: false);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        var layers = new Dictionary<string, Weights>();
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.EntryType != TarEntryType.RegularFile || !entry.Name.EndsWith(".onnx", StringComparison.Ordinal)) continue;
            if (entry.Length is <= 0 or > 5_000_000 || layers.Count >= 3 || entry.DataStream == null)
                throw new InvalidDataException();
            byte[] graph = GC.AllocateUninitializedArray<byte>((int)entry.Length);
            entry.DataStream.ReadExactly(graph);
            layers.Add(Path.GetFileNameWithoutExtension(entry.Name), new Weights(graph));
        }
        return layers;
    }

    void ReadTensor(ReadOnlySpan<byte> tensor, ReadOnlySpan<byte> name = default)
    {
        if (!Field(tensor, 2).SequenceEqual([ (byte)1 ])) return;
        var raw = Field(tensor, 9);
        if (raw.IsEmpty || raw.Length % 4 != 0) return;
        if (name.IsEmpty) name = Field(tensor, 8);
        values.Add(Encoding.UTF8.GetString(name), MemoryMarshal.Cast<byte, float>(raw).ToArray());
    }

    static ReadOnlySpan<byte> Field(ReadOnlySpan<byte> data, int id)
    {
        var fields = new Fields(data);
        while (fields.Next(out int field, out var bytes))
            if (field == id) return bytes;
        return default;
    }

    ref struct Fields(ReadOnlySpan<byte> input)
    {
        ReadOnlySpan<byte> remaining = input;

        int Varint()
        {
            int value = 0;
            for (int i = 0; i < Math.Min(remaining.Length, 10); i++)
            {
                byte b = remaining[i];
                if (i < 5) value |= (b & 127) << (7 * i);
                if (b < 128)
                {
                    remaining = remaining[(i + 1)..];
                    return value;
                }
            }
            throw new InvalidDataException();
        }

        public bool Next(out int field, out ReadOnlySpan<byte> bytes)
        {
            field = 0;
            bytes = default;
            if (remaining.IsEmpty) return false;
            int tag = Varint();
            field = tag >> 3;
            if ((tag & 7) == 0)
            {
                var start = remaining;
                Varint();
                bytes = start[..(start.Length - remaining.Length)];
                return true;
            }
            int length = (tag & 7) switch
            {
                1 => 8, 2 => Varint(), 5 => 4, _ => throw new InvalidDataException()
            };
            if ((uint)length > (uint)remaining.Length) throw new InvalidDataException();
            bytes = remaining[..length];
            remaining = remaining[length..];
            return true;
        }
    }
}
