using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.App;

public partial class SoundView : UserControl
{
    private static readonly FilePickerFileType MusicType = new("Sound chip music") { Patterns = ["*.ym", "*.psg"] };
    private EditorSession? _session;
    private bool _refreshing;
    private string? _measured;
    private List<Tune> _tunes = [];

    public SoundView()
    {
        InitializeComponent();
        EffectBox.ItemsSource = Enum.GetValues<SoundEvent>();
        EffectBox.SelectionChanged += (_, _) => { if (!_refreshing && EffectBox.SelectedItem is SoundEvent e) Session?.SelectEffect(e); };
        StepCount.Maximum = SoundStep.MaxSteps;
        StepCount.ValueChanged += (_, _) => { if (!_refreshing && StepCount.Value is { } value) Session?.SetEffectLength((int)value); };

        ImportTitle.Click += async (_, _) => await ChooseTune(title: true);
        ImportLevel.Click += async (_, _) => await ChooseTune(title: false);
        RemoveTitle.Click += (_, _) => Session?.Edit(() => Session.Project.TitleTune = null);
        LevelBox.SelectionChanged += (_, _) => { if (!_refreshing && LevelBox.SelectedIndex >= 0) Session?.SelectLevel(LevelBox.SelectedIndex); };
        LevelTuneBox.SelectionChanged += (_, _) =>
        {
            if (_refreshing || Session is not { } session || LevelTuneBox.SelectedIndex < 0) return;
            var tune = LevelTuneBox.SelectedIndex == 0 ? null : _tunes[LevelTuneBox.SelectedIndex - 1];
            // Afterwards, because this can change the list, which must not happen while it is being used.
            Dispatcher.UIThread.Post(() => session.Edit(() => session.Level.Tune = tune));
        };
        PlayTitle.Click += (_, _) => Play(p => p.TitleTune is { } t ? SoundPreview.ForAy(t) : null);
        PlayTitleBeeper.Click += (_, _) => Play(p => p.TitleTune is { } t ? SoundPreview.ForBeeper(t) : null);
        PlayLevel.Click += (_, _) => Play(_ => Session!.Level.Tune is { } t ? SoundPreview.ForAy(t) : null);
        PlayEffect.Click += (_, _) => Play(_ => Session!.Effect is { Count: > 0 } e ? SoundPreview.ForAy(e) : null);
        PlayEffectBeeper.Click += (_, _) => Play(_ => Session!.Effect is { Count: > 0 } e ? SoundPreview.ForBeeper(e) : null);
        StopButton.Click += (_, _) => Player.Stop();
        DetachedFromVisualTree += (_, _) => Player.Stop(); // on leaving the tab or closing the window
    }

    public ISoundPlayer Player { get; set; } = new SystemSoundPlayer();

    /// <summary>Where to report trouble.</summary>
    public Action<string> Report { get; set; } = _ => { };

    public EditorSession? Session
    {
        get => _session;
        set
        {
            if (_session is not null) _session.Changed -= Refresh;
            _session = value;
            Shape.Session = value;
            if (_session is not null) _session.Changed += Refresh;
            Refresh();
        }
    }

    private void Play(Func<GameProject, byte[]?> sound)
    {
        if (Session is not { } session || sound(session.Project) is not { } wav) return;
        try { Player.Play(wav); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or DllNotFoundException)
        {
            Report($"Could not play the sound: {e.Message}");
        }
    }

    private async Task ChooseTune(bool title)
    {
        if (TopLevel.GetTopLevel(this) is not { } window) return;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a tune", FileTypeFilter = [MusicType] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) Import(path, title);
    }

    public void Import(string path, bool title)
    {
        try
        {
            var tune = TuneImporter.Import(path);
            Session?.Edit(() =>
            {
                if (title) Session.Project.TitleTune = tune;
                else Session.Level.Tune = tune;
            });
            Report($"Imported {tune.Name}.");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Report($"Could not import {path}: {e.Message}");
        }
    }

    private void Refresh()
    {
        if (Session is not { } session) return;
        _refreshing = true;
        var project = session.Project;
        TitleText.Text = Describe(project.TitleTune);
        MainWindow.FillLevels(LevelBox, session);
        // Any tune in the game can be used again for another level.
        _tunes = project.Levels.Select(l => l.Tune).Prepend(project.TitleTune).OfType<Tune>().Distinct(Tune.SameSound).ToList();
        if (!LevelTuneBox.Items.OfType<string>().Skip(1).SequenceEqual(_tunes.Select(t => t.Name)) || LevelTuneBox.Items.Count == 0)
        {
            LevelTuneBox.Items.Clear();
            foreach (var name in _tunes.Select(t => t.Name).Prepend("None")) LevelTuneBox.Items.Add(name);
        }
        LevelTuneBox.SelectedIndex = SoundCompiler.Number(_tunes, session.Level.Tune);
        LevelText.Text = session.Level.Tune is null ? "" : Describe(session.Level.Tune);
        PlayTitle.IsEnabled = PlayTitleBeeper.IsEnabled = RemoveTitle.IsEnabled = project.TitleTune is not null;
        PlayLevel.IsEnabled = session.Level.Tune is not null;
        EffectBox.SelectedItem = session.SelectedEffect;
        StepCount.Value = session.Effect.Count;
        LengthText.Text = $"{session.Effect.Count / 25.0:0.00} seconds";
        PlayEffect.IsEnabled = PlayEffectBeeper.IsEnabled = session.Effect.Count > 0;

        // Packing a long tune takes a moment, so do it only when a sound has changed.
        var now = string.Join('|', [.. _tunes.Prepend(project.TitleTune).Select(t => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t).ToString()),
            .. project.Effects.Values.Select(e => string.Join(' ', e))]);
        if (_measured != now)
        {
            _measured = now;
            var sound = SoundCompiler.Compile(project);
            SizeText.Text = string.Join('\n', sound.Problem is { } problem ? [.. sound.Messages, problem] : sound.Messages);
            SizeText.Foreground = sound.Problem is null ? Avalonia.Media.Brushes.LightGray : Avalonia.Media.Brushes.OrangeRed;
        }
        _refreshing = false;
    }

    private static string Describe(Tune? tune) => tune is null ? "None"
        : $"{tune.Name}, {tune.Seconds:0} seconds, then repeats from {(tune.LoopFrame == 0 ? "the start" : $"{tune.LoopFrame / (double)Tune.FramesPerSecond:0.0} seconds")}";
}
