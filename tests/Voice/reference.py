"""Generate deterministic, independent ONNX Runtime fixtures. Run in a scratch folder."""
from pathlib import Path
import hashlib
import io
import tarfile
import urllib.request

import numpy as np
import onnxruntime as ort

BASE = "https://raw.githubusercontent.com/"
DF = BASE + "Rikorose/DeepFilterNet/7b14b895fe7fc42cab72b4a4c1e49c982bd6404b/models/"
GT = BASE + "Xiaobin-Rong/gtcrn/502ebfab64da7c4a9af78dcb9c6ceef1ebb01c73/stream/onnx_models/"
STEPS = 32


def fetch(url, sha):
    path = Path(url.split("/")[-1])
    if not path.exists():
        with urllib.request.urlopen(url, timeout=60) as response:
            path.write_bytes(response.read())
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != sha:
        raise ValueError(path.name)
    return data


def session(graph):
    options = ort.SessionOptions()
    options.intra_op_num_threads = 1
    return ort.InferenceSession(graph, options, providers=["CPUExecutionProvider"])


def deep_filter(n, sha):
    raw = fetch(DF + f"DeepFilterNet{n}_onnx.tar.gz", sha)
    with tarfile.open(fileobj=io.BytesIO(raw), mode="r:gz") as archive:
        layers = {Path(entry.name).stem: session(archive.extractfile(entry).read())
                  for entry in archive if entry.name.endswith(".onnx")}
    rng = np.random.default_rng(6)
    erb = rng.normal(0, .2, (1, 1, STEPS, 32)).astype("float32")
    spec = rng.normal(0, .09, (1, 2, STEPS, 96)).astype("float32")
    result = layers["enc"].run(None, {"feat_erb": erb, "feat_spec": spec})
    encoded = {k.name: v for k, v in zip(layers["enc"].get_outputs(), result)}

    def decode(name):
        net = layers[name]
        return net.run(None, {x.name: encoded[x.name] for x in net.get_inputs()})[0]

    gains = decode("erb_dec").reshape(STEPS, -1)
    coef = decode("df_dec").reshape(STEPS, -1)
    np.concatenate([erb.reshape(STEPS, -1), spec.transpose(0, 2, 1, 3).reshape(STEPS, -1),
                    gains, coef], axis=1).tofile(f"df{n}.ref")


def gtcrn():
    model = session(fetch(GT + "gtcrn.onnx", "f648b02f2d7ff96ebcb0eec2219688a08ed12fe7e3d50f248605a90eba8cad17"))
    inputs = model.get_inputs()
    state = [np.zeros(x.shape, dtype="float32") for x in inputs[1:]]
    rng = np.random.default_rng(6)
    with open("gtcrn.ref", "wb") as output:
        for _ in range(STEPS):
            mix = rng.normal(0, 1, (1, 257, 1, 2)).astype("float32")
            audio, *state = model.run(None, {x.name: v for x, v in zip(inputs, [mix, *state])})
            mix.tofile(output)
            audio.tofile(output)


if __name__ == "__main__":
    deep_filter(2, "412e81d8d1779b8f925ac4b53472655a9f866c4af73dbf930ab587359f631628")
    deep_filter(3, "c94d91f70911001c946e0fabb4aa9adc37045f45a03b56008cb0c8244cb63616")
    gtcrn()
