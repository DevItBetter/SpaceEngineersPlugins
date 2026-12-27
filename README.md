# Invisible Objects Fix (Linux)

A [Pulsar](https://github.com/SpaceGT/Pulsar) plugin for Space Engineers running natively on Linux (Pulsar Interim).

Some blocks can stay invisible after a world loads, until the game is restarted. The renderer shows an empty placeholder while a model loads, then looks for the objects to update by the model's exact file path. On Linux that path can differ in upper and lower case, so the objects are never found. This plugin makes the search ignore case and slashes, and once a second asks again for the model of anything still on the placeholder.

It only changes what is drawn on your own screen. It changes nothing in the world, and other players don't need it. Windows isn't affected by this and Pulsar won't load the plugin there.

## Install

1. Start Pulsar with the `-sources` option, then open **Plugins** > **Sources**.
2. Copy this line and click **Add Remote Hub**; the boxes fill themselves in:
   `sehub/devitbetter/spaceengineersplugins/invisible-objects-fix`
   (All lowercase on purpose: Pulsar allows one hub per repo name, so this keeps it apart from the other plugins in this repo.)
3. Click **Add**, then **Apply**.
4. In the plugin list, click **+**, turn on **Invisible Objects Fix (Linux)**, click **Apply** and restart.

When it repairs something it writes a line starting with `ModelPathFix:` to the game log.
