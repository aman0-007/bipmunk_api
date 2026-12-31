using System.Text.RegularExpressions;

namespace ScanAndGo.Application.Pictures;

/// <summary>
/// A simple drawing of a product, made from its name and category. Nothing is stored, so new products get one too.
/// </summary>
public sealed class ProductPicture
{
    // The same in light and dark, so that white and black packs both stand out.
    private static readonly Rgb Backdrop = Rgb.Hex(0xE6E2D6);
    private static readonly Rgb White = Rgb.Hex(0xFFFFFF);
    private static readonly Rgb Red = Rgb.Hex(0xD8342B);
    private static readonly Rgb Orange = Rgb.Hex(0xEE8A2C);
    private static readonly Rgb Yellow = Rgb.Hex(0xF6C945);
    private static readonly Rgb Green = Rgb.Hex(0x3F9A4C);
    private static readonly Rgb Leaf = Rgb.Hex(0x6BB04A);
    private static readonly Rgb Teal = Rgb.Hex(0x1F9C94);
    private static readonly Rgb Sky = Rgb.Hex(0x5DB4E5);
    private static readonly Rgb Blue = Rgb.Hex(0x2A5DB0);
    private static readonly Rgb Purple = Rgb.Hex(0x6A3D9A);
    private static readonly Rgb Pink = Rgb.Hex(0xE77AA0);
    private static readonly Rgb Brown = Rgb.Hex(0x7A4A2B);
    private static readonly Rgb Tan = Rgb.Hex(0xD9A566);
    private static readonly Rgb Cream = Rgb.Hex(0xF6E7C1);
    private static readonly Rgb Dark = Rgb.Hex(0x2E2A27);

    /// <summary>The colour of the pack and of its label, by a word in the name. The first match wins.</summary>
    private static readonly (string Word, Rgb Pack, Rgb Label)[] Colours =
    [
        ("ariel", Green, White),
        ("henko", Blue, Orange),
        ("genteel", Pink, White),
        ("ezee", Purple, White),
        ("safewash", Blue, White),
        ("comfort", Sky, Blue),
        ("softouch", Pink, Purple),
        ("vanish", Pink, Yellow),
        ("revive", Sky, Orange),
        ("sunlight", Yellow, Green),
        ("giffy", Leaf, Yellow),
        ("scotch-brite", Green, Yellow),
        ("domex", Blue, Green),
        ("good knight", Red, White),
        ("all out", Orange, Blue),
        ("mortein", Red, Yellow),
        ("hit", Red, Dark),
        ("godrej aer", Purple, Pink),
        ("cycle", Yellow, Red),
        ("hari darshan", Brown, Yellow),
        ("cherry blossom", Red, Dark),
        ("eveready", Red, White),
        ("tissue", White, Sky),
        ("lux", Pink, White),
        ("hamam", Green, White),
        ("cinthol lime", Leaf, Yellow),
        ("cinthol", Red, White),
        ("godrej no.1", Leaf, White),
        ("medimix", Green, Orange),
        ("himalaya baby", White, Pink),
        ("himalaya neem", Leaf, Orange),
        ("himalaya antiseptic", White, Green),
        ("lifebuoy", Red, White),
        ("clinic plus", Blue, White),
        ("sunsilk", Dark, Pink),
        ("head and shoulders", White, Blue),
        ("meera", Leaf, Brown),
        ("closeup", Red, White),
        ("pepsodent", White, Blue),
        ("dabur red", Red, Yellow),
        ("vicco", Yellow, Brown),
        ("listerine", Teal, White),
        ("gillette", Blue, White),
        ("vaseline", Blue, White),
        ("glow and lovely", Pink, White),
        ("navratna", Red, Yellow),
        ("dabur vatika", Green, White),
        ("nihar", Teal, White),
        ("johnson's baby", White, Pink),
        ("godrej nupur", Green, Orange),
        ("savlon", Yellow, Blue),
        ("nua", Pink, Purple),
        ("apsara", Dark, Yellow),
        ("camlin", Orange, White),
        ("jk easy", White, Green),
        ("fevikwik", Red, Yellow),
        ("diet coke", Rgb.Hex(0xC9CDD1), Red),
        ("coca", Red, White),
        ("thums", Blue, Red),
        ("sprite", Green, Yellow),
        ("7up nimbooz", Leaf, Yellow),
        ("7up", Green, Red),
        ("mountain dew", Leaf, Red),
        ("pepsi", Blue, White),
        ("sting", Red, Dark),
        ("red bull", Blue, Rgb.Hex(0xC9CDD1)),
        ("maaza", Orange, Red),
        ("frooti", Yellow, Green),
        ("appy", Dark, Red),
        ("smoodh", Brown, Cream),
        ("pulpy", Orange, Green),
        ("coconut water", Leaf, White),
        ("kinley soda", Dark, Yellow),
        ("soda", Teal, White),
        ("bailley", Purple, White),
        ("water", Sky, White),
        ("parle-g", Yellow, Red),
        ("krackjack", Tan, Red),
        ("monaco", Yellow, Blue),
        ("hide and seek", Purple, Cream),
        ("good day", Sky, Yellow),
        ("bourbon", Brown, Orange),
        ("marie", Yellow, Blue),
        ("50-50", Green, White),
        ("little hearts", Red, Pink),
        ("digestive", Tan, Green),
        ("nutrichoice", Orange, Purple),
        ("krunch", Purple, Orange),
        ("tiger", Red, Yellow),
        ("oreo", Blue, White),
        ("dark fantasy", Dark, Orange),
        ("choco chip", Brown, Tan),
        ("cashew", Orange, Cream),
        ("nariyal", Green, White),
        ("choco pie", Red, Brown),
        ("classic salted", Yellow, Red),
        ("yippee", Orange, Purple),
        ("magic masala", Blue, Orange),
        ("cream and onion", Leaf, White),
        ("west indies", Orange, Red),
        ("puffcorn", Leaf, Yellow),
        ("kurkure", Orange, Green),
        ("uncle", Leaf, Yellow),
        ("lay's", Blue, Yellow),
        ("taka tak", Blue, Red),
        ("bhujia", Red, Yellow),
        ("crunchex", Sky, Orange),
        ("tangy", Red, White),
        ("wafers", White, Yellow),
        ("dairy milk", Purple, White),
        ("5 star", Yellow, Red),
        ("gems", Purple, Pink),
        ("chocobakes", Purple, Tan),
        ("kitkat", Red, White),
        ("dark chocolate", Dark, Orange),
        ("hajmola", Purple, Yellow),
        ("bournvita", Orange, Purple),
        ("boost", Red, Dark),
        ("glucose", Green, Yellow),
        ("red label", Red, Yellow),
        ("taj mahal", Blue, Cream),
        ("taaza tea", Green, Yellow),
        ("super dust", Green, Yellow),
        ("agni", Red, Orange),
        ("elaichi", Leaf, Brown),
        ("nescaf", Brown, Red),
        ("bru", Green, Brown),
        ("chocolate peanut", Brown, Sky),
        ("peanut", Tan, Sky),
        ("mayonnaise", Cream, Red),
        ("schezwan", Red, Dark),
        ("ketchup", Red, Green),
        ("mango", Orange, Green),
        ("jam", Red, Yellow),
        ("honey", Orange, Yellow),
        ("hakka", Dark, Red),
        ("noodles", Yellow, Red),
        ("peppy", Red, Yellow),
        ("veggie", Green, Yellow),
        ("masala oats", Orange, Red),
        ("quaker", Blue, White),
        ("oats", Yellow, Red),
        ("muesli", Orange, Yellow),
        ("buttermilk", White, Green),
        ("butter ", Yellow, Red),
        ("cheese", Blue, Yellow),
        ("paneer 200", White, Green),
        ("milk", White, Sky),
        ("gowardhan", White, Red),
        ("dahi", White, Green),
        ("ghee", Yellow, Red),
        ("sunflower", Yellow, Orange),
        ("rice bran", Tan, Green),
        ("groundnut", Tan, Red),
        ("immunity", Yellow, Green),
        ("almond", Tan, Purple),
        ("parachute", Blue, White),
        ("active oil", Yellow, Red),
        ("oil", Yellow, Green),
        ("tata salt", Orange, White),
        ("salt 1", Sky, Orange),
        ("jeera", Brown, Tan),
        ("amchur", Dark, Leaf),
        ("chilli powder", Red, Dark),
        ("jaljira", Teal, Leaf),
        ("chat masala", Green, Red),
        ("kitchen king", Yellow, Red),
        ("meat", Brown, Yellow),
        ("paneer", Orange, White),
        ("sambar", Red, Green),
        ("sambhar", Tan, Red),
        ("kandi", Yellow, Brown),
        ("maida", Purple, White),
        ("rawa", Green, White),
        ("besan", Yellow, White),
        ("poha", Orange, White),
        ("vermicelli", Red, Cream),
        ("organic", Green, Cream),
        ("atta", Orange, Yellow),
        ("toor", Green, Yellow),
        ("moong", Leaf, Orange),
        ("kala chana", Green, Brown),
        ("soya", Red, Yellow),
        ("dant kanti", White, Green),
        ("colgate", Red, White),
        ("sensodyne", Sky, White),
        ("toothpaste", White, Red),
        ("pears", Orange, Cream),
        ("mysore", Red, Green),
        ("dove", White, Blue),
        ("antiseptic", Brown, Green),
        ("dettol", White, Green),
        ("santoor", Orange, White),
        ("shampoo", Green, Yellow),
        ("talc", Pink, White),
        ("aloe", Leaf, White),
        ("lip balm", White, Red),
        ("turmeric", Orange, Yellow),
        ("eno", Green, Red),
        ("vapo", Blue, Teal),
        ("buds", Sky, White),
        ("surf", Blue, Red),
        ("wheel", Green, Yellow),
        ("rin", Sky, Blue),
        ("vim", Green, Yellow),
        ("bathroom", Red, White),
        ("harpic", Blue, Red),
        ("lizol", Yellow, Blue),
        ("odonil", Teal, Pink),
        ("sabena", Teal, Dark),
        ("fevicol", White, Blue),
        ("classmate", Blue, White),
        ("navneet", Orange, White),
    ];

