using SC.Core.Heuristics.PrimalHeuristic;
using SC.Core.ObjectModel;
using SC.Core.ObjectModel.Additionals;
using SC.Core.ObjectModel.Configuration;
using SC.Core.ObjectModel.Generator;

namespace SC.Tests;

public class Generator
{
    [Fact]
    public void TetrisPiecesMarkedThisSideUpKeepTheirUprightOrientations()
    {
        var pieces = InstanceGenerator.GenerateTetrisPieces(300, 2, 5, 1, 2, seed: 1);
        var restricted = pieces.Where(p => p.ForbiddenOrientations.Count > 0).ToList();
        Assert.NotEmpty(restricted);
        var expected = MeshConstants.ORIENTATIONS.Except(MeshConstants.ORIENTATIONS_THIS_SIDE_UP).ToHashSet();
        Assert.All(restricted, p => Assert.True(p.ForbiddenOrientations.SetEquals(expected)));
    }

    [Fact]
    public void TetrisShowcaseIsPackedCompletelyWithTrueShapes()
    {
        // The showcase is designed so that the pieces only fit when packed with their true (tetris) shapes
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "SardineCan.sln")))
            root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("Repository root not found");
        var instance = Instance.ReadXML(Path.Combine(root, "Material", "Instances", "Showcases", "ShowcaseTetrisDesks.xinst"));
        var config = new Configuration(MethodType.ExtremePointInsertion, true) { TimeLimit = TimeSpan.FromSeconds(10), Log = _ => { } };
        var method = new ExtremePointInsertionHeuristic(instance, config);
        method.Run();
        var solution = method.Solution;
        Assert.Equal(instance.Pieces.Count, solution.NumberOfPiecesPacked);
        Assert.All(solution.ContainerContent.SelectMany(c => c), p => Assert.DoesNotContain(solution.Orientations[p.VolatileID], p.ForbiddenOrientations));
    }
}
