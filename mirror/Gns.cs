using System.Runtime.InteropServices;
using Microsoft.Win32;

// Terraria's own UDP network library, loaded from the user's copy of the game. It isn't included here.
static unsafe class Gns
{
    const string Lib = "GNS_Wrapper";
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern void GNS_Startup();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern uint GNS_Recieve(byte* buffer, ref int size, int max);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int GNS_ConnectionEvents(uint* events, int max);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern uint GNS_Listen(int port);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern uint GNS_ConnectString(string address);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern void GNS_CloseSocket(uint socket);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern void GNS_SocketSend(uint socket, byte* data, int size);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern byte GNS_GetSocketAddress(uint socket, IntPtr buffer, int size);

    const int ChunkSize = 8192; // what the game uses
    static readonly object Gate = new();
    static readonly byte[] Incoming = new byte[65536];

    public static event Action<uint> Connected = delegate { };
    public static event Action<uint> Closed = delegate { };
    public static event Action<uint, byte[]> Received = delegate { };

    public static void Start(string folder)
    {
        // Loaded first so that the wrapper finds it.
        NativeLibrary.Load(Path.Combine(folder, "steamnetworkingsockets.dll"));
        IntPtr wrapper = NativeLibrary.Load(Path.Combine(folder, "GNS_Wrapper.dll"));
        NativeLibrary.SetDllImportResolver(typeof(Gns).Assembly, (name, _, _) => name == Lib ? wrapper : IntPtr.Zero);
        GNS_Startup();
        new Thread(Poll) { IsBackground = true, Name = "network" }.Start();
    }

    public static uint Listen(int port) { lock (Gate) return GNS_Listen(port); }
    public static uint Connect(string address)
    {
        lock (Gate) { uint id = GNS_ConnectString(address); lock (Outgoing) Outgoing.Add(id); return id; }
    }
    static readonly HashSet<uint> Outgoing = []; // connections this program made itself (self-test)
    public static bool IsOutgoing(uint id) { lock (Outgoing) return Outgoing.Contains(id); }
    public static void Close(uint socket) { lock (Gate) GNS_CloseSocket(socket); }

    /// <summary>Sends all of the data with nothing from another thread in the middle.</summary>
    public static void Send(uint socket, byte[] data)
    {
        lock (Gate)
            fixed (byte* p = data)
                for (int i = 0; i < data.Length; i += ChunkSize)
                    GNS_SocketSend(socket, p + i, Math.Min(ChunkSize, data.Length - i));
    }

    public static string AddressOf(uint socket)
    {
        byte[] text = new byte[64];
        lock (Gate) fixed (byte* p = text) if (GNS_GetSocketAddress(socket, (IntPtr)p, 64) == 0) return "?";
        string s = System.Text.Encoding.ASCII.GetString(text).TrimEnd('\0');
        int colon = s.LastIndexOf(':');
        return (colon > 0 ? s[..colon] : s).Trim('[', ']').Replace("::ffff:", "");
    }

    static void Poll()
    {
        uint[] events = new uint[256];
        while (true)
        {
            int count;
            lock (Gate) fixed (uint* e = events) count = GNS_ConnectionEvents(e, events.Length / 2);
            for (int i = 0; i < count; i++)
                if (events[i * 2] == 1) Connected(events[i * 2 + 1]);
                else if (events[i * 2] == 2) Closed(events[i * 2 + 1]);
            while (true)
            {
                int size = 0; uint from;
                lock (Gate) fixed (byte* b = Incoming) from = GNS_Recieve(b, ref size, Incoming.Length);
                if (from == 0 || size <= 0) break;
                Received(from, Incoming.AsSpan(0, size).ToArray());
            }
            Thread.Sleep(2);
        }
    }

    public static string FindTerraria()
    {
        var places = new List<string> { AppContext.BaseDirectory, Library.Folder };
        if (OperatingSystem.IsWindows() && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steam)
        {
            places.Add(Path.Combine(steam, @"steamapps\common\Terraria"));
            string libraries = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(libraries))
                places.AddRange(File.ReadLines(libraries).Where(l => l.Contains("\"path\"")).Select(l => Path.Combine(l.Split('"')[3].Replace(@"\\", @"\"), @"steamapps\common\Terraria")));
        }
        return places.Select(Path.GetFullPath).FirstOrDefault(HasLibrary);
    }

    public static bool HasLibrary(string folder) => File.Exists(Path.Combine(folder, "GNS_Wrapper.dll"));
}
