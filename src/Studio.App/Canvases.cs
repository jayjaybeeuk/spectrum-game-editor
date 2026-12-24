using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Studio.Core;
using Studio.Core.Model;

namespace Studio.App;

/// <summary>Shared behaviour: a control that draws the session and edits it with mouse strokes.</summary>
public abstract class SessionCanvas : Control
{
    private EditorSession? _session;

    public EditorSession? Session
    {
        get => _session;
        set
        {
            if (_session is not null) _session.Changed -= Refresh;
            _session = value;
            if (_session is not null) _session.Changed += Refresh;
            Refresh();
        }
    }

    protected virtual void Refresh()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected static WriteableBitmap Draw(int width, int height, Func<int, int, uint> pixel, bool transparent = false)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888,
            transparent ? AlphaFormat.Premul : AlphaFormat.Opaque);
        using var buffer = bitmap.Lock();
        var line = new int[width];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++) line[x] = unchecked((int)pixel(x, y));
            System.Runtime.InteropServices.Marshal.Copy(line, 0, buffer.Address + y * buffer.RowBytes, width);
        }
        return bitmap;
    }

    protected static uint TilePixel(Tile tile, int x, int y) =>
        tile[x, y] ? tile.Attribute.InkRgb : tile.Attribute.PaperRgb;

    protected static void Grid(DrawingContext context, double width, double height, double step, double opacity)
    {
        var pen = new Pen(new SolidColorBrush(Colors.White, opacity));
        for (var x = 0d; x <= width; x += step) context.DrawLine(pen, new Point(x, 0), new Point(x, height));
        for (var y = 0d; y <= height; y += step) context.DrawLine(pen, new Point(0, y), new Point(width, y));
    }
}

/// <summary>Magnified 8x8 editor. Left button draws ink, right button draws paper.</summary>
public sealed class TileCanvas : SessionCanvas
{
    private const int Zoom = 32;
    private bool? _ink;

    public TileCanvas()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    protected override Size MeasureOverride(Size available) => new(Tile.Size * Zoom, Tile.Size * Zoom);

    public override void Render(DrawingContext context)
    {
        if (Session is null) return;
        var area = new Rect(0, 0, Tile.Size * Zoom, Tile.Size * Zoom);
        using var image = Draw(Tile.Size, Tile.Size, (x, y) => TilePixel(Session.Tile, x, y));
        context.DrawImage(image, area);
        Grid(context, area.Width, area.Height, Zoom, 0.18);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var buttons = e.GetCurrentPoint(this).Properties;
        if (Session is null || (!buttons.IsLeftButtonPressed && !buttons.IsRightButtonPressed)) return;
        _ink = buttons.IsLeftButtonPressed;
        Session.BeginEdit();
        e.Pointer.Capture(this);
        Paint(e.GetPosition(this));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_ink is not null) Paint(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) => _ink = null;

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _ink = null;

    private void Paint(Point at)
    {
        var (x, y) = ((int)Math.Floor(at.X / Zoom), (int)Math.Floor(at.Y / Zoom));
        if (Session is null || x is < 0 or >= Tile.Size || y is < 0 or >= Tile.Size || Session.Tile[x, y] == _ink) return;
        Session.Tile[x, y] = _ink!.Value;
        Session.Touch(Parts.Tiles);
    }
}

/// <summary>All tiles in the project. Click to select.</summary>
public sealed class TilePalette : SessionCanvas
{
    private const int Zoom = 4;
    private const int Cell = Tile.Size * Zoom + 4;
    private const int PerRow = 7;

    public TilePalette() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

    protected override Size MeasureOverride(Size available) =>
        new(PerRow * Cell, ((Session?.Project.Tiles.Count ?? 0) + PerRow - 1) / PerRow * Cell);

