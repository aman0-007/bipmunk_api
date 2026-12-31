using System.Globalization;
using System.Text;

namespace ScanAndGo.Application.Pictures;

/// <summary>A colour without transparency.</summary>
internal readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Hex(uint value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value);

    public Rgb Mix(Rgb other, double amount)
    {
        byte Between(byte from, byte to) => (byte)Math.Round(from + (to - from) * amount);
        return new Rgb(Between(R, other.R), Between(G, other.G), Between(B, other.B));
    }

    /// <summary>How bright it looks, from 0 to 1.</summary>
    public double Luminance
    {
        get
        {
            static double Linear(byte value)
            {
                var part = value / 255.0;
                return part <= 0.03928 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);
        }
    }

    public override string ToString() => $"#{R:x2}{G:x2}{B:x2}";
}

/// <summary>Builds the data of an SVG path.</summary>
internal sealed class SvgPath
{
    private readonly StringBuilder _data = new();

    public bool IsEvenOdd { get; private set; }

    public SvgPath MoveTo(double x, double y) => Add('M', x, y);

    public SvgPath LineTo(double x, double y) => Add('L', x, y);

    public SvgPath QuadraticBezierTo(double x1, double y1, double x, double y) => Add('Q', x1, y1, x, y);

    public SvgPath CubicTo(double x1, double y1, double x2, double y2, double x, double y) =>
        Add('C', x1, y1, x2, y2, x, y);

    /// <summary>A clockwise arc of at most half a circle.</summary>
    public SvgPath ArcTo(double radius, double x, double y) => Add('A', radius, radius, 0, 0, 1, x, y);

    /// <summary>Overlapping parts become holes.</summary>
    public SvgPath EvenOdd()
    {
        IsEvenOdd = true;
        return this;
    }

    public SvgPath Close()
    {
        _data.Append('Z');
        return this;
    }

    public override string ToString() => _data.ToString();

    private SvgPath Add(char command, params ReadOnlySpan<double> numbers)
    {
        _data.Append(command);
        for (var i = 0; i < numbers.Length; i++)
        {
            if (i > 0)
            {
                _data.Append(' ');
            }

            _data.Append(SvgCanvas.Number(numbers[i]));
        }

        return this;
    }
}

/// <summary>Draws shapes into an SVG of 100 by 100. Only numbers and colours end up in it, never text.</summary>
internal sealed class SvgCanvas
{
    private const string Start = """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100" width="100" height="100">""";

    private readonly StringBuilder _svg = new(Start);
    private int _clips;

    public static string Number(double value) =>
        (Math.Round(value, 2) + 0.0).ToString("0.##", CultureInfo.InvariantCulture);

    public void Fill(SvgPath path, Rgb colour) => _svg.Append(
        $"""<path d="{path}" fill="{colour}"{(path.IsEvenOdd ? " fill-rule=\"evenodd\"" : "")}/>""");

    public void Line(SvgPath path, Rgb colour, double width, double opacity = 1) => _svg.Append(
        $"""<path d="{path}" fill="none" stroke="{colour}" stroke-width="{Number(width)}" stroke-linecap="round" stroke-linejoin="round"{(opacity < 1 ? $" stroke-opacity=\"{Number(opacity)}\"" : "")}/>""");

    /// <summary>An oval around a point.</summary>
    public void Oval(double x, double y, double width, double height, Rgb colour) => _svg.Append(
        $"""<ellipse cx="{Number(x)}" cy="{Number(y)}" rx="{Number(width / 2)}" ry="{Number(height / 2)}" fill="{colour}"/>""");

    public void Rect(double x, double y, double width, double height, Rgb colour, double radius = 0)
    {
        var round = Math.Min(radius, Math.Min(width, height) / 2);
        _svg.Append($"""<rect x="{Number(x)}" y="{Number(y)}" width="{Number(width)}" height="{Number(height)}" fill="{colour}"{(round > 0 ? $" rx=\"{Number(round)}\"" : "")}/>""");
    }

    /// <summary>Moves, turns (in radians) and resizes what is drawn until <see cref="Pop"/>.</summary>
    public void Push(double x, double y, double turn = 0, double scale = 1)
    {
        _svg.Append($"""<g transform="translate({Number(x)} {Number(y)})""");
        if (turn != 0)
        {
            _svg.Append($" rotate({Number(turn * 180 / Math.PI)})");
        }

        if (scale != 1)
        {
            _svg.Append(CultureInfo.InvariantCulture, $" scale({scale:0.#####})");
        }

        _svg.Append("\">");
    }

    /// <summary>Cuts off what is outside the path until <see cref="Pop"/>.</summary>
    public void PushClip(SvgPath path)
    {
        var id = $"c{++_clips}";
        _svg.Append($"""<clipPath id="{id}"><path d="{path}"/></clipPath><g clip-path="url(#{id})">""");
    }

    /// <summary>Remembers a shape under a name, so that <see cref="Use"/> can draw it often in few letters.</summary>
    public void Repeat(string name, Action draw)
    {
        _svg.Append($"""<defs><g id="{name}">""");
        draw();
        _svg.Append("</g></defs>");
    }

    public void Use(string name, double x, double y, double turn) => _svg.Append(
        $"""<use href="#{name}" transform="translate({Number(x)} {Number(y)}) rotate({Number(turn * 180 / Math.PI)})"/>""");

    /// <summary>A letter outline from the font, moved to the right.</summary>
    public void Letter(int x, string path, Rgb colour) =>
        _svg.Append($"""<path transform="translate({x})" d="{path}" fill="{colour}"/>""");

    public void Pop() => _svg.Append("</g>");

    public override string ToString() => $"{_svg}</svg>";
}
