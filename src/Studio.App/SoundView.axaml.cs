using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Studio.Core;
using Studio.Core.Build;
using Studio.Core.Model;

namespace Studio.App;

public partial class SoundView : UserControl
{
    private static readonly FilePickerFileType MusicType = new("Sound chip music") { Patterns = ["*.ym", "*.psg"] };
    private EditorSession? _session;
    private bool _refreshing;
    private (Tune? Title, Tune? Level, string Effects)? _measured;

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
        RemoveLevel.Click += (_, _) => Session?.Edit(() => Session.Project.LevelTune = null);
        PlayTitle.Click += (_, _) => Play(p => p.TitleTune is { } t ? SoundPreview.ForAy(t) : null);
        PlayTitleBeeper.Click += (_, _) => Play(p => p.TitleTune is { } t ? SoundPreview.ForBeeper(t) : null);
        PlayLevel.Click += (_, _) => Play(p => p.LevelTune is { } t ? SoundPreview.ForAy(t) : null);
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
                else Session.Project.LevelTune = tune;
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
        LevelText.Text = Describe(project.LevelTune);
        PlayTitle.IsEnabled = PlayTitleBeeper.IsEnabled = RemoveTitle.IsEnabled = project.TitleTune is not null;
        PlayLevel.IsEnabled = RemoveLevel.IsEnabled = project.LevelTune is not null;
        EffectBox.SelectedItem = session.SelectedEffect;
        StepCount.Value = session.Effect.Count;
        LengthText.Text = $"{session.Effect.Count / 25.0:0.00} seconds";
        PlayEffect.IsEnabled = PlayEffectBeeper.IsEnabled = session.Effect.Count > 0;

        // Packing a long tune takes a moment, so do it only when a sound has changed.
        var now = (project.TitleTune, project.LevelTune, string.Join('|', project.Effects.Values.Select(e => string.Join(' ', e))));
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
