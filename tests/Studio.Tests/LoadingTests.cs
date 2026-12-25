using System.Text.Json.Nodes;
using Studio.Core.Model;

namespace Studio.Tests;

/// <summary>A damaged project is always refused with an InvalidDataException, which the studio and the command line explain.</summary>
public class LoadingTests
{
    private static readonly string Demo = DemoProject.Create().ToJson();

    /// <param name="path">Names and list positions, such as tiles/0/flags.</param>
    private static string With(string path, string value)
    {
        var root = JsonNode.Parse(Demo)!;
        var (at, steps) = (root, path.Split('/'));
        foreach (var step in steps[..^1]) at = int.TryParse(step, out var i) ? at[i]! : at[step]!;
        var node = JsonNode.Parse(value);
        if (int.TryParse(steps[^1], out var last)) at[last] = node;
        else
        {
            Assert.True(at.AsObject().ContainsKey(steps[^1]), $"{path} is not in the demo");
            at[steps[^1]] = node;
        }
        return root.ToJsonString();
    }

    [Theory]
    [InlineData("tiles/0", "null")]
    [InlineData("tiles/0/flags", "null")]
    [InlineData("tiles/0/flags", "\"\"")]
    [InlineData("tiles/0/flags", "\"Bouncy\"")]
    [InlineData("tiles/0/flags", "\"255\"")]
    [InlineData("tiles/0/flags", "\"1\"")]
    [InlineData("tiles/0/flags", "\"Solid, 128\"")]
    [InlineData("tiles/0/pickup", "\"1\"")]
    [InlineData("tiles/0/pixels/3", "null")]
    [InlineData("levels/0", "null")]
    [InlineData("levels/0/map/2", "null")]
    [InlineData("levels/0/enemies/0", "null")]
    [InlineData("blocks/0", "null")]
    [InlineData("tunes/0", "null")]
    [InlineData("tunes/0/data", "null")]
    [InlineData("tunes/0/data", "\"not base 64\"")]
    [InlineData("titleTune/data", "null")]
    [InlineData("titlePicture", "{}")]
    [InlineData("titlePicture", "{\"data\": \"not base 64\"}")]
    [InlineData("titlePicture", "{\"data\": \"AAAA\"}")]
    [InlineData("titlePicture", "{\"data\": \"Y2AYBaNgFIxUAAA=\"}")] // too short
    [InlineData("effects/Jump", "null")]
    [InlineData("sprites/0", "null")]
    [InlineData("sprites/0/role", "null")]
    [InlineData("sprites/0/frames/0", "null")]
    [InlineData("sprites/0/frames/0/pixels/0", "null")]
    [InlineData("sprites/0/animations/0", "null")]
    [InlineData("sprites/0/animations/0/steps", "null")]
    [InlineData("sprites/2/enemy/behaviour", "null")]
    [InlineData("sprites/0/frames/0/hurtbox", "[0, 0, 0, 5]")]
    [InlineData("sprites/0/frames/0/hurtbox", "[0, 0, 5, -1]")]
    [InlineData("sprites/0/frames/0/hurtbox", "[-1, 0, 5, 5]")]
    [InlineData("sprites/0/frames/0/hurtbox", "[0, 20, 5, 5]")]
    [InlineData("sprites/0/frames/0/hitbox", "[20, 0, 5, 5]")]
    [InlineData("sprites/0/frames/0/hitbox", "[2147483647, 0, 2147483647, 5]")]
    [InlineData("sprites/0/frames/0/hitbox", "[1, 2, 3]")]
    public void Damaged_projects_are_refused(string path, string value) =>
        Assert.Throws<InvalidDataException>(() => GameProject.FromJson(With(path, value)));

    [Theory]
    [InlineData("GG")]
    [InlineData("0x")]
    [InlineData("-1")]
    [InlineData(" 1")]
    public void Map_cells_have_to_be_two_hex_digits(string cell)
    {
        var row = JsonNode.Parse(Demo)!["levels"]![0]!["map"]![4]!.GetValue<string>();
        var e = Assert.Throws<InvalidDataException>(() => GameProject.FromJson(With("levels/0/map/4", $"\"{row[..6]}{cell}{row[8..]}\"")));
        Assert.Contains("column 3, row 4", e.Message);
    }

    [Theory]
    [InlineData(16, 16)]
    [InlineData(24, 8)]
    public void The_player_has_to_be_24x24(int width, int height)
    {
        var project = new GameProject { Tiles = { new Tile() }, Levels = { new GameLevel() } };
        project.Sprites.Add(new Sprite(width, height) { Role = SpriteRole.Player, Frames = { new SpriteFrame(width, height) } });
        Assert.Contains("24x24", Assert.Throws<InvalidDataException>(() => GameProject.FromJson(project.ToJson())).Message);
    }

    [Fact]
    public void A_box_may_fill_its_frame_and_flags_may_be_combined()
    {
        Assert.Equal(new Box(0, 0, 24, 24), GameProject.FromJson(With("sprites/0/frames/0/hurtbox", "[0, 0, 24, 24]")).Sprites[0].Frames[0].Hurtbox);
        Assert.Equal(TileFlags.Solid | TileFlags.Hazard, GameProject.FromJson(With("tiles/0/flags", "\"Solid, Hazard\"")).Tiles[0].Flags);
    }
}