    public override void Render(DrawingContext context)
    {
        if (Session is null) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        for (var i = 0; i < Session.Project.Tiles.Count; i++)
        {
            var area = new Rect(i % PerRow * Cell + 2, i / PerRow * Cell + 2, Tile.Size * Zoom, Tile.Size * Zoom);
            var tile = Session.Project.Tiles[i];
            using var image = Draw(Tile.Size, Tile.Size, (x, y) => TilePixel(tile, x, y));
            context.DrawImage(image, area);
            var selected = i == Session.SelectedTile;
            context.DrawRectangle(new Pen(selected ? Brushes.White : Brushes.DimGray, selected ? 2 : 1), area.Inflate(1));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var at = e.GetPosition(this);
        var index = (int)(at.Y / Cell) * PerRow + (int)(at.X / Cell);
        if (Session is not null && at.X >= 0 && at.X < PerRow * Cell && index >= 0 && index < Session.Project.Tiles.Count)
        {
            Session.Select(index);
            // While a block is being put together, tiles go into it.
            if (Session.Tool is MapTool.Enemies or MapTool.Start) Session.SelectTool(MapTool.Tiles);
        }
    }
}

/// <summary>All blocks in the project. Click to select one to stamp.</summary>
public sealed class BlockPalette : SessionCanvas
{
    private const int Side = Block.Size * Tile.Size;
    private const int Zoom = 2;
    private const int Cell = Side * Zoom + 6;
    private const int PerRow = 12;

    public BlockPalette() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

    protected override Size MeasureOverride(Size available) =>
        new(PerRow * Cell, Math.Max(1, ((Session?.Project.Blocks.Count ?? 0) + PerRow - 1) / PerRow) * Cell);

    public static uint BlockPixel(GameProject project, Block block, int x, int y) =>
        TilePixel(project.Tiles[block.Tiles[y / Tile.Size * Block.Size + x / Tile.Size]], x % Tile.Size, y % Tile.Size);

    public override void Render(DrawingContext context)
    {
        if (Session is null) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        for (var i = 0; i < Session.Project.Blocks.Count; i++)
        {
            var area = new Rect(i % PerRow * Cell + 3, i / PerRow * Cell + 3, Side * Zoom, Side * Zoom);
            var block = Session.Project.Blocks[i];
            using var image = Draw(Side, Side, (x, y) => BlockPixel(Session.Project, block, x, y));
            context.DrawImage(image, area);
            var selected = i == Session.SelectedBlock;
            context.DrawRectangle(new Pen(selected ? Brushes.White : Brushes.DimGray, selected ? 2 : 1), area.Inflate(1));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var at = e.GetPosition(this);
        var index = (int)(at.Y / Cell) * PerRow + (int)(at.X / Cell);
        if (Session is not null && at.X >= 0 && at.X < PerRow * Cell && index >= 0 && index < Session.Project.Blocks.Count)
            Session.SelectBlock(index);
    }
}

/// <summary>The four tiles of the selected block. Left button places the selected tile, right button picks one.</summary>
public sealed class BlockCanvas : SessionCanvas
{
    private const int Quarter = 48;

    public BlockCanvas()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    protected override Size MeasureOverride(Size available) => new(Block.Size * Quarter, Block.Size * Quarter);

    public override void Render(DrawingContext context)
    {
        if (Session?.Block is not { } block) return;
        const int side = Block.Size * Tile.Size;
        using var image = Draw(side, side, (x, y) => BlockPalette.BlockPixel(Session.Project, block, x, y));
        context.DrawImage(image, new Rect(Bounds.Size));
        Grid(context, Bounds.Width, Bounds.Height, Quarter, 0.35);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var (at, buttons) = (e.GetPosition(this), e.GetCurrentPoint(this).Properties);
        var (column, row) = ((int)(at.X / Quarter), (int)(at.Y / Quarter));
        if (Session?.Block is not { } block || column is < 0 or >= Block.Size || row is < 0 or >= Block.Size) return;
        var i = row * Block.Size + column;
        if (buttons.IsRightButtonPressed) Session.Select(block.Tiles[i]);
        else if (buttons.IsLeftButtonPressed && block.Tiles[i] != Session.SelectedTile)
            Session.Edit(() => block.Tiles[i] = (byte)Session.SelectedTile);
    }
}

/// <summary>The level, edited with the session's current tool.</summary>
public sealed class MapCanvas : SessionCanvas
{
    /// <summary>Screen pixels for each Spectrum pixel.</summary>
    public int Zoom
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    } = 3;

