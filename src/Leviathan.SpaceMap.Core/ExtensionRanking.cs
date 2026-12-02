namespace Leviathan.SpaceMap;

/// <summary>
/// Which file types get a colour of their own on the space map (spec §14): the extensions that hold the most bytes, one colour each, as WinDirStat does;
/// everything else shares the last colour. A kind-based palette (video, audio, ...) hid what actually fills a disk; one colour per extension shows it.
/// </summary>
public sealed class ExtensionRanking
{
    /// <summary>How many extensions get their own colour.</summary>
    public const int Top = 11;

    /// <summary>The category of every extension without a colour of its own, and of the block that stands for a folder's small items.</summary>
    public const int OtherCategory = Top;

    private readonly Dictionary<string, int> _rank;
    private readonly List<LegendEntry> _legend;

    private ExtensionRanking(Dictionary<string, int> rank, List<LegendEntry> legend)
    {
        _rank = rank;
        _legend = legend;
    }

    /// <summary>The coloured extensions with their totals, biggest first, followed by "other" when anything is left.</summary>
    public IReadOnlyList<LegendEntry> Legend => _legend;

    /// <summary>Counts the files under <paramref name="root"/> and ranks their extensions by total bytes.</summary>
    public static ExtensionRanking Build(SpaceNode root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var totals = new Dictionary<string, (long Bytes, int Files)>(StringComparer.Ordinal);
        var stack = new Stack<SpaceNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.IsFolder)
            {
                foreach (var child in node.Children)
                {
                    stack.Push(child);
                }

                continue;
            }

            var key = KeyOf(node);
            var (bytes, files) = totals.GetValueOrDefault(key);
            totals[key] = (bytes + node.Size, files + 1);
        }

        var ordered = totals.OrderByDescending(e => e.Value.Bytes).ThenBy(e => e.Key, StringComparer.Ordinal).ToList();
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        var legend = new List<LegendEntry>();
        for (var i = 0; i < Math.Min(Top, ordered.Count); i++)
        {
            rank[ordered[i].Key] = i;
            legend.Add(new LegendEntry(i, ordered[i].Key, ordered[i].Value.Bytes, ordered[i].Value.Files));
        }

        if (ordered.Count > Top)
        {
            var rest = ordered.Skip(Top).ToList();
            legend.Add(new LegendEntry(OtherCategory, "other", rest.Sum(e => e.Value.Bytes), rest.Sum(e => e.Value.Files)));
        }

        return new ExtensionRanking(rank, legend);
    }

    /// <summary>The colour group of a node: its extension's place in the ranking, or <see cref="OtherCategory"/>.</summary>
    public int CategoryOf(SpaceNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return !node.IsFolder && _rank.TryGetValue(KeyOf(node), out var at) ? at : OtherCategory;
    }

    private static string KeyOf(SpaceNode node) => node.Extension.Length == 0 ? "(none)" : "." + node.Extension;
}

/// <summary>
/// The shading of a tile (spec §14): a "cushion", as WinDirStat draws it. Each rectangle is lit as if it were a pillow with the light coming from the top left,
/// so neighbouring rectangles of one colour stay apart and the eye can follow the nesting without drawn borders.
/// </summary>
public static class Cushion
{
    private const double Ambient = 0.52;
    private const double Diffuse = 0.62;
    private const double Slope = 1.1;

    // The light, a unit vector pointing at the viewer's top left.
    private static readonly double LightX = -0.48;
    private static readonly double LightY = -0.48;
    private static readonly double LightZ = Math.Sqrt(1 - (LightX * LightX) - (LightY * LightY));

    /// <summary>
    /// How bright pixel (<paramref name="x"/>, <paramref name="y"/>) of <paramref name="tile"/> is, as a factor to multiply its colour by (about 0.5 to 1.2).
    /// The surface rises towards the middle of the tile; its slope at the edge is the same for every tile size, so small and large tiles look alike.
    /// </summary>
    public static double Brightness(TileRect tile, double x, double y)
    {
        if (tile.Width <= 0 || tile.Height <= 0)
        {
            return 1;
        }

        var nx = Slope * ((2 * x) - tile.X - tile.Right) / tile.Width;
        var ny = Slope * ((2 * y) - tile.Y - tile.Bottom) / tile.Height;
        var length = Math.Sqrt((nx * nx) + (ny * ny) + 1);
        var dot = ((nx * LightX) + (ny * LightY) + LightZ) / length;
        return Ambient + (Diffuse * Math.Max(0, dot));
    }
}
