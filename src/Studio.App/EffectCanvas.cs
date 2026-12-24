using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.App;

/// <summary>Draws an effect as three rows of bars: pitch, volume and noise. Drag across to shape it.</summary>
public sealed class EffectCanvas : SessionCanvas
{
    public const int StepWidth = 20, PitchHeight = 150, VolumeHeight = 90, NoiseHeight = 70, Gap = 22;
    private const double LowestHertz = 55, HighestHertz = 7040;
    private static readonly (int Top, int Height, string Label, Color Colour)[] Lanes =
    [
        (Gap, PitchHeight, "Pitch, off at the bottom", Colors.Turquoise),
        (Gap * 2 + PitchHeight, VolumeHeight, "Volume", Colors.LimeGreen),
        (Gap * 3 + PitchHeight + VolumeHeight, NoiseHeight, "Noise, rougher towards the top, off at the bottom", Colors.Orange),
    ];
    private int _lane = -1;
    private Point _last;

    public EffectCanvas() => Cursor = new Cursor(StandardCursorType.Cross);

    private List<SoundStep>? Steps => Session?.Effect;

    protected override Size MeasureOverride(Size available) =>
        new(SoundStep.MaxSteps * StepWidth, Lanes[^1].Top + NoiseHeight);

    /// <summary>How far up its row each part of a step reaches, from 0 to 1.</summary>
    private static double[] Shares(SoundStep step) =>
    [
        step.Tone == 0 ? 0 : 0.08 + 0.92 * Math.Clamp(Math.Log2(SoundCompiler.ToneHertz(step.Tone) / LowestHertz) / Math.Log2(HighestHertz / LowestHertz), 0, 1),
        step.Volume / (double)SoundStep.MaxVolume,
        step.Noise / (double)SoundStep.MaxNoise,
    ];

    private static SoundStep With(SoundStep step, int lane, double share) => lane switch
    {
        0 => step with
        {
            Tone = share < 0.04 ? 0 : (int)Math.Clamp(Math.Round(TuneImporter.SpectrumClock / 16.0
                / (LowestHertz * Math.Pow(HighestHertz / LowestHertz, Math.Max(0, (share - 0.08) / 0.92)))), 1, SoundStep.MaxTone),
        },
        1 => step with { Volume = (int)Math.Round(share * SoundStep.MaxVolume) },
        _ => step with { Noise = (int)Math.Round(share * SoundStep.MaxNoise) },
    };

    public override void Render(DrawingContext context)
    {
        if (Steps is not { } steps) return;
        for (var lane = 0; lane < Lanes.Length; lane++)
        {
            var (top, height, label, colour) = Lanes[lane];
            context.DrawText(new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.Gray), new Point(0, top - 17));
            context.FillRectangle(new SolidColorBrush(Color.FromRgb(20, 20, 20)), new Rect(0, top, SoundStep.MaxSteps * StepWidth, height));
            context.FillRectangle(new SolidColorBrush(Color.FromRgb(42, 42, 48)), new Rect(0, top, steps.Count * StepWidth, height));
            for (var i = 0; i < steps.Count; i++)
            {
                var bar = Shares(steps[i])[lane] * height;
                var brush = new SolidColorBrush(colour, steps[i].IsSilent ? 0.3 : 1);
                context.FillRectangle(brush, new Rect(i * StepWidth + 1, top + height - bar, StepWidth - 2, bar));
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var at = e.GetPosition(this);
        var lane = Array.FindIndex(Lanes, l => at.Y >= l.Top && at.Y < l.Top + l.Height);
        if (lane < 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Steps is not { Count: > 0 }) return;
        (_lane, _last) = (lane, at);
        Session!.BeginEdit();
        e.Pointer.Capture(this);
        Apply(at);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) _lane = -1; // it was let go where we could not see
        if (_lane >= 0) Apply(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) => _lane = -1;

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _lane = -1;

    /// <summary>Sets every step from the last position to this one, so a quick drag leaves no gaps.</summary>
    private void Apply(Point to)
    {
        var from = _last;
        _last = to;
        if (Steps is not { } steps) return;
        var (first, last) = ((int)Math.Floor(from.X / StepWidth), (int)Math.Floor(to.X / StepWidth));
        var (top, height, _, _) = Lanes[_lane];
        var changed = false;
        for (var i = Math.Max(0, Math.Min(first, last)); i <= Math.Min(steps.Count - 1, Math.Max(first, last)); i++)
        {
            var along = first == last ? 1 : (i - first) / (double)(last - first);
            var y = from.Y + (to.Y - from.Y) * along;
            var step = With(steps[i], _lane, Math.Clamp((top + height - y) / height, 0, 1));
            changed |= step != steps[i];
            steps[i] = step;
        }
        if (changed) Session!.Touch(Parts.Sound);
    }
}
