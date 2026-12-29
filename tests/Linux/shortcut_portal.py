"""A private GlobalShortcuts test portal. Used only by window_service.py."""
import os
import subprocess as sp
import time

import dbus
import dbus.service
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

PATH = "/org/freedesktop/portal/desktop"
GLOBAL = "org.freedesktop.portal.GlobalShortcuts"


def nested_niri(root, wait, send):
    config = root / "niri.kdl"
    config.write_text("""
animations { off; }
hotkey-overlay { skip-at-startup; }
xwayland-satellite { off; }
layout {
    gaps 0
    focus-ring { off; }
}
window-rule { open-floating true; }
""")
    with (root / "niri.log").open("w") as log:
        wm = sp.Popen(["niri", "-c", config], env=dict(os.environ, WINIT_UNIX_BACKEND="x11"),
                      stdout=log, stderr=log)
    try:
        display = wait(lambda: next((p for p in root.glob("wayland-*") if p.is_socket()), None), "Wayland")
        socket = wait(lambda: next(root.glob("niri.*.sock"), None), "niri IPC")
        output = wait(lambda: send("search", "--onlyvisible", "--maxdepth", 1, "--name", ".*").splitlines()[1:],
                      "nested output")[0]
        send("windowmove", output, 0, 0, "windowsize", output, 1600, 1000, "windowfocus", output)
        os.environ.update(NIRI_SOCKET=str(socket), XDG_CURRENT_DESKTOP="niri", WAYLAND_DISPLAY=display.name,
                          XDG_SESSION_TYPE="wayland", AWAUI_LINUX_BACKEND="wayland",
                          AWAUI_LINUX_LOG=str(root / "host.log"))
        time.sleep(.25)
        return wm
    except BaseException:
        wm.terminate()
        print((root / "niri.log").read_text()[-1000:])
        raise


class Request(dbus.service.Object):
    @dbus.service.signal("org.freedesktop.portal.Request", signature="ua{sv}")
    def Response(self, code, data):
        pass


class Session(dbus.service.Object):
    @dbus.service.signal("org.freedesktop.portal.Session", signature="a{sv}")
    def Closed(self, data):
        pass


class Portal(dbus.service.Object):
    def __init__(self):
        DBusGMainLoop(set_as_default=True)
        self.loop = GLib.MainContext.default()
        self.bus = dbus.SessionBus()
        name = dbus.service.BusName("org.freedesktop.portal.Desktop", self.bus, do_not_queue=True)
        super().__init__(name, PATH)
        self.registered = self.bound = False
        self.preferred = None

    def pump(self):
        while self.loop.pending():
            self.loop.iteration(False)

    @dbus.service.method("org.freedesktop.host.portal.Registry", in_signature="sa{sv}", out_signature="")
    def Register(self, identity, options):
        assert identity == "AudioRelaySharp"
        self.registered = True

    @dbus.service.method(dbus.PROPERTIES_IFACE, in_signature="ss", out_signature="v")
    def Get(self, interface, name):
        assert self.registered and interface == GLOBAL and name == "version"
        return dbus.UInt32(2)

    def response(self, options, data):
        path = f"{PATH}/request/{self.client}/{options['handle_token']}"
        request = Request(self.bus, path)
        # Deliberately signal before replying to exercise fast implementations.
        request.Response(0, data)
        request.remove_from_connection()
        return dbus.ObjectPath(path)

    @dbus.service.method(GLOBAL, in_signature="a{sv}", out_signature="o", sender_keyword="sender")
    def CreateSession(self, options, sender):
        self.client = sender[1:].replace(".", "_")
        self.path = f"{PATH}/session/{self.client}/{options['session_handle_token']}"
        self.session = Session(self.bus, self.path)
        return self.response(options, {"session_handle": dbus.String(self.path)})

    @dbus.service.method(GLOBAL, in_signature="oa{sv}", out_signature="o")
    def ListShortcuts(self, session, options):
        return self.response(options, {"shortcuts": dbus.Array([], signature="(sa{sv})")})

    @dbus.service.method(GLOBAL, in_signature="oa(sa{sv})sa{sv}", out_signature="o")
    def BindShortcuts(self, session, keys, parent, options):
        assert session == self.path and len(keys) == 1 and keys[0][0] == "microphone"
        self.preferred = keys[0][1]["preferred_trigger"]
        self.bound = True
        bindings = dbus.Array([("microphone", {"trigger_description": "Super+F7"})], signature="(sa{sv})")
        return self.response(options, {"shortcuts": bindings})

    @dbus.service.signal(GLOBAL, signature="osta{sv}")
    def Activated(self, session, key, timestamp, data):
        pass

    @dbus.service.signal(GLOBAL, signature="osta{sv}")
    def Deactivated(self, session, key, timestamp, data):
        pass

    @dbus.service.signal(GLOBAL, signature="oa(sa{sv})")
    def ShortcutsChanged(self, session, keys):
        pass

    def activate(self, variant=""):
        self.Activated(self.path + ("_other" if variant == "not-our-session" else ""),
                       "other" if variant == "wrong-shortcut" else "microphone", 1, {})

    def release(self):
        self.Deactivated(self.path, "microphone", 2, {})

    def remap(self):
        self.ShortcutsChanged(self.path, [("microphone", {"trigger_description": "Alt+F7"})])

    def close(self):
        self.session.Closed({})
