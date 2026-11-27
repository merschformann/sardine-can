using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Aquarium;

namespace SC.GUI.Rendering
{
    /// <summary>
    /// Exports the visible geometry of a scene (lines become thin boxes) as OBJ (with vertex colors) or binary STL.
    /// </summary>
    internal static class MeshExport
    {
        private record struct Triangle(Vector3 A, Vector3 B, Vector3 C, Color4 Color);

        private static List<Triangle> Collect(Scene scene)
        {
            var triangles = new List<Triangle>();
            BoundingBox bounds = scene.GetBounds();
            float lineThickness = Math.Max(1e-4f, (bounds.Max - bounds.Min).Length() * 0.0015f);
            void AddMesh(Mesh mesh, Matrix4x4 transform, Color4 color)
            {
                for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
                    triangles.Add(new Triangle(
                        Vector3.Transform(mesh.Positions[mesh.Indices[i]], transform),
                        Vector3.Transform(mesh.Positions[mesh.Indices[i + 1]], transform),
                        Vector3.Transform(mesh.Positions[mesh.Indices[i + 2]], transform), color));
            }
            foreach (SceneBatch batch in scene.Batches.Where(b => b.Visible))
            {
                if (batch is InstanceBatch instances)
                {
                    instances.Read(span =>
                    {
                        foreach (Aquarium.Instance instance in span)
                            if (instance.Color.A > 0)
                                AddMesh(instances.Mesh, Matrix4x4.CreateScale(instance.Size) * Matrix4x4.CreateFromQuaternion(instance.Rotation) * Matrix4x4.CreateTranslation(instance.Position), instance.Color);
                    });
                }
                else if (batch is LineBatch lines)
                {
                    Line[] all = Array.Empty<Line>();
                    lines.Read(memory => all = memory.ToArray());
                    foreach (Line line in all)
                    {
                        Vector3 direction = line.To - line.From;
                        float length = direction.Length();
                        if (length <= 0) continue;
                        Quaternion rotation = RotationFromX(direction / length);
                        Matrix4x4 transform = Matrix4x4.CreateScale(length, lineThickness, lineThickness) * Matrix4x4.CreateFromQuaternion(rotation)
                            * Matrix4x4.CreateTranslation((line.From + line.To) / 2);
                        AddMesh(Mesh.Box, transform, line.Color);
                    }
                }
            }
            return triangles;
        }

        private static Quaternion RotationFromX(Vector3 direction)
        {
            float dot = Vector3.Dot(Vector3.UnitX, direction);
            if (dot > 0.99999f) return Quaternion.Identity;
            if (dot < -0.99999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI);
            Vector3 axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitX, direction));
            return Quaternion.CreateFromAxisAngle(axis, MathF.Acos(dot));
        }

        /// <summary>
        /// Writes the scene as Wavefront OBJ (vertex colors as "v x y z r g b").
        /// </summary>
        public static void WriteObj(Scene scene, string file)
        {
            List<Triangle> triangles = Collect(scene);
            using var writer = new StreamWriter(file, false, new UTF8Encoding(false));
            writer.WriteLine("# Exported by SardineCan");
            string F(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);
            foreach (Triangle t in triangles)
                foreach (Vector3 v in new[] { t.A, t.B, t.C })
                    writer.WriteLine($"v {F(v.X)} {F(v.Y)} {F(v.Z)} {F(t.Color.R / 255f)} {F(t.Color.G / 255f)} {F(t.Color.B / 255f)}");
            for (int i = 0; i < triangles.Count; i++)
                writer.WriteLine($"f {3 * i + 1} {3 * i + 2} {3 * i + 3}");
        }

        /// <summary>
        /// Writes the scene as binary STL.
        /// </summary>
        public static void WriteStl(Scene scene, string file)
        {
            List<Triangle> triangles = Collect(scene);
            using var writer = new BinaryWriter(File.Create(file));
            writer.Write(new byte[80]);
            writer.Write((uint)triangles.Count);
            void Write(Vector3 v) { writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z); }
            foreach (Triangle t in triangles)
            {
                Vector3 normal = Vector3.Cross(t.B - t.A, t.C - t.A);
                Write(normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.Zero);
                Write(t.A); Write(t.B); Write(t.C);
                writer.Write((ushort)0);
            }
        }
    }
}
