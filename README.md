# Terraria dedicated server that a Nintendo Switch can join

In Terraria 1.4.6, a Nintendo Switch can join a game that someone hosts from inside Terraria, but not a dedicated server, even on the same Wi-Fi. This repo has two ways around that:

| | **Mirror** | **Server patch** |
|---|---|---|
| Runs on | A Windows PC on the Switch's network | The server |
| Changes the server? | No | Yes, two lines |
| Switch and server in different homes? | Yes | Not by itself: the Switch only lists local games |
| Status | Worked with one Switch, on a home server and on a public server in another country | Worked with one Switch, server 1.4.6.2 on Linux |

They work together: the mirror can connect to a patched server too.

> **Unofficial.** Not made or approved by Re-Logic or Nintendo. Re-Logic [reportedly](https://mixed-news.com/en/terraria-146-crossplay-local-network-switch-dedicated-server/) left dedicated servers out on Switch because of Nintendo's security and safety restrictions, and this works around that. An update could break it. Use it at your own risk, with people you know, on servers you run or have permission to use this way.

No game files are included. Both tools get what they need from your own copy or from terraria.org. Nothing is changed on the Switch.

[![Watch the video guide on YouTube](https://i.ytimg.com/vi/k1-gGPF-MXw/maxresdefault.jpg)](https://youtu.be/k1-gGPF-MXw)

**[Watch the video guide](https://youtu.be/k1-gGPF-MXw)** (2:25)

## What happens without it

The Switch finds the server, accepts the password, loads the world, and then leaves by itself less than a second after joining. The server never kicks it.

| Server | Time between "has joined" and "has left" |
|---|---|
| Normal dedicated server, try 1 | 0.8 seconds |
| Normal dedicated server, try 2 | 0.1 seconds |
| Patched server | about 20 seconds, until we stopped |
| Normal server through the mirror | 74 seconds, until we stopped |

The Switch appears to look for a player marked as the **host**. A dedicated server never has one. The patch tells each joining player that they are the host. Full story: [docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md).

## Mirror: no server changes

1. Run `TerrariaSwitchMirror.exe` on a Windows PC on the same network as the Switch.
2. Type the server's address, and its port if it isn't 7777. If Windows asks about the firewall, click **Allow**.
3. On the Switch, open **Multiplayer**, look under **Local**, and join. Keep the window open while you play.

You don't need Terraria on the PC. If it isn't there, the mirror downloads the free dedicated server from terraria.org once (57 MB) and keeps two network library files from it.

Windows may warn that the app is from an unknown publisher, because it isn't signed. To build it yourself, install the [.NET 9 SDK](https://dotnet.microsoft.com/download) and run `dotnet publish -c Release -o ../dist` in the `mirror` folder. `--self-test` checks that it works on your PC.

- To show a different name: `TerrariaSwitchMirror.exe play.example.com 7777 --name=Friends`
- Everyone using the same mirror reaches the server from one address, so an address ban affects all of them.
- The server's owner needs TCP port 7777 open, as for any PC player.

**If the server refuses you,** the mirror's window shows the reason. Two common ones:
- **Your character's name.** Some servers only allow plain letters and numbers.
- **Your address.** Some public servers block proxies and similar connections. Ask the owner first, don't keep retrying, and don't try to get around a block.

Stuck? Open an issue and paste what the window says.

## Server patch, option 1: Docker on Linux

```sh
mkdir -p data/worlds
cp serverconfig.example.txt data/serverconfig.txt   # then change the password and world name in it
docker compose up -d --build
docker logs -f terraria                             # wait for "Server started"
```

On the Switch, open **Multiplayer**, look under **Local**, and join.

- The files in `data` must belong to the user in `compose.yaml` (1000:1000 by default).
- `network_mode: host` matters. Devices find local games through a broadcast on UDP port 8888, and Docker's normal network keeps that broadcast to itself.
- To save by hand: `docker exec terraria bash -c 'echo save > /tmp/console'`. `docker stop` also saves.

## Server patch, option 2: a server you already have

Needs the [.NET 9 SDK](https://dotnet.microsoft.com/download).

```sh
cd patcher
dotnet run -- "/path/to/TerrariaServer.exe" "/path/to/TerrariaServer.patched.exe"
```

Stop the server, back up your world and the original `TerrariaServer.exe`, then put the patched file in its place. On Windows the patcher makes the same change, but a Switch hasn't been tested against a Windows server.

## Good to know

- **Undo the patch:** put the original `TerrariaServer.exe` back. The world file isn't affected.
- **Updates:** patch again after every server update. If the code has changed, the patcher stops and writes nothing.
- **Everyone is marked as host** in that one message. The server's own check for host powers in the game is separate and isn't changed.
- **Not tested:** long sessions, several Switches, Switch 2 and TShock.
- **Be careful about the internet:** set a password, and don't open ports you don't need.

## License

The code here is [MIT](LICENSE). Terraria belongs to Re-Logic, and this license doesn't cover any of its files.
