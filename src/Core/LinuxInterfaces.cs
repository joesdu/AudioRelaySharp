using System.Net;
using System.Runtime.InteropServices;

namespace Relay;

// Discovery only needs live IPv4 addresses and masks. The full Linux
// NetworkInterface snapshot also reads routes, DNS and per-interface files
// from procfs on every scan. Keep the list fresh without caching stale IPs.
internal static unsafe partial class LinuxInterfaces
{
    const uint Up = 0x1, Loopback = 0x8, Running = 0x40;
    const ushort Inet = 2;

    // Prefixes of Linux struct ifaddrs and sockaddr_in. Follow native pointers
    // only while the owning list is alive, copying the four network-order bytes.
    [StructLayout(LayoutKind.Sequential)]
    struct Entry
    {
        public Entry* Next;
        public nint Name;
        public uint Flags;
        public Address* Ip;
        public Address* Mask;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Address
    {
        public ushort Family, Port;
        public uint Value;
    }

    [LibraryImport("libc")]
    private static partial int getifaddrs(out Entry* first);
    [LibraryImport("libc")]
    private static partial void freeifaddrs(Entry* first);

    internal static bool TryRead(List<(IPAddress Ip, IPAddress Broadcast)> result)
    {
        Entry* first;
        try { if (getifaddrs(out first) != 0) return false; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
        try
        {
            for (var p = first; p != null; p = p->Next)
            {
                if ((p->Flags & (Up | Loopback | Running)) != (Up | Running) ||
                    p->Ip == null || p->Ip->Family != Inet || p->Mask == null || p->Mask->Family != Inet) continue;
                uint broadcast = p->Ip->Value | ~p->Mask->Value;
                result.Add((new IPAddress(new ReadOnlySpan<byte>(&p->Ip->Value, 4)),
                    new IPAddress(new ReadOnlySpan<byte>(&broadcast, 4))));
            }
            return true;
        }
        finally { freeifaddrs(first); }
    }
}
