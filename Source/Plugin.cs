using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.GameSystems.Conveyors;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using VRage.Plugins;
using VRage.Utils;
using VRageMath;

namespace ConveyorPaint
{
    // Chat command: look at a conveyor block and type /paintconveyors (or /pconv).
    // Follows the game's own conveyor graph from that block, on that grid only, and paints every
    // conveyor piece it reaches (tubes, ducts, junctions, sorters, converters, frames, caps) with
    // the colour and skin you would paint with (the K screen selection and its apply toggles).
    //
    //   /pconv        follow the whole network, passing through containers and machines
    //   /pconv stop   stop at containers and machines (only the conveyor run you are looking at)
    //   /pconv undo   put back the colours and skins from the last paint
    //
    // Painting goes through the same grid requests as the paint tool, so it syncs in multiplayer
    // and the server applies the usual paint permission check.
    public class Plugin : IPlugin
    {
        private IMyUtilities hooked;

        public void Init(object gameInstance)
        {
            MyLog.Default.WriteLineAndConsole("ConveyorPaint: loaded");
        }

        public void Update()
        {
            var utilities = MySession.Static != null ? MyAPIGateway.Utilities : null;
            if (utilities == hooked) return;
            if (hooked != null)
            {
                hooked.MessageEntered -= OnMessage;
            }
            hooked = utilities;
            if (hooked != null)
            {
                hooked.MessageEntered += OnMessage;
            }
            Painter.ClearUndo();
        }

        public void Dispose()
        {
            if (hooked != null)
            {
                hooked.MessageEntered -= OnMessage;
            }
            hooked = null;
        }

        private static void OnMessage(string text, ref bool sendToOthers)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var parts = text.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var cmd = parts[0].ToLowerInvariant();
            if (cmd != "/paintconveyors" && cmd != "/pconv") return;
            sendToOthers = false;

            var arg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
            try
            {
                switch (arg)
                {
                    case "": Painter.Paint(throughMachines: true); break;
                    case "stop": Painter.Paint(throughMachines: false); break;
                    case "undo": Painter.Undo(); break;
                    default:
                        Say("Look at a conveyor, then: /pconv (whole network), /pconv stop (stop at containers and machines), /pconv undo");
                        break;
                }
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole("ConveyorPaint: error: " + e);
                Say("Error: " + e.Message);
            }
        }

