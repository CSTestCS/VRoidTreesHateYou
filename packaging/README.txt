VRoid Avatar for Trees Hate You
===============================

Play Trees Hate You as your own VRoid Studio character. Your avatar keeps its own body
proportions, plays all of the game character's animations, and is resized to the game
character's height. Hair and skirts swing (VRM spring bones) and the avatar blinks.

INSTALL - WINDOWS
  1. Unzip this folder anywhere (e.g. Downloads).
  2. Double-click Install.bat.
     It finds the game in your Steam library, installs the BepInEx mod loader and this mod,
     then asks you to pick your avatar's .vrm file.
  3. Start the game from Steam as usual.

INSTALL - STEAM DECK / LINUX
  1. Unzip this folder, open a terminal in it and run:
         ./install.sh ~/path/to/your-avatar.vrm
  2. In Steam: right-click the game > Properties > Launch Options, paste the line the
     installer prints, and start the game.

MANUAL INSTALL (any platform)
  Copy everything inside payload/windows (Windows / Proton) or payload/linux (native Linux)
  into the game folder, then everything inside payload/plugin. Put your .vrm in
  <game>/BepInEx/plugins/VRoidTreesHateYou/Avatars.
  On Linux/Proton set the Steam launch option shown in install.sh.

GETTING A .VRM
  In VRoid Studio: open your character > Export > Export as VRM. Both VRM 0.x and 1.0 work.

IN GAME
  F7   show / hide the avatar (switch back to the original character)
  F8   next avatar in the Avatars folder (also reloads after you replace a file)
  F9   write BepInEx/VRoidTreesHateYou_dump.txt for troubleshooting

SETTINGS
  After the first start, edit BepInEx/config/com.vroidtreeshateyou.avatar.cfg
  (sizes, shader, physics, hotkeys, detection). Each setting is explained in the file.

UNINSTALL
  Windows: double-click Uninstall.bat. Linux: ./install.sh --uninstall
  Your .vrm files are backed up to "VRoidTreesHateYou Avatars" in Documents / home.

TROUBLESHOOTING
  * Nothing changes: check BepInEx/LogOutput.log. If it doesn't exist, BepInEx didn't load
    (on Linux/Deck the launch option is missing).
  * "Could not identify these bones" / avatar not appearing: press F9 and look at the
    dump file; set PlayerObjectName or BoneMap in the config. Please attach the dump and
    LogOutput.log when reporting a problem.
  * Avatar is pink, black or invisible: set Shader = Universal Render Pipeline/Unlit in
    the config.
  * Arms too high/low: toggle EnforceTPose. Feet float/sink: adjust VerticalOffset.
  * Wrong size: HeightMultiplier, or HeightMode = Manual with ManualHeight.
