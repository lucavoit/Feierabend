using System.Collections.Concurrent;
using System.Globalization;

namespace Feierabend.Core.Companion;

/// <summary>A picture made of whole pixels, 0xAARRGGBB, row by row.</summary>
public sealed class PixelSheet(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public uint[] Pixels { get; } = new uint[width * height];

    public void Dot(int x, int y, uint color)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height || color >> 24 == 0)
            return;
        var a = color >> 24;
        var (at, under) = (y * Width + x, Pixels[y * Width + x]);
        if (a == 255 || under >> 24 == 0)
        {
            Pixels[at] = color;
            return;
        }
        uint Mix(int shift) => (((color >> shift) & 255) * a + ((under >> shift) & 255) * (255 - a)) / 255 << shift;
        Pixels[at] = 0xFF000000 | Mix(16) | Mix(8) | Mix(0);
    }

    public void Fill(int x, int y, int width, int height, uint color)
    {
        for (var j = y; j < y + height; j++)
            for (var i = x; i < x + width; i++)
                Dot(i, j, color);
    }

    public void Stamp(PixelSheet other, int x, int y)
    {
        for (var j = 0; j < other.Height; j++)
            for (var i = 0; i < other.Width; i++)
                Dot(x + i, y + j, other.Pixels[j * other.Width + i]);
    }

    public static uint Color(string hex) => 0xFF000000 | uint.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}

/// <summary>Something that flies by. <paramref name="Along"/> runs from 0 to 1 across the scene.</summary>
public readonly record struct Visitor(double Along, bool WingsUp, double Height);

/// <summary>
/// Helpmut, called Heli: his pictures and how he moves. Dockhand and Feierabend have the same copy of this file and of
/// heli.txt (only the namespace differs), so that he looks and acts the same in both. It knows nothing of screens.
/// </summary>
public static class Heli
{
    /// <summary>Room above his ears for a hat.</summary>
    public const int Above = 12;

    /// <summary>His size when he sits, without that room.</summary>
    public const int Width = 56, Height = 56;

    public const string RainHat = "rain";

    private static readonly Dictionary<char, uint> _colors = [];
    private static readonly Dictionary<string, string[]> _poses = [], _face = [], _hats = [];
    private static readonly ConcurrentDictionary<(string, string?, bool), PixelSheet> _made = new();

    static Heli()
    {
        using var stream = typeof(Heli).Assembly.GetManifestResourceStream("heli.txt")!;
        using var reader = new StreamReader(stream);
        List<string>? rows = null;
        Action? done = null;
        while (reader.ReadLine() is { } line)
        {
            var words = line.Split(' ');
            if (words.Length == 1)
            {
                rows!.Add(line);
                continue;
            }
            done?.Invoke();
            done = null;
            if (words[0] == "color")
            {
                _colors[words[1][0]] = PixelSheet.Color(words[2]);
                continue;
            }
            var (list, into, name, wide) = (new List<string>(), words[0] == "pose" ? _poses : words[0] == "face" ? _face : _hats, words[1], int.Parse(words[2], CultureInfo.InvariantCulture));
            rows = list;
            done = () => into[name] = [.. list.Select(r => r.PadRight(wide, '.'))]; // rows end with their last pixel
        }
        done?.Invoke();
    }

    public static IReadOnlyCollection<string> Poses => _poses.Keys;

    private static bool Walks(string pose) => pose.StartsWith("walk", StringComparison.Ordinal);
    private static bool Lies(string pose) => pose.StartsWith("sleep", StringComparison.Ordinal);

    private static int WidthOf(string pose) => Walks(pose) || Lies(pose) ? 66 : Width;

    /// <summary>
    /// He in one pose, with <see cref="Above"/> empty rows on top. <paramref name="middle"/> is the column to stand on
    /// a point with; his feet are on the last row.
    /// </summary>
    public static PixelSheet Picture(string pose, out int middle, string? hat = null, bool left = false)
    {
        var wide = WidthOf(pose);
        middle = Walks(pose) || Lies(pose) ? wide / 2 : left ? wide - 25 : 25;
        if (_made.Count > 160) // he can look in many directions
            _made.Clear();
        return _made.GetOrAdd((pose, hat, left), static key =>
        {
            var (pose, hat, left) = key;
            var rows = pose[0] == '@' ? Looking(pose) : _poses[pose];
            var wide = WidthOf(pose);
            var sheet = new PixelSheet(wide, rows.Length + Above);
            void Art(string[] art, int x, int y)
            {
                for (var j = 0; j < art.Length; j++)
                    for (var i = 0; i < art[j].Length; i++)
                        if (_colors.TryGetValue(art[j][i], out var color))
                            sheet.Dot(left ? wide - 1 - i - x : i + x, Above + j + y, color);
            }
            Art(rows, 0, 0);
            if (hat is not null && !Lies(pose) && _hats.GetValueOrDefault(hat) is { } worn)
                Art(worn, (Walks(pose) ? 49 : 24) - worn[0].Length / 2, (Walks(pose) ? 7 : 11 + Bob(pose)) - worn.Length);
            return sheet;
        });
    }

