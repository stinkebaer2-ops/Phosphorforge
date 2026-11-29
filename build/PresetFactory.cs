#:project ../src/PhosphorForge.Core/PhosphorForge.Core.csproj
#:property PublishAot=false
#:property TreatWarningsAsErrors=false

// Erzeugt die mitgelieferten Presets (presets/*.pfpreset) und Demo-Projekte (demos/*.pfproj).
// Aufruf aus dem Repository-Wurzelordner:  dotnet run build/PresetFactory.cs
// Die Dateien werden eingecheckt; dieses Skript macht sie nachvollziehbar und reproduzierbar.
using PhosphorForge.Core.Effects;
using PhosphorForge.Core.Formulas;
using PhosphorForge.Core.Modulation;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Timeline;

var root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
var presetDir = Path.Combine(root, "presets");
var demoDir = Path.Combine(root, "demos");
Directory.CreateDirectory(presetDir);
Directory.CreateDirectory(demoDir);
foreach (var old in Directory.GetFiles(presetDir, "*.pfpreset").Concat(Directory.GetFiles(demoDir, "*.pfproj")))
{
    File.Delete(old);
}

var presets = new List<(string File, PresetDocument Preset)>();

void Preset(string file, string name, string category, string description, string[] tags, ProjectDocument doc)
{
    doc.Name = name;
    doc.Scene.Name = name;
    presets.Add((file, new PresetDocument
    {
        Kind = PresetKind.Scene,
        Name = name,
        Category = category,
        Description = description,
        Tags = [.. tags],
        Author = "PhosphorForge",
        Project = doc,
    }));
}

