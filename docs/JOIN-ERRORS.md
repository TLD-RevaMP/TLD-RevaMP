# Join errors

When a multiplayer join fails, or a session ends on its own, the Multiplayer screen shows why in full: a title, what
happened, what you can do, and a code. **Details** shows the technical part (Steam's own reason, build ids, the list of
mods that differ); **Copy** puts all of it on the clipboard. Put the code in a bug report or a message to the host.
The host's chat says why a player couldn't join.

The messages live in one place, `src/TLDRevamp/Net/JoinErrors.cs`; `tools/unit/JoinErrorsTest` checks every code and
that the table below is the one the code makes (regenerate it with
`dotnet run --project tools/unit/JoinErrorsTest.csproj -- --doc`).

## How the messages are written

These rules hold for every multiplayer error screen, the mod download prompt's included:

- a title of a few words;
- one or two plain sentences on what happened and why;
- exactly what the player can do, with the versions and names filled in ("Update TLD Revamp to 0.69.6");
- the code last. No jargon or stack traces in the main text: those go under Details and in `BepInEx/LogOutput.log`;
- other people's mods are named only as data from the player's or the host's own mod list.

## How a message reaches the joiner

- The host's refusals go out in the Reject message: the whole message as text (what an older joiner shows), then the
  code and its facts (docs/PROTOCOL.md, 65). The joiner writes the message from its own catalog, so a joiner reads it in
  its own words even from a newer or older host. An older host's texts are read back into the same codes.
- Steam ending the connection: Steam's end reason picks the code (offline, no answer at an address, a router or firewall
  between you, the host gone, the connection lost).
- The joiner's own checks: Steam not running or offline, an address that isn't one, the game's own multiplayer lobby,
  the host's world description (another map type, the 2023 terrain's files, unreadable settings).

## The catalog

Shown with example facts: the host plays 0.69.6, the joiner has 0.69.5; client 1 hosts, client 2 joins.