    private int CellSize => Tile.Size * Zoom;
    private WriteableBitmap? _image;
    private int _drawn; // the version of the tiles and map in the image
    private bool _dragging;
    private bool _showGrid = true;
    private bool _showBehaviour;

    public MapCanvas()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public event Action<int, int>? Hovered;

    public bool ShowGrid
    {
        get => _showGrid;
        set { _showGrid = value; InvalidateVisual(); }
    }

    public bool ShowBehaviour
    {
        get => _showBehaviour;
        set { _showBehaviour = value; InvalidateVisual(); }
    }

    public static readonly Color PickupColour = Colors.HotPink;

    public static Color BehaviourColour(TileFlags flags) => flags switch
    {
        _ when flags.HasFlag(TileFlags.Hazard) => Colors.OrangeRed,
        _ when flags.HasFlag(TileFlags.Exit) => Colors.Gold,
        _ when flags.HasFlag(TileFlags.Solid) => Colors.CornflowerBlue,
        _ when flags.HasFlag(TileFlags.Ladder) => Colors.LimeGreen,
        _ when flags.HasFlag(TileFlags.Rope) => Colors.Turquoise,
        _ when flags.HasFlag(TileFlags.Crumble) => Colors.SandyBrown,
        _ when flags.HasFlag(TileFlags.Platform) => Colors.Violet,
        _ => Colors.Transparent,
    };

    /// <summary>The whole map, drawn again only when it is on show and has changed.</summary>
    private WriteableBitmap Image(EditorSession session)
    {
        var version = session.Version(Parts.Tiles | Parts.Map);
        if (_image is not null && _drawn == version) return _image;
        var (tiles, map) = (session.Project.Tiles, session.Level.Map);
        _image?.Dispose();
        _drawn = version;
        return _image = Draw(map.Columns * 8, TileMap.Rows * 8, (x, y) => TilePixel(tiles[map[x / 8, y / 8]], x % 8, y % 8));
    }

    protected override Size MeasureOverride(Size available) =>
        new((Session?.Level.Map.Columns ?? 0) * CellSize, TileMap.Rows * CellSize);

    public override void Render(DrawingContext context)
    {
        if (Session is null) return;
        var (project, level) = (Session.Project, Session.Level);
        var (width, height) = (level.Map.Columns * CellSize, TileMap.Rows * CellSize);
        context.DrawImage(Image(Session), new Rect(0, 0, width, height));
        if (ShowBehaviour)
            for (var c = 0; c < level.Map.Columns; c++)
                for (var r = 0; r < TileMap.Rows; r++)
                    if (project.Tiles[level.Map[c, r]] is var tile && (tile.Flags != TileFlags.None || tile.Pickup != Pickup.None))
                        context.FillRectangle(new SolidColorBrush(tile.Pickup != Pickup.None ? PickupColour : BehaviourColour(tile.Flags), 0.55), new Rect(c * CellSize, r * CellSize, CellSize, CellSize));
        if (ShowGrid) Grid(context, width, height, Session.Tool == MapTool.Blocks ? CellSize * Block.Size : CellSize, 0.10);

        var screen = new Pen(new SolidColorBrush(Colors.White, 0.45), 1, DashStyle.Dash);
        for (var c = EngineFormat.WindowColumns; c < level.Map.Columns; c += EngineFormat.WindowColumns)
            context.DrawLine(screen, new Point(c * CellSize, 0), new Point(c * CellSize, height));

        var fill = new SolidColorBrush(Colors.Magenta, 0.35);
        var outline = new Pen(Brushes.Magenta, 2);
        foreach (var clash in Session.Compiled.Clashes)
            context.DrawRectangle(fill, outline, new Rect(clash.Column * CellSize, clash.Row * CellSize, 2 * CellSize, CellSize));

        for (var i = 0; i < level.Enemies.Count; i++)
        {
            var enemy = level.Enemies[i];
            var selected = Session.Tool == MapTool.Enemies && i == Session.SelectedEnemy;
            var pen = new Pen(Brushes.Orange, selected ? 3 : 1);
            var y = (enemy.At.Row + 1) * CellSize - 1;
            var (from, to) = ((enemy.At.Column - enemy.Left + 0.5) * CellSize, (enemy.At.Column + enemy.Right + 0.5) * CellSize);
            context.DrawLine(pen, new Point(from, y), new Point(to, y));
            foreach (var x in new[] { from, to }) context.DrawLine(pen, new Point(x, y - 6), new Point(x, y));
            DrawSprite(context, project.Sprites[enemy.Sprite], enemy.At, selected ? Brushes.Orange : null);
        }
        if (project.Sprites.FirstOrDefault(s => s.Role == SpriteRole.Player) is { } player)
            DrawSprite(context, player, level.Start, Session.Tool == MapTool.Start ? Brushes.LimeGreen : null);
    }

