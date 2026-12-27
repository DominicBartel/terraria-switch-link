using System.Text;

record struct Message(byte Kind, byte[] Payload)
{
    // Message types this program cares about.
    public const byte Hello = 1, Kick = 2, Slot = 3, Spawn = 12, ServerInfo = 163, PlatformInfo = 164;

    public byte[] ToBytes()
    {
        byte[] all = new byte[Payload.Length + 3];
        BitConverter.TryWriteBytes(all, (ushort)all.Length);
        all[2] = Kind;
        Payload.CopyTo(all, 3);
        return all;
    }

    /// <summary>Reads one message: 2-byte length (including itself), 1-byte type, payload.</summary>
    public static Message Read(Stream s)
    {
        byte[] head = new byte[2];
        s.ReadExactly(head);
        int size = BitConverter.ToUInt16(head);
        if (size < 3) throw new InvalidDataException($"bad message length {size}");
        byte[] body = new byte[size - 2];
        s.ReadExactly(body);
        return new Message(body[0], body[1..]);
    }

    /// <summary>Why the server refused the player. Built-in reasons are names such as "LegacyMultiplayer.4" (wrong version).</summary>
    public string KickReason()
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(Payload));
            r.ReadByte();
            string text = r.ReadString();
            return new string(text.Where(c => !char.IsControl(c)).Take(300).ToArray());
        }
        catch (Exception e) when (e is IOException or FormatException) { return "no reason given"; }
    }

    /// <summary>The player's own platform info with its last field, "is host", set to true.</summary>
    public static Message AsHost(byte[] platformInfo)
    {
        byte[] copy = (byte[])platformInfo.Clone();
        copy[^1] = 1;
        return new Message(PlatformInfo, copy);
    }
}

/// <summary>The greeting (message 163) a 1.4.6 server sends to every new connection.</summary>
record ServerInfo(string World, ushort Width, bool Crimson, int Mode, byte Max, byte Players)
{
    public static ServerInfo Parse(byte[] payload)
    {
        using var r = new BinaryReader(new MemoryStream(payload));
        r.ReadInt32();
        string world = r.ReadString();
        r.ReadString();
        return new ServerInfo(world, r.ReadUInt16(), r.ReadBoolean(), r.ReadInt32(), r.ReadByte(), r.ReadByte());
    }

    /// <summary>What a server broadcasts to UDP port 8888 so that devices list it under Local.</summary>
    public byte[] Announcement(int port, string name)
    {
        var m = new MemoryStream();
        using var w = new BinaryWriter(m, Encoding.UTF8);
        w.Write(1010); w.Write(port); w.Write(name ?? World); w.Write("");
        w.Write(Width); w.Write(Crimson); w.Write(Mode); w.Write(Max); w.Write(Players); w.Write(false);
        w.Flush();
        return m.ToArray();
    }
}