    /// <summary>How much lower his head sits, so that a hat goes along.</summary>
    private static int Bob(string pose) => pose switch { "breath" or "laugh" => 1, "yawn" => -1, _ => 0 };

    // ---- what he does ----

    private static readonly Dictionary<string, (string Pose, int Ms)[]> _moves = new()
    {
        ["look"] = [("lookl", 900), ("sit", 260), ("lookr", 1000)],
        ["up"] = [("lookup", 1300)],
        ["blink2"] = [("blink", 140), ("sit", 160), ("blink", 140)],
        ["tail"] = [("tail", 200), ("sit", 180), ("tail", 200), ("sit", 180), ("tail", 260)],
        ["ear"] = [("ear", 140), ("sit", 120), ("ear", 140)],
        ["scratch"] = [("scratch0", 150), ("scratch1", 150), ("scratch0", 150), ("scratch1", 150), ("scratch0", 150), ("scratch1", 150)],
        ["yawn"] = [("blink", 280), ("yawn", 1100), ("blink", 260)],
        ["giggle"] = [("happy", 150), ("laugh", 150), ("happy", 150), ("laugh", 150), ("happy", 150), ("laugh", 150), ("happy", 300)],
        ["nod"] = [("lookd", 170), ("sit", 170), ("lookd", 170), ("sit", 170), ("lookd", 170)],
        ["sip"] = [("cup", 250), ("sip", 900), ("cup", 450)],
        ["left"] = [("lookl", 1100)], ["right"] = [("lookr", 1100)], ["down"] = [("lookd", 900)], ["above"] = [("lookup", 900)],
        ["hello"] = [("wave", 1300)],
    };

    private static readonly string[] _order = ["look", "tail", "up", "ear", "look", "scratch", "blink2", "tail", "yawn"], _late = ["yawn", "look", "yawn", "tail", "scratch"];

    /// <summary>The pose at <paramref name="ms"/> into a move, or null once it is over.</summary>
    public static string? During(string move, long ms)
    {
        if (ms < 0)
            return null;
        foreach (var (pose, time) in _moves[move])
        {
            if (ms < time)
                return pose;
            ms -= time;
        }
        return null;
    }

    /// <summary>Nobody needs him: he breathes slowly, blinks, and every five seconds or so does one small thing.</summary>
    public static string Idle(long ms, bool late = false)
    {
        var list = late ? _late : _order;
        var (slot, at) = (ms / 5400, ms % 5400);
        if (at > 2600 && During(list[(slot * 5 + (slot >> 2)) % list.Length], at - 2600) is { } pose)
            return pose;
        return at < 150 ? "blink" : ms % 2700 > 1700 ? "breath" : "sit";
    }

    public static string Asleep(long ms) => ms % 4800 < 2400 ? "sleep" : "sleep1";

    public static string Drinking(long ms) => ms % 5000 > 3200 ? During("sip", ms % 5000 - 3200) ?? "cup" : "cup";

    /// <summary>Now and then something passes by: a butterfly by day, a firefly in the evening. <paramref name="step"/> is how often it moves, in ms.</summary>
    public static Visitor? Passing(long ms, int step = 240)
    {
        var at = (ms + 13000) % 31000 / step * step;
        return at < 5600 ? new Visitor(at / 5600.0, at / 240 % 2 == 1, Math.Sin(at / 420.0) * 5) : null;
    }

    private static readonly (int X, int Y)[] _wings = [(-3, -2), (-2, -2), (2, -2), (3, -2), (-3, -1), (-2, -1), (-1, -1), (1, -1), (2, -1), (3, -1), (-2, 0), (-1, 0), (1, 0), (2, 0), (-2, 1), (2, 1)],
        _folded = [(-1, -3), (1, -3), (-1, -2), (1, -2), (-1, -1), (1, -1), (-1, 0), (1, 0)];

    /// <summary>Draws what flies by; returns where it is.</summary>
    public static int Draw(PixelSheet on, Visitor visitor, int y, bool evening)
    {
        var (x, top) = ((int)Math.Round(-4 + (on.Width + 8) * visitor.Along), (int)Math.Round(y + visitor.Height));
        if (evening)
        {
            if (visitor.WingsUp)
                foreach (var (i, j) in new[] { (0, -1), (-1, 0), (1, 0), (0, 1) })
                    on.Dot(x + i, top + j, 0x8CFFE26E);
            on.Dot(x, top, 0xFFFFF3A8);
            return x;
        }
        foreach (var (i, j) in visitor.WingsUp ? _wings : _folded)
            on.Dot(x + i, top + j, j < -1 ? 0xFFFFB03A : 0xFFFFFFFF);
        on.Dot(x, top - 1, 0xFF16333C);
        on.Dot(x, top, 0xFF16333C);
        return x;
    }

