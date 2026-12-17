using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aquarium;
using SC.Core.ObjectModel;
using SC.Core.ObjectModel.Additionals;
using SC.Core.ObjectModel.Elements;

namespace SC.GUI.Rendering
{
    /// <summary>
    /// How to draw a solution.
    /// </summary>
    internal sealed record DrawOptions(
        ColoringMode Coloring = ColoringMode.Random,
        ColoringPallet Pallet = ColoringPallet.Beamer,
        bool Labels = false,
        bool MarkSpecials = false,
        bool ExtremePoints = false);

    /// <summary>
    /// A text drawn at a 3D position (see <see cref="Controls.LabelOverlay"/>). <paramref name="Size"/> is the world size available for the text.
    /// </summary>
    internal readonly record struct Label3D(Vector3 Position, string Text, float Size);

    /// <summary>
    /// A 3D scene showing an instance / solution: containers next to each other along the x-axis, the pieces that were not packed (offload) next to them.
    /// </summary>
    internal sealed class SolutionScene
    {
        private readonly List<object> _pieceObjects = new(), _offloadObjects = new(), _floorObjects = new();
        private readonly InstanceBatch _pieces, _offload, _floors, _selection;
        private readonly Dictionary<Container, Vector3> _offsets = new();
        private Dictionary<VariablePiece, int> _shapeIndices;

        /// <summary>
        /// The scene to render.
        /// </summary>
        public Scene Scene { get; }

        /// <summary>
        /// The solution shown (null for the orientation overview).
        /// </summary>
        public COSolution Solution { get; private set; }

        /// <summary>
        /// Texts to draw onto the pieces (IDs etc.).
        /// </summary>
        public IReadOnlyList<Label3D> Labels => _labels;
        private readonly List<Label3D> _labels = new();

        /// <summary>
        /// The batch containing the offloaded pieces (hidden for exports without offload).
        /// </summary>
        public InstanceBatch OffloadBatch => _offload;

        /// <summary>
        /// The position of the container's origin in the scene.
        /// </summary>
        public Vector3 GetOffset(Container container) => _offsets.TryGetValue(container, out Vector3 offset) ? offset : Vector3.Zero;

        private SolutionScene()
        {
            Scene = new Scene { Background = Palette.Background };
            _floors = Scene.Add(new InstanceBatch(Mesh.Box, "Containers") { ShowEdges = false });
            _pieces = Scene.Add(new InstanceBatch(Mesh.Box, "Pieces"));
            _offload = Scene.Add(new InstanceBatch(Mesh.Box, "Offload"));
            _selection = Scene.Add(new InstanceBatch(Mesh.Box, "Selection") { Pickable = false, ShowEdges = false, Transparent = true });
        }

        #region Solution

