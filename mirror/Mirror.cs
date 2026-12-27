using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

class Mirror(string server, int serverPort, bool addHostMessage = true)
{
    readonly ConcurrentDictionary<uint, Session> sessions = new();
    readonly bool addHost = addHostMessage;
    volatile ServerInfo info;
    public int Port { get; private set; }
    public ServerInfo Info => info;

    static void Log(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {text}");

    TcpClient Dial()
    {
        var c = new TcpClient { NoDelay = true };
        if (!c.ConnectAsync(server, serverPort).Wait(10_000)) { c.Dispose(); throw new IOException("the server didn't answer"); }
        return c;
    }

    public void FetchInfo()
    {
        using var c = Dial();
        c.ReceiveTimeout = 4_000;
        // Some big public servers run custom software that stays silent until the player says hello.
        // The greeting is only used for the name in the Local list, so carry on without it.
        info = new ServerInfo(server, 4200, false, 0, 255, 0);
        try
        {
            var first = Message.Read(c.GetStream());
            if (first.Kind == Message.ServerInfo) info = ServerInfo.Parse(first.Payload);
        }
        catch (EndOfStreamException) { throw new IOException("the server closed the connection"); }
        catch (IOException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut }) { }
    }

    public void Listen(int firstPort, int tries)
    {
        for (int port = firstPort; port < firstPort + tries; port++)
        {
            // Skip ports in use, for example by a game hosted on this computer.
            if (System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e => e.Port == port)) continue;
            if (Gns.Listen(port) == 0) continue;
            Port = port;
            Gns.Connected += id => { if (!Gns.IsOutgoing(id)) sessions[id] = new Session(this, id); };
            Gns.Closed += id => { if (sessions.TryRemove(id, out var s)) s.End("the device"); };
            Gns.Received += (id, data) => { if (sessions.TryGetValue(id, out var s)) s.FromDevice.Add(data); };
            return;
        }
        throw new IOException($"no free UDP port from {firstPort}");
    }

    public string Announce(string name)
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Connect(Dns.GetHostAddresses(server, AddressFamily.InterNetwork)[0], 9); // sends nothing, just picks the network adapter
        var here = ((IPEndPoint)probe.LocalEndPoint).Address;
        var sender = new UdpClient(new IPEndPoint(here, 0)) { EnableBroadcast = true };
        new Thread(() =>
        {
            for (; ; Thread.Sleep(1000))
                try { sender.Send(info.Announcement(Port, name), new IPEndPoint(IPAddress.Broadcast, 8888)); }
                catch (SocketException e) { Log("couldn't announce: " + e.Message); }
        }) { IsBackground = true }.Start();
        return here.ToString();
    }

    class Session
    {
        public readonly BlockingCollection<byte[]> FromDevice = [];
        readonly Mirror mirror; readonly uint id; readonly string who; readonly DateTime started = DateTime.Now;
        TcpClient upstream; int ended; volatile byte[] platform;

        public Session(Mirror mirror, uint id)
        {
            this.mirror = mirror; this.id = id; who = Gns.AddressOf(id);
            new Thread(Run) { IsBackground = true }.Start();
        }

        void Run()
        {
            try { upstream = mirror.Dial(); }
            catch (Exception e) { Log($"{who} couldn't reach the server: {e.GetBaseException().Message}"); End("the mirror"); return; }
            Log($"{who} connected");
            var stream = upstream.GetStream();
            new Thread(() => ServerToDevice(stream)) { IsBackground = true }.Start();
            try { DeviceToServer(stream); }
            catch (EndOfStreamException) { }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { End("the server"); }
            catch (Exception e) { Log($"{who} problem: {e.Message}"); End("the mirror"); }
        }

        void DeviceToServer(Stream server)
        {
            bool told = false;
            var device = new QueueStream(FromDevice);
            while (true)
            {
                var m = Message.Read(device);
                // Sent again whenever the server gives the player a new slot, for example when moving between worlds.
                if (m.Kind == Message.PlatformInfo && m.Payload.Length >= 4) { platform = m.Payload; told = false; }
                if (m.Kind == Message.Spawn && !told && mirror.addHost)
                {
                    told = true;
                    // Always sent. A server patched with the patcher in this repo sends the same thing, and hearing it twice is harmless.
                    if (platform == null) Log($"{who} never sent its platform info, so the host message can't be added");
                    else { Gns.Send(id, Message.AsHost(platform).ToBytes()); Log($"{who} joining: told it that it's the host"); }
                }
                server.Write(m.ToBytes());
            }
        }

        void ServerToDevice(Stream server)
        {
            var pace = new Pacer();
            try
            {
                while (true)
                {
                    var m = Message.Read(server);
                    pace.Wait(m.Payload.Length + 3);
                    if (m.Kind == Message.ServerInfo) mirror.info = ServerInfo.Parse(m.Payload);
                    if (m.Kind == Message.Kick) Log($"{who} was refused by the server: {m.KickReason()}");
                    // If the server passes on this player's own info as "not the host", correct it.
                    if (m.Kind == Message.PlatformInfo && mirror.addHost && platform is byte[] own && m.Payload.Length >= 4 && m.Payload[0] == own[0]) m = Message.AsHost(m.Payload);
                    Gns.Send(id, m.ToBytes());
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidDataException)
            {
                Thread.Sleep(300); // let the last message, such as a refusal, arrive first
                End("the server");
            }
        }

        public void End(string by)
        {
            if (Interlocked.Exchange(ref ended, 1) != 0) return;
            Log($"{who} disconnected after {(DateTime.Now - started).TotalSeconds:0.0}s, closed by {by}");
            mirror.sessions.TryRemove(id, out _);
            FromDevice.CompleteAdding();
            Gns.Close(id);
            upstream?.Close();
        }
    }
}

/// <summary>
/// The game's network library silently drops data once about 512 KB is waiting to be sent, which would corrupt
/// the connection. This keeps well under that. While it waits, the server's TCP connection simply holds back.
/// </summary>
class Pacer
{
    const double Burst = 200_000, BytesPerSecond = 160_000;
    double available = Burst; DateTime last = DateTime.UtcNow;
    public void Wait(int bytes)
    {
        while (true)
        {
            var now = DateTime.UtcNow;
            available = Math.Min(Burst, available + (now - last).TotalSeconds * BytesPerSecond);
            last = now;
            if (available >= bytes) { available -= bytes; return; }
            Thread.Sleep(5);
        }
    }
}

/// <summary>Reads queued blocks of data as one continuous stream.</summary>
class QueueStream(BlockingCollection<byte[]> queue) : Stream
{
    byte[] block = []; int used;
    public override int Read(byte[] buffer, int offset, int count)
    {
        while (used == block.Length)
        {
            if (!queue.TryTake(out block, Timeout.Infinite)) { block = []; used = 0; return 0; }
            used = 0;
        }
        int n = Math.Min(count, block.Length - used);
        Array.Copy(block, used, buffer, offset, n);
        used += n;
        return n;
    }
    public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
    public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
}