    private void DrawSprite(DrawingContext context, Sprite sprite, Cell at, IBrush? highlight)
    {
        var frame = sprite.Frames[0];
        using var image = Draw(sprite.Width, sprite.Height,
            (x, y) => SpritePaint.Pixel(sprite, frame, x, y) is var pixel && pixel == SpritePaint.Clear ? 0 : pixel, transparent: true);
        var area = new Rect(Placement.X(at, sprite.Width) * Zoom, Placement.Y(at, sprite.Height) * Zoom, sprite.Width * Zoom, sprite.Height * Zoom);
        context.DrawImage(image, area);
        if (highlight is not null) context.DrawRectangle(new Pen(highlight, 2), area);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Session is null || CellAt(e.GetPosition(this)) is not { } cell) return;
        var buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsRightButtonPressed) RightClick(cell);
        if (!buttons.IsLeftButtonPressed) return;
        if (Session.Tool == MapTool.Enemies)
        {
            if (Session.EnemyAt(cell.Column, cell.Row) is { } enemy) Session.SelectEnemy(enemy);
            else if (!Session.AddEnemy(cell)) return;
        }
        _dragging = true;
        Session.BeginEdit();
        e.Pointer.Capture(this);
        if (Session.Tool != MapTool.Enemies) Use(cell);
    }

    private void RightClick(Cell cell)
    {
        if (Session!.Tool != MapTool.Enemies) Session.Select(Session.Level.Map[cell.Column, cell.Row]);
        else if (Session.EnemyAt(cell.Column, cell.Row) is { } enemy)
        {
            Session.SelectEnemy(enemy);
            Session.DeleteEnemy();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (CellAt(e.GetPosition(this)) is not { } cell) return;
        Hovered?.Invoke(cell.Column, cell.Row);
        if (_dragging) Use(cell);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) => _dragging = false;

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _dragging = false;

    private Cell? CellAt(Point at)
    {
        var (column, row) = ((int)Math.Floor(at.X / CellSize), (int)Math.Floor(at.Y / CellSize));
        return Session is not null && column >= 0 && column < Session.Level.Map.Columns && row is >= 0 and < TileMap.Rows
            ? new Cell(column, row) : null;
    }

    private void Use(Cell cell)
    {
        if (Session is null) return;
        switch (Session.Tool)
        {
            case MapTool.Blocks: Session.Stamp(cell.Column, cell.Row); break;
            case MapTool.Enemies: Session.ChangeEnemy(enemy => enemy with { At = cell }); break;
            case MapTool.Start: Session.MoveStart(cell); break;
            case MapTool.Tiles when Session.Level.Map[cell.Column, cell.Row] != Session.SelectedTile:
                Session.Level.Map[cell.Column, cell.Row] = (byte)Session.SelectedTile;
                Session.Touch(Parts.Map);
                break;
        }
    }
}