        internal static void Say(string message) => MyAPIGateway.Utilities?.ShowMessage("ConveyorPaint", message);
    }

    // The colour picker's "apply colour" / "apply skin" toggles live on an internal class.
    internal static class PickerToggles
    {
        private static readonly Type Picker =
            typeof(MySession).Assembly.GetType("Sandbox.Game.Gui.MyGuiScreenColorPicker", false);

        private static bool Read(string name)
        {
            var prop = Picker?.GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            return prop == null || (bool)prop.GetValue(null); // vanilla default is true
        }

        public static bool ApplyColor => Read("ApplyColor");
        public static bool ApplySkin => Read("ApplySkin");
    }

    internal static class Painter
    {
        private const double Reach = 100;
        private const int MaxBlocks = 20000;

        private struct Saved
        {
            public Vector3I Position;
            public Vector3 Hsv;
            public MyStringHash Skin;
        }

        private static MyCubeGrid undoGrid;
        private static readonly List<Saved> undo = new List<Saved>();

        public static void ClearUndo()
        {
            undoGrid = null;
            undo.Clear();
        }

        public static void Paint(bool throughMachines)
        {
            if (!PickerToggles.ApplyColor && !PickerToggles.ApplySkin)
            {
                Plugin.Say("Colour and skin are both switched off in the colour picker (K), so there is nothing to paint.");
                return;
            }

            var start = BlockInView(out var grid);
            if (start == null)
            {
                Plugin.Say("Look at a conveyor block (within " + Reach + " m) first.");
                return;
            }
            PaintFrom(grid, start, throughMachines);
        }

        public static void PaintFrom(MyCubeGrid grid, MySlimBlock start, bool throughMachines)
        {
            if (!IsConveyorPiece(start))
            {
                Plugin.Say("That is a " + start.BlockDefinition.DisplayNameText + ", not a conveyor. Look at a tube, duct, junction or sorter.");
                MyLog.Default.WriteLineAndConsole("ConveyorPaint: refused non-conveyor start " + start.BlockDefinition.Id);
                return;
            }

            var found = Collect(grid, start, throughMachines);

            Vector3? hsv = PickerToggles.ApplyColor ? MyPlayer.SelectedColor : (Vector3?)null;
            MyStringHash? skin = PickerToggles.ApplySkin ? MyStringHash.GetOrCompute(MyPlayer.SelectedArmorSkin) : (MyStringHash?)null;

            undoGrid = grid;
            undo.Clear();
            int changed = 0;
            foreach (var block in found)
            {
                bool sameColor = !hsv.HasValue || block.ColorMaskHSV == hsv.Value;
                bool sameSkin = !skin.HasValue || block.SkinSubtypeId == skin.Value;
                if (sameColor && sameSkin) continue;
                undo.Add(new Saved { Position = block.Position, Hsv = block.ColorMaskHSV, Skin = block.SkinSubtypeId });
                grid.SkinBlocks(block.Position, block.Position, hsv, skin, playSound: changed == 0);
                changed++;
            }

            string note = found.Count >= MaxBlocks ? " Stopped at the " + MaxBlocks + " block limit." : "";
            Plugin.Say("Painted " + changed + " of " + found.Count + " connected conveyor blocks on " + grid.DisplayName +
                       (throughMachines ? "" : " (stopping at containers and machines)") + "." + note +
                       (changed > 0 ? " /pconv undo puts them back." : ""));
            MyLog.Default.WriteLineAndConsole("ConveyorPaint: " + grid.DisplayName + ": painted " + changed + " of " + found.Count +
                                              " (throughMachines=" + throughMachines + ", hsv=" + (hsv?.ToString() ?? "-") +
                                              ", skin=" + (skin?.ToString() ?? "-") + ")");
        }

        public static void Undo()
        {
            if (undoGrid == null || undoGrid.Closed || undo.Count == 0)
            {
                Plugin.Say("Nothing to undo.");
                return;
            }
            int restored = 0;
            foreach (var s in undo)
            {
                var block = undoGrid.GetCubeBlock(s.Position);
                if (block == null) continue;
                undoGrid.SkinBlocks(s.Position, s.Position, s.Hsv, s.Skin, playSound: restored == 0);
                restored++;
            }
            Plugin.Say("Restored " + restored + " blocks on " + undoGrid.DisplayName + ".");
            ClearUndo();
        }

        // Whatever block the camera is pointing at, like the paint tool's target.
        private static MySlimBlock BlockInView(out MyCubeGrid grid)
        {
            grid = null;
            var camera = MyAPIGateway.Session?.Camera;
            if (camera == null) return null;
            var from = camera.WorldMatrix.Translation;
            var dir = camera.WorldMatrix.Forward;
            var to = from + dir * Reach;
            if (!MyAPIGateway.Physics.CastRay(from, to, out IHitInfo hit) || hit == null) return null;

            grid = hit.HitEntity as MyCubeGrid ?? (hit.HitEntity as MyEntity)?.GetTopMostParent() as MyCubeGrid;
            if (grid == null) return null;
            var pos = grid.RayCastBlocks(from, hit.Position + dir * 0.2);
            return pos.HasValue ? grid.GetCubeBlock(pos.Value) : null;
        }

        internal static bool IsConveyorPiece(MySlimBlock block)
        {
            var id = block.BlockDefinition.Id;
            var type = id.TypeId.ToString();
            if (type.EndsWith("_Conveyor") || type.EndsWith("_ConveyorConnector") || type.EndsWith("_ConveyorSorter"))
                return true;
            return IsCap(block);
        }

        private static bool IsCap(MySlimBlock block)
        {
            var subtype = block.BlockDefinition.Id.SubtypeName ?? "";
            return subtype.IndexOf("Conveyor", StringComparison.OrdinalIgnoreCase) >= 0 &&
                   subtype.IndexOf("Cap", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Breadth-first over the conveyor graph: a tube block belongs to one conveyor line, and every
        // endpoint block (junction, sorter, container, machine) has a line per port. A line holds the
        // cells of its tubes and knows the blocks at both ends.
        private static List<MySlimBlock> Collect(MyCubeGrid grid, MySlimBlock start, bool throughMachines)
        {
            var result = new List<MySlimBlock>();
            var seen = new HashSet<MySlimBlock> { start };
            var seenLines = new HashSet<MyConveyorLine>();
            var queue = new Queue<MySlimBlock>();
            queue.Enqueue(start);
            result.Add(start);
            if (IsCap(start)) // a cap isn't in the graph; start from what it is attached to
                foreach (var n in Neighbours(grid, start))
                    Consider(n);

            void Consider(MySlimBlock b)
            {
                if (b == null || b.CubeGrid != grid || !seen.Add(b)) return;
                if (IsConveyorPiece(b))
                {
                    result.Add(b);
                    if (!IsCap(b)) queue.Enqueue(b);
                }
                else if (throughMachines && b.FatBlock is IMyConveyorEndpointBlock)
                {
                    queue.Enqueue(b); // walk through, but don't paint it
                }
            }

            void WalkLine(MyConveyorLine line)
            {
                if (line == null || !seenLines.Add(line)) return;
                foreach (var cell in line)
                    Consider(grid.GetCubeBlock(cell));
                for (int i = 0; i < 2; i++)
                {
                    var endpoint = line.GetEndpoint(i);
                    Consider(endpoint?.CubeBlock?.SlimBlock);
                    // The end position is the last tube's own cell, facing out of the line.
                    var end = line.GetEndpointPosition(i);
                    Consider(grid.GetCubeBlock(end.LocalGridPosition));
                    // An open end may be closed by a cap, which isn't part of the conveyor graph.
                    if (endpoint == null)
                    {
                        var beyond = grid.GetCubeBlock(end.NeighbourGridPosition);
                        if (beyond != null && IsCap(beyond)) Consider(beyond);
                    }
                }
            }

            while (queue.Count > 0 && result.Count < MaxBlocks)
            {
                var block = queue.Dequeue();
                var fat = block.FatBlock;
                if (fat is IMyConveyorSegmentBlock segment)
                    WalkLine(segment.ConveyorSegment?.ConveyorLine);
                if (fat is IMyConveyorEndpointBlock endpointBlock && endpointBlock.ConveyorEndpoint != null)
                {
                    var endpoint = endpointBlock.ConveyorEndpoint;
                    for (int i = 0; i < endpoint.GetLineCount(); i++)
                        WalkLine(endpoint.GetConveyorLine(i));
                }
                // Caps on a junction's or sorter's spare ports.
                if (fat is IMyConveyorEndpointBlock && IsConveyorPiece(block))
                    foreach (var n in Neighbours(grid, block))
                        if (IsCap(n)) Consider(n);
            }
            return result;
        }

        private static IEnumerable<MySlimBlock> Neighbours(MyCubeGrid grid, MySlimBlock block)
        {
            var dirs = new[] { Vector3I.Up, Vector3I.Down, Vector3I.Left, Vector3I.Right, Vector3I.Forward, Vector3I.Backward };
            for (int x = block.Min.X; x <= block.Max.X; x++)
            for (int y = block.Min.Y; y <= block.Max.Y; y++)
            for (int z = block.Min.Z; z <= block.Max.Z; z++)
                foreach (var d in dirs)
                {
                    var n = grid.GetCubeBlock(new Vector3I(x, y, z) + d);
                    if (n != null && n != block) yield return n;
                }
        }
    }
}
