# Moon Sweepers trailer mod

Buy and tow up to 4 trailers behind the Crater Crawler. Windows / Steam. Still being tested.

## Install

1. Download this repo (green **Code** button > **Download ZIP**) and unzip it.
2. Close the game. In Steam, right-click Moon Sweepers > Manage > Browse local files.
3. Copy everything inside the `game` folder into that folder, next to `MoonSweepers.exe`.
4. Start the game. The first start takes a few minutes.

## How to use

- In the garage, open the Crater Crawler page and click Buy Trailer (same price as a Crawler).
- Back the Crawler up to the parked trailer and press K to hitch it.
- Press K away from a parked trailer to unhitch the last one.
- Each container you carry lowers top speed by 10%. Empty trailers do not slow you.

Multiplayer:

- Hosting works like single player, whether or not the others have the mod.
- As a guest you can buy, hitch and tow too, whether or not the host has the mod.
- If the host has the mod, guests can also carry extra containers and pay for trailers. Without it, a guest carries one container and may not be charged.
- Players with the mod see each other's hitched trailers. Players without it see a normal Crawler.

To remove it: delete `winhttp.dll` from the game folder.

## Included software

The `game` folder contains [BepInEx](https://github.com/BepInEx/BepInEx) 6 build 794 (LGPL-2.1) with the .NET runtime it ships.
