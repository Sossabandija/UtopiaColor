using Godot;
using UtopiaSim;
using Expression = UtopiaSim.Expression;

namespace UtopiaViewer;

/// <summary>Ficha del ser seleccionado: quién es, qué está haciendo, sus genes y sus necesidades.</summary>
public partial class InspectorView : Control
{
    const int TextSize = 14;
    const float LineHeight = 18;
    const float BarHeight = 16;
    const float BarStep = 21;

    Simulation? sim;
    Creature? creature;

    internal void SetCreature(Simulation? s, Creature? c)
    {
        sim = s;
        creature = c;
        if (s != null && c != null)
        {
            bool seedsWorld = s.Species.Any(sp => sp.IsPlant && sp.Plant.Dispersal != null);
            int lines = c.IsPlant
                ? 3 + ShownGenes(s, c).Count() + (s.Config.World.Fertility != null ? 1 : 0) + (c.Def.Plant.Dispersal != null ? 1 : 0) + (c.Def.Plant.Dispersal?.SpecializeAt != null ? 1 : 0) + (HasToughSeeds(c) ? 1 : 0)
                  + (SpecializationMatters(c) ? 1 : 0) + (c.Def.Plant.Harvest != null ? 1 : 0)
                : 6 + ShownGenes(s, c).Count() + (c.Def.StageGeneIndex >= 0 ? 1 : 0) + (seedsWorld || c.Def.DietGeneIndex >= 0 ? 1 : 0);
            // Diploide: el alelo oculto de un gen de 3 o más esquinas va en su propia línea.
            if (c.Alleles != null) lines += ShownGenes(s, c).Count(g => g.Space is PolygonSpace { Sides: >= 3 });
            float height = 34 + lines * LineHeight + (c.IsPlant ? 0 : 6 + Need.Count * BarStep);
            CustomMinimumSize = new Vector2(400, height);
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (sim == null || creature == null) return;
        var c = creature;
        var font = Palette.Font;
        float width = Size.X;
        float y = 22;

        void Line(string text, Color? color = null)
        {
            DrawString(font, new Vector2(0, y), text, HorizontalAlignment.Left, width, TextSize, color ?? Palette.TextDim);
            y += LineHeight;
        }

        // Encabezado: color del ser + nombre.
        DrawRect(new Rect2(0, 5, 22, 22), Palette.ForCreature(c, Palette.ColorGene(sim)));
        DrawRect(new Rect2(0, 5, 22, 22), Palette.ForSpecies(c.Species), false, 2);
        string title = c.IsPlant ? $"Planta #{c.Id}" : c.Name;
        DrawString(font, new Vector2(30, y), title, HorizontalAlignment.Left, -1, 19, Colors.White);
        if (!c.IsPlant)
        {
            float tw = font.GetStringSize(title, HorizontalAlignment.Left, -1, 19).X;
            DrawString(font, new Vector2(38 + tw, y), $"{c.Def.Name} #{c.Id}", HorizontalAlignment.Left, -1, TextSize, Palette.ForSpecies(c.Species));
        }
        y += 26;

        double ticksPerDay = sim.Config.World.TicksPerDay;
        if (c.Dead) Line($"Murió: {DeathText(c.CauseOfDeath)}", Palette.Danger);
        else Line($"Edad {(sim.Tick - c.BirthTick) / ticksPerDay:0.00} días · generación {c.Generation} · hijos {c.Children}");
        // Epigenética de una generación: cuánto nació corrido hacia lo que comió su madre (a sus crías no se lo pasa).
        if (c.EpigeneticBase is { } inherited && c.Def.EpigeneticGeneIndex is >= 0 and var eg)
        {
            double shift = sim.Genes[eg].Space.Distance(inherited, c.Genes[eg]);
            Line($"Epigenética: nació con su {sim.Genes[eg].Name} corrido {shift:0.000} hacia lo que comió su madre (no lo hereda)", Palette.TextDim);
        }
        // Veda (oldPrey de quien la caza): joven, solo se la caza con la ventana normal; vieja, también con la ancha.
        var veda = sim.Species.FirstOrDefault(sp => sp.Config.OldPrey != null && sim.PreySpeciesOf(sp.Index).Contains(c.Species));
        if (!c.Dead && veda?.Config.OldPrey is { } old)
            Line(sim.AgeDays(c) < old.MinAgeDays
                ? $"Joven: en veda para {veda.Name} hasta los {old.MinAgeDays:0.##} días"
                : $"Fuera de veda: {veda.Name} puede cazarlo con su rango amplio", Palette.TextDim);
        Line(c.ParentA == null
            ? "Población inicial"
            : c.ParentB == null ? $"Madre: #{c.ParentA}" : $"Padres: #{c.ParentA} y #{c.ParentB}");

        if (c.IsPlant)
        {
            if (!c.Landed) Line("Semilla en vuelo");
            else if (!c.Dead && Simulation.IsSeedling(c))
                Line($"Brote, tamaño {c.PlantSize:0.00}: riesgo de morir {sim.SeedlingRiskPerDay(c):0.0}/día hasta {c.Def.Plant.Seedling!.UntilSize:0.0#}");
            else Line($"Tamaño {c.PlantSize:0.00} (suelta semilla al llegar a 1)");
            if (c.Landed && sim.Map.TileOf(c.X, c.Y) is var (tx, ty) && sim.SoilOf(tx, ty) is { } soil)
                Line($"Suelo {Palette.SoilName(soil)} (da {sim.SoilPlants(soil)}): ahora caben {sim.PlantCapacity(tx, ty)} en su casilla", Palette.TextDim);
            if (c.Def.Plant.Dispersal != null)
            {
                string origin = c.ParentA == null ? "" : $"Llegó {OriginText(c.Origin)} · ";
                Line($"{origin}frutos {c.Fruits} · abrojos {c.Burrs}");
                if (c.Def.Plant.Dispersal is { SpecializeAt: not null } dsp)
                {
                    // Con zona básica: qué modo usa y con cuánta intensidad (la que se aplica, elevada a exponent).
                    var (mode, strength) = sim.DispersalMode(c);
                    var names = sim.Genes[c.Def.DispersalGeneIndex].Config.VertexNames;
                    Line(mode < 0
                        ? "Dispersión: semilla básica (zona del centro)"
                        : $"Dispersión: {names?[mode] ?? $"esquina {mode + 1}"}, intensidad {100 * Math.Pow(strength, dsp.Exponent):0}%");
                }
                if (HasToughSeeds(c))
                    Line($"Sus semillas resisten un estómago: {100 * sim.SeedToughness(c):0}% + la dieta del que las come");
                if (SpecializationMatters(c) && c.Def.Plant.Dispersal is { } def)
                {
                    // Cuánto le cuesta al que se la quiere comer: ventana de tamaño y distancia de color (entera y frutos).
                    double spec = sim.Specialization(c);
                    var parts = new List<string>();
                    if (def.SpecializedDefense > 0) parts.Add($"ventana ×{1 - def.SpecializedDefense * spec:0.00}");
                    if (def.SpecializedColorNarrowing > 0) parts.Add($"color cuenta ×{1 + def.SpecializedColorNarrowing * spec:0.00}");
                    if (def.SpecializedFruitColorNarrowing > 0) parts.Add($"en frutos ×{1 + def.SpecializedFruitColorNarrowing * spec:0.00}");
                    Line($"Especialización {spec:0.00}: {string.Join(" · ", parts)}");
                }
            }
            if (c.Def.Plant.Harvest is { } harvest) Line(HarvestText(c, harvest));
        }
        else
        {
            Line($"Peso {c.Needs[Need.Food]:0.00} · comidas {c.Meals} · tragos {c.Drinks}");
            string status = sim.IsDigesting(c) ? $" · saciado {(c.DigestUntil - sim.Tick) / ticksPerDay * 24:0.0} h más"
                : sim.IsHuntCooldown(c) ? $" · cazó sin éxito, espera {(c.HuntCooldownUntil - sim.Tick) / ticksPerDay * 24:0.0} h"
                : "";
            if (sim.InRefugeZone(c)) status += " · en su refugio";
            if (c.DigTicks > 0)
                status += $" · cavando {100.0 * sim.DigProgress(c):0}%";
            if (c.TooCrowdedToBreed) status += " · demasiados rivales para criar";
            if (!c.Hibernating && c.Cave == null && !c.Domesticated && sim.HibernationTime(c.Species) &&
                c.Def.Config.Hibernation?.MinFood is { } minFood && c.Needs[Need.Food] < minFood)
                status += $" · con hambre para hibernar (necesita comida {minFood:0.00})";
            if (!c.Dead && sim.ColdFactor(c) is var cold and > 1) status += $" · con frío (hambre ×{cold:0.0})";
            if (!c.Dead) Line($"Ahora: {Doing(sim, c)}{status}", Colors.White);
            if (c.Def.Config.FoodMemory != null && c.FoodMemoryTick >= 0)
                Line($"Recuerda comida a {sim.Map.LoopDistance(c.X, c.Y, c.FoodMemory.X, c.FoodMemory.Y) / sim.Map.TileSize:0.0} casillas " +
                     $"(la vio hace {(sim.Tick - c.FoodMemoryTick) / ticksPerDay * 24:0.0} h)");
            if (c.Def.WanderGeneIndex >= 0)
            {
                var heading = c.Genes[c.Def.WanderGeneIndex];
                double degrees = (Math.Atan2(heading.Y, heading.X) * 180 / Math.PI + 360) % 360;
                Line($"Rumbo al deambular: {degrees:0}° · lo sigue {100 * heading.Length:0}% de las veces");
            }
            if (c.Def.StageGeneIndex >= 0) Line($"Prefiere presas en etapa {sim.PreferredStage(c):0.00} (0 = temprano, 1 = tardío)");
            bool seedsWorld = sim.Species.Any(sp => sp.IsPlant && sp.Plant.Dispersal != null);
            string carried = $"{c.SeedsInGut} semillas en el estómago · {c.BurrsCarried} abrojos";
            if (c.Def.DietGeneIndex >= 0) Line($"Dieta {sim.Diet(c):0.00} · {carried}");
            else if (seedsWorld) Line($"Lleva {carried}");
        }

        foreach (var g in ShownGenes(sim, c))
        {
            string value = ValueText(g, c.Genes[g.Index]);
            // Genética diploide: el alelo que no se expresa, el de las manchas (codominancia) o los dos que se promedian
            // (dominancia incompleta). Si los dos dominan igual, se expresa el punto medio.
            string? hidden = null;
            if (c.Alleles is { } al)
            {
                string Text(Vec2 v) => g.Space is DiskSpace ? $"tono {DiskSpace.Hue(v):0.00}" : ValueText(g, v);
                int h = c.HiddenAllele(g.Index);
                hidden = c.Averaged(g.Index) ? $"promedio de {Text(al[2 * g.Index].Value)} y {Text(al[2 * g.Index + 1].Value)}"
                    : h < 0 ? "los dos dominan igual"
                    : c.Expression == Expression.Codominance ? $"manchas: {Text(al[2 * g.Index + h].Value)}"
                    : $"oculto: {Text(al[2 * g.Index + h].Value)}";
            }
            bool mutates = c.Def.Mutation[g.Index] != null;
            bool longValue = g.Space is PolygonSpace { Sides: >= 3 }; // no cabe en una línea: el oculto va en la siguiente
            Line($"Gen {g.Name}: {value}{(hidden != null && !longValue ? $" · {hidden}" : "")}{(mutates ? "" : " (no muta)")}");
            if (hidden != null && longValue) Line($"    {hidden}");
        }

        if (c.IsPlant) return;

        y += 6;
        Line("Urgencia (barra larga = más urgente):");
        var caps = sim.Config.Needs.Caps;
        float barX = 112, barWidth = width - barX - 4;
        for (int i = 0; i < Need.Count; i++)
        {
            float top = y - 13;
            DrawString(font, new Vector2(0, top + 13), Palette.Capitalize(Need.Names[i]), HorizontalAlignment.Right, barX - 8, TextSize, Palette.TextDim);
            float available = (float)(1 - caps[i]) * barWidth;
            DrawRect(new Rect2(barX, top, available, BarHeight), new Color(0, 0, 0, 0.6f));
            float urgency = (float)Math.Clamp(1 - c.Needs[i], 0, 1) * barWidth;
            DrawRect(new Rect2(barX, top, Math.Min(urgency, available), BarHeight), Palette.Needs[i]);
            if (i == c.TopNeed && !c.Dead) DrawRect(new Rect2(barX - 2, top - 2, available + 4, BarHeight + 4), Colors.White, false, 2);
            y += BarStep;
        }
    }

    static string DeathText(DeathCause? cause) => cause switch
    {
        DeathCause.Eaten => "comido",
        DeathCause.Starved => "de hambre",
        DeathCause.Dehydrated => "de sed",
        DeathCause.Crowded => "sin espacio (su casilla estaba llena)",
        DeathCause.Seedling => "como brote, antes de establecerse",
        DeathCause.Drowned => "ahogada (la semilla cayó al agua)",
        DeathCause.Withered => "marchita (la estación dejó lugar para menos plantas en su casilla)",
        DeathCause.OldAge => "de vieja",
        DeathCause.Trampled => "pisada por un animal",
        DeathCause.Displaced => "como brote, una semilla le quitó el lugar",
        _ => "?",
    };

    /// <summary>Genes que importan para este ser: los que muta su especie o los que usa (color, etapa, dieta, dispersión).</summary>
    static IEnumerable<GeneDef> ShownGenes(Simulation sim, Creature c) => sim.Genes.Where(g =>
        c.Def.Mutation[g.Index] != null || g == sim.MatchGene || g.Index == c.Def.StageGeneIndex ||
        g.Index == c.Def.DietGeneIndex || g.Index == c.Def.DispersalGeneIndex);

    /// <summary>¿Cambia la especialización qué tan fácil es comérsela (specializedDefense o rango de color)?</summary>
    /// <summary>Su cosecha (plant.harvest): qué da y cuánto le falta.</summary>
    string HarvestText(Creature c, HarvestConfig harvest)
    {
        var kind = sim!.HarvestKindOf(c);
        string what = kind switch
        {
            HarvestKind.Strawberries => "frutillas",
            HarvestKind.Wheat => "trigo",
            HarvestKind.Vegetable => "hortaliza",
            _ => "",
        };
        if (kind == HarvestKind.None) return "Diente de león: no da cosecha";
        if (c.FirstSeedTick == long.MinValue) return $"Cosecha ({what}): cuando sea adulta (al soltar su primera semilla)";
        if (!sim.IsHarvestable(c))
        {
            double left = harvest.AfterAdultDays - (sim.Tick - c.FirstSeedTick) / sim.Config.World.TicksPerDay;
            return $"Cosecha ({what}): empieza en {left:0.0} días";
        }
        return sim.IsRipe(c) ? $"Cosecha ({what}): madura" : $"Cosecha ({what}): madura en {sim.DaysToRipe(c):0.0} días ({100 * sim.Ripeness(c):0}%)";
    }

    static bool SpecializationMatters(Creature c) => c.Def.Plant.Dispersal is { } d &&
        (d.SpecializedDefense > 0 || d.SpecializedColorNarrowing > 0 || d.SpecializedFruitColorNarrowing > 0);

    /// <summary>¿Tienen sus semillas una supervivencia base en los estómagos (minSeedSurvival o seedToughness)?</summary>
    static bool HasToughSeeds(Creature c) => c.Def.Plant.Dispersal?.Fruit is { } f && (f.MinSeedSurvival > 0 || f.SeedToughness > 0);

    static string OriginText(SeedOrigin origin) => origin switch
    {
        SeedOrigin.Wind => "con el viento",
        SeedOrigin.Gut => "en el estómago de un animal",
        SeedOrigin.Burr => "pegada a un animal (abrojo)",
        _ => "cayendo de su madre",
    };

    static string ValueText(GeneDef g, Vec2 v) => g.Space switch
    {
        DiskSpace => $"tono {DiskSpace.Hue(v):0.00} · saturación {DiskSpace.Saturation(v):0.00}",
        PolygonSpace { Sides: 2 } line => $"{line.LinePosition(v):0.00}",
        PolygonSpace polygon => string.Join(" / ", polygon.VertexWeights(v).Select((w, i) =>
            g.Config.VertexNames is { } names ? $"{names[i]} {w:0.00}" : w.ToString("0.00"))),
        _ => "",
    };

    static string Doing(Simulation sim, Creature c)
    {
        string den = c.Cave?.Kind switch { SleepPlace.Burrow => "una madriguera", SleepPlace.Bush => "un arbusto", _ => "su cueva" };
        if (c.Hibernating) return $"hiberna en {den}";
        if (c.TargetKind == TargetKind.Cave) return $"va a hibernar a {den}";
        if (c.TargetKind == TargetKind.Explore)
        {
            string where = c.Def.Config.Explore is { TowardEmpty: true } ? "se va a donde hay menos de los suyos" : "va de excursión";
            return $"{where} (le faltan {sim.Map.LoopDistance(c.X, c.Y, c.TargetPoint.X, c.TargetPoint.Y) / sim.Map.TileSize:0.0} casillas)";
        }
        double tiles = sim.Map.LoopDistance(c.X, c.Y, c.TargetPoint.X, c.TargetPoint.Y) / sim.Map.TileSize;
        // Día dilatado (dilatedHide): quieto en un arbusto, cada vez menos visible y menos atento.
        string clocks = sim.BushVisibility(c) < 1 || sim.BushAlertness(c) < 1
            ? $" (lo ven a {100 * sim.BushVisibility(c):0}%, vigila a {100 * sim.BushAlertness(c):0}%)" : "";
        if (c.HidingInBush) return c.BushSince >= 0 ? $"escondido en un arbusto{clocks}" : $"va a esconderse en un arbusto (le faltan {tiles:0.0} casillas)";
        if (c.PatrolBush != null && c.TargetKind == TargetKind.Bush) return $"va a revisar un arbusto (le faltan {tiles:0.0} casillas)";
        if (c.SleepPlace != SleepPlace.None)
        {
            string place = c.SleepPlace switch
            {
                SleepPlace.Bush => "en un arbusto",
                SleepPlace.Burrow => "en su madriguera",
                SleepPlace.Forest => "en el bosque",
                SleepPlace.Cave => "en su cueva",
                _ => "a la intemperie",
            };
            return c.Asleep ? $"duerme {place}{clocks}" : $"va a dormir {place}";
        }
        string target = c.TargetKind switch
        {
            TargetKind.Creature => $"{c.TargetCreature!.Def.Name} #{c.TargetCreature.Id}",
            TargetKind.Water => "agua",
            _ => "",
        };
        bool hasTarget = target.Length > 0;
        return c.TopNeed switch
        {
            Need.Food => hasTarget ? $"va a comerse a {target}" : "busca comida (deambula)",
            Need.Water => c.TargetKind != TargetKind.Water && sim.TimeDilation > 1 && c.Def.Config.DilatedPatrol is { Wander: true }
                ? "pasea (satisfecho)" // dilatedPatrol.wander: no tiene que ir a beber
                : "va a beber",
            Need.Mate => hasTarget ? $"busca pareja: {target}" : "busca pareja (deambula)",
            Need.Rest => "duerme",
            Need.Safety => c.FleeDigging ? "cava una madriguera para esconderse"
                : c.Burrow != null ? (sim.InBurrow(c) ? "escondido en su madriguera" : "huye a su madriguera")
                : c.CoverPlant != null ? (sim.InCover(c) ? $"escondido en la planta #{c.CoverPlant.Id}" : $"corre a esconderse en la planta #{c.CoverPlant.Id}")
                : c.TargetKind == TargetKind.Refuge ? "huye a su refugio"
                : c.TargetKind == TargetKind.Player ? "huye del jugador"
                : hasTarget ? $"huye de {target}" : "huye",
            Need.Care => hasTarget ? $"cuida a su cría {target}" : "cuida a su cría",
            _ => "recién nacido",
        };
    }
}
