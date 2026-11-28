using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SC.Core.Heuristics;
using SC.Core.ObjectModel;
using SC.Core.ObjectModel.Additionals;
using SC.Core.ObjectModel.Configuration;
using SC.Core.ObjectModel.IO;

namespace SC.GUI
{
    /// <summary>
    /// The main window: toolbar, setup panel (generator, settings, evaluation), 3D view, log and info panel.
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>
        /// The methods offered for solving (the space indexed model does not work right now).
        /// </summary>
        private static readonly MethodType[] Methods =
        {
            MethodType.ExtremePointInsertion, MethodType.SpaceDefragmentation, MethodType.PushInsertion, MethodType.ALNS,
            MethodType.FrontLeftBottomStyle, MethodType.TetrisStyle, MethodType.HybridStyle,
        };

        private Instance _instance;
        private Action _cancelAction;
        private volatile bool _busy;
        private readonly ConcurrentQueue<string> _logQueue = new();
        private readonly StringBuilder _log = new();
        private const int MaxLogLength = 400_000;
        private DateTime _jobStart;
        private volatile bool _timing;
        private GridLength _sidePanelWidth = new(400), _infoPanelWidth = new(320), _logHeight = new(160);

        public MainWindow()
        {
            InitializeComponent();

            // Choices
            ComboMethod.ItemsSource = Methods;
            ComboMethod.SelectedItem = MethodType.ExtremePointInsertion;
            ComboEvalMethod.ItemsSource = new[] { MethodType.FrontLeftBottomStyle, MethodType.TetrisStyle, MethodType.ExtremePointInsertion, MethodType.SpaceDefragmentation, MethodType.PushInsertion };
            ComboEvalMethod.SelectedIndex = 0;
            ComboGoal.ItemsSource = Enum.GetValues<OptimizationGoal>();
            ComboGoal.SelectedItem = OptimizationGoal.MaxUtilization;
            ComboSolver.ItemsSource = Enum.GetValues<Solvers>();
            ComboSolver.SelectedItem = Solvers.Gurobi;
            ComboMerit.ItemsSource = new[] { MeritFunctionType.None, MeritFunctionType.MFV, MeritFunctionType.MMPSXY, MeritFunctionType.LPXY, MeritFunctionType.MRSU, MeritFunctionType.MEDXYZ, MeritFunctionType.MEDXY };
            ComboMerit.SelectedItem = MeritFunctionType.None;
            ComboPieceOrder.ItemsSource = Enum.GetValues<PieceOrderType>();
            ComboPieceOrder.SelectedItem = PieceOrderType.VwH;
            ComboColoring.ItemsSource = Enum.GetValues<ColoringMode>();
            ComboColoring.SelectedItem = ColoringMode.Random;
            ComboPalette.ItemsSource = Enum.GetValues<ColoringPallet>();
            ComboPalette.SelectedItem = ColoringPallet.Beamer;

            // Dependent controls
            CheckRealistic.IsCheckedChanged += (_, _) =>
            {
                GridRealisticContainers.IsVisible = CheckRealistic.IsChecked == true;
                GridRandomContainers.IsVisible = CheckRealistic.IsChecked != true;
            };
            CheckGenerateTetris.IsCheckedChanged += (_, _) => GridTetris.IsEnabled = CheckGenerateTetris.IsChecked == true;
            CheckTuned.IsCheckedChanged += (_, _) => PanelHeuristic.IsEnabled = GridHeuristic.IsEnabled = CheckTuned.IsChecked != true;

            // Drawing options are applied immediately
            foreach (var combo in new[] { ComboColoring, ComboPalette })
                combo.SelectionChanged += (_, _) => DrawOptionsChanged();
            foreach (var check in new[] { CheckLabels, CheckMarkSpecials, CheckExtremePoints })
                check.IsCheckedChanged += (_, _) => DrawOptionsChanged();
            UpdateDrawOptions();

            // Export directory
            if (!Directory.Exists(ExportationConstants.ExportDir))
                Directory.CreateDirectory(ExportationConstants.ExportDir);
            TextExportDir.Text = "Folder: " + Path.GetFullPath(ExportationConstants.ExportDir);

            InitView();
            UpdateInfoPanel();

            // Log and timer updates
            DispatcherTimer.Run(() =>
            {
                FlushLog();
                if (_timing)
                    TextTime.Text = (DateTime.Now - _jobStart).ToString(@"hh\:mm\:ss");
                return true;
            }, TimeSpan.FromMilliseconds(150));
        }

