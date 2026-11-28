using System.Numerics;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Geometry;
using PhosphorForge.Core.Import;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Text;

namespace PhosphorForge.Tests.Core;

public class TextAndImportTests
{
    [Fact]
    public void Embedded_font_contains_alphabet_digits_and_umlauts()
    {
        var font = StrokeFont.Default;
        foreach (var c in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789ÄÖÜäöüß.,!?-+:;'\"()/=*#_%<>")
        {
            font.Contains(c).Should().BeTrue($"Zeichen '{c}' fehlt");
            font.Get(c).Strokes.Should().NotBeEmpty($"Zeichen '{c}' hat keine Striche");
        }

        font.Get(' ').Strokes.Should().BeEmpty();
    }

    [Fact]
    public void Glyphs_stay_within_their_cell()
    {
        foreach (var c in StrokeFont.Default.Characters)
        {
            var g = StrokeFont.Default.Get(c);
            foreach (var p in g.Strokes.SelectMany(s => s.Points))
            {
                p.X.Should().BeInRange(-0.8f, g.Advance + 0.8f, $"'{c}'");
                p.Y.Should().BeInRange(-2.5f, 7.6f, $"'{c}'");
            }
        }
    }

    [Fact]
    public void Unknown_characters_fall_back_to_question_mark()
    {
        StrokeFont.Default.Get('€').Should().BeSameAs(StrokeFont.Default.Get('?'));
    }

    [Fact]
    public void Font_parser_rejects_broken_lines()
    {
        var act = () => StrokeFont.Parse("space 2:\n? 3: M0,0 L1\n");
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Layout_centers_lines_and_respects_alignment()
    {
        var glyphs = TextLayout.Layout("HI", StrokeFont.Default, TextAlign.Center);
        var minX = glyphs.Min(g => g.Left);
        var maxX = glyphs.Max(g => g.Right);
        (minX + maxX).Should().BeApproximately(0, 1e-4f);

        var two = TextLayout.Layout("A\\nLONGER", StrokeFont.Default, TextAlign.Left);
        two.First(g => g.Character == 'A').Left.Should().BeApproximately(two.First(g => g.Character == 'L').Left, 1e-4f);
        two.First(g => g.Character == 'A').Strokes[0].Points.Max(p => p.Y)
            .Should().BeGreaterThan(two.First(g => g.Character == 'L').Strokes[0].Points.Max(p => p.Y));
    }

    [Fact]
    public void Text_shape_compiles_to_scene()
    {
        var scene = new Scene();
        var t = ShapeRegistry.Create("text");
        t.SetText(TextShapeType.TextKey, "Hello World");
        scene.Shapes.Add(t);
        var result = SceneCompiler.Compile(scene);
        result.Diagnostics.Should().BeEmpty();
        result.Scene.Should().BeOfType<CompiledShapeScene>();
    }

    [Fact]
    public void Marquee_scrolls_over_time_and_stays_in_window()
    {
        var t = ShapeRegistry.Create("text");
        t.SetText(TextShapeType.TextKey, "SCROLLING TEXT");
        t.Set("marquee", 1);
        t.Set("marqueeWidth", 1.6);
        var scene = new Scene();
        scene.Shapes.Add(t);
        var compiled = SceneCompiler.Compile(scene).Scene;

        float MeanX(double time)
        {
            var ctx = new SampleContext { Time = time };
            double sum = 0;
            for (var i = 0; i < 2000; i++)
            {
                compiled.Sample(i / 2000.0, ref ctx, out var x, out var y);
                x.Should().BeInRange(-1.6f, 1.6f);
                sum += x;
            }

            return (float)(sum / 2000);
        }

        // Das Bild bewegt sich: der Mittelwert der X-Positionen ändert sich mit der Zeit.
        var a = MeanX(0.0);
        var b = MeanX(0.37);
        Math.Abs(a - b).Should().BeGreaterThan(0.005f);
    }

    [Fact]
    public void Svg_path_with_all_commands_is_parsed()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 200">
              <path d="M10,10 L50,10 H90 V50 l-10,10 h-20 v-10 Z
                       M100 100 C 120 80, 160 80, 180 100 S 200 160 180 180
                       Q 150 200 120 180 T 100 100
                       M10 150 a 30 20 0 1 0 60 0 a30,20 0 1,0 -60,0z" />
            </svg>
            """;
        var result = SvgImporter.Import(svg);
        result.Warnings.Should().BeEmpty();
        result.Paths.Paths.Should().HaveCount(3);
        result.Paths.Paths[0].Closed.Should().BeTrue();
        foreach (var p in result.Paths.Paths.SelectMany(p => p.Points))
        {
            p.X.Should().BeInRange(-1.0001f, 1.0001f);
            p.Y.Should().BeInRange(-1.0001f, 1.0001f);
        }
    }

    [Fact]
    public void Svg_arc_produces_correct_ellipse()
    {
        // Vollständige Ellipse aus zwei Bögen, Radien 30×20, Mittelpunkt (40,150)
        var paths = PathData.Parse("M10 150 a 30 20 0 1 0 60 0 a30,20 0 1,0 -60,0z", 0.01f);
        var pts = paths.Single().Points;
        foreach (var p in pts)
        {
            var nx = (p.X - 40) / 30;
            var ny = (p.Y - 150) / 20;
            ((nx * nx) + (ny * ny)).Should().BeApproximately(1, 0.01f);
        }

        pts.Max(p => p.Y).Should().BeApproximately(170, 0.1f);
    }

    [Fact]
    public void Svg_compact_number_syntax_and_flags_are_handled()
    {
        var paths = PathData.Parse("M0,0L10-5l.5.5a5 5 0 0110 0", 0.01f);
        paths.Single().Points[1].Should().Be(new Vector2(10, -5));
        paths.Single().Points[2].Should().Be(new Vector2(10.5f, -4.5f));
        paths.Single().Points[^1].X.Should().BeApproximately(20.5f, 1e-4f);
    }

    [Fact]
    public void Svg_transforms_are_applied_in_order()
    {
        var m = SvgImporter.ParseTransform("translate(10,0) scale(2)");
        Vector2.Transform(new Vector2(1, 1), m).Should().Be(new Vector2(12, 2));
        var r = SvgImporter.ParseTransform("rotate(90)");
        var p = Vector2.Transform(new Vector2(1, 0), r);
        p.X.Should().BeApproximately(0, 1e-5f);
        p.Y.Should().BeApproximately(1, 1e-5f);
    }

    [Fact]
    public void Svg_basic_shapes_groups_and_hidden_elements()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="100">
              <g transform="translate(50,50)">
                <circle r="40"/>
                <rect x="-10" y="-10" width="20" height="20"/>
                <line x1="-40" y1="0" x2="40" y2="0"/>
                <polygon points="0,-30 10,-20 -10,-20"/>
                <ellipse rx="20" ry="10" style="display: none"/>
                <text>ignored</text>
              </g>
              <defs><path d="M0 0 L 100 100"/></defs>
            </svg>
            """;
        var result = SvgImporter.Import(svg);
        result.Paths.Paths.Should().HaveCount(4);
        result.Warnings.Should().ContainSingle(w => w.Contains("text"));
    }

    [Theory]
    [InlineData("not xml at all")]
    [InlineData("<html></html>")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'></svg>")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'><path d='M 0 0 L x y'/></svg>")]
    public void Invalid_svg_yields_warnings_not_exceptions(string svg)
    {
        var result = SvgImporter.Import(svg);
        result.Paths.IsEmpty.Should().BeTrue();
        result.Warnings.Should().NotBeEmpty();
    }

    [Fact]
    public void Svg_with_external_entities_is_not_resolved()
    {
        const string svg = """
            <?xml version="1.0"?>
            <!DOCTYPE svg [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>
            <svg xmlns="http://www.w3.org/2000/svg"><path d="M0 0 L10 10"/><text>&xxe;</text></svg>
            """;
        var act = () => SvgImporter.Import(svg);
        act.Should().NotThrow();
    }

    [Fact]
    public void Default_svg_shape_builds()
    {
        var s = ShapeRegistry.Create("svg");
        s.Type.Build(s).IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void Freehand_points_roundtrip_and_smoothing_adds_points()
    {
        var strokes = new List<IReadOnlyList<Vector2>>
        {
            new List<Vector2> { new(-0.5f, 0), new(0, 0.5f), new(0.5f, 0) },
            new List<Vector2> { new(0, -0.5f), new(0.1f, -0.6f) },
        };
        var text = FreehandShapeType.Serialize(strokes);
        var parsed = FreehandShapeType.ParseStrokes(text);
        parsed.Should().HaveCount(2);
        parsed[0][1].Should().Be(new Vector2(0, 0.5f));

        var shape = ShapeRegistry.Create("freehand");
        shape.SetText(FreehandShapeType.PointsKey, text);
        shape.Set("smoothing", 0);
        var raw = shape.Type.Build(shape).Paths[0].Points.Count;
        shape.Set("smoothing", 3);
        shape.Type.Build(shape).Paths[0].Points.Count.Should().BeGreaterThan(raw);
    }

    [Fact]
    public void Freehand_ignores_garbage()
    {
        FreehandShapeType.ParseStrokes("a,b 1,2 NaN,1 3,4|||").Single().Should().HaveCount(2);
    }
}
