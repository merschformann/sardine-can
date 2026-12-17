using System.Collections.Generic;
using System.Linq;
using Aquarium;
using Avalonia.Media;
using SC.Core.ObjectModel.Additionals;
using SC.Core.ObjectModel.Elements;

namespace SC.GUI.Rendering
{
    /// <summary>
    /// The colors used for drawing instances and solutions.
    /// </summary>
    internal static class Palette
    {
        private static Color4 C(Color color) => new(color.R, color.G, color.B, color.A);

        /// <summary>
        /// A beamer friendly color-set.
        /// </summary>
        public static readonly Color4[] Beamer =
        {
            C(Colors.LightPink), C(Colors.LightSeaGreen), C(Colors.LightCoral), C(Colors.LightGreen), C(Colors.LightSalmon), C(Colors.LightSkyBlue),
            C(Colors.LightSlateGray), C(Colors.LightBlue), C(Colors.LightCyan), C(Colors.LightGray), C(Colors.LightGoldenrodYellow), C(Colors.LightSteelBlue),
            C(Colors.LightYellow),
        };

        /// <summary>
        /// A big set of colors.
        /// </summary>
        public static readonly Color4[] Full =
        {
            C(Colors.CadetBlue), C(Colors.Chartreuse), C(Colors.Sienna), C(Colors.CornflowerBlue), C(Colors.Crimson), C(Colors.DarkBlue), C(Colors.DarkGreen),
            C(Colors.DarkMagenta), C(Colors.DarkOrange), C(Colors.DarkRed), C(Colors.DarkSeaGreen), C(Colors.DarkSlateBlue), C(Colors.DarkSlateGray), C(Colors.DeepPink),
            C(Colors.Firebrick), C(Colors.ForestGreen), C(Colors.Gold), C(Colors.Gray), C(Colors.Green), C(Colors.GreenYellow), C(Colors.IndianRed), C(Colors.Indigo),
            C(Colors.Khaki), C(Colors.LawnGreen), C(Colors.LightGreen), C(Colors.LightSeaGreen), C(Colors.LightSkyBlue), C(Colors.Lime), C(Colors.Maroon),
            C(Colors.MediumBlue), C(Colors.MediumSlateBlue), C(Colors.MidnightBlue), C(Colors.Navy), C(Colors.Olive), C(Colors.OliveDrab), C(Colors.Orange),
            C(Colors.OrangeRed), C(Colors.PaleGreen), C(Colors.Peru), C(Colors.Purple), C(Colors.Red), C(Colors.RoyalBlue), C(Colors.SeaGreen), C(Colors.Chocolate),
            C(Colors.SkyBlue), C(Colors.SlateBlue), C(Colors.SpringGreen), C(Colors.SteelBlue), C(Colors.Teal), C(Colors.Tomato), C(Colors.Violet), C(Colors.Yellow),
            C(Colors.YellowGreen), C(Colors.White),
        };

        /// <summary>
        /// Expressive colors for each material classification.
        /// </summary>
        public static readonly Dictionary<MaterialClassification, Color4> PerMaterial = new()
        {
            { MaterialClassification.Default, C(Colors.Gray) },
            { MaterialClassification.Explosive, C(Colors.Yellow) },
            { MaterialClassification.FlammableGas, C(Colors.OrangeRed) },
            { MaterialClassification.FlammableLiquid, C(Colors.Red) },
            { MaterialClassification.Toxic, C(Colors.LimeGreen) },
            { MaterialClassification.FreshFood, C(Colors.LawnGreen) },
            { MaterialClassification.LiveAnimals, C(Colors.Brown) },
            { MaterialClassification.Merged, C(Colors.DarkGray) },
        };

        public static readonly Color4 Black = new(0, 0, 0);
        public static readonly Color4 White = new(255, 255, 255);
        public static readonly Color4 Background = new(245, 245, 245);
        public static readonly Color4 ContainerEdge = new(40, 40, 40);
        public static readonly Color4 ContainerFloor = new(225, 225, 225);
        public static readonly Color4 VirtualPiece = new(90, 90, 90);
        public static readonly Color4 Slant = new(0, 0, 0, 90);
        public static readonly Color4 Selection = new(255, 140, 0, 110);

        public static Color4[] Get(ColoringPallet pallet) => pallet == ColoringPallet.Full ? Full : Beamer;

        /// <summary>
        /// The beamer colors reordered to make neighboring shapes easy to tell apart (sky blue, salmon, sea green, pink, ...).
        /// </summary>
        private static readonly int[] BeamerShapeOrder = { 5, 4, 1, 0, 3, 10, 6, 2, 7, 11, 9, 8, 12 };
        private static readonly int[] FullShapeOrder = Enumerable.Range(0, Full.Length).ToArray();

        private static int[] ShapeOrder(Color4[] colors) => colors == Beamer ? BeamerShapeOrder : FullShapeOrder;

        /// <summary>
        /// Selects a color for the given piece according to the coloring mode.
        /// </summary>
        /// <param name="shapeIndex">The index of the piece's shape among the instance's shapes (for <see cref="ColoringMode.Shape"/>).</param>
        public static Color4 Select(VariablePiece piece, ColoringMode mode, ColoringPallet pallet, int shapeIndex = 0)
        {
            Color4[] colors = Get(pallet);
            Color4 ByFlag(int flag) => piece.GetFlag(flag) is int value ? colors[((value % colors.Length) + colors.Length) % colors.Length] : Black;
            return mode switch
            {
                ColoringMode.Shape => colors[ShapeOrder(colors)[shapeIndex % colors.Length]],
                ColoringMode.ClassDependent => piece.Material != null && PerMaterial.TryGetValue(piece.Material.MaterialClass, out Color4 color) ? color : C(Colors.Gray),
                ColoringMode.WireFrame => Black,
                ColoringMode.Flag0 => ByFlag(0),
                ColoringMode.Flag1 => ByFlag(1),
                ColoringMode.Flag2 => ByFlag(2),
                ColoringMode.Flag3 => ByFlag(3),
                _ => colors[((piece.ID % colors.Length) + colors.Length) % colors.Length],
            };
        }
    }
}