// ---------- Geometrie ----------
{
    var heart = S("heart", "Herz", ("radius", 0.85));
    var doc = Doc(95, "neon", heart);
    Lfo(doc, 0, LfoShape.Sine, 1.1);
    Route(doc, ModSource.Lfo1, EngineModTarget.Size, 0.14);
    Route(doc, ModSource.Lfo1, EngineModTarget.Volume, 0.1);
    doc.Look.Glow = 1.1;
    Preset("01-pulsierendes-herz", "Pulsierendes Herz", "Animation", "Ein Herz, das im Takt eines LFOs pocht – Größe und Lautstärke atmen mit.", ["Herz", "LFO", "Puls"], doc);
}
{
    var star = S("star", "Zacken", ("points", 5), ("inner", 0.45), ("radius", 0.2));
    star.Effects.Add(E("kaleido", ("copies", 6), ("mirror", 1), ("offset", 0.55)));
    star.Effects.Add(E("spin", ("speed", 24)));
    var core = S("polygon", "Kern", ("sides", 6), ("radius", 0.16));
    core.Effects.Add(E("spin", ("speed", -40)));
    var doc = Doc(70, "white", star, core);
    Preset("02-kaleidoskop-stern", "Kaleidoskop-Stern", "Geometrie", "Ein Stern, sechsfach gespiegelt und gedreht, mit gegenläufigem Kern.", ["Stern", "Kaleidoskop", "Symmetrie"], doc);
}
{
    var arm = S("line", "Arm", ("x1", 0), ("y1", 0.12), ("x2", 0), ("y2", 0.88));
    arm.Effects.Add(E("kaleido", ("copies", 6), ("mirror", 1), ("offset", 0.55)));
    var branchA = S("line", "Zweig außen", ("x1", 0), ("y1", 0.62), ("x2", 0.2), ("y2", 0.8));
    branchA.Effects.Add(E("kaleido", ("copies", 6), ("mirror", 1), ("offset", 0)));
    var branchB = S("line", "Zweig innen", ("x1", 0), ("y1", 0.36), ("x2", 0.14), ("y2", 0.5));
    branchB.Effects.Add(E("kaleido", ("copies", 6), ("mirror", 1), ("offset", 0)));
    var hex = S("polygon", "Mitte", ("sides", 6), ("radius", 0.13), (CommonParams.Rotation, 30));
    var doc = Doc(62, "white", arm, branchA, branchB, hex);
    Lfo(doc, 0, LfoShape.Sine, 0.08);
    Route(doc, ModSource.Lfo1, EngineModTarget.Rotation, 0.17);
    doc.Look.PersistenceMs = 90;
    Preset("03-schneeflocke", "Schneeflocke", "Geometrie", "Sechsstrahliger Eiskristall aus gespiegelten Linien, der sich langsam dreht.", ["Winter", "Kristall", "Symmetrie"], doc);
}
{
    var liss = S("lissajous", "Blüte", ("a", 5), ("b", 4), ("phase", 90), ("radius", 0.85));
    var rose = S("rose", "Stempel", ("n", 7), ("d", 3), ("radius", 0.28));
    rose.Effects.Add(E("spin", ("speed", -30)));
    var doc = Doc(75, "amber", liss, rose);
    Lfo(doc, 0, LfoShape.Triangle, 0.05);
    ShapeRoute(doc, ModSource.Lfo1, liss, "phase", 0.25);
    Lfo(doc, 1, LfoShape.Sine, 0.13);
    ShapeRoute(doc, ModSource.Lfo2, rose, CommonParams.ScaleX, 0.15);
    ShapeRoute(doc, ModSource.Lfo2, rose, CommonParams.ScaleY, 0.15);
    Preset("04-lissajous-blume", "Lissajous-Blume", "Geometrie", "Eine Lissajous-Figur 5:4 als Blüte, deren Phase langsam wandert, mit einer Rosenkurve als Stempel.", ["Lissajous", "Rose", "Blume"], doc);
}
{
    var spiro = S("hypotrochoid", "Galaxie", ("R", 11), ("r", 7), ("d", 1.9), ("radius", 0.8));
    spiro.Effects.Add(E("twist", ("amount", 120), ("speed", 0.4)));
    spiro.Effects.Add(E("spin", ("speed", 12)));
    var doc = Doc(68, "blue", spiro);
    doc.Look.Glow = 1.2;
    doc.Look.PersistenceMs = 120;
    Lfo(doc, 0, LfoShape.Sine, 0.07);
    ShapeRoute(doc, ModSource.Lfo1, spiro, "d", 0.08);
    Preset("05-spirograph-galaxie", "Spirograph-Galaxie", "Geometrie", "Ein Spirograph mit Wirbel – die Arme drehen sich wie eine Spiralgalaxie.", ["Spirograph", "Galaxie", "Wirbel"], doc);
}
{
    var spiral = S("spiral", "Spirale", ("turns", 9), ("inner", 0.02), ("radius", 0.92), ("pingpong", 1));
    spiral.Effects.Add(E("twist", ("amount", 220), ("speed", 1.2)));
    spiral.Effects.Add(E("spin", ("speed", -45)));
    var doc = Doc(58, "p31", spiral);
    Lfo(doc, 0, LfoShape.SawUp, 0.25, bipolar: false);
    Route(doc, ModSource.Lfo1, EngineModTarget.Scale, 0.35);
    doc.Look.PersistenceMs = 140;
    Preset("06-spirale-ins-unendliche", "Spirale ins Unendliche", "Animation", "Eine Spirale, die sich immer weiter in sich hineindreht und dabei wächst.", ["Spirale", "Hypnose", "Zoom"], doc);
}
{
    // Kreis → Quadrat → Dreieck: Radius in Polarform, zwischen den Formen überblendet (9 s pro Umlauf).
    const string ph = "(frac(time/9)*3)";
    const string sq = "(cos(pi/4)/cos(mod(tau*t + tau - pi/4, tau/4) - pi/4))";
    const string tr = "(cos(pi/3)/cos(mod(tau*t + tau - pi/2, tau/3) - pi/3))";
    var r = $"if({ph} < 1, lerp(1, {sq}, {ph}), if({ph} < 2, lerp({sq}, {tr}, {ph} - 1), lerp({tr}, 1, {ph} - 2)))";
    var morph = F("Morph", $"0.8*{r}*cos(tau*t)", $"0.8*{r}*sin(tau*t)", resolution: 1536, closed: true);
    var doc = Doc(100, "p31", morph);
    Preset("07-morph-kreis-quadrat-dreieck", "Morph: Kreis → Quadrat → Dreieck", "Formeln", "Eine Formel überblendet fließend zwischen Kreis, Quadrat und Dreieck – der Klang wird dabei immer obertonreicher.", ["Morph", "Formel", "Grundformen"], doc);
}
{
    // Tunnel: 8 Ringe, die mit Perspektive auf den Betrachter zukommen.
    const string z = "frac(floor(t*8)/8 + time*0.22)";
    var rr = $"(0.04 + 0.96*pow({z}, 2))";
    var x = $"{rr}*cos(tau*frac(t*8)) + 0.18*(1 - {z})*sin(time*0.7)";
    var y = $"{rr}*sin(tau*frac(t*8)) + 0.14*(1 - {z})*cos(time*0.53)";
    var tunnel = F("Tunnel", x, y, resolution: 2048, closed: false);
    var doc = Doc(55, "blue", tunnel);
    doc.Look.PersistenceMs = 45;
    Preset("08-tunnel", "Tunnel", "Formeln", "Acht Kreise fliegen mit Perspektive auf dich zu – ein endloser Flug durch einen Tunnel.", ["Tunnel", "Perspektive", "Formel"], doc);
}
{
    const string phase = "(tau*2*(-0.9 + 1.8*{0} + 0.9)/1.8 + time*1.6)";
    string Ph(string u) => string.Format(System.Globalization.CultureInfo.InvariantCulture, phase, u);
    var ua = "(2*t)";
    var ub = "(1 - (2*t - 1))";
    var x = $"if(t < 0.5, 0.36*sin({Ph(ua)}), 0.36*sin({Ph(ub)} + pi))";
    var y = $"if(t < 0.5, -0.9 + 1.8*{ua}, -0.9 + 1.8*{ub})";
    var strands = F("Stränge", x, y, resolution: 1536, closed: false);
    // Sprossen: 12 Querverbindungen zwischen beiden Strängen.
    var uy = "((floor(t*12) + 0.5)/12)";
    var w = "if(frac(t*12) < 0.5, frac(t*12)*2, 2 - frac(t*12)*2)";
    var rx = $"0.36*sin({Ph(uy)})*(1 - 2*{w})";
    var ry = $"-0.9 + 1.8*{uy}";
    var rungs = F("Sprossen", rx, ry, resolution: 768, closed: false);
    rungs.Set(CommonParams.Weight, 0.6);
    var doc = Doc(60, "custom", strands, rungs);
    doc.Look.CustomColor = "#3CE6FF";
    Preset("09-dna-helix", "DNA-Helix", "Formeln", "Zwei verdrehte Stränge mit Sprossen – eine rotierende Doppelhelix.", ["DNA", "Helix", "Wissenschaft"], doc);
}
{
    var x = "0.8*sin(tau*t*3 + 2*sin(time*0.7))*cos(tau*t + time*0.3)";
    var y = "0.8*cos(tau*t*5 + 1.5*cos(time*0.5))*sin(tau*t*2 + time*0.2 + lfo1)";
    var plasma = F("Plasma", x, y, resolution: 2048, closed: true);
    var doc = Doc(85, "neon", plasma);
    Lfo(doc, 0, LfoShape.SmoothRandom, 0.3);
    doc.Look.Glow = 1.3;
    Preset("10-plasma-formel", "Plasma-Formel", "Formeln", "Verschachtelte Sinusschwingungen, die sich ständig verformen – nie zweimal gleich.", ["Plasma", "Formel", "Chaos"], doc);
}
{
    // Uhr: Zifferblatt mit 12 Kerben und drei Zeigern; „clock“ ist die Ortszeit in Sekunden.
    var face = F("Zifferblatt", "(0.9 - 0.1*max(0, 1 - abs(frac(t*12 + 0.5) - 0.5)*30))*sin(tau*t)", "(0.9 - 0.1*max(0, 1 - abs(frac(t*12 + 0.5) - 0.5)*30))*cos(tau*t)", resolution: 1024, closed: true);
    var hour = F("Stundenzeiger", "0.45*t*sin(tau*frac(clock/43200))", "0.45*t*cos(tau*frac(clock/43200))", resolution: 64, closed: true);
    var minute = F("Minutenzeiger", "0.68*t*sin(tau*frac(clock/3600))", "0.68*t*cos(tau*frac(clock/3600))", resolution: 64, closed: true);
    var second = F("Sekundenzeiger", "0.8*t*sin(tau*frac(floor(clock)/60))", "0.8*t*cos(tau*frac(floor(clock)/60))", resolution: 64, closed: true);
    hour.Set(CommonParams.Weight, 0.35);
    minute.Set(CommonParams.Weight, 0.4);
    second.Set(CommonParams.Weight, 0.35);
    var doc = Doc(60, "amber", face, hour, minute, second);
    Preset("11-uhr", "Uhr mit echter Uhrzeit", "Animation", "Eine analoge Uhr, die die Uhrzeit deines Computers zeigt – mit tickendem Sekundenzeiger.", ["Uhr", "Zeit", "Formel"], doc);
}
{
    const string u = "if(mod(floor(t*5), 2) < 1, frac(t*5), 1 - frac(t*5))";
    var x = $"-0.92 + 1.84*{u}";
    var y = $"-0.62 + 0.3*floor(t*5) + 0.07*sin(tau*(1.5*{u} + time*0.25*(floor(t*5) + 1))) + 0.035*sin(tau*(3.3*{u} - time*0.45))";
    var ocean = F("Wellen", x, y, resolution: 2048, closed: false);
    ocean.Effects.Add(E("wave", ("amount", 0.03), ("frequency", 2), ("speed", 0.6), ("axis", 1)));
    var doc = Doc(64, "blue", ocean);
    doc.Look.PersistenceMs = 80;
    Preset("12-wellen-ozean", "Wellen-Ozean", "Animation", "Fünf Wellenzüge übereinander, jeder mit eigenem Tempo – ein ruhiges Meer.", ["Wasser", "Wellen", "Ruhig"], doc);
}

