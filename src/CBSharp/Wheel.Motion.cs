using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CBSharp;

internal sealed partial class Wheel
{
    // Keep motion off the input/layout path. WPF animates the retained drawing
    // while hit testing continues to use the final coordinates of the sectors.
    private sealed class Layer
    {
        private readonly ScaleTransform scale = new();
        private readonly DrawingGroup visual;
        private AnimationClock? zoom;
        internal Layer() => visual = new DrawingGroup { Transform = scale };

        internal void Draw(DrawingContext dc, Drawing drawing)
        {
            if (visual.Children.Count == 0) visual.Children.Add(drawing);
            else if (!ReferenceEquals(visual.Children[0], drawing)) visual.Children[0] = drawing;
            dc.DrawDrawing(visual);
        }

        internal void Start(double x, double y, double from, double opacity, int duration)
        {
            if (!SystemParameters.ClientAreaAnimation) { Stop(); return; }
            scale.CenterX = x;
            scale.CenterY = y;
            var time = TimeSpan.FromMilliseconds(duration);
            zoom = new DoubleAnimation(from, 1, time)
            {
                DecelerationRatio = .92, FillBehavior = FillBehavior.Stop
            }.CreateClock();
            scale.ApplyAnimationClock(ScaleTransform.ScaleXProperty, zoom);
            scale.ApplyAnimationClock(ScaleTransform.ScaleYProperty, zoom);
            visual.BeginAnimation(DrawingGroup.OpacityProperty, new DoubleAnimation(opacity, 1, time)
            {
                DecelerationRatio = 1, FillBehavior = FillBehavior.Stop
            });
        }

        internal void Stop()
        {
            if (zoom == null) return;
            scale.ApplyAnimationClock(ScaleTransform.ScaleXProperty, null);
            scale.ApplyAnimationClock(ScaleTransform.ScaleYProperty, null);
            visual.BeginAnimation(DrawingGroup.OpacityProperty, null);
            zoom = null;
        }

        internal bool Moving => zoom?.CurrentState == ClockState.Active;
    }

    private readonly Layer main = new(), branch = new();
    internal bool Opening => main.Moving;
    internal bool Expanding => branch.Moving;
    internal void Reveal() => main.Start(Width / 2, Height / 2, IsMap ? .986 : .958, .6, 105);
    internal void StopMotion() { main.Stop(); branch.Stop(); }

    // Bound the cache to one library, query, DPI and visible page. None of the
    // cached groups include clocks or mutable references to the menu model.
    private enum Part { Circle, Sector, Children, Map, Hint }
    private readonly Dictionary<(Part, int, int), DrawingGroup> drawings = [];
    private DrawingGroup? circleBackground, mapBackground;

    private static DrawingGroup Record(Action<DrawingContext> draw)
    {
        var result = new DrawingGroup();
        using (var context = result.Open()) draw(context);
        result.Freeze();
        return result;
    }

    private DrawingGroup Cached(Part part, int first, int second, Action<DrawingContext> draw)
    {
        var key = (part, first, second);
        if (!drawings.TryGetValue(key, out var group))
            drawings[key] = group = Record(draw);
        return group;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        drawings.Clear();
        InvalidateVisual();
    }
}
