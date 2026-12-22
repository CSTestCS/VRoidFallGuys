# VRoid Fall Guys

Play the Steam version of Fall Guys as your own VRoid avatar. The avatar uses the bean's animations, keeps its own
proportions, and is scaled to the bean's height.

**Download:** [`release/VRoidFallGuys.zip`](release/VRoidFallGuys.zip). Extract it into the Fall Guys folder and start
the game from Steam. Full steps, limits and removal: [`package/README.txt`](package/README.txt).

The mod runs without Easy Anti-Cheat, so expect online matches to be unavailable while it is installed. It contains
nothing to get around that.

## Status

Tested outside the game: loading, scaling, retargeting, ground contact and physics, on 18 VRM files (17 VRM 0.x, one VRM 1.0).
**Not yet tested inside Fall Guys itself.**

## How it works

- `src/VRoidFallGuys/Core` is plain C#: reads the VRM, trims see-through texture areas out of the mesh (so no custom
  shader is needed), retargets the bean's pose, and simulates hair and skirts.
- `src/VRoidFallGuys/Game` is the BepInEx plugin: finds the local player's bean, hides it and draws the avatar.

## Building

    dotnet run --project tests -- avatar.vrm
    dotnet build src/VRoidFallGuys -c Release -p:BepInExCore=<BepInEx/core> -p:InteropDir=<BepInEx/interop>
    python3 tools/package.py <BepInEx-Unity.IL2CPP-win-x64 zip> <VRoidFallGuys.dll>

`BepInEx/interop` is generated inside the Fall Guys folder the first time the game starts with BepInEx.