// ---------- 3D ----------
{
    var cube = S("mesh", "Würfel", ("model", 0), ("size", 0.72), ("spinX", 23), ("spinY", 47), ("spinZ", 9), ("perspective", 0.42));
    var doc = Doc(80, "p31", cube);
    Preset("13-rotierender-wuerfel", "Rotierender Würfel", "3D", "Ein Drahtgitter-Würfel mit Perspektive, der sich um alle drei Achsen dreht.", ["Würfel", "3D", "Klassiker"], doc);
}
{
    var torus = S("mesh", "Torus", ("model", 6), ("size", 0.7), ("rotX", 60), ("spinX", 18), ("spinY", 26), ("perspective", 0.3));
    var doc = Doc(64, "blue", torus);
    Lfo(doc, 0, LfoShape.Sine, 0.22);
    Route(doc, ModSource.Lfo1, EngineModTarget.Size, 0.18);
    Lfo(doc, 1, LfoShape.Sine, 0.11);
    Route(doc, ModSource.Lfo2, EngineModTarget.Volume, 0.15);
    doc.Look.PersistenceMs = 100;
    Preset("14-atmender-torus", "Atmender Torus", "3D", "Ein Torus, der sich langsam dreht und dabei ruhig ein- und ausatmet.", ["Torus", "3D", "Ruhig"], doc);
}
{
    var planet = S("mesh", "Planet", ("model", 5), ("size", 0.52), ("rotX", 15), ("spinY", 28), ("perspective", 0.25));
    var ring = S("ellipse", "Ring", ("radiusX", 0.95), ("radiusY", 0.2), (CommonParams.Rotation, -16));
    ring.Set(CommonParams.Weight, 0.5);
    var moon = S("circle", "Mond", ("radius", 0.06));
    moon.Set(CommonParams.Weight, 0.15);
    var doc = Doc(58, "white", planet, ring, moon);
    Lfo(doc, 0, LfoShape.Sine, 0.12);
    Lfo(doc, 1, LfoShape.Sine, 0.12, phase: 0.25);
    ShapeRoute(doc, ModSource.Lfo1, moon, CommonParams.PosX, 0.4);
    ShapeRoute(doc, ModSource.Lfo2, moon, CommonParams.PosY, 0.12);
    Preset("15-drahtgitter-planet", "Drahtgitter-Planet", "3D", "Eine Drahtgitter-Kugel mit schrägem Ring und einem kreisenden Mond.", ["Planet", "3D", "Weltraum"], doc);
}

