using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SC.Core.Heuristics;
using SC.Core.Heuristics.PrimalHeuristic;
using SC.Core.Linear;
using SC.Core.ObjectModel;
using SC.Core.ObjectModel.Additionals;
using SC.Core.ObjectModel.Configuration;
using SC.Core.ObjectModel.Elements;
using SC.Core.ObjectModel.Generator;
using SC.Core.ObjectModel.Interfaces;
using SC.Core.Toolbox;

namespace SC.GUI
{
    /// <summary>
    /// Generating instances, solving and evaluations.
    /// </summary>
    public partial class MainWindow
    {
        private static int Int(NumericUpDown control) => (int)(control.Value ?? 0);
        private static double Double(NumericUpDown control) => (double)(control.Value ?? 0);

        #region Generator

        private void ButtonGenerate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Instance instance = GenerateInstance(Int(NumGeneratorSeed));
                ClearLog();
                _instance = instance;
                LogLine($"Generated {instance.Name}: {instance.Pieces.Count} pieces, {instance.Containers.Count} containers");
                ShowInstance(instance.CreateSolution(new Configuration { Tetris = false }), fit: true);
            }
            catch (ArgumentException ex)
            {
                LogLine("Cannot generate: " + ex.Message);
            }
        }

        /// <summary>
        /// Generates an instance with the parameters of the generator panel.
        /// </summary>
        internal Instance GenerateInstance(int seed)
        {
            int containerCount = Int(NumContainerCount), pieceCount = Int(NumPieceCount), minEquals = Int(NumMinEquals), maxEquals = Int(NumMaxEquals), rounding = Int(NumRounding);
            double minSize = Double(NumPieceMinSize), maxSize = Double(NumPieceMaxSize), containerMinSize = Double(NumContainerMinSize), containerMaxSize = Double(NumContainerMaxSize);
            bool tetris = CheckGenerateTetris.IsChecked == true, realistic = CheckRealistic.IsChecked == true;
            int[] uld = { Int(NumLD3), Int(NumAKW), Int(NumAMP), Int(NumRKN), Int(NumAMJ) };
            if (realistic && uld.Sum() == 0)
                throw new ArgumentException("Specify at least one container to generate");
            if (minSize > maxSize || containerMinSize > containerMaxSize || minEquals > maxEquals)
                throw new ArgumentException("A minimum is larger than its maximum");

            var instance = new Instance();
            instance.Containers.AddRange(realistic
                ? InstanceGenerator.GenerateRealisticContainers(uld[0], uld[1], uld[2], uld[3], uld[4])
                : InstanceGenerator.GenerateContainer(containerCount, containerMinSize, containerMaxSize, rounding, seed));
            instance.Pieces.AddRange(tetris
                ? InstanceGenerator.GenerateTetrisPieces(pieceCount, minSize, maxSize, minEquals, maxEquals, Int(NumWeightBox), Int(NumWeightL), Int(NumWeightT), Int(NumWeightU),
                    seed, rounding, Double(NumBreakL), Double(NumBreakT), Double(NumBreakU))
                : InstanceGenerator.GeneratePieces(pieceCount, maxSize, minSize, minEquals, maxEquals, seed, rounding));
            instance.Name = instance.GetIdent();
            return instance;
        }

        private async void ButtonGenerateSet_Click(object sender, RoutedEventArgs e)
        {
            IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder for the generated instances" });
            string path = folders.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            ClearLog();
            int rounding = Int(NumRounding);
            try
            {
                for (int seed = 1; seed <= Int(NumInstanceCount); seed++)
                {
                    Instance instance = GenerateInstance(seed);
                    string file = Path.Combine(path, $"{instance.GetIdent()}-s{seed}-r{rounding}.xinst");
                    instance.WriteXML(file);
                    LogLine("Generated " + file);
                }
            }
            catch (ArgumentException ex)
            {
                LogLine("Cannot generate: " + ex.Message);
            }
        }

        #endregion

        #region Solving

        private void ButtonSolve_Click(object sender, RoutedEventArgs e) => Solve(fast: sender == ButtonSolveFast);

        /// <summary>
        /// Solves the current instance with the selected method (in the background).
        /// </summary>
        internal void Solve(bool fast)
        {
            if (_instance == null)
            {
                LogLine("Nothing to solve, load or generate an instance first.");
                return;
            }
            IMethod method = CreateMethod(_instance, (MethodType)ComboMethod.SelectedItem, fast);
            var runner = new OptimizationRunner(method, _instance, ExportationConstants.ExportDir, DisplaySolution, () => { }, StartTiming, StopTiming);
            RunJob("Solving", finish =>
            {
                runner.Run(null);
                finish();
            }, runner.Cancel);
        }

        /// <summary>
        /// Creates the method with the configuration of the toolbar and the settings panel.
        /// </summary>
        internal IMethod CreateMethod(Instance instance, MethodType type, bool fast)
        {
            bool tuned = CheckTuned.IsChecked == true, tetris = CheckTetris.IsChecked == true;
            var merit = (MeritFunctionType)ComboMerit.SelectedItem;
            var configuration = new Configuration(type, tetris)
            {
                TimeLimit = TimeSpan.MaxValue,
                Log = Log,
                SubmitSolution = DisplaySolution,
                HandleGravity = CheckGravity.IsChecked == true,
                HandleRotatability = CheckRotation.IsChecked == true,
                HandleForbiddenOrientations = CheckForbiddenOrientations.IsChecked == true,
                HandleStackability = CheckStackability.IsChecked == true,
                HandleCompatibility = CheckCompatibility.IsChecked == true,
                ThreadLimit = Int(NumThreads),
            };
            // Goal and solver only apply to the linear models (as before)
            if (type is MethodType.FrontLeftBottomStyle or MethodType.TetrisStyle or MethodType.HybridStyle)
            {
                configuration.Goal = (OptimizationGoal)ComboGoal.SelectedItem;
                configuration.SolverToUse = (Solvers)ComboSolver.SelectedItem;
            }
            // Heuristic settings (unless the tuned parameters are used)
            bool heuristic = type is MethodType.ExtremePointInsertion or MethodType.SpaceDefragmentation or MethodType.PushInsertion or MethodType.ALNS;
            if (heuristic)
                configuration.Seed = Int(NumSeed);
            if (heuristic && !tuned)
            {
                configuration.Tetris = type != MethodType.SpaceDefragmentation && tetris;
                configuration.BestFit = type is MethodType.ExtremePointInsertion or MethodType.ALNS && merit != MeritFunctionType.None;
                configuration.MeritType = type is MethodType.ExtremePointInsertion or MethodType.ALNS ? merit : MeritFunctionType.None;
                configuration.Improvement = type == MethodType.ALNS || CheckImprovement.IsChecked == true;
                configuration.PieceOrder = (PieceOrderType)ComboPieceOrder.SelectedItem;
                configuration.PieceReorder = CheckScoreOrder.IsChecked == true ? PieceReorderType.Score : PieceReorderType.None;
                configuration.InflateAndReplaceInsertion = type is MethodType.SpaceDefragmentation or MethodType.ALNS;
            }
            if (heuristic && fast)
            {
                configuration.Tetris = false;
                configuration.Improvement = type == MethodType.ALNS; // ALNS is an improvement method
                configuration.BestFit = false;
            }
            return type switch
            {
                MethodType.FrontLeftBottomStyle => new LinearModelFLB(instance, configuration),
                MethodType.TetrisStyle => new LinearModelTetris(instance, configuration),
                MethodType.HybridStyle => new LinearModelHybrid(instance, configuration),
                MethodType.ExtremePointInsertion => new ExtremePointInsertionHeuristic(instance, configuration),
                MethodType.SpaceDefragmentation => new SpaceDefragmentationHeuristic(instance, configuration),
                MethodType.PushInsertion => new PushInsertion(instance, configuration),
                MethodType.ALNS => new ALNS(instance, configuration),
                _ => throw new ArgumentException("Unsupported method: " + type),
            };
        }

        #endregion

        #region Evaluation

        private void ButtonEvaluate_Click(object sender, RoutedEventArgs e)
        {
            var method = (MethodType)ComboEvalMethod.SelectedItem;
            var runner = new EvaluationRunner(method, ExportationConstants.ExportDir, DisplaySolution, Log, () => { }, StartTiming, StopTiming)
            {
                SeedPasses = Int(NumEvalSeedPasses),
                GeneratorConfig = new InstanceGeneratorConfiguration
                {
                    ContainerMin = Int(NumEvalContainerMin),
                    ContainerMax = Int(NumEvalContainerMax),
                    MaxBoxCount = Int(NumEvalPieceCount),
                    PieceMinSize = Double(NumEvalPieceMinSize),
                    PieceMaxSize = Double(NumEvalPieceMaxSize),
                    ContainerSideLengthMin = Double(NumEvalContainerMinSize),
                    ContainerSideLengthMax = Double(NumEvalContainerMaxSize),
                    PieceMinEquals = Int(NumEvalMinEquals),
                    PieceMaxEquals = Int(NumEvalMaxEquals),
                    Rounding = Int(NumEvalRounding),
                },
                Config = new Configuration(method, true)
                {
                    Goal = (OptimizationGoal)ComboGoal.SelectedItem,
                    SolverToUse = (Solvers)ComboSolver.SelectedItem,
                    Log = Log,
                },
            };
            CheckFitAfterDrawing.IsChecked = true;
            RunJob("Evaluation", finish => { runner.Run(null); finish(); }, runner.Cancel);
        }

        private async void ButtonChooseFolder_Click(object sender, RoutedEventArgs e)
        {
            IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder with instances (.xinst)" });
            string path = folders.FirstOrDefault()?.TryGetLocalPath();
            if (path != null)
                TextEvalFolder.Text = path;
        }

        private void ButtonEvaluateFolder_Click(object sender, RoutedEventArgs e)
        {
            string folder = TextEvalFolder.Text;
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                LogLine("Choose a folder with instances first.");
                return;
            }
            List<string> files = Directory.GetFiles(folder)
                .Where(f => f.Contains("xinst", StringComparison.OrdinalIgnoreCase) && !f.Contains("solution", StringComparison.OrdinalIgnoreCase)).ToList();
            if (files.Count == 0)
            {
                LogLine("No instances (.xinst) found in " + folder);
                return;
            }
            var instances = new List<Instance>();
            var names = new Dictionary<Instance, string>();
            foreach (string file in files)
            {
                Instance instance = Instance.ReadXML(file);
                instances.Add(instance);
                names[instance] = Path.GetFileName(file);
            }
            IMethod method = CreateMethod(instances[0], (MethodType)ComboMethod.SelectedItem, fast: false);
            var runner = new EvaluationFolderRunner(method, instances, names, folder, null, () => { }, TimeSpan.FromSeconds(Int(NumEvalFolderTimeout)))
            {
                DetailedLog = CheckEvalFolderDetailedLog.IsChecked == true,
            };
            LogLine($"Evaluating {instances.Count} instances in {folder} ...");
            RunJob("Folder evaluation", finish => { runner.Run(null); finish(); LogLine("Folder evaluation finished, results are in " + folder); }, runner.Cancel);
        }

        private async void ButtonChooseFillingData_Click(object sender, RoutedEventArgs e)
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "SKU data (CSV)",
                FileTypeFilter = new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } }, FilePickerFileTypes.All },
            });
            string path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path != null)
                TextFillFile.Text = path;
        }

        private void ButtonFill_Click(object sender, RoutedEventArgs e)
        {
            string file = TextFillFile.Text;
            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            {
                LogLine("Choose a CSV file with SKU data first.");
                return;
            }
            // SKUs: name;length;width;height (with header)
            List<(string name, double length, double width, double height)> skus = CSVIO.ReadCSV(file, ';', Log).Skip(1)
                .Where(s => s.Length == 4)
                .Select(s => (s[0], double.Parse(s[1], CultureInfo.InvariantCulture), double.Parse(s[2], CultureInfo.InvariantCulture), double.Parse(s[3], CultureInfo.InvariantCulture)))
                .ToList();
            if (skus.Count == 0)
            {
                LogLine("No SKUs found in " + file);
                return;
            }
            double length = Double(NumFillLength), width = Double(NumFillWidth), height = Double(NumFillHeight);
            double containerVolume = length * width * height;
            IMethod method = CreateMethod(new Instance(), (MethodType)ComboMethod.SelectedItem, fast: false);
            method.Config.SubmitSolution = null; // Only draw the final solutions

            var queue = new Queue<(string name, double length, double width, double height)>(skus);
            Instance NextInstance()
            {
                if (queue.Count == 0) return null;
                var sku = queue.Dequeue();
                // More pieces than fit into the container
                int pieceCount = (int)Math.Ceiling(containerVolume / (sku.length * sku.width * sku.height));
                var container = new Container { ID = 0, Mesh = new MeshCube { Length = length, Width = width, Height = height } };
                container.Seal();
                var instance = new Instance { Name = sku.name };
                instance.Containers.Add(container);
                for (int i = 1; i <= pieceCount; i++)
                {
                    var piece = new VariablePiece { ID = i };
                    piece.AddComponent(0, 0, 0, sku.length, sku.width, sku.height);
                    piece.ForbiddenOrientations = new HashSet<int>(); // "This side up" is not enforced
                    piece.Seal();
                    instance.Pieces.Add(piece);
                }
                return instance;
            }
            string resultDir = Path.Combine(Path.GetDirectoryName(file),
                string.Join("-", new[] { length, width, height }.Select(v => v.ToString("0.##", ExportationConstants.FORMATTER))));
            var runner = new BatchRunner
            {
                Method = method,
                InstanceCreator = NextInstance,
                LogAction = Log,
                ResultsDir = resultDir,
                StartSingleSolveAction = StartTiming,
                FinishSingleSolveAction = StopTiming,
                FinishAction = () => { },
                Timeout = Double(NumFillTimeout),
                StatisticsFile = "binfill.csv",
                SubmitSolutionAction = DisplaySolution,
            };
            RunJob("Filling", finish => { runner.Run(null); finish(); LogLine("Filling finished, results are in " + resultDir); }, runner.Cancel);
        }

        #endregion
    }
}
