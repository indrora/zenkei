// Packs the designed app artwork (art/fullIcon/fullIcon<N>.png) into a multi-resolution
// Windows .ico used for both the executable icon and the main window icon.
//
// Usage: dotnet run --project tools/icongen -- [art-dir] [output.ico]
//        (defaults: art/fullIcon  PanoTool/Assets/zenkei.ico — run from the repo root,
//         or just use `just icon`)
//
// Hand-tuned PNGs exported from the artwork are embedded as-is when a file for that
// size exists.  Sizes Windows asks for that the artwork does not ship (24, 48) are
// downscaled from the largest available master so the shell never has to resample.

using SkiaSharp;

var artDir  = args.Length > 0 ? args[0] : Path.Combine("art", "fullIcon");
var outPath = args.Length > 1 ? args[1] : Path.Combine("PanoTool", "Assets", "zenkei.ico");

// Sizes the Windows shell requests at 100–200% DPI (16/24/32/48) plus large-icon views.
int[] sizes = [16, 24, 32, 48, 64, 128, 256];

if (!Directory.Exists(artDir))
{
    Console.Error.WriteLine($"Artwork directory not found: {Path.GetFullPath(artDir)}");
    return 1;
}

// Discover the PNGs that exist: fullIcon16.png, fullIcon32.png, …
var available = new SortedDictionary<int, string>();
foreach (var file in Directory.EnumerateFiles(artDir, "fullIcon*.png"))
{
    var digits = Path.GetFileNameWithoutExtension(file)["fullIcon".Length..];
    if (int.TryParse(digits, out var px) && px > 0)
        available[px] = file;
}

if (available.Count == 0)
{
    Console.Error.WriteLine($"No fullIcon<N>.png files found in {Path.GetFullPath(artDir)}");
    return 1;
}

// Largest PNG is the master every missing size is derived from.
var masterPath = available.Last().Value;
using var master = SKBitmap.Decode(masterPath);
if (master == null)
{
    Console.Error.WriteLine($"Could not decode master artwork: {masterPath}");
    return 1;
}

var frames = new List<(int Size, byte[] Png)>();
foreach (var size in sizes)
{
    if (available.TryGetValue(size, out var native))
    {
        frames.Add((size, File.ReadAllBytes(native)));
        Console.WriteLine($"  {size,3}px  {Path.GetFileName(native)}");
    }
    else
    {
        frames.Add((size, Downscale(master, size)));
        Console.WriteLine($"  {size,3}px  scaled from {Path.GetFileName(masterPath)}");
    }
}

var outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

WriteIco(outPath, frames);
Console.WriteLine($"Wrote {outPath} ({frames.Count} sizes)");
return 0;

// ── Scaling ───────────────────────────────────────────────────────────────────

// Trilinear (mipmapped) sampling: plain bicubic aliases badly on a 512 → 24 reduction.
static byte[] Downscale(SKBitmap source, int size)
{
    var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var scaled = source.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
        ?? throw new InvalidOperationException($"Could not scale artwork to {size}px.");
    using var image = SKImage.FromBitmap(scaled);
    using var data  = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

// ── ICO writer ────────────────────────────────────────────────────────────────
// Modern ICO layout: PNG images embedded directly (supported since Windows Vista).

static void WriteIco(string path, IReadOnlyList<(int Size, byte[] Png)> frames)
{
    using var ms = new MemoryStream();
    using var bw = new BinaryWriter(ms);

    // ICONDIR header
    bw.Write((short)0);            // reserved
    bw.Write((short)1);            // type: icon
    bw.Write((short)frames.Count);

    // ICONDIRENTRY per image; data follows the directory back-to-back.
    var offset = 6 + frames.Count * 16;
    foreach (var (size, png) in frames)
    {
        bw.Write((byte)(size >= 256 ? 0 : size)); // width  (0 means 256)
        bw.Write((byte)(size >= 256 ? 0 : size)); // height (0 means 256)
        bw.Write((byte)0);    // palette colour count (0 = truecolour)
        bw.Write((byte)0);    // reserved
        bw.Write((short)1);   // colour planes
        bw.Write((short)32);  // bits per pixel
        bw.Write(png.Length);
        bw.Write(offset);
        offset += png.Length;
    }

    foreach (var (_, png) in frames)
        bw.Write(png);

    bw.Flush();
    File.WriteAllBytes(path, ms.ToArray());
}