// ---------- Text ----------
{
    var text = S("text", "Laufschrift", ("size", 0.45), ("marquee", 1), ("marqueeSpeed", 2.2), ("marqueeWidth", 1.8));
    text.SetText("text", "PHOSPHORFORGE * OSZILLOSKOP-MUSIK *");
    var doc = Doc(42, "neon", text);
    doc.Look.Glow = 1.4;
    doc.Look.BeamWidth = 2.6;
    Preset("16-neon-laufschrift", "Neon-Text-Laufschrift", "Text", "Leuchtende Laufschrift wie eine Neonreklame. Text im Inspector ändern.", ["Text", "Neon", "Laufschrift"], doc);
}
{
    var text = S("text", "Hello World", ("size", 0.42), ("lineSpacing", 1.5));
    text.SetText("text", "HELLO\\nWORLD");
    text.Effects.Add(E("wave", ("amount", 0.025), ("frequency", 1.5), ("speed", 1), ("axis", 1)));
    var doc = Doc(48, "p31", text);
    Preset("17-hello-world", "„Hello World“-Text", "Text", "Der Klassiker als zweizeiliger Text, sanft gewellt.", ["Text", "Klassiker"], doc);
}
{
    var logo = S("text", "Logo", ("size", 0.5), ("letterSpacing", 0.08));
    logo.SetText("text", "GLITCH");
    logo.Effects.Add(E("quantize", ("steps", 56), ("mix", 0.7)));
    logo.Effects.Add(E("jitter", ("amount", 0.012)));
    var frame = S("rectangle", "Rahmen", ("width", 1.9), ("height", 0.75));
    frame.Effects.Add(E("quantize", ("steps", 28), ("mix", 1)));
    frame.Set(CommonParams.Weight, 0.5);
    var doc = Doc(46, "custom", logo, frame);
    doc.Look.CustomColor = "#FF3C5A";
    Lfo(doc, 0, LfoShape.SampleHold, 7);
    Lfo(doc, 1, LfoShape.SampleHold, 3.3);
    ShapeRoute(doc, ModSource.Lfo1, logo, CommonParams.PosX, 0.025);
    ShapeRoute(doc, ModSource.Lfo2, logo, CommonParams.ScaleY, 0.12);
    Route(doc, ModSource.Lfo2, EngineModTarget.OffsetY, 0.02);
    Preset("18-glitch-bitcrush-logo", "Glitch-Bitcrush-Logo", "Text", "Ein Schriftzug, grob gerastert und zufällig verrutscht – digitaler Glitch-Look mit rauem Klang.", ["Glitch", "Bitcrush", "Logo"], doc);
}

