using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Aquarium;
using Aquarium.Avalonia;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SC.Core.ObjectModel;
using SC.Core.ObjectModel.Additionals;
using SC.Core.ObjectModel.Elements;
using SC.GUI.Rendering;

namespace SC.GUI
{
    /// <summary>
    /// Drawing solutions in the 3D view, selection, info panel and exports.
    /// </summary>
    public partial class MainWindow
    {
        private readonly SlantMeshCache _slantMeshes = new();
        private volatile DrawOptions _drawOptions = new();
        private SolutionScene _current;
        private COSolution _solution;
        private object _selected;
        // Fit the view to the first solution of a job (the scene usually shrinks once the pieces are packed)
        private volatile bool _fitOnNextSolution;

        /// <summary>
        /// The scene currently shown (for tests).
        /// </summary>
        internal SolutionScene CurrentScene => _current;

        private void InitView()
        {
            Labels.View = View;
            View.Picked += hit => Select(_current?.GetObject(hit));
            View.GlInitialized += (info, error) => Dispatcher.UIThread.Post(() =>
            {
                if (error != null)
                {
                    Text3DError.Text = "The 3D view is not available: " + error.Message;
                    Text3DError.IsVisible = true;
                    TextPlaceholder.IsVisible = false;
                    LogLine("3D view: " + error.Message);
                }
            });
        }

        #region Drawing

        private void UpdateDrawOptions() => _drawOptions = new DrawOptions(
            (ColoringMode)(ComboColoring.SelectedItem ?? ColoringMode.Random),
            (ColoringPallet)(ComboPalette.SelectedItem ?? ColoringPallet.Beamer),
            CheckLabels.IsChecked == true,
            CheckMarkSpecials.IsChecked == true,
            CheckExtremePoints.IsChecked == true);

        private void DrawOptionsChanged()
        {
            UpdateDrawOptions();
            if (_solution == null) return;
            try
            {
                Show(SolutionScene.Build(_solution, _drawOptions, _slantMeshes), _solution, fit: false);
            }
            catch (Exception) when (_busy)
            {
                // The method changed the solution meanwhile - its next solution is drawn with the new options
            }
        }

        /// <summary>
        /// Shows an instance / solution (without exporting it).
        /// </summary>
        private void ShowInstance(COSolution solution, bool fit) => Show(SolutionScene.Build(solution, _drawOptions, _slantMeshes), solution, fit);

        /// <summary>
        /// Draws a (new) solution. Called by the methods whenever they found a new solution (from their thread, which waits until the solution is shown).
        /// </summary>
        internal void DisplaySolution(COSolution solution, bool hasSolution, string exportDir, string exportName)
        {
            if (!hasSolution || solution == null) return;
            // The scene is built on the calling thread (the solution does not change meanwhile)
            SolutionScene scene = SolutionScene.Build(solution, _drawOptions, _slantMeshes);
            RunOnUi(() =>
            {
                Show(scene, solution, fit: _fitOnNextSolution || CheckFitAfterDrawing.IsChecked == true);
                _fitOnNextSolution = false;
                if (ComboExport.SelectedIndex > 0)
                    _ = Export(scene, exportDir ?? ExportationConstants.ExportDir, exportName ?? solution.InstanceLinked.GetIdent(), allFormats: ComboExport.SelectedIndex > 1,
                        withOffload: CheckExportOffload.IsChecked == true);
            });
        }

        private void Show(SolutionScene scene, COSolution solution, bool fit)
        {
            bool first = _current == null;
            _current = scene;
            _solution = solution;
            View.Scene = scene.Scene;
            Labels.Labels = scene.Labels;
            TextPlaceholder.IsVisible = false;
            // Keep the selection (pieces and containers stay the same objects across solutions)
            if (_selected != null)
                scene.Select(_selected);
            if (fit || first)
                View.FitToScene();
            UpdateInfoPanel();
        }

        private void ShowOrientationOverview(IEnumerable<Piece> pieces, bool wrapAround)
        {
            Color4[] colors = Palette.Get(_drawOptions.Pallet);
            List<Piece> list = pieces.ToList();
            SolutionScene scene = SolutionScene.BuildOrientationOverview(list, id => colors[id % list.Count % colors.Length], wrapAround);
            _current = scene;
            _solution = null;
            _selected = null;
            View.Scene = scene.Scene;
            Labels.Labels = scene.Labels;
            TextPlaceholder.IsVisible = false;
            View.FitToScene();
            UpdateInfoPanel();
        }

