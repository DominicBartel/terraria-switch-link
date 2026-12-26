# How it works

Version studied: Terraria server 1.4.6.2. Names below come from decompiling the server.

## 1. Finding the server

The server announces itself about once a second by broadcasting to UDP port 8888. The message holds a marker (1010), the port, world name, a blank host name, world size, evil type, difficulty, player limit, player count and hard mode.

**Nothing in it says "dedicated server".** The Switch does see a dedicated server in its Local list.

If the server runs in Docker's normal network, the broadcast never leaves it. That was the first problem we hit, and `network_mode: host` fixed it.

## 2. Comparing it with Host & Play

Host & Play starts the same `TerrariaServer.exe` in the background, with a few extra options such as `-autoshutdown` and `-hosttoken`. Then your own game joins it through `127.0.0.1`.

So one difference is that a player is connected **from the same machine**. The server uses exactly that to decide who the host is:

```csharp
public static bool DoesPlayerSlotCountAsAHost(int plr)
{
    if (Clients[plr].State == 10)
        return Clients[plr].Socket.GetRemoteAddress().IsLocalHost();
    return false;
}
```

## 3. The host flag

Message 164 describes a player: slot, platform, player ID, a name if they're on Nintendo, and finally **is this player the host?** The server sends it when a player joins.

- **Host & Play:** the Switch is told about the hosting player, with host = true.
- **Dedicated server:** the flag is never true. If nobody else is on, the Switch gets no message 164 at all, because the server only sends you the *other* players.

## 4. What the Switch does

The connection worked, the password was accepted and the world loaded. Then the Switch itself closed the connection, 0.8 and 0.1 seconds after joining. A network capture of one attempt showed the closing message coming from the Switch. That's the same moment player details arrive.

## 5. The patch

```diff
  // NetMessage.SendData, message 164
- writer.Write(Main.netMode == 2 && Netplay.DoesPlayerSlotCountAsAHost(number));
+ writer.Write(Main.netMode == 2);

  // NetMessage.SyncConnectedPlayer
+ SendData(164, plr, -1, null, plr);
  SyncOnePlayer(plr, -1, plr);
```

The first change always says "host". The second makes sure the joining player gets the message even on an empty server. With both, the Switch stayed connected.

## 6. The mirror

The mirror does the same thing without touching the server. It announces the server on the Switch's network, passes messages both ways, and adds message 164 with host = true when the Switch spawns.

**The Switch only used UDP.** PC players can connect over plain TCP, but in our capture the Switch sent UDP packets and no TCP at all. Its connection uses Valve's GameNetworkingSockets, which is encrypted, so a simple port forwarder can't add a message. Our first version only answered on TCP, and the Switch said "failed to join session". The mirror now uses the same network library as the game to talk to the Switch, and TCP to talk to the server.

**Pacing.** That library silently drops data if too much is waiting to be sent. In our test, sending world data at full speed corrupted it. The mirror limits itself to 160 KB per second after a 200 KB burst.

**With a patched server** the Switch hears the same host message twice, which should be harmless.

## What we know and what we're guessing

- **Known:** the server never says "host" on a dedicated server, the Switch closes the connection itself, and with this patch it stays.
- **Guess:** that the Switch's rule is "leave if no player is the host". We haven't seen the Switch's code. We also didn't test the two changes separately, so one of them alone might be enough.