    /// <summary>For products without a colour of their own. The same name always gets the same one.</summary>
    private static readonly Rgb[] Spare = [Red, Orange, Green, Teal, Blue, Purple, Brown, Leaf];

    /// <summary>
    /// What a word in the name or in a category of one's own says about the kind of product. The first match wins.
    /// </summary>
    private static readonly (string Kind, string Words)[] Kinds =
    [
        ("home care",
            "detergent|dish ?wash|cleaner|phenyl|toilet|mosquito|insect|freshener|agarbatti|incense|dhoop|batter(y|ies)|" +
            "bulb|tissue|fabric|laundry|washing|bleach|scrub|candle|match ?box|home|house|clean"),
        ("personal care",
            "soap|shampoo|conditioner|tooth|mouthwash|(face|hand|body) ?wash|lotion|hair|talc|deo|perfume|razor|shav|" +
            "sanitary|sanitizer|diaper|baby powder|moisturi|face cream|cold cream|henna|mehndi|cosmetic|beauty|bath|" +
            "toiletr|personal|skin|hygiene|" + SoapBrands),
        ("stationery", "stationery|note ?book|book|pens?\\b|pencil|eraser|marker|glue|scale\\b|copier"),
        ("biscuits", "biscuit|cookie|rusk|cracker"),
        ("noodles and breakfast", "noodle|pasta|macaroni|oats|muesli|corn ?flakes|cereal|breakfast"),
        ("chips and namkeen", "chips|namkeen|bhujia|wafer|snack|popcorn|kurkure"),
        ("spreads and sauces", "ketchup|sauce|jam\\b|honey|pickle|chutney|peanut butter|mayonnaise|spread"),
        ("chocolate and sweets", "chocolate|cand(y|ies)|toffee|sweet|gum\\b|mithai"),
        ("health drinks", "bournvita|horlicks|health drink|protein"),
        ("tea and coffee", "tea\\b|chai\\b|coffee"),
        ("cold drinks", "juice|cola\\b|drink|beverage"),
        ("water and soda", "water|soda\\b"),
        ("oil and ghee", "oil\\b|ghee"),
        ("dairy", "dairy|milk|butter|cheese|paneer|curd|dahi|lassi|yogh?urt"),
        ("salt and masala", "salt\\b|masala|spice|turmeric|haldi|chilli powder"),
        ("sugar and jaggery", "sugar|jaggery"),
        ("eggs and bread", "eggs?\\b|bread|pav\\b|bun\\b|bakery"),
        ("atta and flour", "atta\\b|flour|besan|maida|suji|rava|poha"),
        ("dal and pulses", "dals?\\b|pulses|lentil|rajma|chana"),
        ("rice and grains", "rice\\b|grain|millet|wheat"),
        ("fruit and vegetables", "fruit|vegetable"),
    ];

    private const string SoapBrands =
        "lux\\b|lifebuoy|hamam|cinthol|medimix|mysore sandal|margo\\b|liril|rexona|chandrika|pears\\b|santoor|vivel|fiama";

    private readonly SvgCanvas _canvas = new();
    private readonly string _name;
    private readonly string _text;

    /// <summary>One of <see cref="Kinds"/>, whatever the category is called.</summary>
    private readonly string _kind;
    private readonly Rgb _pack;
    private readonly Rgb _label;

    private ProductPicture(string name, string category)
    {
        _name = name.Trim();
        _text = _name.ToLowerInvariant();
        (_pack, _label) = ColoursOf(_text);

        var written = category.Trim().ToLowerInvariant();
        if (Kinds.Any(kind => kind.Kind == written))
        {
            // Nobody eats soap: the name is right when it is with the wrong things.
            _kind = HasWord("soap|shampoo|tooth(paste|brush)|detergent|dish ?wash|(face|hand|body) ?wash")
                && written is not "home care"
                ? "personal care"
                : written;
        }
        else
        {
            _kind = KindOf(written) ?? KindOf(_text) ?? "other";
            // A category such as "Soap" also tells what "Rose 100 g" is.
            _text = $"{_text} {written}";
        }
    }

    private static string? KindOf(string text) =>
        Kinds.FirstOrDefault(kind => Regex.IsMatch(text, $"\\b({kind.Words})", RegexOptions.CultureInvariant)).Kind;

    private Rgb Shade => Mix(_pack, Dark, 0.18);

    /// <summary>The drawing as an SVG that fills a square.</summary>
    public static string Draw(string name, string category)
    {
        var picture = new ProductPicture(name, category);
        picture._canvas.Rect(0, 0, 100, 100, Backdrop);
        picture.PackOf()();
        return picture._canvas.ToString();
    }

