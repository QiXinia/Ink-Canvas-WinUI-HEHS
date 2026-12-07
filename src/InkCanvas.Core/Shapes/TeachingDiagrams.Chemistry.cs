using System.Numerics;

namespace InkCanvas.Core.Shapes;

public static partial class TeachingDiagrams
{
    private static void DrawExtendedChemistry(Drawing d, ShapeKind kind)
    {
        switch (kind)
        {
            case ShapeKind.WatchGlass:
                d.Arc(new(.5f, .36f), .42f, .11f);
                d.Arc(new(.5f, .36f), .42f, .29f, 0, MathF.PI);
                break;
            case ShapeKind.EvaporatingDish:
                d.Arc(new(.5f, .28f), .38f, .10f);
                d.Arc(new(.5f, .28f), .38f, .48f, 0, MathF.PI);
                d.Poly((.78f, .21f), (.91f, .18f), (.84f, .33f));
                break;
            case ShapeKind.Crucible:
                d.Poly((.18f, .24f), (.32f, .83f), (.68f, .83f), (.82f, .24f));
                d.Arc(new(.5f, .24f), .32f, .08f);
                d.Poly((.18f, .18f), (.36f, .13f), (.44f, .13f), (.44f, .07f), (.56f, .07f), (.56f, .13f), (.64f, .13f), (.82f, .18f));
                break;
            case ShapeKind.GlassRod:
                d.Poly((.15f, .82f), (.80f, .13f), (.85f, .18f), (.20f, .87f), (.15f, .82f));
                break;
            case ShapeKind.ReagentBottle:
                d.Poly((.36f, .21f), (.36f, .33f), (.23f, .43f), (.23f, .88f), (.77f, .88f), (.77f, .43f), (.64f, .33f), (.64f, .21f));
                d.Rectangle(.34f, .10f, .66f, .21f);
                d.Rectangle(.32f, .51f, .68f, .70f);
                break;
            case ShapeKind.PetriDish:
                d.Arc(new(.5f, .36f), .42f, .14f);
                d.Line(.08f, .36f, .08f, .58f);
                d.Line(.92f, .36f, .92f, .58f);
                d.Arc(new(.5f, .58f), .42f, .14f, 0, MathF.PI);
                break;
            case ShapeKind.MortarPestle:
                d.Arc(new(.44f, .43f), .35f, .10f);
                d.Arc(new(.44f, .43f), .35f, .34f, 0, MathF.PI);
                d.Line(.25f, .80f, .63f, .80f);
                d.Poly((.43f, .48f), (.74f, .10f), (.84f, .17f), (.53f, .55f), (.43f, .48f));
                break;
            case ShapeKind.Dropper:
                d.Arc(new(.5f, .23f), .14f, .17f);
                d.Poly((.42f, .37f), (.42f, .66f), (.49f, .91f), (.51f, .91f), (.58f, .66f), (.58f, .37f));
                break;
            case ShapeKind.VolumetricFlask:
            case ShapeKind.RoundBottomFlask:
                d.Poly((.40f, .09f), (.40f, .36f));
                d.Poly((.60f, .09f), (.60f, .36f));
                d.Line(.37f, .09f, .63f, .09f);
                d.Arc(new(.5f, .64f), .30f, .30f, -.5f * MathF.PI + .34f, MathF.Tau - .68f);
                if (kind == ShapeKind.VolumetricFlask)
                {
                    d.Line(.36f, .27f, .64f, .27f);
                    d.Line(.35f, .93f, .65f, .93f);
                }
                break;
            case ShapeKind.Pipette:
                d.Poly((.47f, .07f), (.47f, .35f), (.39f, .43f), (.39f, .55f), (.47f, .63f), (.47f, .85f), (.5f, .94f), (.53f, .85f), (.53f, .63f), (.61f, .55f), (.61f, .43f), (.53f, .35f), (.53f, .07f));
                d.Line(.43f, .22f, .57f, .22f);
                break;
            case ShapeKind.Burette:
                d.Poly((.43f, .07f), (.43f, .73f), (.48f, .79f), (.48f, .94f), (.52f, .94f), (.52f, .79f), (.57f, .73f), (.57f, .07f));
                d.Line(.35f, .79f, .65f, .79f);
                for (int i = 0; i < 10; i++)
                    d.Line(.50f, .13f + i * .057f, .57f, .13f + i * .057f);
                break;
            case ShapeKind.LinearMolecule:
                DrawMolecule(d, [new(.14f, .5f), new(.86f, .5f)]);
                break;
            case ShapeKind.TrigonalPlanar:
                DrawMolecule(d, [new(.5f, .12f), new(.17f, .69f), new(.83f, .69f)]);
                break;
            case ShapeKind.TetrahedralMolecule:
                DrawMolecule(d, [new(.5f, .12f), new(.17f, .64f), new(.83f, .64f), new(.5f, .88f)]);
                break;
            case ShapeKind.TrigonalPyramid:
                DrawMolecule(d, [new(.16f, .65f), new(.84f, .65f), new(.5f, .88f)]);
                break;
            case ShapeKind.OctahedralMolecule:
                DrawMolecule(d, [new(.5f, .12f), new(.5f, .88f), new(.12f, .34f), new(.88f, .66f), new(.12f, .66f), new(.88f, .34f)]);
                break;
            case ShapeKind.BenzeneRing:
            case ShapeKind.CyclohexaneRing:
                var vertices = Enumerable.Range(0, 6).Select(i => new Vector2(.5f + .38f * MathF.Cos(i * MathF.Tau / 6),
                    .5f + .38f * MathF.Sin(i * MathF.Tau / 6))).ToArray();
                for (int i = 0; i < vertices.Length; i++) d.Line(vertices[i], vertices[(i + 1) % vertices.Length]);
                if (kind == ShapeKind.BenzeneRing) d.Arc(new(.5f, .5f), .23f, .23f);
                break;
            case ShapeKind.CubicUnitCell:
                d.Rectangle(.13f, .34f, .66f, .87f);
                d.Rectangle(.34f, .13f, .87f, .66f);
                foreach (var point in new Vector2[] { new(.13f,.34f), new(.66f,.34f), new(.13f,.87f), new(.66f,.87f) })
                {
                    var opposite = point + new Vector2(.21f, -.21f);
                    d.Line(point, opposite);
                    d.Dot(point, .035f);
                    d.Dot(opposite, .035f);
                }
                break;
            default:
                DrawChemistryChart(d, kind);
                break;
        }
    }

