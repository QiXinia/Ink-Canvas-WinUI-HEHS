using System.Numerics;

namespace InkCanvas.Core.Shapes;

public static partial class TeachingDiagrams
{
    private static void DrawFunctions(Drawing d, ShapeKind kind)
    {
        if (kind == ShapeKind.CylinderSection)
        {
            d.Arc(new(.5f, .22f), .34f, .12f);
            d.Arc(new(.5f, .78f), .34f, .12f);
            d.Line(.16f, .22f, .16f, .78f);
            d.Line(.84f, .22f, .84f, .78f);
            d.Poly((.16f,.40f),(.84f,.40f),(.84f,.89f),(.16f,.89f),(.16f,.40f));
            return;
        }
        d.Arrow(.06f,.78f,.95f,.78f);
        d.Arrow(.5f,.94f,.5f,.06f);
        switch (kind)
        {
            case ShapeKind.ParabolaGraph:
                d.Curve(40,t => new(.12f+.76f*t,.78f-.62f*MathF.Pow(2*t-1,2))); break;
            case ShapeKind.ExponentialGraph:
                d.Curve(40,t => new(.09f+.82f*t,.78f-.65f*MathF.Exp(4*(t-1)))); break;
            case ShapeKind.LogarithmGraph:
                d.Curve(40,t => new(.52f+.39f*t,.78f-.23f*MathF.Log(1+12*t))); break;
            case ShapeKind.AbsoluteGraph:
                d.Poly((.12f,.18f),(.5f,.78f),(.88f,.18f)); break;
            case ShapeKind.TangentGraph:
                for (int i = 0; i < 3; i++)
                {
                    float x = .2f + i*.3f;
                    d.Curve(32,t => new(x+.22f*(t-.5f),.5f-.13f*MathF.Tan(2.5f*(t-.5f))));
                    if (i<2) d.Dash(x+.15f,.08f,x+.15f,.94f);
                }
                break;
        }
    }

    private static void DrawChemistry(Drawing d, ShapeKind kind)
    {
        switch (kind)
        {
            case ShapeKind.Beaker:
                d.Poly((.18f,.14f),(.24f,.21f),(.24f,.88f),(.8f,.88f),(.8f,.14f));
                d.Line(.24f,.55f,.8f,.55f);
                for(int i=0;i<4;i++) d.Line(.65f,.3f+i*.12f,.78f,.3f+i*.12f);
                break;
            case ShapeKind.TestTube:
                d.Poly((.33f,.1f),(.36f,.15f),(.36f,.72f));
                d.Arc(new(.5f,.72f),.14f,.18f,0,MathF.PI);
                d.Poly((.64f,.72f),(.64f,.15f),(.67f,.1f));
                d.Line(.36f,.53f,.64f,.53f);
                break;
            case ShapeKind.ErlenmeyerFlask:
                d.Poly((.39f,.12f),(.39f,.38f),(.13f,.88f),(.87f,.88f),(.61f,.38f),(.61f,.12f));
                d.Line(.36f,.12f,.64f,.12f); d.Line(.26f,.65f,.74f,.65f);
                break;
            case ShapeKind.GraduatedCylinder:
                d.Poly((.33f,.1f),(.36f,.15f),(.36f,.83f),(.64f,.83f),(.64f,.1f));
                d.Rectangle(.23f,.83f,.77f,.89f);
                for (int i=0;i<8;i++) d.Line(.48f,.22f+i*.075f,.63f,.22f+i*.075f);
                break;
            case ShapeKind.Funnel:
                d.Poly((.12f,.15f),(.45f,.55f),(.45f,.9f),(.55f,.9f),(.55f,.55f),(.88f,.15f),(.12f,.15f));
                break;
            case ShapeKind.WaterMolecule:
                d.Line(.43f,.5f,.25f,.72f); d.Line(.57f,.5f,.75f,.72f);
                d.Arc(new(.5f,.4f),.13f,.13f); d.Arc(new(.19f,.78f),.09f,.09f); d.Arc(new(.81f,.78f),.09f,.09f);
                break;
            case ShapeKind.CrystalLattice:
                for(int y=0;y<3;y++) for(int x=0;x<3;x++)
                {
                    float a=.18f+x*.32f,b=.18f+y*.32f;
                    d.Arc(new(a,b),.055f,.055f);
                    if(x<2) d.Line(a+.055f,b,a+.265f,b);
                    if(y<2) d.Line(a,b+.055f,a,b+.265f);
                }
                break;
            case ShapeKind.HeatingCurve:
                d.Arrow(.1f,.88f,.94f,.88f); d.Arrow(.1f,.88f,.1f,.08f);
                d.Poly((.14f,.82f),(.32f,.63f),(.48f,.63f),(.65f,.30f),(.8f,.30f),(.92f,.12f));
                break;
            default:
                DrawExtendedChemistry(d, kind);
                break;
        }
    }

