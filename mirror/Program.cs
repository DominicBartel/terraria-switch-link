// Makes a remote, unmodified Terraria server show up under Local so that a Nintendo Switch can join it.
//   TerrariaSwitchMirror.exe                          asks for the server address
//   TerrariaSwitchMirror.exe play.example.com [port] [--name=NAME] [--port=N] [--terraria=FOLDER] [--no-announce] [--no-host-message]
//   TerrariaSwitchMirror.exe --self-test              checks that this computer can run it
//   --download uses the free server's network library even if Terraria is installed
bool asked = args.Length == 0;
try
{
    string Option(string name) => args.FirstOrDefault(a => a.StartsWith($"--{name}="))?.Split('=', 2)[1];
    bool Flag(string name) => args.Contains("--" + name);
    var plain = args.Where(a => !a.StartsWith("--")).ToList();

    string folder = Option("terraria") ?? (Flag("download") ? Library.Download() : Gns.FindTerraria());
    if (folder == null || !Gns.HasLibrary(folder))
        folder = Option("terraria") == null ? Library.Download() : throw new Exception("GNS_Wrapper.dll isn't in that folder");
    Gns.Start(folder);

    if (Flag("self-test")) { SelfTest.Run(); return 0; }
    if (Option("probe") is string target) { SelfTest.Probe(target); return 0; }

    if (asked)
    {
        Console.Write("Terraria server address: ");
        string address = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(address)) return 1;
        plain.Add(address);
        Console.Write("Server port (press Enter for 7777): ");
        string p = Console.ReadLine()?.Trim();
        if (!string.IsNullOrEmpty(p)) plain.Add(p);
    }
    if (plain.Count == 0) throw new Exception("Which server? For example: TerrariaSwitchMirror.exe play.example.com");

    var mirror = new Mirror(plain[0], plain.Count > 1 ? int.Parse(plain[1]) : 7777, !Flag("no-host-message"));
    mirror.FetchInfo();
    if (Option("port") is string port) mirror.Listen(int.Parse(port), 1); else mirror.Listen(7777, 10);
    Console.WriteLine($"Connected to \"{mirror.Info.World}\". Mirroring on UDP port {mirror.Port}.");
    if (!Flag("no-announce"))
    {
        string here = mirror.Announce(Option("name"));
        Console.WriteLine($"On the Switch: Multiplayer, then Local, then \"{Option("name") ?? mirror.Info.World}\" ({here}).");
    }
    Console.WriteLine("If Windows asks about the firewall, click Allow. Keep this window open while you play.\n");
    Thread.Sleep(Timeout.Infinite);
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine("Stopped: " + e.GetBaseException().Message);
    if (asked) { Console.WriteLine("Press Enter to close."); Console.ReadLine(); }
    return 1;
}