        /// <summary>
        /// Builds the scene for a solution (or just the instance, if nothing is packed). Can be called from any thread.
        /// </summary>
        /// <param name="solution">The solution to draw.</param>
        /// <param name="options">How to draw it.</param>
        /// <param name="slantMeshes">A cache for the meshes of the slants (reused, since meshes stay on the GPU).</param>
        public static SolutionScene Build(COSolution solution, DrawOptions options, SlantMeshCache slantMeshes)
        {
            var result = new SolutionScene() { Solution = solution };
            SC.Core.ObjectModel.Instance instance = solution.InstanceLinked;
            var lines = new List<Line>();
            var stripes = new List<Line>();
            var pieces = new List<Aquarium.Instance>();
            var offload = new List<Aquarium.Instance>();
            var floors = new List<Aquarium.Instance>();
            var points = new List<Aquarium.Instance>();
            bool wire = options.Coloring == ColoringMode.WireFrame;
            if (options.Coloring == ColoringMode.Shape)
                result._shapeIndices = GetShapeIndices(instance.Pieces);

            List<Container> containers = instance.Containers.ToList();
            float minContainerSide = containers.Count > 0 ? (float)containers.Min(c => Math.Min(c.Mesh.Length, Math.Min(c.Mesh.Width, c.Mesh.Height))) : 1;
            float gap = containers.Count > 0 ? (float)containers.Min(c => c.Mesh.Length) * 0.1f : 0;
            float floorThickness = minContainerSide * 0.005f;
            float offsetX = 0;

            // Containers (the fullest first) with their content
            bool HasContent(Container c) => solution.ContainerContent != null && solution.ContainerContent.Length > c.VolatileID;
            foreach (Container container in containers.OrderByDescending(c => HasContent(c) ? solution.ContainerContent[c.VolatileID].Sum(p => p.Original.Components.Sum(com => com.Volume)) : 0))
            {
                var offset = new Vector3(offsetX, 0, 0);
                var size = new Vector3((float)container.Mesh.Length, (float)container.Mesh.Width, (float)container.Mesh.Height);
                result._offsets[container] = offset;
                LineBatch.AddBoxEdges(lines, new BoundingBox(offset, offset + size), Palette.ContainerEdge);
                floors.Add(Aquarium.Instance.FromCorner(offset - new Vector3(0, 0, floorThickness), new Vector3(size.X, size.Y, floorThickness), Palette.ContainerFloor));
                result._floorObjects.Add(container);

                // Slants: the unusable space as dark transparent volume
                foreach (Slant slant in container.Slants)
                    if (slantMeshes.Get(slant, container) is Mesh mesh)
                        result.Scene.Add(new InstanceBatch(mesh, "Slant") { Pickable = false, ShowEdges = false, Transparent = true })
                            .Set(new[] { new Aquarium.Instance(offset, Vector3.One, Palette.Slant) });

                // Virtual pieces (fixed, e.g. obstacles) as wireframes
                foreach (VirtualPiece virtualPiece in container.VirtualPieces)
                    foreach (MeshCube component in virtualPiece[virtualPiece.FixedOrientation].Components)
                    {
                        Vector3 min = offset + ToVector(virtualPiece.FixedPosition) + ToVector(component.RelPosition);
                        LineBatch.AddBoxEdges(lines, new BoundingBox(min, min + Size(component)), Palette.VirtualPiece);
                    }

                // Content
                if (HasContent(container))
                    foreach (VariablePiece piece in solution.ContainerContent[container.VolatileID])
                    {
                        int orientation = solution.Orientations[piece.VolatileID];
                        Vector3 position = offset + ToVector(solution.Positions[piece.VolatileID]);
                        result.AddPiece(piece, piece[orientation], position, options, pieces, result._pieceObjects, lines, stripes, wire);
                    }

                // Extreme points
                if (options.ExtremePoints && solution.ExtremePoints != null && solution.ExtremePoints.Length > container.VolatileID && solution.ExtremePoints[container.VolatileID] != null)
                    foreach (MeshPoint point in solution.ExtremePoints[container.VolatileID])
                        points.Add(new Aquarium.Instance(offset + ToVector(point), new Vector3(minContainerSide * 0.025f), new Color4(200, 30, 30)));

                offsetX += size.X + gap;
            }

            // Offload: the pieces not packed, in rows next to the containers
            List<VariablePiece> unpacked = solution.ContainerContent == null
                ? instance.Pieces.ToList()
                : instance.Pieces.Except(solution.ContainerContent.SelectMany(c => c)).ToList();
            if (unpacked.Count > 0)
            {
                float deltaX = (float)instance.Pieces.Min(p => p.Original.BoundingBox.Length) * 0.1f;
                float deltaY = (float)instance.Pieces.Min(p => p.Original.BoundingBox.Width) * 0.1f;
                float maxRowLength = (float)instance.Pieces.Max(p => p.Original.BoundingBox.Length) * 6;
                float startX = offsetX + (containers.Count > 0 ? gap : 0), x = startX, y = 0, rowWidth = 0;
                foreach (VariablePiece piece in unpacked)
                {
                    result.AddPiece(piece, piece.Original, new Vector3(x, y, 0), options, offload, result._offloadObjects, lines, stripes, wire);
                    x += (float)piece.Original.BoundingBox.Length + deltaX;
                    rowWidth = Math.Max(rowWidth, (float)piece.Original.BoundingBox.Width);
                    if (x > startX + maxRowLength)
                    {
                        y += rowWidth + deltaY;
                        rowWidth = 0;
                        x = startX;
                    }
                }
            }

            result._floors.Set(floors.ToArray());
            result._pieces.Set(pieces.ToArray());
            result._offload.Set(offload.ToArray());
            if (wire)
            {
                // Invisible, but still pickable
                result._pieces.Transparent = result._offload.Transparent = true;
                result._pieces.ShowEdges = result._offload.ShowEdges = false;
            }
            result.Scene.Add(new LineBatch("Edges")).Set(lines.ToArray());
            if (stripes.Count > 0)
                result.Scene.Add(new LineBatch("Markings")).Set(stripes.ToArray());
            if (points.Count > 0)
                result.Scene.Add(new InstanceBatch(Mesh.Sphere, "Extreme points") { Pickable = false, ShowEdges = false }).Set(points.ToArray());
            return result;
        }

