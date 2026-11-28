using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Aquarium;
using Aquarium.Avalonia;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using SC.GUI.Rendering;

namespace SC.GUI.Controls
{
    /// <summary>
    /// Draws texts (e.g. piece IDs) at 3D positions on top of an <see cref="AquariumView"/>.
    /// Texts hidden behind other objects of the scene are omitted. Does not take mouse input.
    /// </summary>
    internal sealed class LabelOverlay : Control
    {
        private const double MinFontSize = 8, MaxFontSize = 16;
        private static readonly Typeface Typeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        private AquariumView _view;
        private IReadOnlyList<Label3D> _labels = Array.Empty<Label3D>();
        private bool _invalidatePosted;

        public LabelOverlay()
        {
            IsHitTestVisible = false;
        }

        /// <summary>
        /// The view whose camera determines the positions of the labels.
        /// </summary>
        public AquariumView View
        {
            get => _view;
            set
            {
                if (_view != null) _view.FrameRendered -= OnFrameRendered;
                _view = value;
                if (_view != null) _view.FrameRendered += OnFrameRendered;
            }
        }

        /// <summary>
        /// The labels to draw.
        /// </summary>
        public IReadOnlyList<Label3D> Labels
        {
            get => _labels;
            set { _labels = value ?? Array.Empty<Label3D>(); InvalidateVisual(); }
        }

        // Follow the camera: redraw whenever the 3D view rendered a frame
        private void OnFrameRendered(TimeSpan _)
        {
            if (_invalidatePosted) return;
            _invalidatePosted = true;
            Dispatcher.UIThread.Post(() => { _invalidatePosted = false; InvalidateVisual(); }, DispatcherPriority.Render);
        }

        public override void Render(DrawingContext context)
        {
            if (_view == null || _labels.Count == 0 || !_view.IsVisible || Bounds.Width <= 0 || Bounds.Height <= 0) return;
            Scene scene = _view.Scene;
            Camera camera = _view.Camera;
            float width = (float)Bounds.Width, height = (float)Bounds.Height;
            Matrix4x4 viewProjection = camera.GetViewProjection(width / height);
            // Camera axes (rows of the view matrix) for the projected size of the labels
            Matrix4x4 view = camera.View;
            var right = new Vector3(view.M11, view.M21, view.M31);
            Vector3 eye = camera.Position;

            foreach (Label3D label in _labels)
            {
                if (Project(label.Position, viewProjection, width, height) is not Vector2 center) continue;
                if (Project(label.Position + right * label.Size, viewProjection, width, height) is not Vector2 side) continue;
                double available = Vector2.Distance(center, side);
                var text = new FormattedText(label.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface, MaxFontSize, Brushes.Black);
                // Shrink the text to the space available on the top face, omit it if it gets too small
                double fontSize = Math.Min(MaxFontSize, MaxFontSize * available * 0.8 / Math.Max(1, text.Width));
                if (fontSize < MinFontSize) continue;
                // Hidden behind something else?
                if (scene != null && camera.Orthographic == false)
                {
                    Vector3 toLabel = label.Position - eye;
                    float distance = toLabel.Length();
                    PickResult? hit = scene.Pick(new Ray(eye, toLabel / distance));
                    if (hit is PickResult h && h.Distance < distance - Math.Max(1e-3f, distance * 1e-3f)) continue;
                }
                text.SetFontSize(fontSize);
                var origin = new Point(center.X - text.Width / 2, center.Y - text.Height / 2);
                // Light halo for readability on dark pieces
                var halo = new FormattedText(label.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface, fontSize, Brushes.White);
                foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                    context.DrawText(halo, origin + new Point(dx, dy));
                context.DrawText(text, origin);
            }
        }

        private static Vector2? Project(Vector3 position, Matrix4x4 viewProjection, float width, float height)
        {
            Vector4 clip = Vector4.Transform(new Vector4(position, 1), viewProjection);
            if (clip.W <= 1e-6f) return null;
            float x = clip.X / clip.W, y = clip.Y / clip.W;
            if (x < -1.2f || x > 1.2f || y < -1.2f || y > 1.2f) return null;
            return new Vector2((x + 1) / 2 * width, (1 - y) / 2 * height);
        }
    }
}
