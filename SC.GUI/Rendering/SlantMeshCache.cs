using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aquarium;
using SC.Core.ObjectModel.Elements;

namespace SC.GUI.Rendering
{
    /// <summary>
    /// Creates (and caches) the meshes visualizing the space cut off by slants: the part of the container where (x - position) · normal > 0.
    /// The meshes are in container coordinates. They are cached, since meshes are uploaded to the GPU once and kept.
    /// </summary>
    internal sealed class SlantMeshCache
    {
        private readonly Dictionary<(Slant, double, double, double), Mesh> _meshes = new();

        public Mesh Get(Slant slant, Container container)
        {
            var key = (slant, container.Mesh.Length, container.Mesh.Width, container.Mesh.Height);
            lock (_meshes)
            {
                if (!_meshes.TryGetValue(key, out Mesh mesh))
                    _meshes[key] = mesh = Create(
                        new Vector3((float)container.Mesh.Length, (float)container.Mesh.Width, (float)container.Mesh.Height),
                        SolutionScene.ToVector(slant.Position), SolutionScene.ToVector(slant.NormalVector));
                return mesh;
            }
        }

        /// <summary>
        /// Clips the box [0, size] to the half-space (x - point) · normal >= 0 and triangulates the resulting convex polyhedron (null if empty).
        /// </summary>
        internal static Mesh Create(Vector3 size, Vector3 point, Vector3 normal)
        {
            if (normal == Vector3.Zero) return null;
            float Side(Vector3 x) => Vector3.Dot(x - point, normal);
            Vector3 C(int x, int y, int z) => new(x * size.X, y * size.Y, z * size.Z);
            // The faces of the box with their outward normals
            var faces = new (Vector3[] polygon, Vector3 outward)[]
            {
                (new[] { C(0, 0, 0), C(0, 1, 0), C(1, 1, 0), C(1, 0, 0) }, -Vector3.UnitZ),
                (new[] { C(0, 0, 1), C(1, 0, 1), C(1, 1, 1), C(0, 1, 1) }, Vector3.UnitZ),
                (new[] { C(0, 0, 0), C(1, 0, 0), C(1, 0, 1), C(0, 0, 1) }, -Vector3.UnitY),
                (new[] { C(0, 1, 0), C(0, 1, 1), C(1, 1, 1), C(1, 1, 0) }, Vector3.UnitY),
                (new[] { C(0, 0, 0), C(0, 0, 1), C(0, 1, 1), C(0, 1, 0) }, -Vector3.UnitX),
                (new[] { C(1, 0, 0), C(1, 1, 0), C(1, 1, 1), C(1, 0, 1) }, Vector3.UnitX),
            };
            var polygons = new List<(List<Vector3> polygon, Vector3 outward)>();
            var cap = new List<Vector3>();
            foreach (var (polygon, outward) in faces)
            {
                // Sutherland-Hodgman against the plane
                var clipped = new List<Vector3>();
                for (int i = 0; i < polygon.Length; i++)
                {
                    Vector3 a = polygon[i], b = polygon[(i + 1) % polygon.Length];
                    float sa = Side(a), sb = Side(b);
                    if (sa >= 0) clipped.Add(a);
                    if ((sa >= 0) != (sb >= 0))
                    {
                        Vector3 cut = a + (b - a) * (sa / (sa - sb));
                        clipped.Add(cut);
                        cap.Add(cut);
                    }
                }
                if (clipped.Count >= 3)
                    polygons.Add((clipped, outward));
            }
            if (polygons.Count == 0) return null;
            // The cap (cut surface) faces against the normal, its points are sorted around their center
            if (cap.Count >= 3)
            {
                Vector3 center = cap.Aggregate(Vector3.Zero, (s, p) => s + p) / cap.Count;
                Vector3 n = Vector3.Normalize(normal);
                Vector3 u = Vector3.Normalize(Vector3.Cross(n, Math.Abs(n.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY));
                Vector3 v = Vector3.Cross(n, u);
                // Each cut point is found twice (from both faces of the edge)
                var unique = new List<Vector3>();
                float tolerance = size.LengthSquared() * 1e-10f;
                foreach (Vector3 p in cap)
                    if (!unique.Any(q => Vector3.DistanceSquared(p, q) <= tolerance))
                        unique.Add(p);
                List<Vector3> sorted = unique.OrderBy(p => MathF.Atan2(Vector3.Dot(p - center, v), Vector3.Dot(p - center, u))).ToList();
                if (sorted.Count >= 3)
                    polygons.Add((sorted, -n));
            }

            // Triangulate (fans; the polygons are convex), counter-clockwise when seen from outside
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var indices = new List<uint>();
            foreach (var (polygon, outward) in polygons)
            {
                uint start = (uint)positions.Count;
                positions.AddRange(polygon);
                normals.AddRange(Enumerable.Repeat(outward, polygon.Count));
                for (int i = 1; i + 1 < polygon.Count; i++)
                {
                    Vector3 triangleNormal = Vector3.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]);
                    if (Vector3.Dot(triangleNormal, outward) >= 0)
                        indices.AddRange(new[] { start, start + (uint)i, start + (uint)i + 1 });
                    else
                        indices.AddRange(new[] { start, start + (uint)i + 1, start + (uint)i });
                }
            }
            return new Mesh("Slant", positions.ToArray(), normals.ToArray(), indices.ToArray());
        }
    }
}
