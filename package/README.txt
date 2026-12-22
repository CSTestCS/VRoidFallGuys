VROID FALL GUYS
Play Fall Guys (Steam) as your own VRoid avatar.


INSTALL
1. In Steam, right-click Fall Guys > Manage > Browse local files.
2. Open the zip and drag everything inside it into that folder.
   Choose "Replace the files in the destination" when Windows asks.
3. Start Fall Guys from Steam as usual.
   The FIRST start takes a few minutes and needs internet, because the mod
   loader prepares itself. The screen can stay blank meanwhile. Let it finish.
4. At the main menu a window asks for your avatar. Pick your .vrm file
   (VRoid Studio: Export > Export as VRM). It is remembered from then on.


KEYS
F8   choose another avatar
F9   switch between avatar and bean


GOOD TO KNOW
- Mods cannot run together with Easy Anti-Cheat, so this starts the game
  without it (that is what the included FallGuys_client.ini does). Expect
  online matches to refuse or disconnect you while the mod is installed.
  This mod does not try to trick the servers into letting you in.
- Modding is against the game's terms, so use it at your own risk.
- Only you see your avatar. Everyone else sees your normal bean.
- The winners' podium still shows the bean.
- The avatar only changes how you look. Collisions stay those of the bean.


SETTINGS (optional)
BepInEx\config\vroidfallguys.cfg appears after the first start. It has the
keys, a height multiplier, and switches for blinking and hair physics.


REMOVE / PLAY ONLINE AGAIN
1. Delete winhttp.dll from the Fall Guys folder.
2. In Steam: right-click Fall Guys > Properties > Installed Files >
   Verify integrity of game files.
To use the mod again, repeat the install steps.


SOMETHING WRONG?
- "Untrusted system file" or "Application Error": a game update restored
  FallGuys_client.ini. Repeat step 2 of the install.
- "No exchange code was found": start the game from Steam, not from the .exe.
- Still the bean: press F9, then F8 and pick the file again.
- Otherwise BepInEx\LogOutput.log says what happened.