    private static void DrawBiology(Drawing d, ShapeKind kind)
    {
        switch (kind)
        {
            case ShapeKind.PlantCell:
            case ShapeKind.AnimalCell:
                if(kind == ShapeKind.PlantCell)
                {
                    d.Rectangle(.08f,.08f,.92f,.92f); d.Rectangle(.13f,.13f,.87f,.87f);
                    d.Arc(new(.6f,.55f),.21f,.24f);
                    for(int i=0;i<3;i++) d.Arc(new(.23f,.25f+i*.22f),.07f,.045f);
                }
                else d.Arc(new(.5f,.5f),.42f,.39f);
                d.Arc(new(.43f,.39f),.13f,.13f); d.Arc(new(.43f,.39f),.035f,.035f);
                d.Arc(new(.65f,.76f),.10f,.045f); d.Curve(16,t=>new(.56f+.18f*t,.76f+.02f*MathF.Sin(t*4*MathF.PI)));
                break;
            case ShapeKind.Chromosome:
                d.Poly((.24f,.1f),(.34f,.1f),(.5f,.39f),(.66f,.1f),(.76f,.1f),(.76f,.22f),(.57f,.5f),(.76f,.78f),(.76f,.9f),(.66f,.9f),(.5f,.61f),(.34f,.9f),(.24f,.9f),(.24f,.78f),(.43f,.5f),(.24f,.22f),(.24f,.1f));
                break;
            case ShapeKind.LeafSection:
                d.Arc(new(.5f,.5f),.42f,.36f); d.Line(.08f,.5f,.92f,.5f);
                for(int i=0;i<5;i++) { float x=.23f+i*.13f; d.Line(x,.5f,x+.09f,.28f); d.Line(x,.5f,x+.09f,.72f); }
                break;
            case ShapeKind.FoodChain:
                for(int i=0;i<3;i++) d.Rectangle(.05f+i*.34f,.36f,.27f+i*.34f,.64f);
                d.Arrow(.27f,.5f,.39f,.5f); d.Arrow(.61f,.5f,.73f,.5f);
                break;
            case ShapeKind.CellCycle:
                for(int i=0;i<4;i++)
                {
                    float angle=i*MathF.PI/2; var center=new Vector2(.5f+.31f*MathF.Cos(angle),.5f+.31f*MathF.Sin(angle));
                    d.Arc(center,.11f,.11f);
                    float start=angle+.40f; d.Arc(new(.5f,.5f),.31f,.31f,start,.77f);
                    d.Head(new(.5f+.31f*MathF.Cos(start+.6f),.5f+.31f*MathF.Sin(start+.6f)),new(.5f+.31f*MathF.Cos(start+.77f),.5f+.31f*MathF.Sin(start+.77f)));
                }
                break;
        }
    }

    private static void DrawEngineering(Drawing d, ShapeKind kind)
    {
        switch(kind)
        {
            case ShapeKind.LogicAnd:
                d.Poly((.28f,.15f),(.5f,.15f)); d.Arc(new(.5f,.5f),.23f,.35f,-MathF.PI/2,MathF.PI); d.Poly((.5f,.85f),(.28f,.85f),(.28f,.15f));
                d.Line(0,.33f,.28f,.33f); d.Line(0,.67f,.28f,.67f); d.Line(.73f,.5f,1,.5f); break;
            case ShapeKind.LogicOr:
                d.Curve(24,t=>new(.24f+.52f*t,.14f+.36f*t*t)); d.Curve(24,t=>new(.24f+.52f*t,.86f-.36f*t*t));
                d.Curve(24,t=>new(.24f+.14f*MathF.Sin(t*MathF.PI),.14f+.72f*t)); d.Line(0,.33f,.35f,.33f); d.Line(0,.67f,.35f,.67f); d.Line(.76f,.5f,1,.5f); break;
            case ShapeKind.LogicNot:
                d.Poly((.27f,.12f),(.72f,.5f),(.27f,.88f),(.27f,.12f)); d.Arc(new(.77f,.5f),.05f,.09f); d.Line(0,.5f,.27f,.5f); d.Line(.82f,.5f,1,.5f); break;
            case ShapeKind.OpAmp:
                d.Poly((.27f,.1f),(.78f,.5f),(.27f,.9f),(.27f,.1f)); d.Line(0,.3f,.27f,.3f); d.Line(0,.7f,.27f,.7f); d.Line(.78f,.5f,1,.5f);
                d.Letter('+',.35f,.3f,.045f); d.Letter('−',.35f,.7f,.045f); break;
            case ShapeKind.FlowProcess:
                d.Rectangle(.12f,.2f,.88f,.8f); break;
            case ShapeKind.FlowDecision:
                d.Poly((.5f,.08f),(.94f,.5f),(.5f,.92f),(.06f,.5f),(.5f,.08f)); break;
            case ShapeKind.CantileverBeam:
                d.Line(.15f,.13f,.15f,.87f); d.Rectangle(.15f,.45f,.89f,.55f); for(int i=0;i<7;i++) d.Line(.06f,.2f+i*.1f,.15f,.13f+i*.1f); d.Arrow(.85f,.18f,.85f,.45f); break;
            case ShapeKind.StressStrain:
                d.Arrow(.1f,.9f,.94f,.9f); d.Arrow(.1f,.9f,.1f,.06f); d.Curve(40,t=>new(.1f+.8f*t,.9f-.75f*(1-MathF.Exp(-7*t))+.17f*t*t*t)); break;
        }
    }
}
