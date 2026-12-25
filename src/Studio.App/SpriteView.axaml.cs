using Avalonia.Controls;
using Avalonia.VisualTree;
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
                     (SpriteRole.Boss, 24, Sprite.BossHeight), (SpriteRole.Shot, 16, 8),
                 })
        {
            var item = new MenuItem { Header = $"{role} {width}x{height}" };
            item.Click += (_, _) => Session?.AddSprite(role, width, height);
            menu.Items.Add(item);
        }
        AddSprite.Flyout = menu;
        CopySprite.Click += (_, _) => Session?.DuplicateSprite();
        DeleteSprite.Click += (_, _) => Session?.DeleteSprite();
        SpriteList.SelectionChanged += (_, _) => { if (!_refreshing && SpriteList.SelectedIndex >= 0) Session?.SelectSprite(SpriteList.SelectedIndex); };

        SpriteName.MaxLength = Sprite.MaxNameLength;
        SpriteName.TextChanged += (_, _) => Change(s => s.Name != SpriteName.Text, s => s.Name = SpriteName.Text ?? "");
        OutlineBox.IsCheckedChanged += (_, _) => Change(s => s.Outline != OutlineBox.IsChecked, s => s.Outline = OutlineBox.IsChecked == true);
        OffsetX.ValueChanged += (_, _) => Change(s => s.OffsetX != (int)(OffsetX.Value ?? 0), s => s.OffsetX = (int)(OffsetX.Value ?? 0));
        OffsetY.ValueChanged += (_, _) => Change(s => s.OffsetY != (int)(OffsetY.Value ?? 0), s => s.OffsetY = (int)(OffsetY.Value ?? 0));

        (Damage.Maximum, Points.Maximum) = (Sprite.MaxDamage, Sprite.MaxPoints);
        BehaviourBox.ItemsSource = Enum.GetValues<Behaviour>();
        BehaviourBox.SelectionChanged += (_, _) =>
        {
            if (BehaviourBox.SelectedItem is Behaviour behaviour) Change(s => s.Behaviour != behaviour, s => s.Behaviour = behaviour);
        };
        Health.ValueChanged += (_, _) => { if (Health.Value is { } value) Change(s => s.Health != (int)value, s => s.Health = (int)value); };
        Damage.ValueChanged += (_, _) => { if (Damage.Value is { } value) Change(s => s.Damage != (int)value, s => s.Damage = (int)value); };
        // The game counts in tens, so 125 becomes 120.
        Points.ValueChanged += (_, _) =>
        {
            if (Points.Value is { } value) Change(s => s.Points != (int)value / 10 * 10, s => s.Points = (int)value / 10 * 10);
        };

        foreach (var (button, tool) in new[]
                 {
                     (InkTool, SpriteTool.Ink), (BlackTool, SpriteTool.Black),
                     (BodyTool, SpriteTool.Body), (AttackTool, SpriteTool.Attack),
                 })
            button.IsCheckedChanged += (_, _) => { if (button.IsChecked == true) FrameEditor.Tool = tool; };
        PreviousBox.IsCheckedChanged += (_, _) => FrameEditor.ShowPrevious = PreviousBox.IsChecked == true;

        FlipAcross.Click += (_, _) => Session?.FlipFrame(upsideDown: false);
        FlipOver.Click += (_, _) => Session?.FlipFrame(upsideDown: true);
        foreach (var (button, right, down) in new[] { (ShiftLeft, -1, 0), (ShiftRight, 1, 0), (ShiftUp, 0, -1), (ShiftDown, 0, 1) })
            button.Click += (_, _) => Session?.ShiftFrame(right, down);

        AddFrame.Click += (_, _) => Session?.AddFrame(copySelected: false);
        CopyFrame.Click += (_, _) => Session?.AddFrame(copySelected: true);
        DeleteFrame.Click += (_, _) => Session?.DeleteFrame();
        AnimationBox.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && AnimationBox.SelectedItem is string name) Session?.SelectAnimation(name);
        };
        AddStep.Click += (_, _) => Session?.AddStep();
        RemoveStep.Click += (_, _) => Session?.RemoveStep();
        AttachedToVisualTree += (_, _) => Refresh();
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
        if (Session is not { } session || !this.IsAttachedToVisualTree()) return; // on another tab
        _refreshing = true;
        var names = session.Project.Sprites.Select(s => $"{s.Name} ({s.Role.ToString().ToLowerInvariant()})").ToList();
        if (SpriteList.ItemsSource is not List<string> shown || !shown.SequenceEqual(names)) SpriteList.ItemsSource = names;
        SpriteList.SelectedIndex = names.Count == 0 ? -1 : session.SelectedSprite;

        var sprite = session.Sprite;
        Details.IsVisible = Editor.IsVisible = CopySprite.IsEnabled = DeleteSprite.IsEnabled = sprite is not null;
        EmptyText.IsVisible = sprite is null;
        if (sprite is not null)
        {
            if (SpriteName.Text != sprite.Name) SpriteName.Text = sprite.Name;
            SizeText.Text = $"{sprite.Width} x {sprite.Height} pixels";
            OutlineBox.IsChecked = sprite.Outline;
            OffsetXPanel.IsVisible = OffsetYPanel.IsVisible = sprite.Role == SpriteRole.Weapon;
            OffsetX.Value = sprite.OffsetX;
            OffsetY.Value = sprite.OffsetY;
            EnemyPanel.IsVisible = sprite.IsFoe || sprite.Role == SpriteRole.Shot;
            BehaviourPanel.IsVisible = sprite.Role == SpriteRole.Enemy;
            HealthPanel.IsVisible = PointsPanel.IsVisible = sprite.IsFoe;
            FightPanel.IsVisible = sprite.Behaviour != Behaviour.Swing;
            BehaviourBox.SelectedItem = sprite.Behaviour;
            BehaviourHint.Text = sprite.Role switch
            {
                SpriteRole.Boss => "Has a level to itself, and beating it completes the level. It walks towards the player, stops to wind up, and throws a Shot halfway through its attack. Shots go low, then high. Below half its health it attacks more often. Poses that look the same facing either way take half the memory.",
                SpriteRole.Shot => "What a boss throws. Low ones are for jumping and high ones for crouching. The sword knocks them away.",
                _ => sprite.Behaviour switch
                {
                    Behaviour.Fly => "Patrols while bobbing up and down.",
                    Behaviour.Jump => "Patrols, hopping every couple of seconds.",
                    Behaviour.Swing => "A rope: swings across its patrol and does no harm. The player holds its bottom end.",
                    _ => "Walks to and fro across its patrol.",
                },
            };
            Health.Maximum = sprite.MostHealth;
            Health.Value = sprite.Health;
            Damage.Value = sprite.Damage;
            Points.Value = sprite.Points;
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