        private void AddPiece(VariablePiece piece, ComponentsSet shape, Vector3 position, DrawOptions options,
            List<Aquarium.Instance> target, List<object> objects, List<Line> lines, List<Line> stripes, bool wire)
        {
            Color4 color = Palette.Select(piece, options.Coloring, options.Pallet, _shapeIndices?.GetValueOrDefault(piece) ?? 0);
            if (wire) color = color with { A = 0 };
            MeshCube top = shape.Components.OrderByDescending(c => c.RelPosition.Z + c.Height).First();
            foreach (MeshCube component in shape.Components)
            {
                Vector3 min = position + ToVector(component.RelPosition);
                Vector3 size = Size(component);
                target.Add(Aquarium.Instance.FromCorner(min, size, color));
                objects.Add(piece);
                if (wire)
                    LineBatch.AddBoxEdges(lines, new BoundingBox(min, min + size), Palette.Black);
                if (options.MarkSpecials && Marking(piece) is (Color4 stripeColor, bool crossed))
                    AddStripes(stripes, min, size, stripeColor, crossed);
                if (options.Labels && component == top)
                    _labels.Add(new Label3D(min + new Vector3(size.X / 2, size.Y / 2, size.Z), piece.ID.ToString(), Math.Min(size.X, size.Y)));
            }
        }

        /// <summary>
        /// Numbers the distinct shapes of the pieces (in order of their first occurrence).
        /// </summary>
        private static Dictionary<VariablePiece, int> GetShapeIndices(IEnumerable<VariablePiece> pieces)
        {
            var shapes = new Dictionary<string, int>();
            var result = new Dictionary<VariablePiece, int>();
            foreach (VariablePiece piece in pieces)
            {
                string key = string.Join(";", piece.Original.Components
                    .Select(c => FormattableString.Invariant($"{c.RelPosition.X:F3},{c.RelPosition.Y:F3},{c.RelPosition.Z:F3},{c.Length:F3},{c.Width:F3},{c.Height:F3}"))
                    .OrderBy(c => c, StringComparer.Ordinal));
                if (!shapes.TryGetValue(key, out int index))
                    shapes[key] = index = shapes.Count;
                result[piece] = index;
            }
            return result;
        }

        /// <summary>
        /// Special pieces are marked with stripes: not stackable (white), forbidden orientations (black), both (black, crossed).
        /// </summary>
        private static (Color4, bool)? Marking(VariablePiece piece)
        {
            bool forbidden = piece.ForbiddenOrientations != null && piece.ForbiddenOrientations.Any();
            if (forbidden) return (Palette.Black, !piece.Stackable);
            return piece.Stackable ? null : (Palette.White, false);
        }

        /// <summary>
        /// Adds diagonal stripes to the visible faces (all but the bottom) of a box.
        /// </summary>
        private static void AddStripes(List<Line> lines, Vector3 min, Vector3 size, Color4 color, bool crossed)
        {
            float spacing = Math.Max(size.X, Math.Max(size.Y, size.Z)) / 10;
            float eps = Math.Min(size.X, Math.Min(size.Y, size.Z)) * 0.002f + 1e-4f;
            Vector3 max = min + size;
            // Faces given by an origin and two axes
            var faces = new (Vector3 origin, Vector3 u, Vector3 v)[]
            {
                (new Vector3(min.X, min.Y, max.Z + eps), new Vector3(size.X, 0, 0), new Vector3(0, size.Y, 0)), // top
                (new Vector3(min.X, min.Y - eps, min.Z), new Vector3(size.X, 0, 0), new Vector3(0, 0, size.Z)), // front
                (new Vector3(min.X, max.Y + eps, min.Z), new Vector3(size.X, 0, 0), new Vector3(0, 0, size.Z)), // back
                (new Vector3(min.X - eps, min.Y, min.Z), new Vector3(0, size.Y, 0), new Vector3(0, 0, size.Z)), // left
                (new Vector3(max.X + eps, min.Y, min.Z), new Vector3(0, size.Y, 0), new Vector3(0, 0, size.Z)), // right
            };
            foreach (var (origin, u, v) in faces)
            {
                float a = u.Length(), b = v.Length();
                Vector3 du = u / a, dv = v / b;
                for (float c = spacing; c < a + b; c += spacing)
                {
                    // Lines u + v = c (and u - v = c - b for crossed)
                    float u0 = Math.Max(0, c - b), u1 = Math.Min(a, c);
                    lines.Add(new Line(origin + du * u0 + dv * (c - u0), origin + du * u1 + dv * (c - u1), color));
                    if (crossed)
                    {
                        float d = c - b; // u - v = d
                        float w0 = Math.Max(0, d), w1 = Math.Min(a, d + b);
                        lines.Add(new Line(origin + du * w0 + dv * (w0 - d), origin + du * w1 + dv * (w1 - d), color));
                    }
                }
            }
        }

