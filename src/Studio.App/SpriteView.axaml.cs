using Avalonia.Controls;
using Studio.Core.Model;

namespace Studio.App;

public partial class SpriteView : UserControl
{
    private EditorSession? _session;
    private bool _refreshing;

    public SpriteView()
    {
        InitializeComponent();
        var menu = new MenuFlyout();
        foreach (var (role, width, height) in new[]
                 {
                     (SpriteRole.Player, 24, 24), (SpriteRole.Weapon, 24, 8), (SpriteRole.Weapon, 24, 24),
                     (SpriteRole.Enemy, 16, 16), (SpriteRole.Enemy, 16, 24), (SpriteRole.Enemy, 24, 24),
                 })
        {
            var item = new MenuItem { Header = $"{role} {width}x{height}" };
            item.Click += (_, _) => Session?.AddSprite(role, width, height);
            menu.Items.Add(item);
        }
        AddSprite.Flyout = menu;
        DeleteSprite.Click += (_, _) => Session?.DeleteSprite();
        SpriteList.SelectionChanged += (_, _) => { if (!_refreshing && SpriteList.SelectedIndex >= 0) Session?.SelectSprite(SpriteList.SelectedIndex); };

        SpriteName.TextChanged += (_, _) => Change(s => s.Name != SpriteName.Text, s => s.Name = SpriteName.Text ?? "");
        OutlineBox.IsCheckedChanged += (_, _) => Change(s => s.Outline != OutlineBox.IsChecked, s => s.Outline = OutlineBox.IsChecked == true);
        OffsetX.ValueChanged += (_, _) => Change(s => s.OffsetX != (int)(OffsetX.Value ?? 0), s => s.OffsetX = (int)(OffsetX.Value ?? 0));
        OffsetY.ValueChanged += (_, _) => Change(s => s.OffsetY != (int)(OffsetY.Value ?? 0), s => s.OffsetY = (int)(OffsetY.Value ?? 0));

        foreach (var (button, tool) in new[]
                 {
                     (InkTool, SpriteTool.Ink), (BlackTool, SpriteTool.Black),
                     (BodyTool, SpriteTool.Body), (AttackTool, SpriteTool.Attack),
                 })
            button.IsCheckedChanged += (_, _) => { if (button.IsChecked == true) FrameEditor.Tool = tool; };
        PreviousBox.IsCheckedChanged += (_, _) => FrameEditor.ShowPrevious = PreviousBox.IsChecked == true;

        AddFrame.Click += (_, _) => Session?.AddFrame(copySelected: false);
        CopyFrame.Click += (_, _) => Session?.AddFrame(copySelected: true);
        DeleteFrame.Click += (_, _) => Session?.DeleteFrame();
        AnimationBox.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && AnimationBox.SelectedItem is string name) Session?.SelectAnimation(name);
        };
        AddStep.Click += (_, _) => Session?.AddStep();
        RemoveStep.Click += (_, _) => Session?.RemoveStep();
        Duration.ValueChanged += (_, _) => { if (!_refreshing && Duration.Value is { } value) Session?.SetStepDuration((int)value); };
    }

    public EditorSession? Session
    {
        get => _session;
        set
        {
            if (_session is not null) _session.Changed -= Refresh;
            _session = value;
            FrameEditor.Session = Frames.Session = Timeline.Session = Preview.Session = value;
            if (_session is not null) _session.Changed += Refresh;
            Refresh();
        }
    }

    private void Change(Func<Sprite, bool> differs, Action<Sprite> apply)
    {
        if (!_refreshing && Session?.Sprite is { } sprite && differs(sprite)) Session.EditSprites(() => apply(sprite));
    }

    private void Refresh()
    {
        if (Session is not { } session) return;
        _refreshing = true;
        var names = session.Project.Sprites.Select(s => $"{s.Name} ({s.Role.ToString().ToLowerInvariant()})").ToList();
        if (SpriteList.ItemsSource is not List<string> shown || !shown.SequenceEqual(names)) SpriteList.ItemsSource = names;
        SpriteList.SelectedIndex = names.Count == 0 ? -1 : session.SelectedSprite;

        var sprite = session.Sprite;
        Details.IsVisible = Editor.IsVisible = DeleteSprite.IsEnabled = sprite is not null;
        EmptyText.IsVisible = sprite is null;
        if (sprite is not null)
        {
            if (SpriteName.Text != sprite.Name) SpriteName.Text = sprite.Name;
            SizeText.Text = $"{sprite.Width} x {sprite.Height} pixels";
            OutlineBox.IsChecked = sprite.Outline;
            OffsetXPanel.IsVisible = sprite.Role == SpriteRole.Weapon;
            OffsetYPanel.IsVisible = sprite.Role != SpriteRole.Player;
            OffsetYLabel.Text = sprite.Role == SpriteRole.Weapon ? "Distance below player's head" : "Height above ground";
            OffsetX.Value = sprite.OffsetX;
            OffsetY.Value = sprite.OffsetY;
            DeleteFrame.IsEnabled = sprite.Frames.Count > 1;

            var animations = SpriteAnimation.NamesFor(sprite.Role);
            if (AnimationBox.ItemsSource is not string[] current || !current.SequenceEqual(animations)) AnimationBox.ItemsSource = animations;
            AnimationBox.SelectedItem = session.SelectedAnimation;
            var steps = session.Animation?.Steps ?? [];
            LengthText.Text = $"{steps.Sum(s => s.Duration) / 25.0:0.00} seconds";
            RemoveStep.IsEnabled = Duration.IsEnabled = steps.Count > 0;
            if (steps.Count > 0) Duration.Value = steps[session.SelectedStep].Duration;
        }
        _refreshing = false;
    }
}