        #region Log, timer and busy state

        /// <summary>
        /// Appends a message to the log (thread-safe; messages are expected to contain their line breaks).
        /// </summary>
        internal void Log(string message)
        {
            if (message != null)
                _logQueue.Enqueue(message);
        }

        private void LogLine(string message) => Log(message + Environment.NewLine);

        private void ClearLog()
        {
            _logQueue.Clear();
            RunOnUi(() => { _log.Clear(); TextLog.Text = ""; });
        }

        internal void FlushLog()
        {
            if (_logQueue.IsEmpty) return;
            while (_logQueue.TryDequeue(out string message))
                _log.Append(message);
            if (_log.Length > MaxLogLength)
                _log.Remove(0, _log.Length - MaxLogLength / 2);
            TextLog.Text = _log.ToString();
            // Scroll to the start of the last line
            int lastLine = TextLog.Text.TrimEnd().LastIndexOf('\n') + 1;
            TextLog.CaretIndex = Math.Max(0, lastLine);
        }

        private void StartTiming()
        {
            _jobStart = DateTime.Now;
            _timing = true;
        }

        private void StopTiming()
        {
            _timing = false;
            RunOnUi(() => TextTime.Text = (DateTime.Now - _jobStart).ToString(@"hh\:mm\:ss"));
        }

        /// <summary>
        /// Enables / disables the controls while a job (solving, evaluation) runs.
        /// </summary>
        private void SetBusy(bool busy)
        {
            _busy = busy;
            RunOnUi(() =>
            {
                foreach (Control control in new Control[] { ButtonLoad, ButtonSave, ButtonGenerate, ButtonGenerate2, ButtonGenerateSet, ButtonSolve, ButtonSolveFast,
                    ButtonEvaluate, ButtonEvaluateFolder, ButtonFill })
                    control.IsEnabled = !busy;
                ButtonCancel.IsEnabled = busy;
            });
        }