    private static void DrawMolecule(Drawing d, Vector2[] outer)
    {
        var center = new Vector2(.5f, .5f);
        foreach (var point in outer)
        {
            var direction = Vector2.Normalize(point - center);
            d.Line(center + direction * .10f, point - direction * .07f);
            d.Arc(point, .07f, .07f);
        }
        d.Arc(center, .10f, .10f);
    }

    private static void DrawChemistryChart(Drawing d, ShapeKind kind)
    {
        d.Arrow(.09f, .90f, .94f, .90f);
        d.Arrow(.09f, .90f, .09f, .06f);
        switch (kind)
        {
            case ShapeKind.ExothermicEnergy:
            case ShapeKind.EndothermicEnergy:
                float start = kind == ShapeKind.ExothermicEnergy ? .60f : .79f;
                float end = kind == ShapeKind.ExothermicEnergy ? .79f : .60f;
                d.Line(.12f, start, .24f, start);
                d.Curve(40, t => new(.24f + .52f * t, start + (end - start) * t - .55f * MathF.Sin(MathF.PI * t)));
                d.Line(.76f, end, .90f, end);
                break;
            case ShapeKind.ConcentrationTime:
                d.Curve(40, t => new(.12f + .78f * t, .18f + .54f * (1 - MathF.Exp(-4 * t))));
                d.Curve(40, t => new(.12f + .78f * t, .85f - .34f * (1 - MathF.Exp(-4 * t))));
                break;
            case ShapeKind.SolubilityCurve:
                d.Curve(40, t => new(.12f + .78f * t, .82f - .66f * t * t));
                d.Curve(40, t => new(.12f + .78f * t, .57f - .13f * t));
                break;
            case ShapeKind.TitrationCurve:
                d.Curve(48, t => new(.12f + .78f * t, .83f - .65f / (1 + MathF.Exp(-20 * (t - .5f)))));
                break;
        }
    }
}
