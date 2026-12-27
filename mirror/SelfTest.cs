using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

// A pretend Switch, using the game's real UDP protocol.
class PretendDevice
{
    readonly BlockingCollection<byte[]> queue = []; readonly QueueStream stream; readonly uint id;
    public PretendDevice(string address)
    {
        stream = new QueueStream(queue);
        var up = new ManualResetEventSlim(); uint mine = 0;
        Gns.Received += (i, d) => { if (i == mine) queue.Add(d); };
        Gns.Connected += i => { if (Gns.IsOutgoing(i)) up.Set(); };
        mine = id = Gns.Connect(address);
        if (!up.Wait(8000)) throw new IOException("no answer over UDP");
    }
    public void Send(byte kind, params byte[] payload) => Gns.Send(id, new Message(kind, payload).ToBytes());
    public Message Next()
    {
        var t = Task.Run(() => Message.Read(stream));
        return t.Wait(8000) ? t.Result : throw new IOException("no message arrived");
    }
    public void Close() => Gns.Close(id);
}

static class SelfTest
{
    static byte[] Bytes(Action<BinaryWriter> write) { var m = new MemoryStream(); using var w = new BinaryWriter(m); write(w); w.Flush(); return m.ToArray(); }

    public static void Run()
    {
        bool patchedServer = false, silent = false;
        byte[] greeting = Bytes(w => { w.Write(7777); w.Write("Test"); w.Write("h"); w.Write((ushort)6400); w.Write(true); w.Write(0); w.Write((byte)8); w.Write((byte)2); w.Write(""); w.Write(false); });
        byte[] mine = Bytes(w => { w.Write((byte)0); w.Write((byte)5); w.Write("id"); w.Write("name"); w.Write(false); });
        byte[] world = new byte[60000]; new Random(1).NextBytes(world);
        const int worldMessages = 25; // 1.5 MB, sent much faster than the network library can take it

        Check(new Message(Message.Kick, Bytes(w => { w.Write((byte)0); w.Write("Name \u001bin use"); })).KickReason() == "Name in use" && new Message(Message.Kick, []).KickReason() == "no reason given", "refusal reasons are readable");
        var seen = new List<Message>();
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        new Thread(() =>
        {
            while (true)
            {
                var s = listener.AcceptTcpClient().GetStream();
                new Thread(() =>
                {
                    try
                    {
                        if (!silent) s.Write(new Message(Message.ServerInfo, greeting).ToBytes());
                        while (true)
                        {
                            var m = Message.Read(s); lock (seen) seen.Add(m);
                            if (m.Kind == Message.Hello)
                                for (int i = 0; i < worldMessages; i++) s.Write(new Message(10, world).ToBytes());
                            if (m.Kind == Message.Spawn && patchedServer) s.Write(Message.AsHost(mine).ToBytes());
                            if (m.Kind == Message.Spawn && silent) s.Write(new Message(Message.PlatformInfo, mine).ToBytes()); // says "not the host"
                            if (m.Kind == Message.Spawn) s.Write(new Message(14, [1, 1]).ToBytes());
                        }
                    }
                    catch (IOException) { }
                }) { IsBackground = true }.Start();
            }
        }) { IsBackground = true }.Start();

        var mirror = new Mirror("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        mirror.FetchInfo();
        mirror.Listen(17777, 50);
        foreach (string kind in new[] { "normal", "patched", "custom" })
        {
        patchedServer = kind == "patched"; silent = kind == "custom"; lock (seen) seen.Clear();
        Console.WriteLine($"With a {kind} server:");
        if (silent)
        {
            var quiet = new Mirror("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
            quiet.FetchInfo();
            Check(quiet.Info.World == "127.0.0.1", "no greeting: uses the address as the name");
        }
        var device = new PretendDevice($"127.0.0.1:{mirror.Port}");
        if (!silent) Check(device.Next() is { Kind: Message.ServerInfo } g && g.Payload.SequenceEqual(greeting), "greeting arrives");
        device.Send(Message.Hello, 1, 65);
        for (int i = 0; i < worldMessages; i++)
            if (device.Next() is not { Kind: 10 } w || !w.Payload.SequenceEqual(world)) throw new Exception("FAILED: world data damaged");
        Check(true, "world data arrives intact");
        device.Send(Message.PlatformInfo, mine);
        device.Send(Message.Spawn, 0);
        var host = device.Next();
        Check(host.Kind == Message.PlatformInfo && host.Payload[^1] == 1 && host.Payload[..^1].SequenceEqual(mine[..^1]), "host message arrives first");
        if (patchedServer || silent) Check(device.Next().Payload.SequenceEqual(host.Payload), "the server's own version says the same");
        Check(device.Next().Kind == 14, "then the player list");
        lock (seen) Check(seen.Count == 3 && seen[1].Payload.SequenceEqual(mine), "the server gets exactly what the device sent");
        if (silent)
        {
            byte[] moved = (byte[])mine.Clone(); moved[0] = 7;
            device.Send(Message.PlatformInfo, moved);
            device.Send(Message.Spawn, 7);
            var again = device.Next();
            Check(again.Kind == Message.PlatformInfo && again.Payload[0] == 7 && again.Payload[^1] == 1, "host message sent again after changing worlds");
        }
        device.Close();
        Thread.Sleep(300);
        }
        Console.WriteLine("All self-tests passed");
    }

    static void Check(bool ok, string what) { if (!ok) throw new Exception("FAILED: " + what); Console.WriteLine("ok: " + what); }

    /// <summary>Connects like a Switch would and says hello. Doesn't log in.</summary>
    public static void Probe(string address)
    {
        var d = new PretendDevice(address);
        byte[] version = System.Text.Encoding.ASCII.GetBytes("Terraria329");
        d.Send(Message.Hello, [(byte)version.Length, .. version]);
        for (int i = 0; i < 20; i++)
        {
            var m = d.Next();
            if (m.Kind == Message.ServerInfo) Console.WriteLine($"Reached \"{ServerInfo.Parse(m.Payload).World}\" over UDP");
            if (m.Kind == Message.Kick) { Console.WriteLine("Refused by the server"); break; }
            if (m.Kind is Message.Slot or 37) { Console.WriteLine(m.Kind == 37 ? "Accepted, asks for a password" : "Accepted by the server"); break; }
        }
        d.Close(); Thread.Sleep(300);
    }
}