        /// <summary>
        /// Executes the action on the UI thread and waits for it (directly, if already on the UI thread).
        /// </summary>
        private static void RunOnUi(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess()) action();
            else Dispatcher.UIThread.Invoke(action);
        }

        /// <summary>
        /// Runs a job on a background thread: busy state, error handling and re-enabling of the controls.
        /// </summary>
        private void RunJob(string name, Action<Action> job, Action cancel)
        {
            SetBusy(true);
            _fitOnNextSolution = true;
            _cancelAction = cancel;
            ClearLog();
            Task.Run(() =>
            {
                bool finished = false;
                void Finish()
                {
                    if (finished) return;
                    finished = true;
                    StopTiming();
                    SetBusy(false);
                }
                try
                {
                    job(Finish);
                }
                catch (Exception ex)
                {
                    LogLine($"{name} failed: {ex.GetType().Name}: {ex.Message}");
                    if (ex.InnerException != null)
                        LogLine("  " + ex.InnerException.Message);
                    Finish();
                }
            });
        }

        private void ButtonCancel_Click(object sender, RoutedEventArgs e)
        {
            LogLine("Cancelling ...");
            _cancelAction?.Invoke();
        }

        #endregion

        #region Panes and shortcuts

        /// <summary>
        /// Shows or hides a pane by collapsing its grid column / row (remembering the size).
        /// </summary>
        private static void SetPaneVisible(DefinitionBase definition, Control pane, Control splitter, bool show, ref GridLength savedSize)
        {
            GridLength current = definition is ColumnDefinition c ? c.Width : ((RowDefinition)definition).Height;
            if (!show && current.Value > 0)
                savedSize = current;
            GridLength size = show ? savedSize : new GridLength(0);
            if (definition is ColumnDefinition column) column.Width = size; else ((RowDefinition)definition).Height = size;
            pane.IsVisible = show;
            splitter.IsVisible = show;
        }

        private void TogglePanes_Changed(object sender, RoutedEventArgs e)
        {
            if (MainGrid == null) return; // Not initialized yet
            SetPaneVisible(MainGrid.ColumnDefinitions[0], SidePanel, SidePanelSplitter, TogglePanel.IsChecked == true, ref _sidePanelWidth);
            SetPaneVisible(MainGrid.ColumnDefinitions[4], InfoPanel, InfoPanelSplitter, ToggleInfo.IsChecked == true, ref _infoPanelWidth);
            SetPaneVisible(CenterGrid.RowDefinitions[2], TextLog, LogSplitter, ToggleLog.IsChecked == true, ref _logHeight);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled) return;
            bool typing = FocusManager?.GetFocusedElement() is TextBox or NumericUpDown;
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            switch (e.Key)
            {
                case Key.B when ctrl: TogglePanel.IsChecked = !TogglePanel.IsChecked; break;
                case Key.I when ctrl: ToggleInfo.IsChecked = !ToggleInfo.IsChecked; break;
                case Key.L when ctrl: ToggleLog.IsChecked = !ToggleLog.IsChecked; break;
                case Key.F5 when !_busy: Solve(fast: e.KeyModifiers.HasFlag(KeyModifiers.Shift)); break;
                case Key.Escape when _busy: ButtonCancel_Click(null, null); break;
                case Key.F when !typing && !ctrl: View.FitToScene(); break;
                default: return;
            }
            e.Handled = true;
        }

        #endregion

        #region Files

        private static readonly FilePickerFileType InstanceFiles = new("Instances (.xinst, .json)") { Patterns = new[] { "*.xinst", "*.json" } };

        private async void ButtonLoad_Click(object sender, RoutedEventArgs e)
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Load instance",
                FileTypeFilter = new[] { InstanceFiles, FilePickerFileTypes.All },
            });
            string path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path != null)
                LoadInstance(path);
        }

        /// <summary>
        /// Reads an instance file and shows it (with its best solution, if any and desired).
        /// </summary>
        internal void LoadInstance(string path)
        {
            Instance instance;
            try
            {
                if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    instance = Instance.ReadJson(File.ReadAllText(path));
                else
                    instance = Instance.ReadXML(path);
            }
            catch (Exception ex)
            {
                LogLine("Error reading instance " + path + ": " + ex.Message + (ex.InnerException != null ? " (" + ex.InnerException.Message + ")" : ""));
                return;
            }
            ClearLog();
            _instance = instance;
            LogLine($"Loaded {Path.GetFileName(path)}: {instance.Pieces.Count} pieces, {instance.Containers.Count} containers");
            foreach (var container in instance.Containers)
                LogLine("  " + container);
            if (CheckDrawLoadedSolution.IsChecked == true && instance.Solutions.Any())
            {
                COSolution best = instance.Solutions.OrderByDescending(s => s.VolumeOfContainersInUse > 0 ? s.VolumeContained / s.VolumeOfContainersInUse : 0).First();
                LogLine($"Showing the best solution (ID {best.ID}): {best.NumberOfContainersInUse} containers used, utilization {Percent(best)}");
                ShowInstance(best, fit: true);
            }
            else
                ShowInstance(instance.CreateSolution(new Configuration { Tetris = false }), fit: true);
        }

        private async void ButtonSave_Click(object sender, RoutedEventArgs e)
        {
            if (_instance == null)
            {
                LogLine("Nothing to save, load or generate an instance first.");
                return;
            }
            IStorageFile file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save instance",
                SuggestedFileName = (_instance.Name ?? "instance") + ".xinst",
                DefaultExtension = "xinst",
                FileTypeChoices = new[] { new FilePickerFileType("XINST") { Patterns = new[] { "*.xinst" } }, new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } },
            });
            string path = file?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllText(path, _instance.WriteJson());
                    if (_instance.Solutions.Any())
                        File.WriteAllText(path[..^5] + ".solution.json", JsonIO.To(_instance.Solutions.Last().ToJsonSolution()));
                }
                else
                    _instance.WriteXML(path);
                LogLine("Saved " + path);
            }
            catch (Exception ex)
            {
                LogLine("Error saving " + path + ": " + ex.Message);
            }
        }

        #endregion

        #region Validation and experimental

        private void ButtonValidate_Click(object sender, RoutedEventArgs e)
        {
            ClearLog();
            if (_solution == null)
            {
                LogLine("No solution to validate.");
                return;
            }
            List<Flaw> flaws = _solution.Validate().ToList();
            LogLine("Flaws found in solution:");
            foreach (Flaw flaw in flaws)
            {
                string Part(SC.Core.ObjectModel.Elements.Piece piece, object cube, object position) => $"{piece}-{cube}-{position}";
                LogLine(flaw.Type switch
                {
                    FlawType.OverlapContainer => $"Out of bounds: {flaw.Container} / {Part(flaw.Piece1, flaw.Cube1, flaw.Position1)}",
                    FlawType.OverlapPiece => $"Overlap: {flaw.Container} / {Part(flaw.Piece1, flaw.Cube1, flaw.Position1)} / {Part(flaw.Piece2, flaw.Cube2, flaw.Position2)}",
                    FlawType.OverlapSlant => $"Overlap (slant): {flaw.Container} / {flaw.Slant} / {Part(flaw.Piece1, flaw.Cube1, flaw.Position1)}",
                    FlawType.Compatibility => $"Incompatibility: {flaw.Container} / {flaw.Piece1}-{(flaw.Piece1 as SC.Core.ObjectModel.Elements.VariablePiece)?.Material.MaterialClass} / {flaw.Piece2}-{(flaw.Piece2 as SC.Core.ObjectModel.Elements.VariablePiece)?.Material.MaterialClass}",
                    FlawType.ForbiddenOrientation => $"Forbidden orientation: {flaw.Container} / {flaw.Piece1}-{flaw.Orientation1}",
                    _ => flaw.Type.ToString(),
                });
            }
            LogLine(flaws.Any() ? $"End of validation ({flaws.Count} flaws)." : "No flaws found.");
        }

        private void ButtonOrientations_Click(object sender, RoutedEventArgs e)
        {
            var pieces = new List<SC.Core.ObjectModel.Elements.VariablePiece>();
            var simple = new SC.Core.ObjectModel.Elements.VariablePiece { ID = 1 };
            simple.AddComponent(0, 0, 0, 1, 2, 3);
            simple.Seal();
            pieces.Add(simple);
            var l = new SC.Core.ObjectModel.Elements.VariablePiece { ID = 2 };
            l.AddComponent(0, 0, 0, 3, 1, 1);
            l.AddComponent(0, 0, 1, 1, 1, 1);
            l.Seal();
            pieces.Add(l);
            var complex = new SC.Core.ObjectModel.Elements.VariablePiece { ID = 3 };
            complex.AddComponent(0, 0, 0, 3, 1, 1);
            complex.AddComponent(0, 0, 1, 1, 2, 1);
            complex.Seal();
            pieces.Add(complex);
            ShowOrientationOverview(pieces, CheckOrientationBreak.IsChecked == true);
        }

        #endregion

        internal static string Percent(COSolution solution)
        {
            double volume = solution.ContainerContent != null ? solution.VolumeOfContainersInUse : 0;
            return (volume > 0 ? solution.VolumeContained / volume * 100 : 0).ToString("0.##", ExportationConstants.FORMATTER) + " %";
        }
    }
}