// ---------- Klang ----------
{
    var rose = S("rose", "Drone", ("n", 3), ("d", 1), ("radius", 0.88));
    rose.Effects.Add(E("saturate", ("drive", 3.5), ("mode", 0)));
    var doc = Doc(55, "amber", rose);
    doc.Synth.Unison = 2;
    doc.Synth.UnisonDetune = 7;
    doc.MasterEffects.Add(E("lowpass", ("cutoff", 2200), ("poles", 1)));
    Lfo(doc, 0, LfoShape.Sine, 0.04);
    Route(doc, ModSource.Lfo1, EngineModTarget.Rotation, 0.25);
    Lfo(doc, 1, LfoShape.Triangle, 0.09);
    ShapeRoute(doc, ModSource.Lfo2, rose, CommonParams.ScaleX, 0.1);
    Preset("19-bass-drone", "Bass-Drone", "Klang", "Tiefer, warmer Dauerton (55 Hz) mit sanfter Sättigung – eine dreiblättrige Rose, die langsam kreist.", ["Bass", "Drone", "Ambient"], doc);
}
{
    var big = S("star", "Stern", ("points", 5), ("inner", 0.42), ("radius", 0.62), (CommonParams.PosX, -0.25));
    big.Effects.Add(E("spin", ("speed", 30)));
    var small = S("star", "Sternchen", ("points", 7), ("inner", 0.5), ("radius", 0.26), (CommonParams.PosX, 0.55), (CommonParams.PosY, 0.4));
    small.Effects.Add(E("spin", ("speed", -60)));
    var doc = Doc(110, "p31", big, small);
    // Zwei Rechteck-LFOs (unipolar) auf die Tonhöhe: Grundton, Quinte, Oktave, Oktave + Quinte.
    Lfo(doc, 0, LfoShape.Square, 4, bipolar: false);
    Lfo(doc, 1, LfoShape.Square, 2, bipolar: false);
    Route(doc, ModSource.Lfo1, EngineModTarget.Pitch, 7.0 / 24);
    Route(doc, ModSource.Lfo2, EngineModTarget.Pitch, 12.0 / 24);
    Preset("20-arpeggio-sterne", "Arpeggio-Sterne", "Klang", "Zwei Sterne, deren Tonhöhe ein Arpeggio spielt (Grundton, Quinte, Oktave) und die sich gegenläufig drehen.", ["Arpeggio", "Stern", "Melodie"], doc);
}