        private void ButtonFit_Click(object sender, RoutedEventArgs e) => View.FitToScene();

        #endregion

        #region Selection and info panel

        private void Select(object selected)
        {
            _selected = selected;
            _current?.Select(selected);
            UpdateInfoPanel();
        }

        /// <summary>
        /// Shows the statistics of the solution and the details of the selected piece / container.
        /// </summary>
        internal void UpdateInfoPanel()
        {
            COSolution solution = _solution;
            var rows = new List<(string, string)>();
            if (solution?.InstanceLinked is SC.Core.ObjectModel.Instance instance)
            {
                try
                {
                    int packed = solution.ContainerContent != null ? solution.NumberOfPiecesPacked : 0;
                    double used = solution.ContainerContent != null ? solution.VolumeOfContainersInUse : 0;
                    double contained = solution.ContainerContent != null ? solution.VolumeContained : 0;
                    rows.Add(("Containers used", $"{(solution.ContainerContent != null ? solution.NumberOfContainersInUse : 0)} / {instance.Containers.Count}"));
                    rows.Add(("Pieces packed", $"{packed} / {instance.Pieces.Count}"));
                    rows.Add(("Volume packed", F(contained)));
                    rows.Add(("Volume of containers in use", F(used)));
                    rows.Add(("Utilization", Percent(solution)));
                    ProgressUtilization.Value = used > 0 ? contained / used * 100 : 0;
                    TextUtilization.Text = Percent(solution);
                    TextStatus.Text = $"{instance.Name ?? instance.GetIdent()}: {instance.Pieces.Count} pieces, {instance.Containers.Count} containers";
                }
                catch (Exception ex)
                {
                    rows.Add(("Error", ex.Message));
                }
            }
            else
            {
                ProgressUtilization.Value = 0;
                TextUtilization.Text = "–";
            }
            FillGrid(GridSolution, rows);

            var details = new List<(string, string)>();
            try
            {
                if (_selected is VariablePiece piece)
                    details.AddRange(Describe(piece, solution));
                else if (_selected is Piece other)
                    details.Add(("Piece", other.ID.ToString()));
                else if (_selected is Container container)
                    details.AddRange(Describe(container, solution));
            }
            catch (Exception ex)
            {
                details.Add(("Error", ex.Message));
            }
            TextSelectionHint.IsVisible = details.Count == 0;
            FillGrid(GridSelection, details);
        }

        private static string F(double value) => value.ToString("0.###", ExportationConstants.FORMATTER);
        private static string F(MeshPoint p) => $"({F(p.X)}, {F(p.Y)}, {F(p.Z)})";

        private static IEnumerable<(string, string)> Describe(VariablePiece piece, COSolution solution)
        {
            yield return ("Piece", piece.ID.ToString());
            Container container = solution?.ContainerContent == null ? null
                : solution.InstanceLinked.Containers.FirstOrDefault(c => solution.ContainerContent.Length > c.VolatileID && solution.ContainerContent[c.VolatileID].Contains(piece));
            yield return ("Container", container != null ? container.ID.ToString() : "not packed");
            ComponentsSet shape = piece.Original;
            if (container != null)
            {
                int orientation = solution.Orientations[piece.VolatileID];
                shape = piece[orientation];
                yield return ("Position", F(solution.Positions[piece.VolatileID]));
                yield return ("Orientation", orientation.ToString());
            }
            yield return ("Size (L × W × H)", $"{F(shape.BoundingBox.Length)} × {F(shape.BoundingBox.Width)} × {F(shape.BoundingBox.Height)}");
            yield return ("Volume", F(piece.Original.Components.Sum(c => c.Volume)));
            yield return ("Components", piece.Original.Components.Count.ToString());
            if (piece.Material != null)
                yield return ("Material", piece.Material.MaterialClass.ToString());
            yield return ("Stackable", piece.Stackable ? "yes" : "no");
            if (piece.ForbiddenOrientations != null && piece.ForbiddenOrientations.Any())
                yield return ("Forbidden orientations", string.Join(", ", piece.ForbiddenOrientations.OrderBy(o => o)));
            for (int flag = 0; flag < 4; flag++)
                if (piece.GetFlag(flag) is int value)
                    yield return ($"Flag {flag}", value.ToString());
        }