        #endregion

        #region Orientation overview

        /// <summary>
        /// Draws the given pieces in all their orientations (one row per piece).
        /// </summary>
        public static SolutionScene BuildOrientationOverview(IEnumerable<Piece> pieces, Func<int, Color4> colorProvider, bool wrapAround)
        {
            var result = new SolutionScene();
            var instances = new List<Aquarium.Instance>();
            const float delta = 0.2f;
            float offsetX = 0;
            foreach (Piece piece in pieces)
            {
                Color4 color = colorProvider(piece.ID);
                void Add(ComponentsSet shape, Vector3 position, string label)
                {
                    MeshCube top = shape.Components.OrderByDescending(c => c.RelPosition.Z + c.Height).First();
                    foreach (MeshCube component in shape.Components)
                    {
                        Vector3 min = position + ToVector(component.RelPosition), size = Size(component);
                        instances.Add(Aquarium.Instance.FromCorner(min, size, color));
                        result._pieceObjects.Add(piece);
                        if (component == top)
                            result._labels.Add(new Label3D(min + new Vector3(size.X / 2, size.Y / 2, size.Z), label, Math.Min(size.X, size.Y)));
                    }
                }
                Add(piece.Original, new Vector3(offsetX, -((float)piece.Original.BoundingBox.Width + delta), 0), "Original " + piece.ID);
                int counter = 0;
                const int maxPerLine = 12;
                float largest = 0, offsetY = 0;
                foreach (int orientation in MeshConstants.ORIENTATIONS)
                {
                    counter++;
                    largest = Math.Max(largest, (float)piece[orientation].BoundingBox.Length);
                    Add(piece[orientation], new Vector3(offsetX, offsetY, 0), orientation.ToString());
                    offsetY += (float)piece[orientation].BoundingBox.Width + delta;
                    if (wrapAround && counter % maxPerLine == 0 && counter != MeshConstants.ORIENTATIONS.Length)
                    {
                        offsetX += largest + delta;
                        offsetY = 0;
                    }
                }
                offsetX += largest + delta;
            }
            result._pieces.Set(instances.ToArray());
            return result;
        }

        #endregion

        #region Picking and selection

        /// <summary>
        /// Returns the piece or container of a picked instance (or null).
        /// </summary>
        public object GetObject(PickResult? hit)
        {
            if (hit is not PickResult h) return null;
            List<object> objects = h.Batch == _pieces ? _pieceObjects : h.Batch == _offload ? _offloadObjects : h.Batch == _floors ? _floorObjects : null;
            return objects != null && h.Index < objects.Count ? objects[h.Index] : null;
        }

        /// <summary>
        /// Highlights the given piece or container (null clears the highlight).
        /// </summary>
        public void Select(object selected)
        {
            var highlight = new List<Aquarium.Instance>();
            void AddAll(InstanceBatch batch, List<object> objects)
            {
                for (int i = 0; i < objects.Count && i < batch.Count; i++)
                    if (ReferenceEquals(objects[i], selected))
                    {
                        Aquarium.Instance target = batch.Get(i);
                        float grow = Math.Min(target.Size.X, Math.Min(target.Size.Y, target.Size.Z)) * 0.08f;
                        highlight.Add(new Aquarium.Instance(target.Position, target.Size + new Vector3(2 * grow), target.Rotation, Palette.Selection));
                    }
            }
            if (selected is Container container && _offsets.TryGetValue(container, out Vector3 offset))
            {
                var size = new Vector3((float)container.Mesh.Length, (float)container.Mesh.Width, (float)container.Mesh.Height);
                highlight.Add(Aquarium.Instance.FromCorner(offset, size, Palette.Selection with { A = 50 }));
            }
            else if (selected != null)
            {
                AddAll(_pieces, _pieceObjects);
                AddAll(_offload, _offloadObjects);
            }
            _selection.Set(highlight.ToArray());
        }

        #endregion

        internal static Vector3 ToVector(MeshPoint point) => new((float)point.X, (float)point.Y, (float)point.Z);
        internal static Vector3 Size(MeshCube cube) => new((float)cube.Length, (float)cube.Width, (float)cube.Height);
    }
}
