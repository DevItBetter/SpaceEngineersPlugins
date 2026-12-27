# HUD Coordinates

A [Pulsar](https://github.com/SpaceGT/Pulsar) plugin for Space Engineers that shows your live X, Y and Z on the HUD, on foot, in a ship or while remote controlling. Only on your own screen; nothing is sent to anyone.

| Control | What it does |
|---|---|
| Ctrl+' | Show or hide the coordinates |
| Ctrl+Shift+' | Copy your position as a GPS line |
| `/coords` | Show or hide |
| `/coords copy` | Copy your position as a GPS line |
| `/coords alt` | Also show height above the ground near planets |
| `/coords pos 0.5 0.08` | Move it (0 0 is top left, 1 1 is bottom right) |
| `/coords size 0.8` | Text size, 0.3 to 3 |
| `/coords reset` | Default place and size |

## Install

1. Start Pulsar with the `-sources` option, then open **Plugins** > **Sources**.
2. Copy this line and click **Add Remote Hub**; the boxes fill themselves in:
   `sehub/DevItBetter/SpaceEngineersPlugins/hud-coordinates`
3. Click **Add**, then **Apply**.
4. In the plugin list, click **+**, turn on **HUD Coordinates**, click **Apply** and restart.
