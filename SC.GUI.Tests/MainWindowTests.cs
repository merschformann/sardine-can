using System;
using System.Linq;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SC.Core.ObjectModel;
using SC.Core.ObjectModel.Elements;
using Xunit;

namespace SC.GUI.Tests
{
    public class MainWindowTests
    {
        private static void WaitFor(MainWindow window, Func<bool> condition, int timeoutMs = 20000)
        {
            for (int waited = 0; !condition() && waited < timeoutMs; waited += 20)
            {
                Thread.Sleep(20);
                Dispatcher.UIThread.RunJobs();
                window.FlushLog();
            }
            Assert.True(condition(), "Timed out");
        }

        private static string Value(Grid grid, string key)
        {
            var cells = grid.Children.OfType<TextBlock>().ToList();
            int index = cells.FindIndex(c => c.Text == key);
            return index >= 0 && index + 1 < cells.Count ? cells[index + 1].Text : null;
        }

        [AvaloniaFact]
        public void GenerateSolveAndInspect()
        {
            var window = new MainWindow();
            window.Show();
            T Find<T>(string name) where T : Control => window.FindControl<T>(name);
            Find<NumericUpDown>("NumPieceCount").Value = 25;
            Find<NumericUpDown>("NumContainerCount").Value = 2;

            // Generate: nothing packed yet, all pieces are shown next to the containers
            Find<Button>("ButtonGenerate").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(window.CurrentScene);
            Assert.Equal("0 / 25", Value(Find<Grid>("GridSolution"), "Pieces packed"));

            // Solve (fast) in the background
            Find<Button>("ButtonSolveFast").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(Find<Button>("ButtonSolve").IsEnabled);
            WaitFor(window, () => Find<Button>("ButtonSolve").IsEnabled && window.CurrentScene?.Solution?.NumberOfPiecesPacked > 0);
            COSolution solution = window.CurrentScene.Solution;
            Assert.Equal($"{solution.NumberOfPiecesPacked} / 25", Value(Find<Grid>("GridSolution"), "Pieces packed"));
            Assert.EndsWith("%", Value(Find<Grid>("GridSolution"), "Utilization"));
            Assert.Contains("Volume utilization", Find<TextBox>("TextLog").Text);

            // Validation of the solution finds no flaws
            Find<Button>("ButtonValidate").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.FlushLog();
            Assert.Contains("No flaws found.", Find<TextBox>("TextLog").Text);

            // Selecting a piece shows its details (and the selection survives redrawing)
            VariablePiece piece = solution.ContainerContent.SelectMany(c => c).First();
            typeof(MainWindow).GetMethod("Select", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, new object[] { piece });
            Assert.Equal(piece.ID.ToString(), Value(Find<Grid>("GridSelection"), "Piece"));
            Assert.NotEqual("not packed", Value(Find<Grid>("GridSelection"), "Container"));
            Find<CheckBox>("CheckLabels").IsChecked = true;
            Assert.Equal(piece.ID.ToString(), Value(Find<Grid>("GridSelection"), "Piece"));
            Assert.NotEmpty(window.CurrentScene.Labels);
        }
    }
}
