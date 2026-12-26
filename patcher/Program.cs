// Patches your own copy of TerrariaServer.exe so a Nintendo Switch stays connected to it.
//   dotnet run -- <path to TerrariaServer.exe> <output path>
// The input file is never modified. See docs/HOW-IT-WORKS.md for what changes and why.
using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

const int PlatformInfoMessage = 164; // slot, platform, player id, [Nintendo name], isHost

if (args.Length != 2) return Fail("usage: SwitchPatcher <TerrariaServer.exe> <output.exe>");
string input = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
if (!File.Exists(input)) return Fail($"not found: {input}");
if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase)) return Fail("output must be a different file from the input");

string libs = Directory.CreateTempSubdirectory("switchpatcher").FullName;
try
{
    var resolver = new DefaultAssemblyResolver();
    resolver.AddSearchDirectory(Path.GetDirectoryName(input));
    resolver.AddSearchDirectory(libs);
    // The Windows server uses Microsoft XNA, which is installed system-wide instead of next to the game.
    string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    foreach (string gac in new[] { "GAC_32", "GAC_MSIL" }.Select(g => Path.Combine(windows, "Microsoft.NET", "assembly", g)).Where(Directory.Exists))
        foreach (string dll in Directory.EnumerateFiles(gac, "Microsoft.Xna.Framework*.dll", SearchOption.AllDirectories))
            resolver.AddSearchDirectory(Path.GetDirectoryName(dll));

    // Terraria embeds some of its libraries as resources. Cecil needs them on disk to write the file back.
    using (var peek = ModuleDefinition.ReadModule(input))
        foreach (var r in peek.Resources.OfType<EmbeddedResource>().Where(r => r.Name.EndsWith(".dll")))
        {
            byte[] data = r.GetResourceData();
            try
            {
                using var lib = AssemblyDefinition.ReadAssembly(new MemoryStream(data));
                File.WriteAllBytes(Path.Combine(libs, lib.Name.Name + ".dll"), data);
            }
            catch (BadImageFormatException) { } // a native library
        }

    using var asm = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { AssemblyResolver = resolver });
    var net = asm.MainModule.GetType("Terraria.NetMessage");
    var send = net?.Methods.SingleOrDefault(m => m.Name == "SendData");
    var sync = net?.Methods.SingleOrDefault(m => m.Name == "SyncConnectedPlayer");
    if (send == null || sync == null) return Fail("this doesn't look like a Terraria server this patch understands");

    // 1. When message 164 is written, always say "this player is a host".
    var checks = send.Body.Instructions
        .Where(i => i.OpCode == OpCodes.Call && (i.Operand as MethodReference)?.Name == "DoesPlayerSlotCountAsAHost").ToList();
    if (checks.Count != 1) return Fail($"expected 1 host check in SendData, found {checks.Count} (already patched, or a different version)");
    checks[0].OpCode = OpCodes.Pop;
    checks[0].Operand = null;
    send.Body.GetILProcessor().InsertAfter(checks[0], Instruction.Create(OpCodes.Ldc_I4_1));

    // 2. Send a joining player their own message 164, first thing. The stock server only sends other players'.
    var il = sync.Body.GetILProcessor();
    var first = sync.Body.Instructions[0];
    foreach (var p in send.Parameters)
        il.InsertBefore(first, p.Name switch
        {
            "msgType" => il.Create(OpCodes.Ldc_I4, PlatformInfoMessage),
            "remoteClient" or "number" => il.Create(OpCodes.Ldarg_0),
            "ignoreClient" => il.Create(OpCodes.Ldc_I4_M1),
            _ when p.ParameterType.FullName == "System.Single" => il.Create(OpCodes.Ldc_R4, 0f),
            _ when p.ParameterType.IsValueType => il.Create(OpCodes.Ldc_I4_0),
            _ => il.Create(OpCodes.Ldnull),
        });
    il.InsertBefore(first, il.Create(OpCodes.Call, send));

    string temp = Path.Combine(libs, "patched.tmp");
    try { asm.Write(temp); }
    catch (AssemblyResolutionException e) { return Fail($"missing a library the server needs: {e.AssemblyReference.Name}"); }
    File.Copy(temp, output, overwrite: true);
    Console.WriteLine($"Patched {asm.Name.Name} {asm.Name.Version} -> {output}");
    return 0;
}
finally { Directory.Delete(libs, true); }

static int Fail(string why) { Console.Error.WriteLine("Not patched: " + why); return 1; }
