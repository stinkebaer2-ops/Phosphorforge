using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Core.Modulation;

/// <summary>Modulation eines Form-Parameters (z. B. Zackenzahl), der eine Neuberechnung der Szene braucht.</summary>
public readonly record struct GeometryRoute(ModSource Source, Guid ShapeId, string Key, double Amount);

/// <summary>
/// Wendet Modulation auf Form-Parameter an, die nicht live im Audio-Thread wirken können (sie ändern
/// die Geometrie). Erzeugt eine Kopie der Szene mit modulierten Werten – das Modell des Nutzers bleibt
/// unverändert (wichtig für Speichern und Undo). Die App kompiliert diese Kopie mit Bildrate neu;
/// die Engine blendet weich über.
/// </summary>
public static class GeometryModulation
{
    /// <summary>
    /// Liefert die modulierte Kopie oder die Originalszene, wenn nichts zu tun ist.
    /// Menge 1 × Quelle 1 = gesamter Regelbereich des Parameters.
    /// </summary>
    public static Scene Apply(Scene scene, IReadOnlyList<GeometryRoute> routes, Func<ModSource, double> sourceValue)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (routes.Count == 0)
        {
            return scene;
        }

        var copy = new Scene { Id = scene.Id, Name = scene.Name, Render = scene.Render };
        foreach (var shape in scene.Shapes)
        {
            ShapeDefinition? modded = null;
            foreach (var r in routes)
            {
                if (r.ShapeId != shape.Id || r.Source == ModSource.None)
                {
                    continue;
                }

                var d = ShapeRegistry.FindParam(shape.TypeId, r.Key);
                if (d is null)
                {
                    continue;
                }

                var s = sourceValue(r.Source);
                if (!double.IsFinite(s))
                {
                    continue;
                }

                modded ??= CloneKeepingId(shape);
                modded.Set(r.Key, modded.Get(r.Key) + (s * r.Amount * (d.Max - d.Min)));
            }

            copy.Shapes.Add(modded ?? shape);
        }

        return copy;
    }

    private static ShapeDefinition CloneKeepingId(ShapeDefinition s)
    {
        var c = s.Clone();
        c.Id = s.Id; // Diagnosen und Live-Modulation finden die Shape weiterhin
        return c;
    }
}