foreach (var (file, preset) in presets)
{
    Validate(preset.Project!);
    PresetSerializer.SaveFile(preset, Path.Combine(presetDir, file + PresetSerializer.Extension));
}

// ---------- Demo-Projekte ----------
{
    var star = S("star", "Stern", ("points", 5), ("inner", 0.4), ("radius", 0.75));
    star.Effects.Add(E("spin", ("speed", 20)));
    var ring = S("polygon", "Ring", ("sides", 12), ("radius", 0.92));
    ring.Set(CommonParams.Weight, 0.6);
    var doc = Doc(110, "p31", star, ring);
    doc.Name = "Sternenmelodie";
    doc.Synth.VoiceLimit = 1; // einstimmig: überlappende Stimmen würden das Bild vermischen
    doc.Scene.Name = "Sternenmelodie";
    Notes(doc, 100, [Mel(0, 1, 60), Mel(1, 1, 64), Mel(2, 1, 67), Mel(3, 1, 72), Mel(4, 2, 71), Mel(6, 2, 67),
        Mel(8, 1, 65), Mel(9, 1, 69), Mel(10, 1, 72), Mel(11, 1, 77), Mel(12, 3, 76), Mel(15, 1, 74)]);
    Repeat(doc, 16, 16);
    Lane(doc, AutomationTargetKind.ShapeParam, star, "points", [(0, Norm("star", "points", 5)), (8, Norm("star", "points", 9)), (16, Norm("star", "points", 5)), (24, Norm("star", "points", 12)), (31.9, Norm("star", "points", 5))]);
    Lane(doc, AutomationTargetKind.ShapeParam, star, "inner", [(0, Norm("star", "inner", 0.4)), (16, Norm("star", "inner", 0.2)), (32, Norm("star", "inner", 0.4))]);
    Validate(doc);
    ProjectSerializer.SaveFile(doc, Path.Combine(demoDir, "Demo 1 – Sternenmelodie.pfproj"));
}
{
    const string z = "frac(floor(t*8)/8 + time*0.22)";
    var rr = $"(0.04 + 0.96*pow({z}, 2))";
    var tunnel = F("Tunnel", $"{rr}*cos(tau*frac(t*8)) + 0.18*(1 - {z})*sin(time*0.7)", $"{rr}*sin(tau*frac(t*8)) + 0.14*(1 - {z})*cos(time*0.53)", resolution: 2048, closed: false);
    var doc = Doc(55, "blue", tunnel);
    doc.Name = "Tunnelfahrt";
    doc.Scene.Name = "Tunnelfahrt";
    doc.Synth.ReleaseMs = 600;
    doc.Synth.GlideMs = 60;
    Macro(doc, 0, "Drehung", 0.5);
    Route(doc, ModSource.Macro1, EngineModTarget.Rotation, 1);
    Notes(doc, 90, [Mel(0, 4, 33), Mel(4, 4, 36), Mel(8, 4, 31), Mel(12, 4, 38)]);
    Repeat(doc, 16, 16);
    Lane(doc, AutomationTargetKind.Size, null, null, [(0, 0.45), (8, 0.9), (16, 0.6), (24, 1), (32, 0.45)], AutomationCurve.Ease);
    Lane(doc, AutomationTargetKind.Macro, null, null, [(0, 0.5), (16, 0.75), (32, 0.25)], AutomationCurve.Ease, index: 0);
    Validate(doc);
    ProjectSerializer.SaveFile(doc, Path.Combine(demoDir, "Demo 2 – Tunnelfahrt.pfproj"));
}
{
    var text = S("text", "Schrift", ("size", 0.4), (CommonParams.PosY, 0.42));
    text.SetText("text", "HALLO");
    var heart = S("heart", "Herz", ("radius", 0.42), (CommonParams.PosY, -0.35));
    heart.Set(CommonParams.Weight, 0.6);
    var doc = Doc(70, "neon", text, heart);
    doc.Name = "Hallo Welt";
    doc.Synth.TimeSlice = true; // Akkord: Stimmen abwechselnd zeichnen statt summieren
    doc.Scene.Name = "Hallo Welt";
    doc.Synth.AttackMs = 20;
    doc.Synth.ReleaseMs = 500;
    Lfo(doc, 0, LfoShape.Sine, 1.6);
    ShapeRoute(doc, ModSource.Lfo1, heart, CommonParams.ScaleX, 0.08);
    ShapeRoute(doc, ModSource.Lfo1, heart, CommonParams.ScaleY, 0.08);
    // Akkordfolge in tiefer Lage (Text braucht lange Pfade = tiefe Töne).
    var chords = new (double Beat, int[] Notes)[] { (0, [45, 52]), (4, [41, 48]), (8, [43, 50]), (12, [40, 47]) };
    var notes = new List<NoteEvent>();
    foreach (var (beat, ns) in chords)
    {
        notes.AddRange(ns.Select(n => Mel(beat, 3.8, n)));
    }

    Notes(doc, 120, [.. notes]);
    Repeat(doc, 16, 16);
    // Schrift wird „geschrieben“: Zeichnen bis 0 → 1 in den ersten 4 Takten.
    Lane(doc, AutomationTargetKind.ShapeParam, text, CommonParams.TraceEnd, [(0, 0), (8, 1), (28, 1), (32, 0)]);
    Validate(doc);
    ProjectSerializer.SaveFile(doc, Path.Combine(demoDir, "Demo 3 – Hallo Welt.pfproj"));
}

