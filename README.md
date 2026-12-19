# VRoid Avatar for Trees Hate You

A BepInEx mod for the Steam version of **Trees Hate You** that replaces the player character with
your own **VRoid Studio** avatar (`.vrm`).

- The avatar **keeps its own proportions** and **plays the game character's animations**. Poses
  are copied through Unity's humanoid muscle space, not bone by bone.
- The avatar is **resized to the game character's height** (configurable).
- Hair, skirts and accessories swing with the VRM spring bones, and the avatar blinks.
- Hats and held items follow the avatar's head and hands. Hats are resized to fit its head.
- Works with VRM 0.x and VRM 1.0, on Windows, Linux and Steam Deck (native or Proton).
- No Unity install, no conversion step. Drop in the `.vrm` from VRoid Studio.

## Install (players)

Download from the [Releases](../../releases) page.

**Windows: `VRoidTreesHateYou-x.y.z-Setup.exe`.** Double-click it and click **Install**. It finds
the game in your Steam libraries and installs the BepInEx mod loader and the mod. Then click
**Add avatar (.vrm)**, or drop a `.vrm` on the window. Run it again to switch avatars, update or
uninstall. No command prompt and no scripts. The program is not code-signed, so Windows
SmartScreen may ask you to click *More info → Run anyway*.

![Setup window](docs/setup.png)

Other downloads (manual install, all done in the file manager):

| Package | Use |
|---|---|
| `…-Windows.zip` | Drag its contents into the game folder (Steam → right-click the game → Manage → Browse local files). |
| `…-Linux.zip` | Native Linux / Steam Deck: extract into the game folder and set the Steam launch option `./run_bepinex.sh %command%`. |
| `…-PluginOnly.zip` | You already have BepInEx 5. |

Avatars go in `<game>/BepInEx/plugins/VRoidTreesHateYou/Avatars/`. Export them from VRoid Studio
with *Export > Export as VRM*.

| Key | Action |
|---|---|
| F7 | Avatar on/off |
| F8 | Next avatar in the Avatars folder (also reloads an edited file) |
| F9 | Write `BepInEx/VRoidTreesHateYou_dump.txt` (diagnostics) |

Settings live in `BepInEx/config/com.vroidtreeshateyou.avatar.cfg`. That file is created on first
launch, and every option is documented inside it. The main options:

| Setting | Default | Meaning |
|---|---|---|
| `HeightMode` | `MatchCharacter` | `MatchCharacter`, `Manual` (`ManualHeight`) or `Original` (VRoid size) |
| `HeightMultiplier` | `1` | Extra size factor |
| `VerticalOffset` | `0` | Raise/lower the avatar if feet float or sink |
| `Shader` | `auto` | URP Lit → Simple Lit → Unlit; set `Universal Render Pipeline/Unlit` for a flat anime look |
| `SpringBones`, `AutoBlink` | on | Hair/cloth physics, blinking |
| `PlayerObjectName` | empty | Pin the player object if auto-detection picks the wrong thing |
| `BoneMap` | empty | Manual bone names, e.g. `Hips=pelvis; LeftUpperArm=arm_L` |
| `EnforceTPose` | on | Straightens an A-posed game rig so the avatar's arms line up |
| `PropKeywords` | hat, cap, … | Player parts that stay visible and follow the avatar (hats, tools) |

## How it works

1. **Finding the player.** The mod has no hard-coded knowledge of the game's classes. Every
   second it scores the animated, skinned characters in the scene by name ("player"), the
   `Player` tag, `Player*` scripts, a `CharacterController`, and distance to the camera. It
   skips anything named like trees or enemies. Characters at or above `MinimumScore` are
   replaced; `ReplaceAllMatches` also covers the customization-menu preview.
2. **Loading the VRM.** A built-in glTF/VRM loader (`src/VRoidTreesHateYou/Gltf`, `Vrm`) builds
   the meshes, skinning, blend shapes, textures and materials at runtime. It handles VRM 0.x and
   1.0 axis conventions, sparse accessors and shared vertex buffers. MToon cannot be compiled
   outside the Unity Editor, so materials use the game's URP shaders. They keep the VRM's base
   color, alpha mode (opaque, cutout, transparent), culling and render order.
3. **Retargeting.** A Mecanim humanoid `Avatar` is built at runtime for the VRM, from its VRM
   humanoid bone map. If the game's Animator is a Unity Humanoid, its avatar is used directly.
   Otherwise one is built from guessed bone names (Mixamo, Unreal, Blender, Biped, VRoid and
   similar styles), the skin bind pose and an enforced T-pose. Each frame,
   `HumanPoseHandler.GetHumanPose` reads the game character and `SetHumanPose` drives the VRM.
   Muscle values are relative to each skeleton, so the avatar keeps its own limb lengths and
   proportions.
4. **Height.** The game character's height is measured from its meshes in bind pose and the
   avatar's from its rest-pose meshes. The avatar root is scaled uniformly by the ratio, so
   proportions are unchanged.
5. **Hiding the original.** The body renderers get `forceRenderingOff`, so the game's own logic
   is untouched. Animators are set to `AlwaysAnimate` so they keep animating while hidden.

## Build from source

```bash
./build.sh            # needs .NET SDK 8+, curl, zip; writes dist/ (Setup.exe + zips)
dotnet run --project tests/GltfParserTests -c Release -- path/to/*.vrm   # parser checks
```

The setup program (`src/Installer`) is a WinForms app for .NET Framework 4.7.2, which is built
into Windows 10/11, with BepInEx and the plugin embedded as resources. The plugin targets
`net472` and compiles against the `UnityEngine.Modules` reference assemblies
and `BepInEx.Core` 5.4 from NuGet. No game files are needed to build. GitHub Actions builds every
push and attaches the files to a release when a `v*` tag is pushed.

## Status and limitations

- **Not yet tested inside the game.** The mod compiles, and the VRM parser is tested against
  VRoid, VRM 0.x and VRM 1.0 sample models. The runtime parts (detection, retargeting,
  rendering) were written without access to the game build. If something is off, press F9 and
  open an issue with `BepInEx/VRoidTreesHateYou_dump.txt` and `BepInEx/LogOutput.log`. Most
  problems can be fixed through `PlayerObjectName` / `BoneMap` in the config.
- Shading is URP Lit/Unlit, not MToon. Outlines and toon shade colors are not reproduced.
- Facial expressions beyond blinking, eye look-at and finger animation are only reproduced if the
  game's rig has them. Hand-held items follow the hand bone position.
- The game must use the Mono scripting backend (SteamDB lists Mono for this game). IL2CPP builds
  would need a BepInEx 6 port.

## License

MIT (see `LICENSE`). Release packages include BepInEx (LGPL-2.1); see
`packaging/THIRD-PARTY-NOTICES.txt`. This is an unofficial fan mod, not affiliated with the
game's developer or with VRoid/pixiv. Respect the license of any avatar you use.
