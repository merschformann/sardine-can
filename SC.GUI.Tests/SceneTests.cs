using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Aquarium;
using SC.Core.Heuristics.PrimalHeuristic;
using SC.Core.ObjectModel;
using SC.Core.ObjectModel.Configuration;
using SC.Core.ObjectModel.Elements;
using SC.Core.ObjectModel.Generator;
using SC.GUI.Rendering;
using Xunit;

namespace SC.GUI.Tests
{
    public class SceneTests
    {
        private static double Volume(Mesh mesh)
        {
            double volume = 0;
            for (int i = 0; i < mesh.Indices.Length; i += 3)
            {
                Vector3 a = mesh.Positions[mesh.Indices[i]], b = mesh.Positions[mesh.Indices[i + 1]], c = mesh.Positions[mesh.Indices[i + 2]];
                volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6.0;
            }
            return volume;
        }

        [Fact]
        public void SlantMeshIsTheClippedPartOfTheContainer()
        {
            // Unusable where (y - 5) - z > 0 in a 10³ container: a prism with the triangle (y: 5..10, z: 0..5) as cross-section
            Mesh mesh = SlantMeshCache.Create(new Vector3(10, 10, 10), new Vector3(0, 5, 0), new Vector3(0, 1, -1));
            Assert.NotNull(mesh);
            // Positive volume = consistently counter-clockwise from outside (required by back-face culling)
            Assert.Equal(125, Volume(mesh), 3);
            Assert.All(mesh.Positions, p => Assert.True(p.Y - 5 - p.Z >= -1e-4f));
            // A plane outside the container cuts off nothing
            Assert.Null(SlantMeshCache.Create(new Vector3(10, 10, 10), new Vector3(0, 20, 0), new Vector3(0, 1, 0)));
        }

        private static COSolution Solve(int pieces, int containers = 1)
        {
            var instance = new SC.Core.ObjectModel.Instance();
            instance.Containers.AddRange(InstanceGenerator.GenerateContainer(containers, 10, 10, 0, 1));
            instance.Pieces.AddRange(InstanceGenerator.GeneratePieces(pieces, 5, 2, 2, 4, 1, 0));
            instance.Name = instance.GetIdent();
            var method = new ExtremePointInsertionHeuristic(instance, new Configuration(MethodType.ExtremePointInsertion, false) { Improvement = false, Log = _ => { } });
            method.Run();
            return method.Solution;
        }

        [Fact]
        public void SceneContainsAllPiecesAndMapsPicksBack()
        {
            COSolution solution = Solve(30);
            SolutionScene scene = SolutionScene.Build(solution, new DrawOptions(Labels: true, MarkSpecials: true), new SlantMeshCache());
            InstanceBatch pieces = scene.Scene.Batches.OfType<InstanceBatch>().Single(b => b.Name == "Pieces");
            InstanceBatch offload = scene.Scene.Batches.OfType<InstanceBatch>().Single(b => b.Name == "Offload");
            int components = solution.InstanceLinked.Pieces.Sum(p => p.Original.Components.Count);
            Assert.Equal(components, pieces.Count + offload.Count);
            Assert.True(pieces.Count > 0);
            Assert.Equal(solution.NumberOfPiecesPacked, scene.Labels.Count(l => l.Position.X <= 10.01f));

            // Picking a piece from above returns the piece (the topmost one at that position)
            Aquarium.Instance first = pieces.Get(0);
            PickResult? hit = scene.Scene.Pick(new Ray(first.Position + new Vector3(0, 0, 100), -Vector3.UnitZ));
            Assert.IsType<VariablePiece>(scene.GetObject(hit));
            // The container floor maps to the container
            Container container = solution.InstanceLinked.Containers[0];
            Assert.Same(container, scene.GetObject(scene.Scene.Pick(new Ray(new Vector3(9.99f, 9.99f, -100), Vector3.UnitZ))));

            // Selecting a piece highlights all its components
            var piece = (VariablePiece)scene.GetObject(hit);
            scene.Select(piece);
            Assert.Equal(piece.Original.Components.Count, scene.Scene.Batches.OfType<InstanceBatch>().Single(b => b.Name == "Selection").Count);
            scene.Select(null);
            Assert.Equal(0, scene.Scene.Batches.OfType<InstanceBatch>().Single(b => b.Name == "Selection").Count);
        }

        [Fact]
        public void ShapeColoringGivesEqualShapesEqualColors()
        {
            var instance = new SC.Core.ObjectModel.Instance();
            instance.Containers.AddRange(InstanceGenerator.GenerateContainer(1, 10, 10, 0, 1));
            VariablePiece Piece(int id, params (double x, double z, double l, double h)[] cubes)
            {
                var piece = new VariablePiece { ID = id };
                foreach (var (x, z, l, h) in cubes) piece.AddComponent(x, 0, z, l, 1, h);
                piece.Seal();
                return piece;
            }
            instance.Pieces.Add(Piece(1, (0, 0, 2, 1)));
            instance.Pieces.Add(Piece(2, (0, 0, 1, 2), (1, 0, 1, 1))); // L
            instance.Pieces.Add(Piece(3, (1, 0, 1, 1), (0, 0, 1, 2))); // same L, components in another order
            instance.Pieces.Add(Piece(4, (0, 0, 2, 1)));
            COSolution solution = instance.CreateSolution(new Configuration { Tetris = true });
            SolutionScene scene = SolutionScene.Build(solution, new DrawOptions(Coloring: ColoringMode.Shape), new SlantMeshCache());
            InstanceBatch offload = scene.Scene.Batches.OfType<InstanceBatch>().Single(b => b.Name == "Offload");
            // Instances: piece 1, piece 2 (2 components), piece 3 (2 components), piece 4
            Color4[] colors = Enumerable.Range(0, offload.Count).Select(i => offload.Get(i).Color).ToArray();
            Assert.Equal(6, colors.Length);
            Assert.Equal(colors[0], colors[5]);
            Assert.All(colors[1..5], c => Assert.Equal(colors[1], c));
            Assert.NotEqual(colors[0], colors[1]);
        }

        [Fact]
        public void ExportsObjAndStl()
        {
            COSolution solution = Solve(10);
            SolutionScene scene = SolutionScene.Build(solution, new DrawOptions(), new SlantMeshCache());
            string dir = Path.Combine(Path.GetTempPath(), "sc-gui-tests-" + Guid.NewGuid());
            Directory.CreateDirectory(dir);
            try
            {
                string obj = Path.Combine(dir, "scene.obj"), stl = Path.Combine(dir, "scene.stl");
                MeshExport.WriteObj(scene.Scene, obj);
                MeshExport.WriteStl(scene.Scene, stl);
                string[] lines = File.ReadAllLines(obj);
                int vertices = lines.Count(l => l.StartsWith("v ")), faces = lines.Count(l => l.StartsWith("f "));
                Assert.True(faces > 0);
                Assert.Equal(3 * faces, vertices);
                // Binary STL: 80 byte header, triangle count, 50 bytes per triangle
                byte[] bytes = File.ReadAllBytes(stl);
                uint triangles = BitConverter.ToUInt32(bytes, 80);
                Assert.Equal(faces, (int)triangles);
                Assert.Equal(84 + 50 * triangles, (uint)bytes.Length);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
