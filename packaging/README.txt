VRoid Avatar for Trees Hate You
===============================

Play Trees Hate You as your own VRoid Studio character. Your avatar keeps its own body
proportions, plays all of the game character's animations, and is resized to the game
character's height. Hair and skirts swing (VRM spring bones) and the avatar blinks.

INSTALL - WINDOWS (recommended)
  1. Double-click VRoidTreesHateYou-Setup.exe.
     If Windows shows "Windows protected your PC", click "More info" then "Run anyway"
     (the program is not code-signed).
  2. Click Install. The setup finds the game in your Steam library by itself.
  3. Click "Add avatar (.vrm)" and pick the file you exported from VRoid Studio
     (or drag the .vrm onto the setup window).
  4. Start the game from Steam as usual.
  Run the setup again any time to add or switch avatars, update, or uninstall.

INSTALL WITHOUT THE SETUP PROGRAM - WINDOWS
  1. In Steam: right-click Trees Hate You > Manage > Browse local files.
  2. Open VRoidTreesHateYou-x.y.z-Windows.zip and drag everything in it into that folder.
  3. Copy your .vrm into BepInEx\plugins\VRoidTreesHateYou\Avatars in the game folder.

INSTALL - STEAM DECK / LINUX
  1. In Steam: right-click Trees Hate You > Manage > Browse local files.
  2. Extract VRoidTreesHateYou-x.y.z-Linux.zip into that folder (in Desktop Mode, open the zip
     with the file manager's Extract option).
  3. Copy your .vrm into BepInEx/plugins/VRoidTreesHateYou/Avatars in the game folder.
  4. In Steam: right-click the game > Properties > Launch Options, and enter:
         ./run_bepinex.sh %command%
     If you play the Windows version through Proton instead, use the Windows zip in step 2
     and enter this launch option:
         WINEDLLOVERRIDES="winhttp=n,b" %command%

GETTING A .VRM
  In VRoid Studio: open your character > Export > Export as VRM. Both VRM 0.x and 1.0 work.

IN GAME
  F7   show / hide the avatar (switch back to the original character)
  F8   next avatar in the Avatars folder (also reloads after you replace a file)
  F9   write BepInEx/VRoidTreesHateYou_dump.txt for troubleshooting

SETTINGS
  After the first start, open BepInEx/config/com.vroidtreeshateyou.avatar.cfg in Notepad
  (sizes, shader, physics, hotkeys, detection). Each setting is explained in the file.

UNINSTALL
  Windows: run the setup program and click Uninstall. Your .vrm files are copied to
  Documents\VRoidTreesHateYou Avatars first.
  Manual: delete the BepInEx folder, winhttp.dll, doorstop_config.ini and .doorstop_version
  (Linux: run_bepinex.sh and libdoorstop.so) from the game folder, and clear the launch option.

TROUBLESHOOTING
  * Nothing changes: check BepInEx/LogOutput.log in the game folder. If it doesn't exist,
    BepInEx didn't load (on Linux/Deck the launch option is missing).
  * Avatar not appearing: press F9 and look at the dump file; set PlayerObjectName or BoneMap
    in the settings file. Please attach the dump and LogOutput.log when reporting a problem.
  * Avatar is pink, black or invisible: set Shader = Universal Render Pipeline/Unlit in
    the settings file.
  * Arms too high/low: toggle EnforceTPose. Feet float/sink: adjust VerticalOffset.
  * Wrong size: HeightMultiplier, or HeightMode = Manual with ManualHeight.