        private static IEnumerable<(string, string)> Describe(Container container, COSolution solution)
        {
            yield return ("Container", container.ID.ToString());
            yield return ("Size (L × W × H)", $"{F(container.Mesh.Length)} × {F(container.Mesh.Width)} × {F(container.Mesh.Height)}");
            yield return ("Volume", F(container.Volume));
            if (solution?.ContainerContent != null && solution.ContainerContent.Length > container.VolatileID)
            {
                HashSet<VariablePiece> content = solution.ContainerContent[container.VolatileID];
                double volume = content.Sum(p => p.Original.Components.Sum(c => c.Volume));
                yield return ("Pieces", content.Count.ToString());
                yield return ("Utilization", (container.Volume > 0 ? volume / container.Volume * 100 : 0).ToString("0.##", ExportationConstants.FORMATTER) + " %");
            }
            if (container.Slants.Any())
                yield return ("Slants", container.Slants.Count().ToString());
            if (container.VirtualPieces.Any())
                yield return ("Virtual pieces", container.VirtualPieces.Count().ToString());
        }

        private static void FillGrid(Grid grid, IReadOnlyList<(string key, string value)> rows)
        {
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var key = new TextBlock { Text = rows[i].key, Foreground = Avalonia.Media.Brushes.DimGray };
                var value = new TextBlock { Text = rows[i].value, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
                Grid.SetRow(key, i);
                Grid.SetRow(value, i);
                Grid.SetColumn(value, 1);
                grid.Children.Add(key);
                grid.Children.Add(value);
            }
        }

        #endregion

        #region Exports

        private async void ButtonSnapshot_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null)
            {
                LogLine("Nothing to export.");
                return;
            }
            IStorageFile file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Snapshot",
                SuggestedFileName = (_solution?.InstanceLinked?.GetIdent() ?? "scene") + ".png",
                DefaultExtension = "png",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("PNG image") { Patterns = new[] { "*.png" } },
                    new FilePickerFileType("OBJ model") { Patterns = new[] { "*.obj" } },
                    new FilePickerFileType("STL model") { Patterns = new[] { "*.stl" } },
                },
            });
            string path = file?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                switch (Path.GetExtension(path).ToLowerInvariant())
                {
                    case ".obj": MeshExport.WriteObj(_current.Scene, path); break;
                    case ".stl": MeshExport.WriteStl(_current.Scene, path); break;
                    default: await SavePng(path); break;
                }
                LogLine("Saved " + path);
            }
            catch (Exception ex)
            {
                LogLine("Snapshot failed: " + ex.Message);
            }
        }

        private async Task SavePng(string file)
        {
            Screenshot shot = await View.CaptureAsync().WaitAsync(TimeSpan.FromSeconds(10));
            using var bitmap = new WriteableBitmap(new PixelSize(shot.Width, shot.Height), new Vector(96, 96), Avalonia.Platform.PixelFormat.Rgba8888, Avalonia.Platform.AlphaFormat.Unpremul);
            using (var buffer = bitmap.Lock())
                for (int y = 0; y < shot.Height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(shot.Rgba, y * shot.Width * 4, buffer.Address + y * buffer.RowBytes, shot.Width * 4);
            bitmap.Save(file, PngBitmapEncoderOptions.Default);
        }

        /// <summary>
        /// Exports a drawn solution to the export folder: a screenshot and optionally OBJ / STL models.
        /// </summary>
        private async Task Export(SolutionScene scene, string dir, string name, bool allFormats, bool withOffload)
        {
            try
            {
                Directory.CreateDirectory(dir);
                if (!withOffload) scene.OffloadBatch.Visible = false;
                await SavePng(Path.Combine(dir, name + "_screenshot.png"));
                if (allFormats)
                {
                    MeshExport.WriteObj(scene.Scene, Path.Combine(dir, name + ".obj"));
                    MeshExport.WriteStl(scene.Scene, Path.Combine(dir, name + ".stl"));
                }
            }
            catch (Exception ex)
            {
                LogLine("Export failed: " + ex.Message);
            }
            finally
            {
                scene.OffloadBatch.Visible = true;
            }
        }

        #endregion
    }
}