    private static Rgb Mix(Rgb colour, Rgb other, double amount) => colour.Mix(other, amount);

    private static (Rgb Pack, Rgb Label) ColoursOf(string text)
    {
        // Only from the start of a word: "oil" is not in "toilet".
        var padded = $" {text} ";
        foreach (var (word, pack, label) in Colours)
        {
            if (padded.Contains($" {word}", StringComparison.Ordinal))
            {
                return (pack, label);
            }
        }

        return (Spare[padded.Sum(letter => letter) % Spare.Length], White);
    }

    /// <summary>Whether one of the words, separated by |, is anywhere in the name.</summary>
    private bool Has(string words) => Regex.IsMatch($"{_text} ", words, RegexOptions.CultureInvariant);

    /// <summary>Whether a word in the name starts with one of the words.</summary>
    private bool HasWord(string words) => Has($"\\b({words})");

    /// <summary>What the product comes in.</summary>
    private Action PackOf() => _kind switch
    {
        "fruit and vegetables" or "eggs and bread" or "sugar and jaggery" => Loose,
        "rice and grains" => Bowl,
        "dal and pulses" => HasWord("chana dal|urad|masoor|rajma|kabuli") ? Bowl : HasWord("soya") ? Box : Pouch,
        "oil and ghee" => HasWord("ghee") ? Jar : HasWord("[3-9] l|1[0-9] l") ? Jug : Bottle,
        "salt and masala" => HasWord("salt|podi") ? Pouch : Box,
        "tea and coffee" or "health drinks" =>
            (HasWord("classic|elaichi|[2-9]00 g") && !HasWord("taj|super|red")) || HasWord("boost 500") ? Jar
            : HasWord("bru|agni|[0-9.]+ g") && !HasWord("[0-9]{3} g|1 kg") ? Pouch
            : Box,
        "dairy" => HasWord("dahi|curd") ? Cup
            : HasWord("butter |cheese") ? Box
            : HasWord("buttermilk|milk 200") ? Carton
            : Pouch,
        "chips and namkeen" or "noodles and breakfast" or "atta and flour" => Pouch,
        "biscuits" => HasWord("choco pie|cookies 450|dark fantasy choco") ? Box : Roll,
        "spreads and sauces" => HasWord("ketchup") ? Bottle : Jar,
        "chocolate and sweets" => HasWord("hajmola") ? Jar : HasWord("gems") ? Pouch : Roll,
        "cold drinks" => HasWord("red bull|diet coke|330") ? Can
            : HasWord("frooti|appy|smoodh|coconut") ? Carton
            : Drink,
        "water and soda" => Drink,
        "stationery" => HasWord("book") ? Book : HasWord("pen|scale|paper") ? Box : Bottle,
        _ => HasWord("batter") ? Battery
            : HasWord("hand ?wash") ? Pump
            : HasWord("dishwash gel|body lotion|body wash|shower|liquid soap|mouthwash|conditioner|remover|spray|foam|baby powder") ? Bottle
            : HasWord("toothpaste|gel|lip balm|face wash|repair") ? Tube
            : HasWord("vaporub|buds|cream|jelly|polish") ? Jar
            : HasWord("soap|beauty bar|freshener|eno|refill|card|agarbatti|dhoop|razor|henna|tissue|toothbrush|bulb") ? Box
            : HasWord("vim bar|bar |dishwash bar") ? Roll
            : HasWord("oil|shampoo|liquid|talc|cleaner|harpic|lizol") ? Bottle
            : HasWord("juice|water|soda|drink") ? Drink
            : HasWord("jam|honey|pickle|chutney") ? Jar
            : _kind == "personal care" && HasWord(SoapBrands) ? Box
            : Pouch
    };

    /// <summary>The first word of the name, as large as fits.</summary>
    private void Word(double x, double y, double width, Rgb background, double max = 11) =>
        Glyphs.Write(_canvas, _name.Split(' ')[0], x, y, width, max, background.Luminance > 0.4 ? Dark : White);

    /// <summary>A label in the second colour, with the word on it.</summary>
    private void Band(double x, double y, double width, double height, double radius = 0)
    {
        _canvas.Rect(x, y, width, height, _label, radius);
        Word(x + width / 2, y + height / 2, width - 5, _label);
    }

    /// <summary>What is inside, drawn small.</summary>
    private void Inside(double x, double y)
    {
        _canvas.Push(x, y);
        switch (_kind)
        {
            case "biscuits":
                Biscuit(Has("bourbon|choco|dark|oreo|hide") ? Mix(Brown, Dark, 0.2) : Tan);
                break;
            case "chips and namkeen" when Has("bhujia|taka|kurkure|mix|phulhari|pataka"):
                foreach (var (dx, dy, turn) in new[] { (-6.0, 2.0, -0.6), (1.0, -3.0, 0.4), (6.0, 3.0, -0.2) })
                {
                    _canvas.Push(dx, dy, turn);
                    _canvas.Rect(-7, -2, 14, 4, Mix(Yellow, Orange, 0.35), 2);
                    _canvas.Pop();
                }

                break;
            case "chips and namkeen":
                _canvas.Oval(-5, 1, 17, 12, Mix(Yellow, Orange, 0.3));
                _canvas.Oval(5, -1, 17, 12, Yellow);
                _canvas.Line(new SvgPath().MoveTo(0, 0).QuadraticBezierTo(5, -4, 10, 0), Mix(Yellow, Orange, 0.5), 1.2);
                break;
            case "noodles and breakfast" when Has("noodle|yippee"):
                _canvas.Oval(0, 2, 24, 14, White);
                for (var i = -2; i <= 2; i++)
                {
                    _canvas.Line(
                        new SvgPath()
                            .MoveTo(-8, i * 2 + 2)
                            .CubicTo(-3, i * 2 - 2, 3, i * 2 + 6, 8, i * 2 + 2),
                        Mix(Yellow, Orange, 0.3),
                        1.4);
                }

                break;
            case "noodles and breakfast" or "atta and flour" or "dal and pulses" or "health drinks":
                Wheat(0, 0);
                break;
            case "tea and coffee":
                _canvas.Fill(
                    new SvgPath()
                        .MoveTo(-8, -4)
                        .LineTo(8, -4)
                        .QuadraticBezierTo(8, 7, 0, 7)
                        .QuadraticBezierTo(-8, 7, -8, -4),
                    White);
                _canvas.Line(new SvgPath().MoveTo(9.1, -2.95).ArcTo(3.5, 9.1, 3.95), White, 1.6);
                _canvas.Oval(0, -4, 16, 4, Brown);
                break;
            case "salt and masala" when Has("salt"):
                foreach (var (dx, dy) in new[] { (-6, 3), (0, 3), (6, 3), (-3, -2), (3, -2), (0, -7) })
                {
                    _canvas.Rect(dx - 2, dy - 2, 4, 4, White, 0.8);
                }

                break;
            case "salt and masala":
                var spice = Has("chilli") ? Red : Mix(Orange, Brown, 0.35);
                _canvas.Fill(new SvgPath().MoveTo(-12, 7).QuadraticBezierTo(0, -16, 12, 7).Close(), spice);
                _canvas.Oval(0, 7, 24, 5, spice);
                break;
            case "personal care" or "home care":
                _canvas.Oval(-5, 2, 9, 9, Mix(White, Sky, 0.3));
                _canvas.Oval(4, -2, 12, 12, Mix(White, Sky, 0.15));
                _canvas.Oval(6, 6, 5, 5, Mix(White, Sky, 0.3));
                break;
            case "dairy":
                Drop(0, 0, _pack == White ? Sky : White);
                break;
            case "oil and ghee":
                Drop(0, 0, Orange);
                break;
            case "chocolate and sweets":
                _canvas.Oval(-8, -1, 7, 7, Red);
                _canvas.Oval(0, 3, 7, 7, Yellow);
                _canvas.Oval(8, -1, 7, 7, Leaf);
                break;
            default:
                _canvas.Oval(0, 0, 14, 14, _label);
                break;
        }

        _canvas.Pop();
    }

