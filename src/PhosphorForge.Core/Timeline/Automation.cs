using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Shapes;

namespace PhosphorForge.Core.Timeline;

/// <summary>
/// Wertet Automationsspuren aus und rechnet normierte Werte (0..1) in echte Parameterwerte um.
/// Wird von der App (Wiedergabe) und später vom Offline-Export benutzt – daher ohne UI-Abhängigkeit.
/// </summary>
public static class Automation
{
    public const double MinDroneHz = 20;
    public const double MaxDroneHz = 2500;

    /// <summary>Aktive Spuren mit Punkten und ihr normierter Wert an <paramref name="beat"/>.</summary>
    public static IEnumerable<(AutomationLane Lane, double Value)> Evaluate(TimelineModel timeline, double beat)
    {
        foreach (var lane in timeline.Lanes)
        {
            if (lane.Enabled && lane.Evaluate(beat) is { } v)
            {
                yield return (lane, Math.Clamp(v, 0, 1));
            }
        }
    }

    /// <summary>Normierten Wert eines Shape-Parameters in den echten Wert umrechnen (null, wenn das Ziel fehlt).</summary>
    public static double? ShapeValue(Scene scene, AutomationLane lane, double normalized)
    {
        var shape = scene.Shapes.FirstOrDefault(s => s.Id == lane.ShapeId);
        if (shape is null || lane.Key is null || ShapeRegistry.FindParam(shape.TypeId, lane.Key) is not { } d)
        {
            return null;
        }

        return d.Clamp(d.Min + (normalized * (d.Max - d.Min)));
    }

    /// <summary>Normierter Wert eines Shape-Parameters (für neue Punkte aus dem aktuellen Wert).</summary>
    public static double? ShapeNormalized(Scene scene, AutomationLane lane)
    {
        var shape = scene.Shapes.FirstOrDefault(s => s.Id == lane.ShapeId);
        if (shape is null || lane.Key is null || ShapeRegistry.FindParam(shape.TypeId, lane.Key) is not { } d || d.Max <= d.Min)
        {
            return null;
        }

        return (shape.Get(lane.Key) - d.Min) / (d.Max - d.Min);
    }

    /// <summary>Wendet einen Shape-Parameter direkt auf das Modell an (Offline-Export).</summary>
    public static bool ApplyToScene(Scene scene, AutomationLane lane, double normalized)
    {
        if (lane.Kind != AutomationTargetKind.ShapeParam || ShapeValue(scene, lane, normalized) is not { } v)
        {
            return false;
        }

        scene.Shapes.First(s => s.Id == lane.ShapeId).Set(lane.Key!, v);
        return true;
    }

    /// <summary>Engine-Command für Nicht-Shape-Ziele (Makro, Dauerton, Größe, Lautstärke).</summary>
    public static EngineCommand? ToEngineCommand(AutomationLane lane, double normalized) => lane.Kind switch
    {
        AutomationTargetKind.Macro => EngineCommand.SetIndexed(EngineParam.Macro, Math.Clamp(lane.Index, 0, 7), normalized),
        AutomationTargetKind.DroneFrequency => EngineCommand.Set(EngineParam.Frequency, DroneHz(normalized)),
        AutomationTargetKind.Size => EngineCommand.Set(EngineParam.ShapeSize, normalized),
        AutomationTargetKind.Volume => EngineCommand.Set(EngineParam.MasterVolume, normalized),
        _ => null,
    };

    /// <summary>Dauerton-Tonhöhe: logarithmisch zwischen 20 Hz und 2,5 kHz.</summary>
    public static double DroneHz(double normalized) => MinDroneHz * Math.Pow(MaxDroneHz / MinDroneHz, Math.Clamp(normalized, 0, 1));

    public static double DroneNormalized(double hz) =>
        Math.Clamp(Math.Log(Math.Max(hz, MinDroneHz) / MinDroneHz) / Math.Log(MaxDroneHz / MinDroneHz), 0, 1);
}