    /// <summary>The pose that looks at something <paramref name="dx"/> of his pixels to the right.</summary>
    public static string Toward(double dx) => dx < -7 ? "lookl" : dx > 7 ? "lookr" : "lookup";

    // ---- looking at something that moves ----

    /// <summary>The pose with the head turned by so many pixels and the eyes by so many. The eyes get there first.</summary>
    public static string LookAt(int headX, int headY, int eyesX, int eyesY, bool shut) =>
        string.Create(CultureInfo.InvariantCulture, $"@{headX},{headY},{eyesX},{eyesY},{(shut ? 1 : 0)}");

    private static string[] Looking(string pose)
    {
        var at = pose[1..].Split(',').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
        var (hx, hy) = (at[0], at[1]);
        const int rows = 31; // his head
        var bare = _face["bare"];
        var made = bare.Select(r => r.ToCharArray()).ToArray();
        void Lay(string layer, int dx, int dy)
        {
            var art = _face[layer];
            for (var j = 0; j < art.Length; j++)
                for (var i = 0; i < art[j].Length; i++)
                    if (art[j][i] != '.' && j + dy is >= 0 and < rows && i + dx is >= 0 and < Width && bare[j + dy][i + dx] == 'f')
                        made[j + dy][i + dx] = art[j][i];
        }
        Lay("cream", hx, Math.Min(hy, 1));
        Lay("muzzle", hx, hy);
        Lay("cheeks", hx, hy);
        Lay("nose", (int)Math.Round(hx * 1.3), hy);
        Lay(at[4] == 1 ? "shut" : "eyes", at[2], at[3]);
        var whiskers = _face["whiskers"];
        for (var j = 0; j < whiskers.Length; j++)
            for (var i = 0; i < whiskers[j].Length; i++)
                if (whiskers[j][i] == 'w' && j + hy >= 0 && j + hy < made.Length && i + (int)Math.Round(hx * 0.4) is >= 0 and < Width and var x)
                    made[j + hy][x] = 'w';
        return [.. made.Select(r => new string(r))];
    }

    /// <summary>From a distance in his own pixels to a direction, each from -1 to 1.</summary>
    public static (double X, double Y) Aim(double dx, double dy) => (Math.Tanh(dx / 50), Math.Tanh(dy / 38));

    /// <summary>Where an idle glance goes, for <see cref="Gaze"/>; null for poses that aren't one.</summary>
    public static (double X, double Y)? Glance(string pose) => pose switch { "lookl" => (-0.75, 0), "lookr" => (0.75, 0), "lookup" => (0, -0.9), _ => null };
}

/// <summary>Follows a point softly: the eyes lead and the head comes after.</summary>
public sealed class Gaze
{
    private readonly int[] _at = new int[4];
    private double _headX, _headY, _eyesX, _eyesY;
    private long _last;

    /// <summary>True until he looks straight ahead again.</summary>
    public bool Busy { get; private set; }

    /// <param name="to">Where to look, or null for nowhere.</param>
    /// <returns>The pose, or null once he looks straight ahead.</returns>
    public string? Step(long now, (double X, double Y)? to)
    {
        var time = Math.Clamp(now - _last, 0, 60);
        _last = now;
        double head = 1 - Math.Exp(-time / 210.0), eye = 1 - Math.Exp(-time / 80.0);
        var (x, y) = to ?? (0, 0);
        _headX += (x * 3.3 - _headX) * head;
        _headY += (y * 2.4 - _headY) * head;
        _eyesX += (x * 3.4 - _eyesX) * eye;
        _eyesY += (y * 3 - _eyesY) * eye;
        static double Lead(double eyes, double head) => Math.Clamp(eyes, head - 1.4, head + 1.4);
        double[] wanted = [_headX, _headY, Lead(_eyesX, _headX), Lead(_eyesY, _headY)];
        for (var i = 0; i < 4; i++)
            if (Math.Abs(wanted[i] - _at[i]) > 0.62) // no flicker between two positions
                _at[i] = (int)Math.Round(wanted[i]);
        Busy = to is not null || _at.Any(v => v != 0) || Math.Abs(_headX) > 0.3;
        return Busy ? Heli.LookAt(_at[0], _at[1], _at[2], _at[3], now % 4100 < 130) : null;
    }
}