    private void Biscuit(Rgb colour)
    {
        _canvas.Oval(0, 0, 19, 19, Mix(colour, White, 0.35));
        _canvas.Oval(0, 0, 16, 16, colour);
        foreach (var (dx, dy) in new[] { (-3.5, -3.0), (3.5, -3.0), (0.0, 0.5), (-3.5, 4.0), (3.5, 4.0) })
        {
            _canvas.Oval(dx, dy, 2, 2, Mix(colour, Dark, 0.35));
        }
    }

    private void Wheat(double x, double y)
    {
        var colour = _pack.Luminance > 0.35 ? Brown : Rgb.Hex(0xF1D37A);
        _canvas.Line(
            new SvgPath()
                .MoveTo(x, y + 9)
                .LineTo(x, y - 7),
            colour,
            1.4);
        for (var i = 0; i < 3; i++)
        {
            foreach (var side in new[] { -1, 1 })
            {
                _canvas.Push(x + side * 3.4, y - 5 + i * 5, side * 0.6);
                _canvas.Oval(0, 0, 3.8, 7, colour);
                _canvas.Pop();
            }
        }
        _canvas.Oval(x, y - 9, 3.6, 6, colour);
    }

    private void Drop(double x, double y, Rgb colour) => _canvas.Fill(
        new SvgPath()
            .MoveTo(x, y - 9)
            .CubicTo(x + 3, y - 4, x + 7, y - 1, x + 7, y + 3)
            .ArcTo(7, x - 7, y + 3)
            .CubicTo(x - 7, y - 1, x - 3, y - 4, x, y - 9),
        colour);

    // Packs

    private void Pouch()
    {
        _canvas.Fill(
            new SvgPath()
                .MoveTo(24, 16)
                .LineTo(76, 16)
                .QuadraticBezierTo(80, 50, 77, 88)
                .LineTo(23, 88)
                .QuadraticBezierTo(20, 50, 24, 16),
            _pack);
        _canvas.Rect(24, 12, 52, 7, Shade, 1.5);
        _canvas.Rect(23, 84, 54, 6, Shade, 1.5);
        Band(22.5, 28, 55, 18);
        Inside(50, 65);
    }

    private void Roll()
    {
        _canvas.Fill(
            new SvgPath()
                .MoveTo(6, 32)
                .LineTo(14, 35)
                .LineTo(14, 67)
                .LineTo(6, 70)
                .Close()
                .MoveTo(94, 32)
                .LineTo(86, 35)
                .LineTo(86, 67)
                .LineTo(94, 70)
                .Close(),
            Shade);
        _canvas.Rect(12, 30, 76, 42, _pack, 5);
        _canvas.Rect(12, 64, 76, 8, Shade, 4);
        Band(18, 39, 40, 18, 4);
        Inside(73, 48);
    }

