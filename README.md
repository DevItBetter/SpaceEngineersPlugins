# Conveyor Paint

A [Pulsar](https://github.com/SpaceGT/Pulsar) plugin for Space Engineers that paints a whole conveyor network at once. Look at a conveyor block (within 100 m) and type a command in chat. It uses the colour and skin selected in the colour picker, and respects its apply toggles.

| Command | What it does |
|---|---|
| `/pconv` | Paint every conveyor piece connected to the one you're looking at, on that grid, passing through containers and machines |
| `/pconv stop` | The same, but stop at containers and machines |
| `/pconv undo` | Put back the colours and skins from the last paint |

`/paintconveyors` works too. It paints tubes, ducts, junctions, sorters, converters, frames and caps, never the containers or machines. In multiplayer it paints the same way the paint tool does, so other players see it and the usual paint permissions apply.

## Install

1. Start Pulsar with the `-sources` option, then open **Plugins** > **Sources**.
2. Copy this line and click **Add Remote Hub**; the boxes fill themselves in:
   `sehub/DevItBetter/SpaceEngineersPlugins/plugins`
3. Click **Add**, then **Apply**.
4. In the plugin list, click **+**, turn on **Conveyor Paint**, click **Apply** and restart.