Console.WriteLine($"{presets.Count} Presets nach {presetDir}, 3 Demos nach {demoDir}");

// ---------- Hilfsfunktionen ----------
static ShapeDefinition S(string type, string name, params (string Key, double Value)[] values)
{
    var s = ShapeRegistry.Create(type, name);
    foreach (var (k, v) in values)
    {
        s.Set(k, v);
    }

    return s;
}

static ShapeDefinition F(string name, string x, string y, int resolution, bool closed)
{
    var s = S("formula", name, ("resolution", resolution), ("closed", closed ? 1 : 0));
    s.SetText(FormulaShapeType.XKey, x);
    s.SetText(FormulaShapeType.YKey, y);
    return s;
}

static EffectDefinition E(string type, params (string Key, double Value)[] values)
{
    var e = new EffectDefinition { TypeId = type };
    foreach (var (k, v) in values)
    {
        e.Set(k, v);
    }

    return e;
}

static ProjectDocument Doc(double frequency, string look, params ShapeDefinition[] shapes)
{
    var doc = new ProjectDocument();
    doc.Scene.Shapes.AddRange(shapes);
    doc.Signal.Frequency = frequency;
    doc.Signal.ShapeSize = 0.8;
    doc.Signal.Volume = 0.5;
    doc.Look.LookId = look;
    for (var i = 0; i < 4; i++)
    {
        doc.Modulation.Lfos.Add(new LfoSettings { Shape = LfoShape.Sine, Rate = 1, Bipolar = true });
    }

    for (var i = 0; i < 8; i++)
    {
        doc.Modulation.Macros.Add(new MacroSettings { Name = $"Makro {i + 1}", Value = 0 });
    }

    return doc;
}

