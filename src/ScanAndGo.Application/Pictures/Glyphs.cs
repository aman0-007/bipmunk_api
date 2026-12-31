using System.Globalization;

namespace ScanAndGo.Application.Pictures;

/// <summary>
/// The letters of Onest Bold as outlines, a thousand units high, so that words look the same everywhere.
/// Each line of glyphs.txt has the character in hexadecimal, its width and its path.
/// </summary>
internal static class Glyphs
{
    // Where the baseline is in a line as high as the letters.
    private const double Baseline = 970 / 1275.0;

    private static readonly Dictionary<char, (int Width, string Path)> All = Load();

    /// <summary>Writes a word around a point, as large as fits. Letters that are not in the font are left out.</summary>
    public static void Write(SvgCanvas canvas, string word, double x, double y, double width, double size, Rgb colour)
    {
        var letters = word.Where(All.ContainsKey).Select(letter => All[letter]).ToList();
        double length = letters.Sum(letter => letter.Width);
        if (length == 0)
        {
            return;
        }

        var scale = Math.Min(size / 1000, width / length);
        canvas.Push(x - length * scale / 2, y + (Baseline - 0.5) * 1000 * scale, scale: scale);
        var at = 0;
        foreach (var (advance, path) in letters)
        {
            canvas.Letter(at, path, colour);
            at += advance;
        }

        canvas.Pop();
    }

    private static Dictionary<char, (int, string)> Load()
    {
        using var stream = typeof(Glyphs).Assembly.GetManifestResourceStream("glyphs.txt")
            ?? throw new InvalidOperationException("glyphs.txt is missing from the build.");
        using var reader = new StreamReader(stream);
        var glyphs = new Dictionary<char, (int, string)>();
        while (reader.ReadLine() is { Length: > 0 } line)
        {
            var parts = line.Split(' ', 3);
            glyphs[(char)int.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture)] =
                (int.Parse(parts[1], CultureInfo.InvariantCulture), parts[2]);
        }

        return glyphs;
    }
}