    private void Box()
    {
        _canvas.Fill(
            new SvgPath()
                .MoveTo(72, 18)
                .LineTo(82, 12)
                .LineTo(82, 80)
                .LineTo(72, 88)
                .Close(),
            Shade);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(22, 18)
                .LineTo(32, 12)
                .LineTo(82, 12)
                .LineTo(72, 18)
                .Close(),
            Mix(_pack, White, 0.3));
        _canvas.Rect(22, 18, 50, 70, _pack);
        Band(22, 28, 50, 18);
        Inside(47, 66);
    }

    private void Carton()
    {
        _canvas.Line(
            new SvgPath()
                .MoveTo(58, 20)
                .LineTo(62, 5)
                .LineTo(70, 4),
            White,
            2.6);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(66, 22)
                .LineTo(75, 17)
                .LineTo(75, 86)
                .LineTo(66, 92)
                .Close(),
            Shade);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(28, 22)
                .LineTo(37, 17)
                .LineTo(75, 17)
                .LineTo(66, 22)
                .Close(),
            Mix(_pack, White, 0.3));
        _canvas.Rect(28, 22, 38, 70, _pack);
        Band(28, 36, 38, 17);
        Drop(47, 72, _label);
    }

    private void Bottle()
    {
        _canvas.Rect(41, 8, 18, 12, _label == White ? Shade : _label, 2);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(42, 20)
                .LineTo(58, 20)
                .CubicTo(58, 30, 72, 30, 72, 42)
                .LineTo(72, 86)
                .QuadraticBezierTo(72, 92, 66, 92)
                .LineTo(34, 92)
                .QuadraticBezierTo(28, 92, 28, 86)
                .LineTo(28, 42)
                .CubicTo(28, 30, 42, 30, 42, 20),
            _pack);
        Band(28, 48, 44, 26);
    }

    private void Drink()
    {
        var isClear = _kind == "water and soda" && _pack == Sky;
        var drink = Has("coca|thums|pepsi") ? Rgb.Hex(0x3A211A)
            : isClear ? Mix(Sky, White, 0.55)
            : Mix(_pack, White, 0.25);
        _canvas.Rect(43, 5, 14, 8, _pack, 2);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(44, 13)
                .LineTo(56, 13)
                .CubicTo(56, 26, 68, 26, 68, 40)
                .QuadraticBezierTo(64, 62, 68, 72)
                .LineTo(67, 90)
                .QuadraticBezierTo(66, 94, 62, 94)
                .LineTo(38, 94)
                .QuadraticBezierTo(34, 94, 33, 90)
                .LineTo(32, 72)
                .QuadraticBezierTo(36, 62, 32, 40)
                .CubicTo(32, 26, 44, 26, 44, 13),
            drink);
        _canvas.Rect(32, 40, 36, 24, _pack);
        _canvas.Rect(32, 61, 36, 3, _label);
        Word(50, 50.5, 32, _pack);
        _canvas.Line(
            new SvgPath()
                .MoveTo(39, 70)
                .LineTo(39, 85),
            White,
            2.4,
            0.4);
    }

    private void Pump()
    {
        _canvas.Line(
            new SvgPath()
                .MoveTo(50, 26)
                .LineTo(50, 12)
                .LineTo(32, 12)
                .LineTo(31, 16),
            _label,
            5);
        _canvas.Rect(41, 23, 18, 9, _label, 2);
        _canvas.Rect(27, 32, 46, 60, _pack, 12);
        Band(27, 48, 46, 22);
    }

    private void Jug()
    {
        _canvas.Rect(30, 8, 17, 9, _label, 2);
        _canvas.Fill(
            new SvgPath()
                .EvenOdd()
                .MoveTo(31, 17)
                .LineTo(46, 17)
                .LineTo(48, 22)
                .LineTo(70, 22)
                .QuadraticBezierTo(80, 22, 80, 34)
                .LineTo(80, 86)
                .QuadraticBezierTo(80, 92, 74, 92)
                .LineTo(26, 92)
                .QuadraticBezierTo(20, 92, 20, 86)
                .LineTo(20, 40)
                .QuadraticBezierTo(20, 28, 31, 17)
                .MoveTo(58, 30)
                .LineTo(66, 30)
                .ArcTo(6, 72, 36)
                .LineTo(72, 37)
                .ArcTo(6, 66, 43)
                .LineTo(58, 43)
                .ArcTo(6, 52, 37)
                .LineTo(52, 36)
                .ArcTo(6, 58, 30),
            _pack);
        Band(20, 54, 60, 24);
    }

    private void Jar()
    {
        _canvas.Rect(28, 12, 44, 14, _label == White ? Shade : _label, 4);
        _canvas.Rect(33, 24, 34, 8, Shade);
        _canvas.Rect(22, 29, 56, 63, _pack, 11);
        _canvas.Rect(22, 44, 56, 28, Cream);
        Word(50, 58, 50, Cream, max: 12);
    }

    private void Can()
    {
        var metal = Rgb.Hex(0xD5D9DC);
        _canvas.Rect(33, 8, 34, 84, metal, 6);
        _canvas.Rect(29, 15, 42, 70, _pack, 4);
        _canvas.Rect(29, 15, 8, 70, Mix(_pack, White, 0.25), 4);
        Band(29, 38, 42, 22);
    }

    private void Cup()
    {
        _canvas.Fill(
            new SvgPath()
                .MoveTo(22, 26)
                .LineTo(78, 26)
                .LineTo(70, 86)
                .QuadraticBezierTo(69, 90, 65, 90)
                .LineTo(35, 90)
                .QuadraticBezierTo(31, 90, 30, 86)
                .Close(),
            _pack);
        _canvas.Rect(18, 18, 64, 10, _label, 4);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(25, 42)
                .LineTo(75, 42)
                .LineTo(72, 66)
                .LineTo(28, 66)
                .Close(),
            _label);
        Word(50, 54, 40, _label);
    }

    private void Tube()
    {
        _canvas.Rect(38, 80, 24, 13, _label == White ? Shade : _label, 3);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(24, 10)
                .LineTo(76, 10)
                .CubicTo(76, 45, 66, 60, 64, 80)
                .LineTo(36, 80)
                .CubicTo(34, 60, 24, 45, 24, 10),
            _pack);
        _canvas.Rect(23, 7, 54, 7, Mix(_pack, Dark, 0.12), 1.5);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(25, 26)
                .LineTo(75, 26)
                .CubicTo(74, 36, 71, 44, 70, 48)
                .LineTo(30, 48)
                .CubicTo(29, 44, 26, 36, 25, 26),
            _label);
        Word(50, 37, 40, _label);
    }

    private void Book()
    {
        _canvas.Rect(25, 13, 54, 76, Mix(White, Dark, 0.12), 3);
        _canvas.Rect(22, 10, 54, 76, _pack, 3);
        _canvas.Rect(22, 10, 9, 76, Shade, 3);
        _canvas.Rect(37, 24, 33, 24, White, 2);
        Word(53.5, 32, 29, White, max: 8);
        foreach (var y in new[] { 39.0, 43.5 })
        {
            _canvas.Rect(41, y, 25, 1.2, Mix(White, Dark, 0.3));
        }
    }

    private void Battery()
    {
        foreach (var x in new[] { 24.0, 54.0 })
        {
            _canvas.Rect(x + 7, 10, 8, 8, Rgb.Hex(0xC9CDD1), 1.5);
            _canvas.Rect(x, 16, 22, 74, Red, 3);
            _canvas.Rect(x, 16, 22, 18, Dark, 3);
            _canvas.Rect(x + 9.5, 21, 3, 9, White);
            _canvas.Rect(x + 6.5, 24, 9, 3, White);
        }
        _canvas.Push(35, 62, -Math.PI / 2);
        Word(0, 0, 44, Red);
        _canvas.Pop();
    }

    // Loose food

    private void Bowl()
    {
        var grain = _text switch
        {
            _ when _text.Contains("rice") => Rgb.Hex(0xF7F2E4),
            _ when _text.Contains("jowar") => Cream,
            _ when _text.Contains("bajra") => Rgb.Hex(0xA9A588),
            _ when _text.Contains("ragi") => Rgb.Hex(0x8E3F2E),
            _ when _text.Contains("masoor") => Rgb.Hex(0xF0824F),
            _ when _text.Contains("rajma") => Rgb.Hex(0x8C2F2A),
            _ when _text.Contains("urad") => Rgb.Hex(0xF3EAD0),
            _ when _text.Contains("kabuli") => Rgb.Hex(0xE6C48F),
            _ => Rgb.Hex(0xF0BE3C)
        };
        var isLarge = Has("rajma|kabuli");
        var isLong = _text.Contains("rice");
        var edge = grain.Luminance < 0.15
                ? Mix(grain, Dark, 0.5)
                : Mix(grain, Brown, 0.28);
        var heap = new SvgPath()
            .MoveTo(17, 54)
            .CubicTo(30, 20, 70, 20, 83, 54)
            .Close();
        _canvas.Fill(heap, Mix(grain, Brown, 0.12));
        _canvas.PushClip(heap);
        var (w, h) = isLarge ? (9.0, 6.8)
            : isLong ? (_text.Contains("basmati") ? 8.5 : 6.5, 2.4)
            : (4.8, 4.4);
        _canvas.Repeat("g", () =>
        {
            _canvas.Oval(0.4, 0.6, w, h, edge);
            _canvas.Oval(0, 0, w * 0.92, h * 0.88, grain);
        });
        // The same name always gets the same pile.
        var random = new Random(_text.Sum(letter => letter));
        var step = isLarge ? 8.5 : 6.0;
        for (var y = 26.0; y < 58; y += step * 0.75)
        {
            for (var x = 16.0; x < 86; x += step)
            {
                _canvas.Use("g", x + random.NextDouble() * 3, y + random.NextDouble() * 2, random.NextDouble() * Math.PI);
            }
        }

        _canvas.Pop();
        var bowl = Teal;
        _canvas.Fill(
            new SvgPath()
                .MoveTo(12, 54)
                .LineTo(88, 54)
                .CubicTo(86, 78, 70, 88, 50, 88)
                .CubicTo(30, 88, 14, 78, 12, 54),
            bowl);
        _canvas.Rect(10, 51, 80, 7, Mix(bowl, White, 0.25), 3.5);
        _canvas.Rect(38, 86, 24, 5, Mix(bowl, Dark, 0.2), 2);
    }

    private void Loose()
    {
        if (_text.Contains("onion"))
        {
            Onion();
        }
        else if (_text.Contains("potato"))
        {
            Potato();
        }
        else if (_text.Contains("tomato"))
        {
            Tomato();
        }
        else if (_text.Contains("ginger"))
        {
            Ginger();
        }
        else if (_text.Contains("garlic"))
        {
            Garlic();
        }
        else if (_text.Contains("chilli"))
        {
            Chilli();
        }
        else if (_text.Contains("coriander"))
        {
            Bunch(Green, isWide: false);
        }
        else if (_text.Contains("spinach"))
        {
            Bunch(Mix(Green, Dark, 0.12), isWide: true);
        }
        else if (_text.Contains("carrot"))
        {
            Carrot();
        }
        else if (_text.Contains("cauliflower"))
        {
            Cauliflower();
        }
        else if (_text.Contains("finger"))
        {
            Okra();
        }
        else if (_text.Contains("lemon"))
        {
            Lemon();
        }
        else if (_text.Contains("banana"))
        {
            Banana();
        }
        else if (_text.Contains("apple"))
        {
            Apple();
        }
        else if (_text.Contains("pomegranate"))
        {
            Pomegranate();
        }
        else if (_text.Contains("papaya"))
        {
            Papaya();
        }
        else if (_text.Contains("coconut"))
        {
            Coconut();
        }
        else if (_text.Contains("egg"))
        {
            Eggs();
        }
        else if (_text.Contains("pav"))
        {
            Pav();
        }
        else if (_text.Contains("bread"))
        {
            Bread();
        }
        else if (_text.Contains("jaggery"))
        {
            Jaggery();
        }
        else if (_text.Contains("sugar"))
        {
            Sugar();
        }
        else
        {
            Basket();
        }
    }

    // A leaf that points up from where it grows.
    private void LeafAt(double x, double y, double turn, double length, double width, Rgb colour)
    {
        _canvas.Push(x, y, turn);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(0, 0)
                .QuadraticBezierTo(width, -length * 0.5, 0, -length)
                .QuadraticBezierTo(-width, -length * 0.5, 0, 0),
            colour);
        _canvas.Line(
            new SvgPath()
                .MoveTo(0, 0)
                .LineTo(0, -length * 0.75),
            Mix(colour, White, 0.25),
            1);
        _canvas.Pop();
    }

    private void Onion()
    {
        var skin = Rgb.Hex(0xB5446E);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(50, 10)
                .CubicTo(50, 30, 88, 32, 88, 60)
                .CubicTo(88, 80, 68, 88, 50, 88)
                .CubicTo(32, 88, 12, 80, 12, 60)
                .CubicTo(12, 32, 50, 30, 50, 10),
            skin);
        foreach (var dx in new[] { -26.0, -9.0, 9.0, 26.0 })
        {
            _canvas.Line(
                new SvgPath()
                    .MoveTo(50, 26)
                    .QuadraticBezierTo(50 + dx * 1.6, 58, 50 + dx * 0.35, 86),
                Mix(skin, White, 0.3),
                1.8);
        }
        _canvas.Line(
            new SvgPath()
                .MoveTo(44, 88)
                .LineTo(41, 93)
                .MoveTo(50, 88)
                .LineTo(50, 94)
                .MoveTo(56, 88)
                .LineTo(59, 93),
            Tan,
            1.8);
    }

    private void Potato()
    {
        var skin = Rgb.Hex(0xC99A5B);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(18, 54)
                .CubicTo(16, 28, 44, 18, 62, 26)
                .CubicTo(84, 32, 92, 56, 78, 72)
                .CubicTo(64, 86, 20, 86, 18, 54),
            skin);
        foreach (var (x, y) in new[]
        {
            (36.0, 44.0),
            (58.0, 38.0),
            (48.0, 62.0),
            (70.0, 56.0),
            (32.0, 62.0)
        })
        {
            _canvas.Oval(x, y, 5, 3, Mix(skin, Brown, 0.5));
        }
    }

    private void Tomato()
    {
        _canvas.Oval(50, 56, 74, 64, Red);
        _canvas.Oval(34, 44, 12, 8, Mix(Red, White, 0.4));
        for (var i = 0; i < 5; i++)
        {
            LeafAt(50, 28, -Math.PI / 2 - 0.35 + i * (Math.PI + 0.7) / 4, 20, 7, Green);
        }
        _canvas.Line(
            new SvgPath()
                .MoveTo(50, 28)
                .LineTo(52, 15),
            Green,
            4);
    }

    private void Ginger()
    {
        var skin = Rgb.Hex(0xD9B27C);
        foreach (var (x, y, w, h, turn) in new[]
        {
            (48.0, 58.0, 68.0, 27.0, -0.2),
            (31.0, 40.0, 22.0, 36.0, -0.3),
            (62.0, 36.0, 21.0, 36.0, 0.35),
            (73.0, 65.0, 22.0, 32.0, -0.6)
        })
        {
            _canvas.Push(x, y, turn);
            _canvas.Oval(0, 0, w, h, skin);
            _canvas.Pop();
        }
        var lines = new SvgPath();
        foreach (var (x, y) in new[]
        {
            (34.0, 58.0),
            (46.0, 55.0),
            (58.0, 52.0),
            (27.0, 36.0),
            (61.0, 32.0)
        })
        {
            lines
                .MoveTo(x - 4, y - 4)
                .QuadraticBezierTo(x + 2, y, x, y + 7);
        }
        _canvas.Line(lines, Mix(skin, Brown, 0.4), 1.6);
    }

    private void Garlic()
    {
        var skin = Rgb.Hex(0xF3EADF);
        var edge = Mix(skin, Purple, 0.28);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(45, 10)
                .LineTo(55, 10)
                .CubicTo(54, 34, 86, 38, 84, 64)
                .CubicTo(82, 84, 64, 88, 50, 88)
                .CubicTo(36, 88, 18, 84, 16, 64)
                .CubicTo(14, 38, 46, 34, 45, 10),
            skin);
        _canvas.Line(
            new SvgPath()
                .MoveTo(49, 30)
                .CubicTo(26, 46, 28, 74, 44, 87)
                .MoveTo(51, 30)
                .CubicTo(74, 46, 72, 74, 56, 87),
            edge,
            2);
        _canvas.Line(
            new SvgPath()
                .MoveTo(42, 89)
                .LineTo(58, 89),
            Tan,
            3.5);
    }

    private void Chilli()
    {
        foreach (var (dx, dy, colour) in new[] { (8.0, -8.0, Mix(Green, Dark, 0.15)), (-6.0, 6.0, Leaf) })
        {
            _canvas.Fill(
                new SvgPath()
                    .MoveTo(68 + dx, 26 + dy)
                    .CubicTo(74 + dx, 50 + dy, 52 + dx, 76 + dy, 18 + dx, 80 + dy)
                    .CubicTo(40 + dx, 66 + dy, 48 + dx, 46 + dy, 54 + dx, 28 + dy)
                    .Close(),
                colour);
            _canvas.Oval(61 + dx, 27 + dy, 17, 8, Mix(Green, Dark, 0.35));
            _canvas.Line(
                new SvgPath()
                    .MoveTo(61 + dx, 25 + dy)
                    .QuadraticBezierTo(62 + dx, 17 + dy, 69 + dx, 15 + dy),
                Mix(Green, Dark, 0.35),
                3);
        }
    }

    private void Bunch(Rgb colour, bool isWide)
    {
        var stem = Mix(colour, White, 0.35);
        for (var i = -3; i <= 3; i++)
        {
            var x = 50 + i * 11.0;
            var y = 36.0 + Math.Abs(i) * 4;
            _canvas.Line(
                new SvgPath()
                    .MoveTo(50 + i * 2.5, 92)
                    .QuadraticBezierTo(50 + i * 3.0, 64, x, y),
                stem,
                2.6);
        }
        for (var i = -3; i <= 3; i++)
        {
            var x = 50 + i * 11.0;
            var y = 40.0 + Math.Abs(i) * 4;
            var shade = i % 2 == 0 ? colour : Mix(colour, Leaf, 0.55);
            if (isWide)
            {
                LeafAt(x, y + 14, i * 0.2, 42, 17, shade);
            }
            else
            {
                foreach (var turn in new[] { -1.1, 0.0, 1.1 })
                {
                    LeafAt(x, y, i * 0.15 + turn, 19, 10, shade);
                }
            }
        }
        _canvas.Rect(39, 70, 22, 6, Red, 3);
    }

    private void Carrot()
    {
        foreach (var turn in new[] { -0.5, 0.0, 0.5 })
        {
            LeafAt(64, 34, 0.75 + turn, 30, 9, turn == 0 ? Leaf : Green);
        }
        _canvas.Fill(
            new SvgPath()
                .MoveTo(52, 28)
                .CubicTo(64, 24, 76, 36, 71, 48)
                .QuadraticBezierTo(50, 78, 14, 88)
                .QuadraticBezierTo(24, 52, 52, 28),
            Orange);
        _canvas.Line(
            new SvgPath()
                .MoveTo(48, 38)
                .LineTo(56, 45)
                .MoveTo(60, 56)
                .LineTo(53, 51)
                .MoveTo(36, 54)
                .LineTo(43, 60)
                .MoveTo(30, 70)
                .LineTo(35, 74),
            Mix(Orange, Brown, 0.4),
            2);
    }

    private void Cauliflower()
    {
        foreach (var turn in new[] { -1.1, -0.6, 0.6, 1.1 })
        {
            LeafAt(50, 88, turn, 58, 22, Math.Abs(turn) > 1 ? Green : Leaf);
        }
        var head = Rgb.Hex(0xF5EED9);
        foreach (var (x, y, r) in new[]
        {
            (30.0, 48.0, 25.0),
            (70.0, 48.0, 25.0),
            (40.0, 34.0, 25.0),
            (60.0, 34.0, 25.0),
            (50.0, 48.0, 30.0),
            (38.0, 62.0, 25.0),
            (62.0, 62.0, 25.0)
        })
        {
            _canvas.Oval(x, y + 1.5, r, r, Mix(head, Tan, 0.35));
            _canvas.Oval(x, y, r - 1.5, r - 2, head);
        }
        LeafAt(40, 92, -0.35, 34, 18, Green);
        LeafAt(60, 92, 0.35, 34, 18, Green);
    }

    private void Okra()
    {
        foreach (var (x, turn, colour) in new[]
        {
            (34.0, -0.25, Green),
            (52.0, 0.05, Leaf),
            (70.0, 0.3, Green)
        })
        {
            _canvas.Push(x, 50, turn);
            _canvas.Fill(
                new SvgPath()
                    .MoveTo(-8, -24)
                    .LineTo(8, -24)
                    .QuadraticBezierTo(9, 12, 0, 38)
                    .QuadraticBezierTo(-9, 12, -8, -24),
                colour);
            _canvas.Line(
                new SvgPath()
                    .MoveTo(-2.5, -20)
                    .LineTo(-1, 24)
                    .MoveTo(3, -20)
                    .LineTo(1, 24),
                Mix(colour, White, 0.3),
                1.2);
            _canvas.Rect(-9, -29, 18, 7, Mix(Green, Dark, 0.3), 3);
            _canvas.Line(
                new SvgPath()
                    .MoveTo(0, -29)
                    .LineTo(0, -37),
                Mix(Green, Dark, 0.3),
                3.5);
            _canvas.Pop();
        }
    }

    private void Lemon()
    {
        var peel = Rgb.Hex(0xF7D83B);
        _canvas.Push(42, 44, -0.4);
        _canvas.Oval(0, 0, 62, 46, peel);
        _canvas.Oval(-31, 0, 12, 12, peel);
        _canvas.Oval(31, 0, 12, 12, peel);
        _canvas.Oval(-12, -11, 14, 6, Mix(peel, White, 0.5));
        _canvas.Pop();
        _canvas.Oval(66, 66, 42, 42, peel);
        _canvas.Oval(66, 66, 36, 36, White);
        for (var i = 0; i < 8; i++)
        {
            var from = i * Math.PI / 4 + 0.08;
            var to = from + Math.PI / 4 - 0.16;
            _canvas.Fill(
                new SvgPath()
                    .MoveTo(66, 66)
                    .LineTo(66 + 16 * Math.Cos(from), 66 + 16 * Math.Sin(from))
                    .ArcTo(16, 66 + 16 * Math.Cos(to), 66 + 16 * Math.Sin(to))
                    .Close(),
                Mix(peel, White, 0.25));
        }
    }

    private void Banana()
    {
        foreach (var (turn, colour) in new[]
        {
            (0.32, Mix(Yellow, Orange, 0.3)),
            (0.0, Yellow),
            (-0.32, Mix(Yellow, White, 0.2))
        })
        {
            _canvas.Push(72, 18, turn);
            _canvas.Fill(
                new SvgPath()
                    .MoveTo(-4, 0)
                    .CubicTo(-2, 36, -24, 56, -56, 56)
                    .CubicTo(-52, 68, -20, 72, 0, 54)
                    .CubicTo(14, 40, 10, 14, 4, 0)
                    .Close(),
                colour);
            _canvas.Oval(-55, 60, 5, 8, Brown);
            _canvas.Pop();
        }
        _canvas.Rect(66, 9, 12, 14, Brown, 3);
    }

    private void Apple()
    {
        _canvas.Fill(
            new SvgPath()
                .MoveTo(50, 32)
                .CubicTo(66, 20, 88, 28, 86, 54)
                .CubicTo(84, 76, 68, 92, 56, 89)
                .QuadraticBezierTo(50, 86, 44, 89)
                .CubicTo(32, 92, 16, 76, 14, 54)
                .CubicTo(12, 28, 34, 20, 50, 32),
            Red);
        _canvas.Oval(29, 46, 9, 16, Mix(Red, White, 0.4));
        _canvas.Line(
            new SvgPath()
                .MoveTo(50, 34)
                .QuadraticBezierTo(49, 20, 55, 11),
            Brown,
            4);
        LeafAt(53, 24, 1.1, 24, 9, Leaf);
    }

    private void Pomegranate()
    {
        var skin = Rgb.Hex(0xC4344A);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(40, 28)
                .LineTo(36, 10)
                .LineTo(45, 17)
                .LineTo(50, 8)
                .LineTo(55, 17)
                .LineTo(64, 10)
                .LineTo(60, 28)
                .Close(),
            skin);
        _canvas.Oval(50, 57, 70, 66, skin);
        _canvas.Oval(55, 60, 44, 42, Cream);
        foreach (var (x, y) in new[]
        {
            (45.0, 50.0),
            (55.0, 47.0),
            (65.0, 51.0),
            (41.0, 60.0),
            (51.0, 58.0),
            (61.0, 60.0),
            (69.0, 61.0),
            (46.0, 70.0),
            (56.0, 69.0),
            (65.0, 70.0)
        })
        {
            _canvas.Oval(x, y, 8, 9, Rgb.Hex(0xA81836));
            _canvas.Oval(x - 1.4, y - 2, 2, 2.4, Pink);
        }
    }

    private void Papaya()
    {
        SvgPath Half(double grow) => new SvgPath()
            .MoveTo(50, 8 + grow)
            .CubicTo(62 - grow, 24, 78 - grow, 46, 78 - grow, 64)
            .CubicTo(78 - grow, 82 - grow, 66, 93 - grow, 50, 93 - grow)
            .CubicTo(34, 93 - grow, 22 + grow, 82 - grow, 22 + grow, 64)
            .CubicTo(22 + grow, 46, 38 + grow, 24, 50, 8 + grow);
        _canvas.Fill(Half(0), Mix(Leaf, Yellow, 0.35));
        _canvas.Fill(Half(4), Rgb.Hex(0xF58A3C));
        _canvas.Oval(50, 65, 24, 38, Mix(Orange, Yellow, 0.45));
        foreach (var (x, y) in new[]
        {
            (50.0, 52.0),
            (45.0, 58.0),
            (55.0, 59.0),
            (50.0, 64.0),
            (44.0, 68.0),
            (56.0, 69.0),
            (50.0, 74.0)
        })
        {
            _canvas.Oval(x, y, 5, 6, Dark);
        }
    }

    private void Coconut()
    {
        _canvas.Oval(40, 44, 60, 60, Brown);
        var hairs = new SvgPath();
        foreach (var (x, y) in new[]
        {
            (24.0, 30.0),
            (38.0, 22.0),
            (20.0, 48.0),
            (34.0, 40.0),
            (50.0, 28.0)
        })
        {
            hairs
                .MoveTo(x, y)
                .LineTo(x - 3, y + 7);
        }
        _canvas.Line(hairs, Tan, 1.6);
        _canvas.Oval(64, 64, 58, 56, Mix(Brown, Dark, 0.2));
        _canvas.Oval(64, 64, 51, 49, White);
        _canvas.Oval(64, 66, 34, 31, Mix(White, Sky, 0.22));
    }

    private void Eggs()
    {
        var isDozen = _name.Contains("12");
        void Egg(double x, double y, double s, Rgb colour)
        {
            _canvas.Fill(
                new SvgPath()
                    .MoveTo(x, y - 17 * s)
                    .CubicTo(x + 9 * s, y - 17 * s, x + 13 * s, y - 2 * s, x + 13 * s, y + 4 * s)
                    .CubicTo(x + 13 * s, y + 18 * s, x - 13 * s, y + 18 * s, x - 13 * s, y + 4 * s)
                    .CubicTo(x - 13 * s, y - 2 * s, x - 9 * s, y - 17 * s, x, y - 17 * s),
                colour);
        }

        var shell = Mix(Cream, White, 0.55);
        if (isDozen)
        {
            foreach (var x in new[] { 25.0, 41.0, 58.0, 75.0 })
            {
                Egg(x, 38, 0.72, Mix(shell, Tan, 0.3));
            }
        }
        foreach (var x in new[] { 27.0, 50.0, 73.0 })
        {
            Egg(x, 52, 0.95, shell);
        }
        var tray = Rgb.Hex(0xA9A096);
        _canvas.Rect(8, 57, 84, 26, tray, 6);
        foreach (var x in new[] { 27.0, 50.0, 73.0 })
        {
            _canvas.Oval(x, 70, 15, 13, Mix(tray, Dark, 0.15));
        }
    }

    private void Pav()
    {
        var crust = Rgb.Hex(0xC97B36);
        foreach (var (x, y) in new[] { (35.0, 40.0), (65.0, 40.0), (35.0, 64.0), (65.0, 64.0) })
        {
            _canvas.Rect(x - 18, y - 16, 36, 35, Mix(crust, Cream, 0.6), 9);
            _canvas.Rect(x - 18, y - 16, 36, 28, crust, 12);
            _canvas.Oval(x - 4, y - 8, 17, 6, Mix(crust, White, 0.35));
        }
    }

    private void Bread()
    {
        var crust = Rgb.Hex(0xB87333);
        void Slice(double x, Rgb edge, Rgb inside)
        {
            foreach (var (grow, colour) in new[] { (0.0, edge), (4.0, inside) })
            {
                _canvas.Fill(
                    new SvgPath()
                        .MoveTo(x + 6 + grow, 86 - grow)
                        .LineTo(x + 6 + grow, 48)
                        .CubicTo(x - 6 + grow, 42, x + grow, 18 + grow, x + 18, 18 + grow)
                        .LineTo(x + 38, 18 + grow)
                        .CubicTo(x + 56 - grow, 18 + grow, x + 62 - grow, 42, x + 50 - grow, 48)
                        .LineTo(x + 50 - grow, 86 - grow)
                        .Close(),
                    colour);
            }
        }

        Slice(34, Mix(crust, Dark, 0.2), Tan);
        Slice(24, Mix(crust, Dark, 0.1), Tan);
        Slice(10, crust, Cream);
    }

    private void Jaggery()
    {
        var block = Rgb.Hex(0xB9702B);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(18, 40)
                .LineTo(34, 24)
                .LineTo(84, 24)
                .LineTo(70, 40)
                .Close(),
            Mix(block, White, 0.3));
        _canvas.Fill(
            new SvgPath()
                .MoveTo(70, 40)
                .LineTo(84, 24)
                .LineTo(84, 60)
                .LineTo(70, 78)
                .Close(),
            Mix(block, Dark, 0.25));
        _canvas.Rect(18, 40, 52, 38, block);
        _canvas.Line(
            new SvgPath()
                .MoveTo(28, 52)
                .LineTo(38, 50)
                .MoveTo(46, 64)
                .LineTo(58, 62)
                .MoveTo(28, 68)
                .LineTo(34, 67),
            Mix(block, Dark, 0.25),
            2);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(66, 84)
                .LineTo(72, 72)
                .LineTo(86, 74)
                .LineTo(90, 86)
                .Close(),
            Mix(block, White, 0.12));
    }

    private void Sugar()
    {
        void Cube(double x, double y)
        {
            _canvas.Fill(
                new SvgPath()
                    .MoveTo(x, y)
                    .LineTo(x + 8, y - 8)
                    .LineTo(x + 36, y - 8)
                    .LineTo(x + 28, y)
                    .Close(),
                White);
            _canvas.Fill(
                new SvgPath()
                    .MoveTo(x + 28, y)
                    .LineTo(x + 36, y - 8)
                    .LineTo(x + 36, y + 18)
                    .LineTo(x + 28, y + 28)
                    .Close(),
                Rgb.Hex(0xC4D3DC));
            _canvas.Rect(x, y, 28, 28, Rgb.Hex(0xE3ECF1));
            foreach (var (dx, dy) in new[]
            {
                (7.0, 8.0),
                (18.0, 6.0),
                (12.0, 16.0),
                (21.0, 20.0),
                (6.0, 22.0)
            })
            {
                _canvas.Rect(x + dx, y + dy, 2, 2, White);
            }
        }

        Cube(32, 28);
        Cube(12, 58);
        Cube(50, 58);
    }

    // For fruit, vegetables and other loose food without a drawing of its own.
    private void Basket()
    {
        _canvas.Oval(34, 42, 28, 28, Red);
        _canvas.Oval(64, 42, 28, 28, Orange);
        _canvas.Oval(50, 34, 28, 28, Leaf);
        _canvas.Fill(
            new SvgPath()
                .MoveTo(12, 48)
                .LineTo(88, 48)
                .LineTo(78, 86)
                .LineTo(22, 86)
                .Close(),
            Tan);
        _canvas.Rect(9, 45, 82, 9, Mix(Tan, Brown, 0.4), 4);
        foreach (var x in new[] { 30.0, 43.0, 57.0, 70.0 })
        {
            _canvas.Line(
                new SvgPath()
                    .MoveTo(x, 58)
                    .LineTo(50 + (x - 50) * 0.85, 82),
                Mix(Tan, Brown, 0.4),
                2);
        }
    }
}
