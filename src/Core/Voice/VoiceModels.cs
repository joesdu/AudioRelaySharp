using System.Buffers;
using System.Net;
using System.Security.Cryptography;
using Relay.Voice;

namespace Relay;

public enum NoiseModel { None, Gtcrn, DeepFilterNet3, DeepFilterNet2 }

public sealed record VoiceModel(NoiseModel Id, string Title, string File, string Hash, int Bytes, int DelayMs, Uri Download)
{
    const string Github = "https://raw.githubusercontent.com/";
    const string DeepFilter = Github + "Rikorose/DeepFilterNet/7b14b895fe7fc42cab72b4a4c1e49c982bd6404b/models/";

    public static IReadOnlyList<VoiceModel> All { get; } = Array.AsReadOnly<VoiceModel>(
    [
        new(NoiseModel.Gtcrn, "GTCRN", "gtcrn.onnx", "f648b02f2d7ff96ebcb0eec2219688a08ed12fe7e3d50f248605a90eba8cad17",
            352084, 34, new(Github + "Xiaobin-Rong/gtcrn/502ebfab64da7c4a9af78dcb9c6ceef1ebb01c73/stream/onnx_models/gtcrn.onnx")),
        new(NoiseModel.DeepFilterNet3, "DeepFilterNet 3", "DeepFilterNet3_onnx.tar.gz",
            "c94d91f70911001c946e0fabb4aa9adc37045f45a03b56008cb0c8244cb63616", 7983136, 40,
            new(DeepFilter + "DeepFilterNet3_onnx.tar.gz")),
        new(NoiseModel.DeepFilterNet2, "DeepFilterNet 2", "DeepFilterNet2_onnx.tar.gz",
            "412e81d8d1779b8f925ac4b53472655a9f866c4af73dbf930ab587359f631628", 8628375, 40,
            new(DeepFilter + "DeepFilterNet2_onnx.tar.gz"))
    ]);

    public static VoiceModel Get(NoiseModel id) => All.First(m => m.Id == id);
}

// Model files are optional, data-only and version-pinned. Never interpret a
// URL, file name or graph supplied in settings. A failed update leaves the
// last verified file in place, and merely visiting the panel is offline.
public sealed class VoiceModels(string profile)
{
    public string Folder { get; } = Path.Combine(profile, "models");
    public string Location(NoiseModel id) => Path.Combine(Folder, VoiceModel.Get(id).File);
    public bool Present(NoiseModel id) => File.Exists(Location(id));

    static void Verify(VoiceModel model, byte[] data)
    {
        if (data.Length != model.Bytes || !Convert.ToHexStringLower(SHA256.HashData(data)).Equals(model.Hash, StringComparison.Ordinal))
            throw new InvalidDataException("模型校验失败，请重新下载");
    }

    internal Func<SpectralFilter>? Load(NoiseModel id)
    {
        if (id == NoiseModel.None) return null;
        var model = VoiceModel.Get(id);
        using var file = File.OpenRead(Location(id));
        if (file.Length != model.Bytes) throw new InvalidDataException("模型大小不正确，请重新下载");
        byte[] data = GC.AllocateUninitializedArray<byte>(model.Bytes);
        file.ReadExactly(data);
        Verify(model, data);
        if (id == NoiseModel.Gtcrn)
        {
            var gt = new Gtcrn(new Weights(data));
            return () => new SpeechFilter(gt);
        }
        var df = new DeepFilterNet(Weights.Archive(data), id == NoiseModel.DeepFilterNet3);
        return () => new WidebandFilter(df);
    }

    public Task DownloadAsync(NoiseModel id, CancellationToken token, Action<int>? progress = null) =>
        DownloadAsync(id, new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, token, progress);

    internal async Task DownloadAsync(NoiseModel id, HttpMessageHandler handler, CancellationToken token,
        Action<int>? progress = null)
    {
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
        var model = VoiceModel.Get(id);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        using var response = await client.GetAsync(model.Download, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
            .ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
        if (response.Content.Headers.ContentLength is { } size && size != model.Bytes)
            throw new InvalidDataException("模型大小不正确，请重新下载");
        using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        await Install(stream, model, progress, deadline.Token).ConfigureAwait(false);
    }

    public Task<NoiseModel> ImportAsync(Stream input, CancellationToken token) => Install(input, null, null, token);

    // Both network and local documents go through the same bounded pass.
    // A picked file may be a non-seekable Android content URI. Its name and
    // advertised length never control the output path or model selection.
    async Task<NoiseModel> Install(Stream input, VoiceModel? expected, Action<int>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Folder);
        int limit = expected?.Bytes ?? VoiceModel.All.Max(m => m.Bytes);
        string tmp = Path.Combine(Folder, "." + Guid.NewGuid().ToString("N") + ".part");
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            int total = 0;
            await using (var dest = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
            {
                while (true)
                {
                    int n = await input.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, limit - total + 1)), token)
                        .ConfigureAwait(false);
                    if (n == 0) break;
                    total += n;
                    if (total > limit) throw new InvalidDataException("模型大小不正确，请重新下载");
                    digest.AppendData(buffer, 0, n);
                    await dest.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                    progress?.Invoke(total * 100 / limit);
                }
            }
            string sha = Convert.ToHexStringLower(digest.GetHashAndReset());
            var model = expected ?? VoiceModel.All.FirstOrDefault(m => total == m.Bytes && m.Hash == sha);
            if (model == null || model.Bytes != total || model.Hash != sha)
                throw new InvalidDataException("模型校验失败，请重新下载");
            token.ThrowIfCancellationRequested();
            File.Move(tmp, Location(model.Id), overwrite: true);
            return model.Id;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            File.Delete(tmp);
        }
    }
}
