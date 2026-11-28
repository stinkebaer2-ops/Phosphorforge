using System.Numerics;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Import;
using PhosphorForge.Core.Meshes;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Tests.Core;

public class MeshTests
{
    [Theory]
    [InlineData(0, 8, 12)]  // Würfel
    [InlineData(1, 4, 6)]   // Tetraeder
    [InlineData(2, 6, 12)]  // Oktaeder
    [InlineData(3, 20, 30)] // Dodekaeder
    [InlineData(4, 12, 30)] // Ikosaeder
    public void Platonic_solids_have_correct_vertex_and_edge_counts(int index, int vertices, int edges)
    {
        var mesh = BuiltinMeshes.Get(index);
        mesh.Vertices.Should().HaveCount(vertices);
        mesh.Edges.Should().HaveCount(edges);
    }

    [Fact]
    public void All_builtin_meshes_are_normalized_and_named()
    {
        BuiltinMeshes.Names.Should().HaveCount(8);
        for (var i = 0; i < BuiltinMeshes.Names.Count; i++)
        {
            var mesh = BuiltinMeshes.Get(i);
            mesh.Edges.Should().NotBeEmpty();
            var r = mesh.Edges.SelectMany(e => new[] { e.A, e.B }).Max(v => mesh.Vertices[v].Length());
            r.Should().BeApproximately(1f, 1e-4f, BuiltinMeshes.Names[i]);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Planner_draws_every_edge_exactly_once(int index)
    {
        var mesh = BuiltinMeshes.Get(index);
        var trails = StrokePlanner.Plan(mesh);
        var drawn = new List<MeshEdge>();
        foreach (var t in trails)
        {
            for (var i = 0; i + 1 < t.Vertices.Count; i++)
            {
                drawn.Add(new MeshEdge(t.Vertices[i], t.Vertices[i + 1]).Normalized());
            }
        }

        drawn.Should().BeEquivalentTo(mesh.Edges.Select(e => e.Normalized()));
    }

    [Fact]
    public void Planner_needs_minimal_number_of_strokes()
    {
        // Würfel: 8 Ecken mit Grad 3 → mindestens 4 Züge. Oktaeder: alle Grad 4 → ein geschlossener Zug.
        StrokePlanner.Plan(BuiltinMeshes.Get(0)).Should().HaveCount(4);
        var octa = StrokePlanner.Plan(BuiltinMeshes.Get(2));
        octa.Should().ContainSingle();
        octa[0].IsClosed.Should().BeTrue();
    }

    [Fact]
    public void Planner_handles_disconnected_parts_and_empty_mesh()
    {
        var v = new[] { Vector3.Zero, Vector3.UnitX, new Vector3(5, 0, 0), new Vector3(6, 0, 0) };
        var mesh = new WireMesh(v, [new MeshEdge(0, 1), new MeshEdge(2, 3)]);
        StrokePlanner.Plan(mesh).Should().HaveCount(2);
        StrokePlanner.Plan(new WireMesh(v, [])).Should().BeEmpty();
    }

    [Fact]
    public void Obj_parser_reads_faces_with_slashes_and_negative_indices()
    {
        const string obj = """
            # Würfel aus Dreiecken
            o cube
            v -1 -1 -1
            v 1 -1 -1
            v 1 1 -1
            v -1 1 -1
            v -1 -1 1
            v 1 -1 1
            v 1 1 1
            v -1 1 1
            vn 0 0 1
            f 1/1/1 2/2/1 3/3/1
            f 1 3 4
            f 5 7 6
            f 5 8 7
            f 1 5 6
            f 1 6 2
            f 2 6 7
            f 2 7 3
            f 3 7 8
            f 3 8 4
            f -8 -4 -1
            f -8 -1 -5
            """;
        var data = ObjImporter.Parse(obj);
        data.Vertices.Should().HaveCount(8);
        data.Faces.Should().HaveCount(12);
        data.Warnings.Should().BeEmpty();

        // Ohne Filter: 12 Würfelkanten + 6 Diagonalen. Mit Filter: nur die 12 echten Kanten.
        ObjMeshShapeType.ToMesh(data, 0).Edges.Should().HaveCount(18);
        ObjMeshShapeType.ToMesh(data, 1).Edges.Should().HaveCount(12);
    }

    [Fact]
    public void Obj_parser_skips_broken_lines_without_throwing()
    {
        var data = ObjImporter.Parse("v 0 0 0\nv 1 x 0\nv 1 1 1\nf 1 2 99\nf 1 0 2\nl 1 3\nusemtl foo\n\0\0garbage");
        data.Vertices.Should().HaveCount(3);
        data.Faces.Should().BeEmpty();
        data.Lines.Should().ContainSingle();
        data.Warnings.Should().HaveCount(2);

        ObjImporter.Parse(string.Empty).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Mesh_shapes_compile_and_stay_finite_while_spinning()
    {
        foreach (var id in new[] { "mesh", "obj" })
        {
            var shape = ShapeRegistry.Create(id);
            shape.Set("spinX", 90);
            var scene = new Scene();
            scene.Shapes.Add(shape);
            var result = SceneCompiler.Compile(scene);
            result.Diagnostics.Should().BeEmpty();

            var ctx = default(SampleContext);
            var maxR = 0f;
            for (var i = 0; i < 4000; i++)
            {
                ctx.Time = i * 0.001;
                result.Scene.Sample(i / 4000.0, in ctx, out var x, out var y);
                float.IsFinite(x).Should().BeTrue();
                float.IsFinite(y).Should().BeTrue();
                maxR = MathF.Max(maxR, MathF.Sqrt((x * x) + (y * y)));
            }

            maxR.Should().BeGreaterThan(0.2f).And.BeLessThan(1.5f, id);
        }
    }

    [Fact]
    public void Spinning_changes_the_picture_over_time_but_static_does_not()
    {
        var shape = ShapeRegistry.Create("mesh");
        shape.Set("spinY", 0);
        var part = ((MeshShapeTypeBase)shape.Type).CreateLivePart(shape, new(), Matrix3x2.Identity)!;
        var a = SampleAt(part, 0.3, 0);
        SampleAt(part, 0.3, 2).Should().Be(a);

        shape.Set("spinY", 90);
        part = ((MeshShapeTypeBase)shape.Type).CreateLivePart(shape, new(), Matrix3x2.Identity)!;
        Vector2.Distance(SampleAt(part, 0.3, 0), SampleAt(part, 0.3, 1)).Should().BeGreaterThan(0.01f);
    }

    [Fact]
    public void Perspective_keeps_points_on_the_z0_plane_unchanged()
    {
        MeshPart.Project(new Vector3(0.5f, -0.25f, 0), 1, 1).Should().Be(new Vector2(0.5f, -0.25f));
        MeshPart.Project(new Vector3(0.5f, 0, 1), 1, 1).X.Should().BeGreaterThan(0.5f);   // näher → größer
        MeshPart.Project(new Vector3(0.5f, 0, -1), 1, 1).X.Should().BeLessThan(0.5f);     // weiter weg → kleiner
        MeshPart.Project(new Vector3(0.5f, 0, -1), 1, 0).X.Should().Be(0.5f);             // parallel
    }

    [Fact]
    public void Lut_has_constant_beam_speed_on_drawn_edges()
    {
        var stroke = new List<Vector3> { Vector3.Zero, new(1, 0, 0), new(1, 3, 0) };
        var lut = MeshPart.BuildLut([stroke], 1000, 1000);
        var step = Vector3.Distance(lut[1], lut[2]);
        // Nur der eine Schritt über die Ecke ist kürzer (Sehne statt Weg).
        var off = Enumerable.Range(1, 700).Count(i => MathF.Abs(Vector3.Distance(lut[i], lut[i + 1]) - step) > step * 0.02f);
        off.Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void Rendering_a_spinning_mesh_does_not_allocate()
    {
        var scene = new Scene();
        scene.Shapes.Add(ShapeRegistry.Create("mesh"));
        var e = new SignalEngine();
        e.SetImmediate(EngineParam.Oversampling, 4);
        e.SetScene(SceneCompiler.Compile(scene).Scene);
        var buf = new float[2 * 512];
        for (var i = 0; i < 300; i++)
        {
            e.Render(buf);
        }

        Thread.Sleep(200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            e.Render(buf);
        }

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    private static Vector2 SampleAt(ScenePart part, double u, double time)
    {
        var ctx = default(SampleContext);
        ctx.Time = time;
        part.Sample(u, in ctx, out var x, out var y);
        return new Vector2(x, y);
    }
}