| Code | Title | What the player reads | What they can do | Host's chat |
|---|---|---|---|---|
| `MP-VERSION` | Different TLD Revamp version | The host plays TLD Revamp 0.69.6, you have 0.69.5. Players can only join each other with the same version. | Update TLD Revamp to 0.69.6, then join again. | client 2 couldn't join: different TLD Revamp version (they have 0.69.5, you 0.69.6). |
| `MP-BUILD` | Different TLD Revamp build | You both have TLD Revamp 0.69.6, but different builds of it (a test build and the release, say). Different builds can't play together. | Both install the same download of TLD Revamp (the same release, or the same test build), then join again. | client 2 couldn't join: another build of TLD Revamp 0.69.6. |
| `MP-REQUEST` | Join request not understood | The host's game couldn't read your join request. That happens when the two games have very different TLD Revamp builds. | Both install the same TLD Revamp release (the host has 0.69.6), then join again. | client 2's join request couldn't be read (another TLD Revamp build). |
| `MP-PASSWORD` | Password needed | This game is protected with a password. | Type the host's password in the password field, then press Join. | client 2 tried to join without the password. |
| `MP-PASSWORD-WRONG` | Wrong password | The password you typed isn't the host's. | Check it with the host and type it again. | client 2 couldn't join: wrong password. |
| `MP-CODE-OLD` | Join code no longer works | The host is playing, but this isn't their current join code. They get a new one each time they host. | Ask the host for the code they have now, then join again. | client 2 couldn't join: an old join code. |
| `MP-FRIENDS-ONLY` | Join code needed | The host doesn't let everyone in: this game is private, or only for the host's Steam friends. | Ask the host for their join code, then press Join by code. | client 2 couldn't join: your game isn't public. They need your join code. |
| `MP-FULL` | Game is full | The host's game already has 16 players, the most it allows. | Try again when someone has left. | client 2 couldn't join: the game is full. |
| `MP-KICKED` | Kicked from the game | The host removed you from this game. | You can join again when the host starts a new session. | client 2 was kicked earlier this session and can't rejoin. |
| `MP-BANNED` | Banned from this server | The host has banned you from this server. | Only the host can lift a ban. | client 2 is banned and was turned away. |
| `MP-IDENTITY` | Steam couldn't confirm you | The host couldn't check who you are on Steam: your Steam ID changed. | Restart Steam and the game, make sure you are signed in, then join again. | client 2 couldn't join: their Steam identity couldn't be checked. |
| `MP-ALREADY-IN` | Already in this game | Your Steam account is already playing in this game: another copy of the game, or a join that hasn't ended yet. | Close the other copy, or wait a few seconds, then join again. | client 2 couldn't join: their Steam account is already in the game. |
| `MP-MODS` | Mods don't match | client 1 plays with mods that everyone in the game must have in the same version, and yours differ. | Install, update or remove the mods listed under Details (the Mods screen installs listed ones), then join again. | client 2 couldn't join: their mods differ from yours. |
| `MP-LOADER-MODS` | TLD Loader mods don't match | The mods in your BepInEx/TLDLoaderMods folder differ from the host's. Their items only work when everyone has the same ones. | Install, update or remove the mods listed under Details by hand, restart the game, then join again. | client 2 couldn't join: their TLD Loader mods differ from yours. |
| `MP-GAME-VERSION` | Different game version | You and the host have different versions of The Long Drive, so the world would come out differently for each of you. | Both update the game in Steam and pick the same beta branch (game Properties, Betas), then join again. | client 2 couldn't join: another version of The Long Drive. |
| `MP-GAME-FILES` | Game files differ | You have the same version of The Long Drive, but some of its data files differ, so the world would come out differently. | Both verify the game files in Steam (game Properties, Installed Files, Verify), then join again. | client 2 couldn't join: their game files differ from yours. |
| `MP-WORLD-MODS` | World mods don't match | Mods that change how the world is made differ between you and the host, so you would each see another world. | Both use the same ones (listed under Details), then join again. | client 2 couldn't join: mods that change the world differ. |
| `MP-UNREACHED` | Couldn't reach the host | Steam couldn't connect you to client 1. They may have stopped hosting, or one of you is offline in Steam. | Check that they are still hosting and that both of you are online in Steam, then try again. | - |
| `MP-NO-ANSWER` | No answer from that address | Nothing answered at 203.0.113.5:27070. Either no one hosts there now, or a router or firewall blocks the connection. | Check the address and port with the host. The host must forward UDP port 27070 on their router and let the game through their firewall. Joining a Steam friend from the list needs neither. | - |
| `MP-BLOCKED` | Network blocked the connection | Steam found the host but couldn't open a connection between you, usually because of a router, VPN or firewall. | Try again in a minute. If it keeps happening, turn off a VPN, or let the game through the firewall on both PCs. | - |
| `MP-STEAM-OFFLINE` | Steam is offline | Your Steam isn't connected to Steam's servers, so it can't connect you to other players. | Open Steam, make sure you are signed in and not in offline mode, then try again. | - |
| `MP-STEAM-MISSING` | Steam isn't running | Multiplayer runs through Steam, and the game couldn't reach it. | Start Steam and sign in, restart the game, then try again. | - |
| `MP-BAD-ADDRESS` | That address isn't valid | "203.0.113.5:27070" isn't an address the game can connect to. | Type the host's IP address and port, for example 203.0.113.5:27070. Names such as myserver.com don't work here. | - |
| `MP-GAME-LOBBY` | Game's own multiplayer is on | You are in the game's built-in multiplayer lobby, and the two can't run at once. | Leave the game's lobby first, then join again. | - |
| `MP-HOST-LEFT` | The host stopped | client 1 stopped hosting or closed the game while you were joining. | Join again when they host again. | - |
| `MP-LOST` | Connection lost while joining | The connection to the host dropped while their world was loading. | Check your internet connection, then join again. | - |
| `MP-LOST-GAME` | Lost connection to the host | The connection to the host dropped. The host may have closed the game, or one of your connections failed. | Join again when the host is back. Your things are kept with the host. | - |
| `MP-LOAD-FAILED` | Joining failed while loading | Something went wrong in TLD Revamp while it loaded the host's world. | Join again. If it happens again, send a bug report (Ctrl+Insert) with this code. | - |
| `MP-MAP-TYPE` | Different map type | The host plays map type 0.69.6, you 0.69.5. | Pick the host's map type in the game mode settings, then join again. | - |
| `MP-HOST-DATA` | Host's world couldn't be read | The host's game sent world settings this copy can't read: the two games have different TLD Revamp builds. | Both install the same TLD Revamp release, then join again. | - |
| `MP-OLD-TERRAIN` | 2023 terrain files needed | The host plays the old 2023 terrain, which needs the 2023 game files on your PC too. | Open Steam's console (steam://open/console), run download_depot ..., restart the game, then join again. | - |
| `MP-TERRAIN-MISSING` | Host's landscape is missing | The host's world uses the landscape from (the landscape mod), which you don't have. | Install (the landscape mod) (Mods screen), restart the game, then join again. | client 2 couldn't join: they don't have the landscape mod (the landscape mod). |
| `MP-REFUSED` | The host refused the join | (the host's own text). |  | client 2 couldn't join. |
