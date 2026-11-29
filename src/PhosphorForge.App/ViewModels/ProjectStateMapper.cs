using System.Globalization;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Project;
using PhosphorForge.Rendering;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>
/// Übersetzt zwischen den ViewModels und dem <see cref="ProjectDocument"/>. Lesen erzeugt ein Dokument,
/// das auf die lebenden Modelle verweist – es wird sofort serialisiert und nie aufbewahrt. Schreiben
/// übernimmt die Objekte des Dokuments (es muss frisch geladen sein).
/// </summary>
public sealed class ProjectStateMapper(
    SceneViewModel scene,
    AudioViewModel audio,
    SynthViewModel synth,
    ModulationViewModel modulation,
    ScopeViewModel scope,
    TimelineViewModel timeline,
    AudioTrackViewModel track)
{
    public ProjectDocument Capture(string name)
    {
        var doc = new ProjectDocument
        {
            Name = name,
            Scene = scene.Model,
            MasterEffects = [.. audio.MasterEffectModel],
            Timeline = timeline.Model,
            AudioTrack = track.CaptureSettings(),
            AudioData = track.Data,
            Signal = new SignalSettings
            {
                Frequency = audio.Frequency,
                ShapeSize = audio.ShapeSize,
                Volume = audio.Volume,
                Oversampling = scene.Oversampling,
                SwapXY = audio.SwapXY,
                InvertX = audio.InvertX,
                InvertY = audio.InvertY,
                DcBlocker = audio.DcBlocker,
                Limiter = audio.Limiter,
            },
            Synth = new SynthSettings
            {
                Drone = synth.Drone,
                VoiceLimit = synth.VoiceLimit,
                TimeSlice = synth.TimeSlice,
                SliceMs = synth.SliceMs,
                AttackMs = synth.AttackMs,
                DecayMs = synth.DecayMs,
                Sustain = synth.Sustain,
                ReleaseMs = synth.ReleaseMs,
                GlideMs = synth.GlideMs,
                GlideLegato = synth.GlideLegato,
                Unison = synth.Unison,
                UnisonDetune = synth.UnisonDetune,
                VelocitySensitivity = synth.VelocitySensitivity,
                PitchBendRange = synth.PitchBendRange,
            },
            Look = new LookSettings
            {
                LookId = scope.SelectedLook.Id,
                CustomColor = scope.CustomColor,
                UsePhosphor = scope.UsePhosphor,
                Intensity = scope.Intensity,
                BeamWidth = scope.BeamWidth,
                Glow = scope.Glow,
                PersistenceMs = scope.PersistenceMs,
                Zoom = scope.Zoom,
                ShowGrid = scope.ShowGrid,
                Crt = scope.Crt,
                Curvature = scope.Curvature,
                Noise = scope.Noise,
            },
        };

        var m = doc.Modulation;
        m.Lfos = [.. modulation.Lfos.Select(l => new LfoSettings { Shape = (LfoShape)l.ShapeIndex, Rate = l.Rate, Phase = l.Phase, Bipolar = l.Bipolar })];
        m.Macros = [.. modulation.Macros.Select(x => new MacroSettings { Name = x.Name, Value = x.Value })];
        m.Routes = [.. modulation.Routes.Select(r => new RouteSettings { Source = r.Source, Engine = r.Target.Engine, ShapeId = r.Target.ShapeId, Key = r.Target.Key, Amount = r.Amount })];
        foreach (var mapping in modulation.MidiMappings)
        {
            if (mapping.Target is PropertyParamTarget p && KeyOf(p.Source) is { } key)
            {
                m.MidiMappings.Add(new MidiMappingSettings { Controller = mapping.Controller, Target = key, Property = p.PropertyName, Min = p.Min, Max = p.Max, Name = p.Name });
            }
        }

        return doc;
    }

    /// <summary>Übernimmt ein frisch geladenes Dokument. <paramref name="keepTimeline"/>: Noten/Automation behalten (Szenen-Presets).</summary>
    public void Apply(ProjectDocument doc, ProjectDocument defaults, bool keepTimeline = false)
    {
        var selected = scene.SelectedShape?.Model.Id;
        scene.Load(doc.Scene);
        scene.Oversampling = doc.Signal.Oversampling is 1 or 2 or 4 ? doc.Signal.Oversampling : 2;
        if (selected is { } id && scene.Shapes.FirstOrDefault(s => s.Model.Id == id) is { } again)
        {
            scene.SelectedShape = again;
        }

        var s = doc.Signal;
        audio.Frequency = s.Frequency;
        audio.ShapeSize = s.ShapeSize;
        audio.Volume = s.Volume;
        audio.SwapXY = s.SwapXY;
        audio.InvertX = s.InvertX;
        audio.InvertY = s.InvertY;
        audio.DcBlocker = s.DcBlocker;
        audio.Limiter = s.Limiter;
        audio.MasterEffects.Reload(doc.MasterEffects);

        var y = doc.Synth;
        synth.Drone = y.Drone;
        synth.VoiceLimit = Math.Clamp(y.VoiceLimit, 1, 8);
        synth.TimeSlice = y.TimeSlice;
        synth.SliceMs = y.SliceMs;
        synth.AttackMs = y.AttackMs;
        synth.DecayMs = y.DecayMs;
        synth.Sustain = y.Sustain;
        synth.ReleaseMs = y.ReleaseMs;
        synth.GlideMs = y.GlideMs;
        synth.GlideLegato = y.GlideLegato;
        synth.Unison = Math.Clamp(y.Unison, 1, 4);
        synth.UnisonDetune = y.UnisonDetune;
        synth.VelocitySensitivity = y.VelocitySensitivity;
        synth.PitchBendRange = y.PitchBendRange;

        var l = doc.Look;
        scope.CustomColor = l.CustomColor;
        scope.SelectedLook = scope.Looks.FirstOrDefault(x => x.Id == l.LookId)
            ?? (l.LookId == "custom" ? ScopeViewModel.CustomLookEntry : PhosphorLook.ClassicGreen);
        scope.UsePhosphor = l.UsePhosphor;
        scope.Intensity = l.Intensity;
        scope.BeamWidth = l.BeamWidth;
        scope.Glow = l.Glow;
        scope.PersistenceMs = l.PersistenceMs;
        scope.Zoom = l.Zoom;
        scope.ShowGrid = l.ShowGrid;
        scope.Crt = l.Crt;
        scope.Curvature = l.Curvature;
        scope.Noise = l.Noise;

        ApplyModulation(doc.Modulation, defaults.Modulation);

        if (!keepTimeline)
        {
            timeline.Load(doc.Timeline);
            track.Apply(doc.AudioTrack, doc.AudioData);
        }
    }

    private void ApplyModulation(ModulationSettings m, ModulationSettings defaults)
    {
        for (var i = 0; i < modulation.Lfos.Count; i++)
        {
            var src = i < m.Lfos.Count ? m.Lfos[i] : i < defaults.Lfos.Count ? defaults.Lfos[i] : new LfoSettings();
            var vm = modulation.Lfos[i];
            vm.ShapeIndex = Math.Clamp((int)src.Shape, 0, vm.ShapeNames.Count - 1);
            vm.Rate = src.Rate;
            vm.Phase = src.Phase;
            vm.Bipolar = src.Bipolar;
        }

        for (var i = 0; i < modulation.Macros.Count; i++)
        {
            var src = i < m.Macros.Count ? m.Macros[i] : i < defaults.Macros.Count ? defaults.Macros[i] : new MacroSettings();
            modulation.Macros[i].Name = string.IsNullOrWhiteSpace(src.Name) ? L.F("Makro {0}", i + 1) : src.Name;
            modulation.Macros[i].Value = Math.Clamp(src.Value, 0, 1);
        }

        modulation.Routes.Clear();
        foreach (var r in m.Routes)
        {
            var target = modulation.Targets.FirstOrDefault(t => r.Engine is { } e ? t.Engine == e : t.Engine is null && t.ShapeId == r.ShapeId && t.Key == r.Key);
            if (target is not null)
            {
                modulation.Routes.Add(new ModRouteViewModel(modulation, r.Source, target, Math.Clamp(r.Amount, -1, 1)));
            }
        }

        modulation.RoutesChanged();

        modulation.MidiMappings.Clear();
        foreach (var mm in m.MidiMappings)
        {
            if (mm.Controller is < 0 or > 127 || Resolve(mm.Target) is not { } source
                || source.GetType().GetProperty(mm.Property) is not { CanWrite: true } property)
            {
                continue;
            }

            modulation.MidiMappings.Add(new MidiMapping(mm.Controller, new PropertyParamTarget(source, property, mm.Min, mm.Max, mm.Name)));
        }
    }

    /// <summary>Stabiler Name eines Regler-Besitzers für gespeicherte MIDI-Zuordnungen.</summary>
    private string? KeyOf(object source) => source switch
    {
        _ when ReferenceEquals(source, audio) => "audio",
        _ when ReferenceEquals(source, synth) => "synth",
        _ when ReferenceEquals(source, scope) => "scope",
        _ when ReferenceEquals(source, timeline) => "timeline",
        _ when ReferenceEquals(source, scene) => "scene",
        _ when ReferenceEquals(source, modulation) => "modulation",
        LfoViewModel l => $"lfo:{l.Index}",
        MacroViewModel x => $"macro:{x.Index}",
        ModRouteViewModel r when modulation.Routes.IndexOf(r) is >= 0 and var i => $"route:{i}",
        ParamViewModel p => $"shape:{p.ShapeId:N}:{p.Key}",
        EffectParamViewModel e => $"effect:{e.EffectId:N}:{e.Descriptor.Key}",
        _ => null,
    };

    private object? Resolve(string key)
    {
        var parts = key.Split(':');
        int Index() => parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : -1;
        Guid Id() => parts.Length > 2 && Guid.TryParse(parts[1], out var g) ? g : Guid.Empty;
        switch (parts[0])
        {
            case "audio": return audio;
            case "synth": return synth;
            case "scope": return scope;
            case "timeline": return timeline;
            case "scene": return scene;
            case "modulation": return modulation;
            case "lfo": return Index() is var lfo && lfo >= 0 && lfo < modulation.Lfos.Count ? modulation.Lfos[lfo] : null;
            case "macro": return Index() is var mac && mac >= 0 && mac < modulation.Macros.Count ? modulation.Macros[mac] : null;
            case "route": return Index() is var r && r >= 0 && r < modulation.Routes.Count ? modulation.Routes[r] : null;
            case "shape" when parts.Length > 2:
                return scene.Shapes.FirstOrDefault(s => s.Model.Id == Id())?.Params.FirstOrDefault(p => p.Key == parts[2]);
            case "effect" when parts.Length > 2:
                var effectId = Id();
                return scene.Shapes.SelectMany(s => s.Effects.Effects).Concat(audio.MasterEffects.Effects)
                    .FirstOrDefault(e => e.Model.Id == effectId)?.Params.FirstOrDefault(p => p.Descriptor.Key == parts[2]);
            default: return null;
        }
    }
}