static void Lfo(ProjectDocument doc, int index, LfoShape shape, double rate, bool bipolar = true, double phase = 0) =>
    doc.Modulation.Lfos[index] = new LfoSettings { Shape = shape, Rate = rate, Bipolar = bipolar, Phase = phase };

static void Macro(ProjectDocument doc, int index, string name, double value) =>
    doc.Modulation.Macros[index] = new MacroSettings { Name = name, Value = value };

static void Route(ProjectDocument doc, ModSource source, EngineModTarget target, double amount) =>
    doc.Modulation.Routes.Add(new RouteSettings { Source = source, Engine = target, Amount = amount });

static void ShapeRoute(ProjectDocument doc, ModSource source, ShapeDefinition shape, string key, double amount) =>
    doc.Modulation.Routes.Add(new RouteSettings { Source = source, ShapeId = shape.Id, Key = key, Amount = amount });

static NoteEvent Mel(double start, double length, int note) => new() { Start = start, Length = length * 0.95, Note = note, Velocity = 0.8 };

static void Notes(ProjectDocument doc, double bpm, NoteEvent[] notes)
{
    doc.Synth.Drone = false;
    doc.Timeline.Bpm = bpm;
    doc.Timeline.Notes.AddRange(notes);
    doc.Timeline.LengthBeats = 32;
    doc.Timeline.LoopEnabled = true;
    doc.Timeline.LoopStart = 0;
    doc.Timeline.LoopEnd = 32;
}

static void Repeat(ProjectDocument doc, double from, double offset)
{
    var copy = doc.Timeline.Notes.Where(n => n.Start < from).Select(n => new NoteEvent { Start = n.Start + offset, Length = n.Length, Note = n.Note, Velocity = n.Velocity }).ToList();
    doc.Timeline.Notes.AddRange(copy);
}

static double Norm(string type, string key, double value)
{
    var d = ShapeRegistry.FindParam(type, key)!;
    return (value - d.Min) / (d.Max - d.Min);
}

static void Lane(ProjectDocument doc, AutomationTargetKind kind, ShapeDefinition? shape, string? key, (double Beat, double Value)[] points, AutomationCurve curve = AutomationCurve.Linear, int index = 0)
{
    var lane = new AutomationLane { Kind = kind, ShapeId = shape?.Id ?? Guid.Empty, Key = key, Index = index };
    lane.Points.AddRange(points.Select(p => new AutomationPoint { Beat = p.Beat, Value = p.Value, Curve = curve }));
    doc.Timeline.Lanes.Add(lane);
}

static void Validate(ProjectDocument doc)
{
    foreach (var s in doc.Scene.Shapes.Where(s => s.TypeId == "formula"))
    {
        foreach (var key in new[] { FormulaShapeType.XKey, FormulaShapeType.YKey })
        {
            var result = FormulaCompiler.Compile(s.GetText(key));
            if (result.Error is { } error)
            {
                throw new InvalidOperationException($"{doc.Name}/{s.Name}.{key}: {error}\n{s.GetText(key)}");
            }
        }
    }
}
