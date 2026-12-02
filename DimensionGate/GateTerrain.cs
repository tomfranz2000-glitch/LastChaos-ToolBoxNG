namespace LastChaos_ToolBoxNG.DimensionGate;

// GameServer's .sat files are row-major cells with either 8-bit attributes or
// little-endian 16-bit attributes. The server truncates world X/Z to cells.
public sealed class GateTerrain
{
    private readonly Dictionary<int, byte[]> maps = new();
    private readonly int width, height, layers;

    private GateTerrain(int width, int height, int layers)
        => (this.width, this.height, this.layers) = (width, height, layers);

    public string Status => maps.Count == layers && layers > 0
        ? "Server terrain available. Positions are checked against the walkable map."
        : $"Terrain available for {maps.Count}/{layers} layers. Only bounds are checked on missing layers.";

    internal static string? CheckoutFor(Main host)
    {
        if (!string.IsNullOrWhiteSpace(host.pSettings.ContentCheckout)) return host.pSettings.ContentCheckout;
        if (string.IsNullOrWhiteSpace(host.pSettings.ClientPath)) return null;
        for (var dir = new DirectoryInfo(host.pSettings.ClientPath); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "x64-server", "compose", "docker-compose.yml")))
                return dir.FullName;
        return null;
    }

    public static GateTerrain Open(string? gameCheckout, int width, int height, int layers, string attrMaps)
    {
        var result = new GateTerrain(width, height, layers);
        if (string.IsNullOrWhiteSpace(gameCheckout) || width <= 0 || height <= 0) return result;
        string? configuredRuntime = Environment.GetEnvironmentVariable("LC_SERVER_RUNTIME");
        var runtime = string.IsNullOrWhiteSpace(configuredRuntime)
            ? Path.Combine(gameCheckout, ".local", "runtime", "ServerRelease-x64-Release")
            : Path.GetFullPath(configuredRuntime, Path.GetFullPath(Path.Combine(gameCheckout, "x64-server", "compose")));
        var server = Path.GetFullPath(Path.Combine(runtime, "Gameserver"));
        var files = attrMaps.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < Math.Min(files.Length, layers); i++)
        {
            if (Path.IsPathRooted(files[i])) continue;
            string path = Path.GetFullPath(Path.Combine(server, files[i]));
            if (!path.StartsWith(server + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetExtension(path).Equals(".sat", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) continue;
            long cells = (long)width * height;
            var size = new FileInfo(path).Length;
            if (size != cells && size != cells * 2)
                throw new InvalidDataException($"Gate terrain file {Path.GetFileName(path)} has the wrong size for the zone dimensions.");
            result.maps.Add(i * 2, File.ReadAllBytes(path));
        }
        return result;
    }

    public void CheckSpawn(int layer, decimal x, decimal z) => Check(layer, x, z, monster: true);
    public void CheckEntrance(int layer, decimal x, decimal z) => Check(layer, x, z, monster: false);

    private void Check(int layer, decimal x, decimal z, bool monster)
    {
        if (!maps.TryGetValue(layer, out var map)) return;
        int cellX = (int)(float)x, cellZ = (int)(float)z;
        if (cellX < 0 || cellX >= width || cellZ < 0 || cellZ >= height)
            throw new InvalidOperationException($"Position ({x}, {z}) falls outside the Gate map.");
        int index = checked(cellZ * width + cellX);
        int flags = map.LongLength == (long)width * height ? map[index] :
            System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(map.AsSpan(checked(index * 2), 2));
        if ((flags & 1) == 0 || (flags & 0x8000) != 0)
            throw new InvalidOperationException($"Position ({x}, {z}) on layer {layer} is outside walkable terrain.");
        if (monster && (flags & 2) != 0)
            throw new InvalidOperationException($"Monster position ({x}, {z}) on layer {layer} is inside a peace area.");
    }
}
