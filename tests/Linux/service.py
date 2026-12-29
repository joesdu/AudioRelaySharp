"""Exercise the packaged service, CLI and TUI against isolated PipeWire endpoints."""
import json
import os
from pathlib import Path
import subprocess as sp
import sys
import time

if os.environ.get("ARS_PRIVATE_AUDIO_TEST") != "1":
    raise SystemExit("Use scripts/test-pipewire.sh --service BINARY")
binary = str(Path(sys.argv[1]).resolve())
root = Path(os.environ["XDG_RUNTIME_DIR"])
children = []


def check_device_listing():
    # Feed the actual NativeAOT CLI a graph larger than the JSON read buffer.
    # Most objects are unrelated to the small list shown to the user.
    graph = root / "graph.json"
    graph.write_text(json.dumps([
        {"info": {"params": {"ignored": "x" * 100000}}},
        {"info": None},
        {"info": {"props": {"media.class": "Video/Source", "node.name": "camera"}}},
        {"info": {"props": {"media.class": "Audio/Sink", "node.name": "ars.hidden"}}},
        {"info": {"props": {"media.class": "Audio/Source", "node.name": "input", "node.description": "麦克风"}}},
        {"info": {"props": {"media.class": "Audio/Sink", "node.name": "headset"}}}
    ]))
    probe = root / "pw-dump"
    probe.write_text('#!/bin/sh\nexec cat "$XDG_RUNTIME_DIR/graph.json"\n')
    probe.chmod(0o700)
    env = dict(os.environ, ARS_LINUX_AUDIO="pipewire", PATH=str(root) + os.pathsep + os.environ["PATH"])
    listing = sp.check_output([binary, "--devices"], env=env, timeout=6, encoding="utf-8")
    assert "in:input" in listing and "麦克风" in listing
    assert "out:headset" in listing and "loop:headset" in listing
    assert "ars.hidden" not in listing and "camera" not in listing


def start(name, **locale):
    env = dict(os.environ, ARS_PROFILE=str(root / name), ARS_LOCAL_ONLY="1", ARS_LINUX_AUDIO="pipewire", **locale)
    for display in ("DISPLAY", "WAYLAND_DISPLAY", "WAYLAND_SOCKET"):
        env.pop(display, None)
    proc = sp.Popen([binary, "serve"], env=env, stdin=sp.DEVNULL)
    children.append(proc)

    def run(*args, ok=True):
        rc = sp.run([binary, *args, "--json"], text=True, capture_output=True, timeout=10, env=env)
        result = json.loads(rc.stdout)
        assert (rc.returncode == 0) == result["ok"] == ok, (args, result, rc.stderr)
        return result

    run("set", "name", name)
    return run, env


def poll(run, ready):
    deadline = time.monotonic() + 8
    while True:
        state = run("status")["state"]
        if ready(state):
            return state
        if time.monotonic() > deadline:
            raise RuntimeError(state)
        time.sleep(.1)


try:
    check_device_listing()
    a, host = start("Studio", LC_ALL="C", LANG="zh_CN.UTF-8")
    b, client = start("Phone", LC_ALL="", LC_MESSAGES="zh_TW.UTF-8", LANG="en_US.UTF-8")
    assert json.loads((root / "Studio" / "settings.json").read_text())["English"] is True
    assert json.loads((root / "Phone" / "settings.json").read_text())["English"] is False
    assert "no display" in a("gui", ok=False)["text"]
    b("set", "ptt", "on")
    b("mic", "on", ok=False)
    b("mic", "toggle", ok=False)
    assert b("status")["state"]["micMuted"]
    b("set", "ptt", "off")
    b("mic", "on")
    assert a("scene", "host", "headset", "preview")["plan"]["sink"] == "virtual"
    a("route", "host", "virtual", "virtual")
    a("host", "on")
    port = a("status")["state"]["port"]
    b("route", "client", "virtual", "virtual", "256", "32")
    a("fec", "on")
    b("fec", "on")
    a("voice", "meeting")
    a("voice", "ai", "df3", ok=False)
    b("connect", f"127.0.0.1:{port}")
    left, right = [poll(r, lambda s: s["requests"])["requests"][0] for r in (a, b)]
    assert left["code"] == right["code"] and len(left["code"]) == 6
    a("allow", "0000000", ok=False)
    a("allow", left["code"])
    poll(a, lambda s: not s["requests"] and s["links"][0]["pairingCode"] == left["code"])
    assert "Verify " + left["code"] in a("requests")["text"]
    b("allow", right["code"])
    states = [poll(r, lambda s: s["links"] and s["links"][0]["received"] > 5) for r in (a, b)]
    first, second = [s["links"][0] for s in states]
    assert first["pairingCode"] == second["pairingCode"] == ""
    assert first["sendCodec"] == "Opus256" and second["sendCodec"] == "Opus32", states
    assert first["transport"] == second["transport"] == "UDP"
    a("gain", first["key"], "send", "67")
    b("buffer", "normal")
    b("mic", "off")
    b("volume", "185", ok=False)
    data = poll(b, lambda s: s["links"][0]["parity"] > 5)
    assert data["micMuted"] and data["links"][0]["bufferMs"] >= 25, data
    print("Duplex service", data["links"][0])
    text = sp.check_output([binary, "tui"], env=client, input="mic on\nstatus\nq\n", text=True, timeout=10)
    assert "Opus 256" in text and not b("status")["state"]["micMuted"]
    a("disconnect", first["key"])
    poll(b, lambda s: not s["links"])
    for r in (a, b):
        r("shutdown")
    for server in children:
        assert server.wait(5) == 0
    print("Service control, IPC pairing, duplex audio and TUI passed")
finally:
    for child in children:
        if child.poll() is None:
            child.terminate()
            try:
                child.wait(5)
            except sp.TimeoutExpired:
                child.kill()
