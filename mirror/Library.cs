using System.IO.Compression;
using System.Security.Cryptography;

// For people without Terraria on this computer: gets the two network library files from the free dedicated
// server on terraria.org. They belong to their owners, so they are downloaded from there and not shipped here.
static class Library
{
    const string Url = "https://terraria.org/api/download/pc-dedicated-server/terraria-server-1462.zip";
    static readonly (string Name, string Sha256)[] Files =
    [
        ("steamnetworkingsockets.dll", "5B3210E57D18A3232F8275A34BA3E3B63EEF3D2C6716AB58AAA025BE4455CE8F"),
        ("GNS_Wrapper.dll", "7B8DEDFEC835B1A77168B0012EB4F17A8965E10CE8CEF988E5944D973FB72C89"),
    ];

    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TerrariaSwitchMirror");

    public static string Download(string folder = null)
    {
        folder ??= Folder;
        Console.WriteLine("Terraria isn't on this computer, so this needs two files from its free server.");
        Console.WriteLine("Downloading from terraria.org (57 MB, only this once)...");
        string zip = Path.GetTempFileName();
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
            using (var from = http.GetStreamAsync(Url).Result)
            using (var to = File.Create(zip)) from.CopyTo(to);
            using var archive = ZipFile.OpenRead(zip);
            var found = new List<(string Name, byte[] Data)>();
            foreach (var (name, sha) in Files)
            {
                var entry = archive.GetEntry("1462/Windows/" + name) ?? throw new Exception($"{name} wasn't in the download");
                using var s = entry.Open();
                var m = new MemoryStream(); s.CopyTo(m);
                if (Convert.ToHexString(SHA256.HashData(m.ToArray())) != sha) throw new Exception($"{name} isn't the expected file, so it wasn't used");
                found.Add((name, m.ToArray()));
            }
            Directory.CreateDirectory(folder);
            foreach (var (name, data) in found) File.WriteAllBytes(Path.Combine(folder, name), data);
        }
        finally { File.Delete(zip); }
        Console.WriteLine("Done.\n");
        return folder;
    }
}
