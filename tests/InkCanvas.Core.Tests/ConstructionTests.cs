using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using System.IO.Compression;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Xunit;
using Entity = AngouriMath.Entity;

namespace InkCanvas.Core.Tests;

public sealed class ConstructionTests
{
    [Fact]
    public void PolygonOperationsFollowEditsAndClipConcavePaths()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(0,0);B=(4,0);p=Polygon(A,B,(4,4),(0,4));q=Polygon((2,-1),(5,-1),(5,2),(2,2));"
            + "i=Area(IntersectPath(p,q));u=Area(Union(p,q));d=Area(Difference(p,q));"
            + "c=Polygon((0,0),(6,0),(6,5),(4,5),(4,2),(2,2),(2,5),(0,5));"
            + "g=Line((-1,3),(7,3));s=IntersectPath(g,c);"
            + "t=IntersectPath(Segment((1,3),(5,3)),c);"
            + "h=IntersectPath(Plane((0,3,0),Vector((0,1,0))),c);"
            + "r=Polygon((0,0,0),(0,0,2),4,Vector((1,0,0)));a=Area(r)");
        var kernel = new ConstructionKernel();
        var before = kernel.Evaluate(document.State).Values;
        Assert.Equal(4, before["i"].Number, 7);
        Assert.Equal(21, before["u"].Number, 7);
        Assert.Equal(12, before["d"].Number, 7);
        Assert.Equal(new[] { 2d, 2d }, before["s"].Items.Select(segment => segment.Direction.Length));
        Assert.Equal(new[] { 1d, 1d }, before["t"].Items.Select(segment => segment.Direction.Length));
        Assert.Equal(new[] { 2d, 2d }, before["h"].Items.Select(segment => segment.Direction.Length));
        Assert.Equal(4, before["a"].Number, 7);
        Assert.All(before["r"].Points, point => Assert.Equal(0, point.X, 7));

        document.Execute("B=(3,0)");
        var after = kernel.Evaluate(document.State).Values;
        Assert.True(after["i"].Defined);
        Assert.Equal(2.5, after["i"].Number, 7);
    }

    [Fact]
    public void PointGraphsIgnoreDuplicatesAndKeepSeparateEdges()
    {
        var result = Evaluate("L={(0,0),(4,0),(4,3),(0,3),(2,1),(0,0)};h=ConvexHull(L);"
            + "m=MinimumSpanningTree(L);l=ConvexHull({(0,0),(1,0),(2,0)});p=PolyLine({(0,0),(1,0),(1,1)})");
        var hull = Assert.Single(result.Values["h"].Paths);
        Assert.Equal(5, hull.Length);
        Assert.Equal(hull[0], hull[^1]);
        Assert.DoesNotContain(new GeoVector(2, 1), hull);
        var edges = result.Values["m"].Paths;
        Assert.Equal(4, edges.Count);
        Assert.Equal(2 * Math.Sqrt(5) + 2 * Math.Sqrt(8), edges.Sum(edge => (edge[1] - edge[0]).Length), 8);
        Assert.Equal(2, Assert.Single(result.Values["l"].Paths).Distinct().Count());
        Assert.Equal(3, Assert.Single(result.Values["p"].Paths).Length);
    }

    [Fact]
    public void ShortestDistanceUsesLengthOrEdgeCountAndKeepsDecimalVerticesConnected()
    {
        var values = Evaluate("A=(0.1,0);B=(0.3,0);C=(0.7,0);D=(1,0);E=(0.5,5);"
            + "L={Segment(A,B),Segment(B,C),Segment(C,D),Segment(A,E),Segment(E,D)};"
            + "w=ShortestDistance(L,A,D,true);u=ShortestDistance(L,A,D,false);"
            + "i=Intersection({1,2,2,3},{2,3,4});n=Normalize({(2,4),(4,3),(6,2)})").Values;
        Assert.Equal(.9, values["w"].Number, 10);
        Assert.Equal(4, Assert.Single(values["w"].Paths).Length);
        Assert.Equal(2, values["u"].Number);
        Assert.Equal(new GeoVector(.5, 5), Assert.Single(values["u"].Paths)[1]);
        Assert.Equal(new[] { 2d, 3d }, values["i"].Items.Select(value => value.Number));
        Assert.Equal(new GeoVector(.5, .5), values["n"].Items[1].Origin);
    }

    [Fact]
    public void PointDiagramsKeepAllSitesAndClipUnboundedVoronoiEdges()
    {
        var document = new ConstructionDocument();
        document.Execute("L={(0,0),(4,0),(4,4),(0,4),(2,2)};d=DelaunayTriangulation(L);"
            + "v=Voronoi(L);l=Voronoi({(0,0),(2,0),(4,0)});t=TravelingSalesman(L);"
            + "skinny=DelaunayTriangulation({(0,0),(1,0),(2,0.00000001)})");
        var kernel = new ConstructionKernel();
        var before = kernel.Evaluate(document.State).Values;
        Assert.Equal(8, before["d"].Paths.Count);
        Assert.Equal(3, before["skinny"].Paths.Count);
        Assert.Equal(8, before["v"].Paths.Count);
        Assert.Equal(2, before["l"].Paths.Count);
        Assert.All(before["l"].Paths, ray =>
        {
            Assert.Equal(ray[0].X, ray[1].X, 10);
            Assert.Equal(new[] { -7.5, 7.5 }, ray.Select(point => point.Y).Order());
        });
        var tour = Assert.Single(before["t"].Paths);
        Assert.Equal(5, tour.Distinct().Count());
        Assert.Equal(tour[0], tour[^1]);
        Assert.Equal(12 + 2 * Math.Sqrt(8), tour.Zip(tour.Skip(1)).Sum(edge => (edge.First - edge.Second).Length), 8);

        document.SetView(document.State with { YMin = -15, YMax = 15 });
        var after = kernel.Evaluate(document.State).Values;
        Assert.Same(before["d"], after["d"]);
        Assert.Contains(after["v"].Paths.SelectMany(path => path), point => Math.Abs(point.Y) == 15);
    }

    [Fact]
    public void MatrixCommandsPreserveExactPolynomialsAndReturnStructuredDecompositions()
    {
        var values = Evaluate("M={{0,1},{2,3}};f=CharacteristicPolynomial(M);"
            + "g=MinimalPolynomial({{2,0},{0,2}});h=MinimalPolynomial({{2,1},{0,2}});"
            + "e=Eigenvalues({{0,-1},{1,0}});lu=LUDecomposition(M);"
            + "qr=QRDecomposition({{1,2},{3,4},{5,6}});w=SVD({{3,0,0},{0,2,0}})").Values;
        foreach (var label in new[] { "f", "g", "h", "e", "lu", "qr", "w" })
            Assert.True(values[label].Defined, label + " " + values[label].Error);
        double ValueAt(string label, double x) => ComputerAlgebra.Real(ComputerAlgebra.Parse(values[label].Expression).Substitute("x", x));
        Assert.Equal(-4, ValueAt("f", 1), 10);
        Assert.Equal(-1, ValueAt("g", 1), 10);
        Assert.Equal(1, ValueAt("h", 1), 10);
        Assert.Equal(2, values["e"].Items.Count);
        Assert.All(values["e"].Items, value => Assert.Equal(GeometryKind.Complex, value.Kind));
        double Cell(string name, int part, int row, int column) => values[name].Items[part].Items[row].Items[column].Number;
        Assert.Equal(3, values["lu"].Items.Count);
        Assert.Equal(1, Cell("lu", 0, 0, 1));
        Assert.Equal(2, Cell("lu", 2, 0, 0));
        Assert.Equal(2, values["qr"].Items.Count);
        Assert.Equal(3, values["w"].Items.Count);
        Assert.Equal(3, Cell("w", 1, 0, 0), 10);
        Assert.Equal(2, Cell("w", 1, 1, 1), 10);
    }

    [Fact]
    public void GroebnerCommandsEliminateVariablesAndFindInconsistentSystems()
    {
        var output = Assert.IsType<AngouriMath.Entity.Set.FiniteSet>(
            ComputerAlgebra.Evaluate("GroebnerLex({x^3-y-2,x^2+y+1},{x,y})"));
        Assert.Equal(2, output.Elements.Count());
        Assert.Contains(output.Elements, member => !member.Vars.Any(variable => variable.ToString() == "x")
            && (member - ComputerAlgebra.Parse("y^3+4*y^2+7*y+5")).Expand().Simplify().ToString() == "0");
        var graded = Assert.IsType<AngouriMath.Entity.Set.FiniteSet>(
            ComputerAlgebra.Evaluate("GroebnerDegRevLex({x^3-y-2,x^2+y+1})"));
        Assert.Equal(3, graded.Elements.Count());
        var inconsistent = Assert.IsType<AngouriMath.Entity.Set.FiniteSet>(
            ComputerAlgebra.Evaluate("GroebnerLexDeg({x+y=1,x+y=2})"));
        Assert.Equal("1", Assert.Single(inconsistent.Elements).ToString());
    }

    [Fact]
    public void LocusEquationEliminatesTheParameterAndIntersectionCoordinates()
    {
        var result = Evaluate("l=Line((0,0),(1,0));P=PointOnObject(l,0.5);"
            + "c=Circle((0,0),2);g=Perpendicular(P,l);Q=Intersect(g,c,1);"
            + "T=LocusEquation(Q,P);truth=Prove(IsOnPath(Q,c))").Values;
        Assert.Equal(1, result["truth"].Number);
        Assert.NotEmpty(result["T"].Paths);
        Assert.All(result["T"].Paths.SelectMany(path => path), point =>
            Assert.InRange(Math.Abs(point.Dot(point) - 4), 0, .05));
    }

    [Fact]
    public void CalculusDrawingCommandsReturnUsableValuesAndVisuals()
    {
        var values = Evaluate("f(x)=x^2;u=UpperSum(f,-2,4,6);l=LowerSum(f,-2,4,6);"
            + "r=RectangleSum(f,0,2,2,1);t=TrapezoidalSum(f,0,2,2);n=u+l;"
            + "s=Spline({(0,0),(1,2),(3,0)},3,abs(x)+0*y);d=ImplicitDerivative(x+2*y=0)").Values;
        Assert.Equal(35, values["u"].Number, 10);
        Assert.Equal(15, values["l"].Number, 10);
        Assert.Equal(5, values["r"].Number, 10);
        Assert.Equal(3, values["t"].Number, 10);
        Assert.Equal(50, values["n"].Number, 10);
        Assert.Equal(6, values["u"].Paths.Count);
        Assert.NotEmpty(values["t"].Faces);
        Assert.Contains(new GeoVector(1, 2), Assert.Single(values["s"].Paths));
        Assert.Equal(-.5, values["d"].Number, 10);
    }

    [Fact]
    public void DropDownSelectionAndRanksWorkWithDuplicateValues()
    {
        var document = new ConstructionDocument();
        document.Execute("L={4,1,2,3,4,2};k=5;choice=Dropdown(L,k);"
            + "i=SelectedIndex(choice);e=SelectedElement(choice);o=OrdinalRank(L);r=TiedRank(L);bins=Classes({1,3,5,7,8,9,10},3)");
        var kernel = new ConstructionKernel();
        var first = kernel.Evaluate(document.State).Values;
        Assert.Equal(5, first["i"].Number);
        Assert.Equal(4, first["e"].Number);
        Assert.Equal(new[] { 5d, 1, 2, 4, 6, 3 }, first["o"].Items.Select(value => value.Number));
        Assert.Equal(new[] { 5.5, 1, 2.5, 4, 5.5, 2.5 }, first["r"].Items.Select(value => value.Number));
        Assert.Equal(new[] { 1d, 4, 7, 10 }, first["bins"].Items.Select(value => value.Number));
        document.RunScript("js: ggbApplet.setValue('choice',6);");
        var second = kernel.Evaluate(document.State).Values;
        Assert.Equal(6, second["i"].Number);
        Assert.Equal(2, second["e"].Number);
        Assert.Equal("", second["e"].ControlKind);
    }

    [Fact]
    public void MatrixShearAndTriangleConstructionsRetainTheirGeometry()
    {
        var values = Evaluate("M={{1,1,0},{0,1,1},{1,0,1}};p=ApplyMatrix(M,(2,1));q=ApplyMatrix(M,(2,1,0));"
            + "c=Circle((0,0),1);e=ApplyMatrix({{2,0},{0,1}},c);"
            + "poly=Polygon((0,0),(4,0),(0,3));s=Shear(poly,xAxis,2);"
            + "a=TriangleCenter((0,0),(4,0),(0,3),4);b=Trilinear((0,0),(4,0),(0,3),1,1,1);v=Area(s)").Values;
        Assert.Equal(new GeoVector(1, 2d / 3), values["p"].Origin);
        Assert.Equal(new GeoVector(3, 1, 2), values["q"].Origin);
        Assert.Equal(GeometryKind.Conic, values["e"].Kind);
        Assert.Equal(2, values["e"].Radius, 10);
        Assert.Equal(1, values["e"].Number, 10);
        Assert.Equal(6, values["v"].Number, 10);
        Assert.Equal(default, values["a"].Origin);
        Assert.Equal(new GeoVector(1, 1), values["b"].Origin);
    }

    [Fact]
    public void RecurrenceAndStretchFollowGeometryAndSeriesInputs()
    {
        var document = new ConstructionDocument();
        document.Execute("""
            A=(0,0); B=(8,0); f(x)=x^2; n=3; C=IterationList(Midpoint(A,Q),Q,{B},n)
            r=IterationList(u+v,u,v,{1,1},5); a=Iteration(f,3,2)
            b=Stretch((2,3),xAxis,2); v=Vector((1,0),(4,0)); D=Stretch(B,v)
            curve=TriangleCurve(A,B,(1,3),A-B=0); list=RootList({-1,0,2})
            text=ReplaceAll("3cos(t)","cos","sin"); pieces=Split("3cos(t)cos(2y)",{"cos"}); df=DataFunction({0,1,3},{0,2,2}); step=StepGraph({(1,1),(3,2),(4,5)},true)
            """);
        var kernel = new ConstructionKernel();
        var values = kernel.Evaluate(document.State).Values;
        Assert.Equal(new[] { 8d, 4d, 2d, 1d }, values["C"].Items.Select(item => item.Origin.X));
        Assert.Equal(new[] { 1d, 1d, 2d, 3d, 5d, 8d }, values["r"].Items.Select(item => item.Number));
        Assert.Equal(81, values["a"].Number);
        Assert.Equal(new GeoVector(2, 6), values["b"].Origin);
        Assert.Equal(new GeoVector(22, 0), values["D"].Origin);
        Assert.True(values["curve"].Defined, values["curve"].Error);
        Assert.NotEmpty(values["curve"].Paths);
        Assert.Equal(new[] { -1d, 0d, 2d }, values["list"].Items.Select(item => item.Origin.X));
        Assert.Equal("3sin(t)", values["text"].Display);
        Assert.Equal(new[] { "3", "(t)", "(2y)" }, values["pieces"].Items.Select(item => item.Display));
        Assert.Equal(1, ConstructionKernel.FunctionValues(document.State, new ConstructionEvaluation(values, 0, TimeSpan.Zero), "df", [0.5])[0], 10);
        Assert.True(values["step"].Paths.Sum(path => path.Length) >= 5);
        document.Execute("B=(16,0)");
        Assert.Equal(2, kernel.Evaluate(document.State).Values["C"].Items[^1].Origin.X);
    }

    [Fact]
    public void CurvatureToolsAcceptGeoGebraPointFirstSyntax()
    {
        var result = Evaluate("f(x)=x^2;v=CurvatureVector((0,0),f);"
            + "g=Curve(cos(t),sin(2*t),t,0,pi);c=Curvature((0,0),g);"
            + "e=Conic({1,1,1,2,2,3});r=OsculatingCircle((-1,0),e)").Values;
        Assert.Equal(new GeoVector(0, 2), result["v"].Direction);
        Assert.Equal(0, result["c"].Number, 7);
        Assert.Equal(.5, result["r"].Radius, 10);
        Assert.Equal(new GeoVector(-1, -.5), result["r"].Origin);
    }

    [Fact]
    public void DrawingCommandsFollowTheirSourceObjects()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(0,0);B=(6,0);s=Segment(A,B);M=Midpoint(s);"
            + "c=Compass(s,A);C=Center(c);q=PerpendicularBisector(s);L=Measure(Length(s),{s},\"长度\")");
        var kernel = new ConstructionKernel();
        var values = kernel.Evaluate(document.State).Values;
        Assert.Equal(new GeoVector(3, 0), values["M"].Origin);
        Assert.Equal(new GeoVector(0, 0), values["C"].Origin);
        Assert.Equal(6, values["c"].Radius);
        Assert.Equal(6, values["L"].Number);
        Assert.Equal(values["M"].Origin, values["L"].TextAnchor);

        document.Execute("B=(8,0)");
        values = kernel.Evaluate(document.State).Values;
        Assert.Equal(new GeoVector(4, 0), values["q"].Origin);
        Assert.Equal(values["q"].Origin, values["M"].Origin);
        Assert.Equal(8, values["c"].Radius);
        Assert.Equal(values["M"].Origin, values["L"].TextAnchor);
        document.Execute("p=Parabola((0,2),Line((-2,0),(2,0)));P=Midpoint(p)");
        Assert.False(kernel.Evaluate(document.State).Values["P"].Defined);
    }

    [Fact]
    public void DrawingCommandsResolveMultiOutputConstructions()
    {
        var result = Evaluate("g=Line((0,0),(1,0));h=Line((0,0),(0,1));b=AngleBisector(g,h);"
            + "k=Parallel((0,4),g);m=AngleBisector(g,k);c=Circle((0,0),2);t=Tangent(g,c);"
            + "I=Intersect(g,c,(3,0));f(x)=x^2-4;J=Intersect(f,g);"
            + "p=Parabola((0,1),Line((0,-1),(1,-1)));u=Tangent(g,p);"
            + "e=Ellipse((-3,0),(3,0),(0,4));v=Tangent(g,e);d=Diameter(g,e)");
        var values = result.Values;
        Assert.Equal(2, values["b"].Items.Count);
        Assert.Equal(0, values["b"].Items[0].Direction.Dot(values["b"].Items[1].Direction), 10);
        Assert.Equal(new GeoVector(0, 2), values["m"].Origin);
        Assert.Equal(new[] { -2d, 2d }, values["t"].Items.Select(item => item.Origin.Y).Order());
        Assert.Equal(new GeoVector(2, 0), values["I"].Origin);
        Assert.Equal(new[] { -2d, 2d }, values["J"].Items.Select(item => Math.Round(item.Origin.X, 8)));
        Assert.Equal(new GeoVector(0, 0), Assert.Single(values["u"].Items).Origin);
        Assert.Equal(new[] { -4d, 4d }, values["v"].Items.Select(item => Math.Round(item.Origin.Y, 8)).Order());
        Assert.Equal(0, values["d"].Direction.X);
        var projection = new GeometryProjection(new(), 800, 600);
        Assert.Equal(2, projection.Paths(values["b"]).Count());
    }

    [Fact]
    public void DrawingCommandsFitPointsAndSampleAConstrainedDriver()
    {
        var result = Evaluate("s=Segment((-2,0),(2,0));P=PointOnObject(s,0.4);Q=Translate(P,Vector((0,2)));"
            + "c=Locus(Q,P);f=FitLine({(0,0),(1,2),(2,1)});u=Vector((1,3));v=VectorFromPoint(Q,u);"
            + "p=Polygon((0,0),(4,0),(4,4),(2,2),(0,4));a=Measure(Angle(p,4),{PolygonVertex(p,4)},\"角度\")");
        var path = Assert.Single(result.Values["c"].Paths);
        Assert.Equal(new GeoVector(-2, 2), path[0]);
        Assert.Equal(new GeoVector(2, 2), path[^1]);
        Assert.Equal(.5, result.Values["f"].Direction.Y, 10);
        Assert.Equal(result.Values["Q"].Origin, Assert.Single(result.Values["v"].Paths)[0]);
        Assert.Equal(new GeoVector(1, 3), result.Values["v"].Direction);
        Assert.Equal(new GeoVector(2, 2), result.Values["a"].TextAnchor);
        Assert.Equal(3 * Math.PI / 2, result.Values["a"].Number, 10);
    }

    private static ConstructionEvaluation Evaluate(string commands)
    {
        var document = new ConstructionDocument();
        document.Execute(commands);
        var result = new ConstructionKernel().Evaluate(document.State);
        Assert.All(result.Values, pair => Assert.True(pair.Value.Defined, pair.Key + " · " + pair.Value.Error));
        return result;
    }

    [Theory]
    [InlineData("Simplify((x^2-1)/(x-1))", "x + 1")]
    [InlineData("Derivative(x^3,x)", "3 * x ^ 2")]
    [InlineData("Integral(x^2,x,0,3)", "9")]
    [InlineData("Determinant([[1,2],[3,4]])", "-2")]
    public void SymbolicEngineComputesExactResults(string input, string expected)
    {
        var actual = ComputerAlgebra.Parse(ComputerAlgebra.Calculate(input).Exact);
        foreach (int x in new[] { 2, 3, 5 })
            Assert.Equal(ComputerAlgebra.Real(ComputerAlgebra.Parse(expected).Substitute("x", x)),
                ComputerAlgebra.Real(actual.Substitute("x", x)), 9);
    }

    [Fact]
    public void DependencyUpdatesAreIncrementalAndUndoRestoresConstruction()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(0,0); B=(4,0); C=Midpoint(A,B); s=Segment(A,C); f(x)=x^2");
        var kernel = new ConstructionKernel();
        var first = kernel.Evaluate(document.State);
        Assert.Equal(2, first.Values["C"].Origin.X);
        Assert.Equal(0, kernel.Evaluate(document.State).EvaluatedObjects);
        document.BeginGesture();
        document.Execute("B=(8,0)");
        document.Execute("B=(10,0)");
        document.EndGesture();
        var next = kernel.Evaluate(document.State);
        Assert.Equal(5, next.Values["C"].Origin.X);
        Assert.Equal(3, next.EvaluatedObjects);
        document.Undo();
        Assert.Equal(2, kernel.Evaluate(document.State).Values["C"].Origin.X);
        document.Redo();
        Assert.Equal(5, kernel.Evaluate(document.State).Values["C"].Origin.X);
    }

    [Fact]
    public void DraggingOnePointReevaluatesOnlyItsDependencyBranch()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(0,0);B=(4,0);M=Midpoint(A,B);s=Segment(A,M);Q=(9,7);r=Circle(Q,2)");
        var kernel = new ConstructionKernel();
        var first = kernel.Evaluate(document.State);
        document.Update("A", item => item with { Definition = "(2,0)" });

        var next = kernel.Evaluate(document.State);

        Assert.Equal(3, next.EvaluatedObjects);
        Assert.Same(first.Values["Q"], next.Values["Q"]);
        Assert.Same(first.Values["r"], next.Values["r"]);
        Assert.Equal(3, next.Values["M"].Origin.X);
    }

    [Fact]
    public void DependencyPlanDetectsLabelsAddedAndRemovedAfterFirstEvaluation()
    {
        var document = new ConstructionDocument();
        document.Execute("B=A");
        var kernel = new ConstructionKernel();
        kernel.Evaluate(document.State);
        document.Execute("A=(2,3)");
        Assert.Equal(new GeoVector(2, 3), kernel.Evaluate(document.State).Values["B"].Origin);
        document.Execute("Delete(A)");
        Assert.NotEqual(GeometryKind.Point, kernel.Evaluate(document.State).Values["B"].Kind);
    }

    [Fact]
    public void SymbolicProofAcceptsNamedPredicateAndAnAttachedPoint()
    {
        var result = Evaluate("A=(0,0);B=(4,2);s=Segment(A,B);C=PointOnObject(s,.25);claim=AreCollinear(A,B,C);p=Prove(claim)");
        Assert.Equal(GeometryKind.Boolean, result.Values["p"].Kind);
        Assert.Equal(1, result.Values["p"].Number);
    }

    [Theory]
    [InlineData("Line((0,-4),(0,4))", "AreEqual(Distance(A,P),3)")]
    [InlineData("Circle(B,3)", "AreEqual(Distance(B,P),3)")]
    public void SymbolicProofReducesCircleIntersectionConstraints(string second, string predicate)
    {
        var result = Evaluate($"A=(0,0);B=(4,0);c=Circle(A,3);g={second};P=Intersect(c,g,1);"
            + $"proof=ProveDetails({predicate});unknown=Prove(AreEqual(P,A))");
        Assert.Equal(GeometryKind.List, result.Values["proof"].Kind);
        Assert.Equal(GeometryKind.Boolean, result.Values["proof"].Items[0].Kind);
        Assert.Equal(1, result.Values["proof"].Number);
        Assert.Contains("构造约束证明", result.Values["proof"].Display);
        Assert.Contains("交点存在条件", result.Values["proof"].Display);
        Assert.Equal(GeometryKind.Text, result.Values["unknown"].Kind);
    }

    [Fact]
    public void SymbolicProofEliminatesIntersectionConstraintsOfTwoConicEquations()
    {
        var result = Evaluate("a=ConicEquation(x^2+4*y^2=16);b=ConicEquation(4*x^2+y^2=16);"
            + "P=Intersect(a,b,2);proof=Prove(AreEqual(x(P)^2,y(P)^2));"
            + "otherBranch=Prove(AreEqual(x(P),y(P)))");
        Assert.True(result.Values["proof"].Kind == GeometryKind.Boolean, result.Values["proof"].Display);
        Assert.Equal(1, result.Values["proof"].Number);
        Assert.Equal(GeometryKind.Text, result.Values["otherBranch"].Kind);
    }

    [Fact]
    public void GeometricPredicatesAndParametricDerivativeUseTheNativeEngine()
    {
        var result = Evaluate("c=Conic(1,4,-4,0,0,0);p=PointIn(c,(1,0.5));inside=IsInRegion(p,c);"
            + "outside=IsInRegion((3,0),c);l=LineEquation(y=1);tangent=IsTangent(l,c);proof=Prove(IsTangent(l,c));"
            + "curve=Curve(2*t,t^2,t,0,4);slopes=ParametricDerivative(curve)");
        Assert.Equal(1, result.Values["inside"].Number);
        Assert.Equal(0, result.Values["outside"].Number);
        Assert.Equal(1, result.Values["tangent"].Number);
        Assert.True(result.Values["proof"].Kind == GeometryKind.Boolean, result.Values["proof"].Display);
        Assert.Equal(1, result.Values["proof"].Number);
        Assert.Equal(new GeoVector(8, 4), result.Values["slopes"].Paths.Single()[^1]);
    }

    [Fact]
    public void ConicIntersectionsFindFourCrossingsAndTangenciesOutsideTheView()
    {
        var result = Evaluate("a=ConicEquation((x-20)^2+4*(y-30)^2=16);"
            + "b=ConicEquation(4*(x-20)^2+(y-30)^2=16);hits=Intersect(a,b);"
            + "c=ConicEquation(y=x^2);d=ConicEquation(y=-x^2);touch=Intersect(c,d)");
        Assert.Equal(4, result.Values["hits"].Items.Count);
        Assert.All(result.Values["hits"].Items, item =>
        {
            Assert.Equal(4 / Math.Sqrt(5), Math.Abs(item.Origin.X - 20), 6);
            Assert.Equal(4 / Math.Sqrt(5), Math.Abs(item.Origin.Y - 30), 6);
        });
        Assert.Equal(new GeoVector(0, 0), Assert.Single(result.Values["touch"].Items).Origin);
    }

    [Fact]
    public void CircleAndConicOverloadsPreserveSpatialGeometryAndAnalyticFeatures()
    {
        var result = Evaluate("A=(0,0,0);B=(0,0,3);g=Line(A,B);p=(2,0,3);c=Circle(g,p);"
            + "d=Circle(B,2,xOyPlane);k=Compass(A,p,B);ellipse=Conic({1,4,-4,0,0,0});"
            + "parabola=ConicEquation(y=x^2);focusPoint=Focus(parabola);"
            + "hyperbola=Conic(1,-1,-1,0,0,0);h=Line((-3,0),(3,0));crossings=Intersect(h,ellipse)");
        Assert.Equal(new GeoVector(0, 0, 3), result.Values["c"].Origin);
        Assert.Equal(new GeoVector(0, 0, 1), result.Values["d"].Normal);
        Assert.Equal(Math.Sqrt(13), result.Values["k"].Radius, 10);
        Assert.Equal(2, result.Values["ellipse"].Radius, 10);
        Assert.Equal(1, result.Values["ellipse"].Number, 10);
        Assert.Equal("hyperbola", result.Values["hyperbola"].Expression);
        Assert.Equal(0.25, result.Values["focusPoint"].Origin.Y, 10);
        Assert.Equal(new[] { -2d, 2d }, result.Values["crossings"].Items.Select(item => item.Origin.X).Order());
    }

    [Fact]
    public void GeoGebraPlaneOverloadsPreserveSpatialOrientation()
    {
        var result = Evaluate("A=(1,0,0);B=(1,2,0);C=(1,0,2);T=Polygon(A,B,C);p=Plane(T);q=Plane(C,p);"
            + "u=Vector(A,B);v=Vector(A,C);r=Plane(A,u,v);g=Line(A,B);h=Line(B,C);s=Plane(g,h);"
            + "c=Circle((0,0),2);t=Plane(c)");
        foreach (var label in new[] { "p", "q", "r", "s" })
        {
            Assert.Equal(GeometryKind.Plane, result.Values[label].Kind);
            Assert.Equal(1, Math.Abs(result.Values[label].Normal.X), 10);
            Assert.Equal(1, result.Values[label].Origin.X, 10);
        }
        Assert.Equal(new GeoVector(0, 0, 1), result.Values["t"].Normal);
    }

    [Fact]
    public void SpatialProofVerifiesCoplanarityCollinearityAndEqualLengths()
    {
        var result = Evaluate("A=(0,0,0);B=(2,0,1);C=(1,2,3);s=Segment(A,B);D=Midpoint(s);"
            + "E=Midpoint(A,C);F=Midpoint(B,C);g=Segment(D,E);h=Segment(B,C);"
            + "coplanar=Prove(AreCoplanar(A,B,C,F));collinear=Prove(AreCollinear(A,B,D));"
            + "parallel=Prove(AreParallel(g,h));length=Prove(Distance(A,D)==Distance(D,B));"
            + "free=(0,0,0);counterexample=Prove(AreCoplanar(A,B,C,free))");
        foreach (string label in new[] { "coplanar", "collinear", "parallel", "length", "counterexample" })
            Assert.True(result.Values[label].Kind == GeometryKind.Boolean, result.Values[label].Display);
        Assert.Equal(1, result.Values["coplanar"].Number);
        Assert.Equal(1, result.Values["collinear"].Number);
        Assert.Equal(1, result.Values["parallel"].Number);
        Assert.Equal(1, result.Values["length"].Number);
        Assert.Equal(0, result.Values["counterexample"].Number);
    }

    [Fact]
    public void SymbolicProofEstablishesConcurrencyOfTriangleMedians()
    {
        var result = Evaluate("A=(0,0);B=(8,0);C=(2,6);D=Midpoint(B,C);E=Midpoint(A,C);F=Midpoint(A,B);"
            + "g=Line(A,D);h=Line(B,E);j=Line(C,F);claim=AreConcurrent(g,h,j);p=Prove(claim)");
        Assert.Equal(1, result.Values["p"].Number);
    }

    [Fact]
    public void SymbolicTriangleCentroidLiesOnEachMedian()
    {
        var result = Evaluate("A=(0,0,1);B=(9,0,0);C=(0,6,2);triangle=Polygon(A,B,C);G=Centroid(triangle);"
            + "F=Midpoint(B,C);p=Prove(AreCollinear(A,G,F));c=Circle((1,2),4);r=Radius(c)");
        Assert.True((new GeoVector(3, 2, 1) - result.Values["G"].Origin).Length < 1e-12);
        Assert.Equal(1, result.Values["p"].Number);
        Assert.Equal(4, result.Values["r"].Number);
    }

    [Fact]
    public void GestureEvaluationUsesCoarseCurvesAndRestoresFinalQuality()
    {
        var document = new ConstructionDocument();
        document.Execute("f(x)=sin(20*x);g=Curve(t,t^2,t,0,1);h=x^2+y^2=16");
        var kernel = new ConstructionKernel();

        var interactive = kernel.Evaluate(document.State, interactive: true);
        var final = kernel.Evaluate(document.State);

        Assert.Equal(129, interactive.Values["f"].Paths[0].Length);
        Assert.Equal(129, interactive.Values["g"].Paths[0].Length);
        int interactiveImplicitPoints = interactive.Values["h"].Paths.Sum(path => path.Length);
        Assert.Equal(513, final.Values["f"].Paths[0].Length);
        Assert.Equal(513, final.Values["g"].Paths[0].Length);
        Assert.True(final.Values["h"].Paths.Sum(path => path.Length) > interactiveImplicitPoints);
        Assert.Equal(3, interactive.EvaluatedObjects);
        Assert.Equal(3, final.EvaluatedObjects);
    }

    [Fact]
    public void DraggingKeepsSettledSamplesForUnchangedGeometry()
    {
        var document = new ConstructionDocument();
        document.Execute("a=1;f(x)=sin(x);g=Curve(t,a*t^2,t,0,1)");
        var kernel = new ConstructionKernel();
        var settled = kernel.Evaluate(document.State);

        document.Execute("a=2");
        var dragging = kernel.Evaluate(document.State, interactive: true);
        Assert.Same(settled.Values["f"], dragging.Values["f"]);
        Assert.Equal(129, dragging.Values["g"].Paths[0].Length);
        Assert.Equal(2, dragging.EvaluatedObjects);

        var released = kernel.Evaluate(document.State);
        Assert.Same(settled.Values["f"], released.Values["f"]);
        Assert.Equal(513, released.Values["g"].Paths[0].Length);
        Assert.Equal(1, released.EvaluatedObjects);
    }

    [Theory]
    [InlineData("Gamma(5)", 24)]
    [InlineData("Erf(0)", 0)]
    [InlineData("Erfc(0)", 1)]
    [InlineData("1+Gamma(2)", 2)]
    [InlineData("Zeta(2)", 1.6449340668482264)]
    [InlineData("Beta(2,3)", 1d / 12)]
    [InlineData("GammaRegularized(1,1)", .6321205588285577)]
    [InlineData("Gamma(1,1)", .6321205588285577)]
    [InlineData("LambertW(e,0)", 1)]
    [InlineData("LambertW(-2/e^2,-1)", -2)]
    [InlineData("SinIntegral(0)", 0)]
    [InlineData("CosIntegral(1)", .3374039229009681)]
    [InlineData("ExpIntegral(1)", 1.8951178163559368)]
    [InlineData("Psi(1)", -.5772156649015329)]
    [InlineData("Polygamma(1,1)", 1.6449340668482264)]
    [InlineData("Beta(2,3,1/2)", .057291666666666664)]
    [InlineData("BetaRegularized(2,3,1/2)", .6875)]
    [InlineData("nPr(5,2)", 20)]
    [InlineData("round(2.34567,3)", 2.346)]
    [InlineData("nroot(-32,5)", -2)]
    [InlineData("cbrt(-27)", -3)]
    [InlineData("log₂(8)+log₁₀(1000)", 6)]
    [InlineData("cosec(pi/6)+cotan(pi/4)", 3)]
    [InlineData("sech(0)+arcsinh(0)+arccosh(1)+arctanh(0)", 1)]
    [InlineData("BetaRegularized(0.5,0.5,0)+BetaRegularized(0.5,0.5,1)", 1)]
    [InlineData("GammaRegularized(0.5,0)", 0)]
    [InlineData("atan2(1,-1)", 3 * Math.PI / 4)]
    [InlineData("atan2d(-1,-1)", -135)]
    [InlineData("atan2(0,-1)", Math.PI)]
    [InlineData("atan2(2,0)", Math.PI / 2)]
    [InlineData("ld(32)+lg(100)", 7)]
    public void SymbolicEngineEvaluatesBuiltInSpecialFunctions(string expression, double expected)
        => Assert.Equal(expected, ComputerAlgebra.Real(ComputerAlgebra.Parse(expression)), 10);

    [Theory]
    [InlineData("f(x)=Erf(x)")]
    [InlineData("f=Function(BetaRegularized(1.5,2.5,x),x,0,1)")]
    [InlineData("f=Function(GammaRegularized(2,x),x,0,5)")]
    [InlineData("f(x)=atan2(x,1)")]
    public void SpecialFunctionsCanDriveDynamicGeometry(string definition)
    {
        var result = Evaluate(definition);

        Assert.Equal(GeometryKind.Function, result.Values["f"].Kind);
        Assert.NotEmpty(result.Values["f"].Paths);
    }

    [Fact]
    public void NestedFunctionCallsResolveRightToLeftAndFollowParameterChanges()
    {
        var document = new ConstructionDocument();
        document.Execute("a=2; f(x)=x+a; g(x)=2*x; value=f(g(f(3)))");
        var kernel = new ConstructionKernel();
        Assert.Equal(12, kernel.Evaluate(document.State).Values["value"].Number);
        document.Execute("a=3");
        Assert.Equal(15, kernel.Evaluate(document.State).Values["value"].Number);
    }

    [Fact]
    public void GeoGebraListOverloadsSupportMatricesAndWeightedValues()
    {
        var result = Evaluate("list={1,2,4}; weights={1,1,2}; mat={{1,2},{3,4}}; entry=Element(mat,2,1); " +
            "n=Length(list); s=Sum(list,2); t=Sum(list,weights); average=Mean(list,weights); p=Sum({(1,2),(2,3)}); q=Sum({\"x\",\"y\"})");
        Assert.Equal(3, result.Values["entry"].Number);
        Assert.Equal(3, result.Values["n"].Number);
        Assert.Equal(3, result.Values["s"].Number);
        Assert.Equal(11, result.Values["t"].Number);
        Assert.Equal(2.75, result.Values["average"].Number);
        Assert.Equal(new GeoVector(3, 5), result.Values["p"].Origin);
        Assert.Equal("xy", result.Values["q"].Display);
    }

    [Fact]
    public void GeoGebraCalculusOverloadsResolveDerivativeOrderBoundsAndInitialGuess()
    {
        var result = Evaluate("f(t)=t^3; d=Derivative(f,2); value=d(2); lo=1; hi=2; area=Integral(f,lo,hi); " +
            "p=2*area; g(x)=(x-5)*(x-10); r=Root(g,8,13); s=Root(g,6)");
        Assert.Equal(12, result.Values["value"].Number);
        Assert.Equal(3.75, result.Values["area"].Number, 8);
        Assert.Equal(7.5, result.Values["p"].Number, 8);
        Assert.Equal(10, result.Values["r"].Origin.X, 7);
        Assert.Equal(5, result.Values["s"].Origin.X, 7);
    }

    [Fact]
    public void ChangingOnlyTheViewDoesNotRaiseEvaluationChange()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(1,2);f(x)=x^2;g=Segment(A,(4,2))");
        int evaluations = 0, views = 0;
        document.EvaluationChanged += () => evaluations++;
        document.ViewChanged += () => views++;
        var kernel = new ConstructionKernel();
        var initial = kernel.Evaluate(document.State);

        document.SetView(document.State with { XMin = -20, XMax = 20 });
        var updated = kernel.Evaluate(document.State);

        Assert.Equal(0, evaluations);
        Assert.Equal(1, views);
        Assert.Equal(1, updated.EvaluatedObjects);
        Assert.Same(initial.Values["A"], updated.Values["A"]);
        Assert.Same(initial.Values["g"], updated.Values["g"]);
    }

    [Fact]
    public void GeoGebraArchiveImportsViewCommandsAndStyles()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        const string xml = """
            <geogebra><euclidianView><size width="1000" height="750"/><coordSystem xZero="500" yZero="375" scale="50" yscale="50"/><evSettings axes="true" grid="true"/></euclidianView><construction>
              <expression label="A" exp="(1, 2)" type="point"/><element type="point" label="A"><show object="true" label="true"/><objColor r="0.7843137254901961" g="0.0784313725490196" b="0.1568627450980392" alpha="1"/><coords x="1" y="2" z="1"/></element>
              <expression label="B" exp="(5, 2)" type="point"/><element type="point" label="B"><show object="true" label="true"/><objColor r="30" g="40" b="50" alpha="255"/><coords x="5" y="2" z="1"/></element>
              <command name="UnknownConstruction"><input a0="A"/><output a0="C"/></command>
              <element type="point" label="C"><coords x="4" y="6" z="2"/></element>
              <element type="line" label="l"><line x="0" y="1" z="-2"/></element>
              <command name="Midpoint"><input a0="A" a1="B"/><output a0="M"/></command>
              <element type="point" label="M"><show object="true" label="true"/></element>
              <command name="Segment"><input a0="A" a1="M"/><output a0="s"/></command>
              <element type="segment" label="s"><show object="true" label="false"/><lineStyle thickness="4"/></element>
              <expression label="a" exp="2"/><element type="numeric" label="a"/>
              <expression label="f" exp="f(x) = a * x"/><element type="function" label="f"/>
              <expression label="h" exp="h(x) = f(x) + 1"/><element type="function" label="h"><condition showObject="showCurve"/></element>
              <element type="boolean" label="showCurve"><value val="false"/></element>
              <expression label="surface" exp="surface(u,v) = a * u + v"/><element type="functionNVar" label="surface"/>
            </construction></geogebra>
            """;
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open())) writer.Write(xml);
            var imported = GeoGebraImport.Load(path);
            var document = new ConstructionDocument(); document.Load(imported.Snapshot);
            var kernel = new ConstructionKernel();
            var result = kernel.Evaluate(document.State);

            Assert.Equal(-10, imported.Snapshot.XMin);
            Assert.Equal(10, imported.Snapshot.XMax);
            Assert.Equal(new GeoVector(3, 2), result.Values["M"].Origin);
            Assert.Equal(0xFFC81428u, document.State.Objects.Single(item => item.Label == "A").Color);
            Assert.Equal(4, document.State.Objects.Single(item => item.Label == "s").LineWidth);
            Assert.Equal(new GeoVector(2, 3), result.Values["C"].Origin);
            Assert.Equal(2, result.Values["l"].Origin.Y);
            Assert.Equal(0xFF1E2832u, document.State.Objects.Single(item => item.Label == "B").Color);
            Assert.Equal(2, imported.Warnings.Count);
            Assert.Equal(GeometryKind.Function, result.Values["h"].Kind);
            Assert.Equal(21, result.Values["h"].Paths[0][^1].Y, 10);
            Assert.NotEmpty(result.Values["surface"].Faces);
            var curve = document.State.Objects.Single(item => item.Label == "h");
            Assert.False(result.IsVisible(curve));
            string hiddenSvg = ConstructionExport.Svg(document.State, result);
            document.Execute("Rename(showCurve,displayCurve); displayCurve=Checkbox(true)");
            var visible = kernel.Evaluate(document.State);
            Assert.True(visible.IsVisible(document.State.Objects.Single(item => item.Label == "h")));
            Assert.Same(result.Values["h"], visible.Values["h"]);
            Assert.NotEqual(hiddenSvg, ConstructionExport.Svg(document.State, visible));
            document.Execute("a=3");
            var edited = kernel.Evaluate(document.State);
            Assert.Equal(31, edited.Values["h"].Paths[0][^1].Y, 10);
            Assert.NotEqual(result.Values["surface"].Faces[0], edited.Values["surface"].Faces[0]);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Theory]
    [InlineData("Cube", 8, 6, 12)]
    [InlineData("Tetrahedron", 4, 4, 6)]
    [InlineData("Octahedron", 6, 8, 12)]
    [InlineData("Icosahedron", 12, 20, 30)]
    [InlineData("Dodecahedron", 20, 12, 30)]
    public void GeoGebraRegularSolidOutputsFollowTheirInputEdge(string command, int vertices, int faces, int edges)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        string xml = $"""
            <geogebra><construction>
              <element type="point3d" label="A"><coords x="0" y="0" z="0" w="1"/></element>
              <element type="point3d" label="B"><coords x="2" y="0" z="0" w="1"/></element>
              <command name="{command}"><input a0="A" a1="B" a2="xOyPlane"/>
                <output a0="solid" a1="C" a2="baseFace" a3="edgeAB"/></command>
              <element type="polyhedron" label="solid"/><element type="point3d" label="C"/>
              <element type="polygon3d" label="baseFace"/><element type="segment3d" label="edgeAB"/>
            </construction></geogebra>
            """;
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open()))
                writer.Write(xml);
            var imported = GeoGebraImport.Load(path);
            Assert.Empty(imported.Warnings);
            var document = new ConstructionDocument();
            document.Load(imported.Snapshot);
            var kernel = new ConstructionKernel();
            var initial = kernel.Evaluate(document.State).Values;
            Assert.All(initial, pair => Assert.True(pair.Value.Defined, pair.Value.Error));
            Assert.Equal(vertices, initial["solid"].Points.Count);
            Assert.Equal(faces, initial["solid"].FaceLoops.Count);
            Assert.Equal(edges, initial["solid"].Paths.Count);
            Assert.All(initial["solid"].Paths, edge => Assert.Equal(2, (edge[0] - edge[1]).Length, 10));
            Assert.Contains(new GeoVector(2, 0, 0), initial["edgeAB"].Paths.Single());
            Assert.Contains(initial["C"].Origin, initial["baseFace"].Points);
            Assert.Equal(0, initial["C"].Origin.Z, 10);

            document.Update("B", item => item with { Definition = "(0,4,0)" });
            var edited = kernel.Evaluate(document.State).Values;
            Assert.All(edited, pair => Assert.True(pair.Value.Defined, pair.Value.Error));
            Assert.Equal(-2 * initial["C"].Origin.Y, edited["C"].Origin.X, 10);
            Assert.Equal(2 * initial["C"].Origin.X, edited["C"].Origin.Y, 10);
            Assert.Contains(new GeoVector(0, 4, 0), edited["edgeAB"].Paths.Single());
            Assert.Contains(edited["C"].Origin, edited["baseFace"].Points);
            Assert.Equal(8 * initial["solid"].Number, edited["solid"].Number, 10);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ParametricCurveDerivativeRetainsItsDomainAndDynamicDependencies()
    {
        var document = new ConstructionDocument();
        document.Execute("a=3; order=2; c=Curve(a*p^2,p^3,p^4,p,1,2); d=CurveDerivative(c,order); e=Derivative(d); f=Derivative(Translate(c,(10,20,30)),2)");
        var kernel = new ConstructionKernel();
        var initial = kernel.Evaluate(document.State).Values;
        Assert.All(initial, pair => Assert.True(pair.Value.Defined, pair.Value.Error));
        Assert.Equal(new GeoVector(6, 6, 12), initial["d"].Paths.Single()[0]);
        Assert.Equal(new GeoVector(6, 12, 48), initial["d"].Paths.Single()[^1]);
        Assert.Equal(new GeoVector(0, 6, 24), initial["e"].Paths.Single()[0]);
        Assert.Equal(initial["d"].Paths.Single(), initial["f"].Paths.Single());

        document.Update("a", item => item with { Definition = "5" });
        document.Update("order", item => item with { Definition = "1" });
        var edited = kernel.Evaluate(document.State).Values;
        Assert.All(edited, pair => Assert.True(pair.Value.Defined, pair.Value.Error));
        Assert.Equal(new GeoVector(10, 3, 4), edited["d"].Paths.Single()[0]);
    }

    [Fact]
    public void GeoGebraGeneratedOutputsAndObjectScriptsRemainEditable()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        const string xml = """
            <geogebra><construction>
              <element type="point3d" label="A"><coords x="0" y="0" z="0" w="1"/></element>
              <element type="point3d" label="B"><coords x="2" y="0" z="0" w="1"/></element>
              <element type="point3d" label="C"><coords x="0" y="2" z="0" w="1"/></element>
              <element type="point3d" label="D"><coords x="0" y="0" z="3" w="1"/></element>
              <command name="Prism"><input a0="A" a1="B" a2="C" a3="D"/><output a0="p" a1="E" a2="F"/></command>
              <element type="point3d" label="E"><coords x="2" y="0" z="3" w="1"/></element>
              <element type="point3d" label="F"><coords x="0" y="2" z="3" w="1"/></element>
              <command name="Pyramid"><input a0="A" a1="B" a2="C" a3="D"/><output a0="q" a1="edgeDB"/></command>
              <element type="segment3d" label="edgeDB"/>
              <command name="Polygon"><input a0="A" a1="B" a2="4"/><output a0="square" a1="side" a2="Q"/></command>
              <element type="segment" label="side"/>
              <element type="point" label="Q"><coords x="2" y="2" z="1"/></element>
              <element type="numeric" label="n"><value val="1"/><javascript onUpdate="ggbApplet.setVisible('next', true);"/></element>
              <element type="button" label="next"><caption val="Next ("/><ggbscript val="SetValue(n,n+1)"/></element>
              <expression label="l" exp="y=n*x+2"/><element type="line" label="l"/>
              <element type="vector" label="v"><coords x="0" y="1" z="0"/></element>
              <command name="Line"><input a0="A" a1="v"/><output a0="m"/></command>
              <element type="line" label="m"/>
              <command name="Intersect"><input a0="l" a1="m"/><output a0="I"/></command>
              <element type="point" label="I"/>
              <command name="Circle"><input a0="A" a1="n"/><output a0="c"/></command>
              <element type="conic" label="c"/>
              <command name="PointIn"><input a0="c"/><output a0="inside"/></command>
              <element type="point" label="inside"><coords x="0.5" y="0.5" z="1"/></element>
            </construction></geogebra>
            """;
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open())) writer.Write(xml);
                using var init = new StreamWriter(archive.CreateEntry("geogebra_javascript.js").Open());
                init.WriteLine("function ggbOnInit() {}");
            }

            var imported = GeoGebraImport.Load(path);
            Assert.Empty(imported.Warnings);
            var document = new ConstructionDocument();
            document.Load(imported.Snapshot);
            var kernel = new ConstructionKernel();
            var initial = kernel.Evaluate(document.State);
            Assert.Equal(new GeoVector(2, 0, 3), initial.Values["E"].Origin);
            Assert.Equal(new GeoVector(0, 2, 3), initial.Values["F"].Origin);
            Assert.Equal("Next (", initial.Values["next"].Display);
            Assert.Equal(GeometryKind.Line, initial.Values["l"].Kind);
            Assert.Equal(GeometryKind.Vector, initial.Values["v"].Kind);
            Assert.Equal(new GeoVector(0, 2), initial.Values["I"].Origin);
            Assert.Equal(new GeoVector(.5, .5), initial.Values["inside"].Origin);
            Assert.True(ConstructionDocument.IsRegionPoint(document.State.Objects.Single(item => item.Label == "inside")));
            Assert.StartsWith("js:", document.State.Objects.Single(item => item.Label == "n").OnUpdate);

            document.Update("B", item => item with { Definition = "(4,0,0)" });
            document.Update("D", item => item with { Definition = "(0,0,5)" });
            document.RunScript(document.State.Objects.Single(item => item.Label == "next").OnClick);
            var edited = kernel.Evaluate(document.State);
            Assert.Equal(new GeoVector(4, 0, 5), edited.Values["E"].Origin);
            Assert.Equal(new GeoVector(0, 2, 5), edited.Values["F"].Origin);
            Assert.Contains(new GeoVector(0, 0, 5), edited.Values["edgeDB"].Paths.Single());
            Assert.Contains(new GeoVector(4, 0, 0), edited.Values["edgeDB"].Paths.Single());
            Assert.Equal(4, edited.Values["side"].Direction.Length, 10);
            Assert.Equal(4, edited.Values["Q"].Origin.X, 10);
            Assert.Equal(4, edited.Values["Q"].Origin.Y, 10);
            Assert.Equal(2, edited.Values["n"].Number);
            Assert.Equal(2, edited.Values["l"].Direction.Y / edited.Values["l"].Direction.X, 10);
            Assert.Equal(new GeoVector(1, 1), edited.Values["inside"].Origin);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void GeoGebraDynamicTextUsesItsImportedPointAnchorAndExportsItsContent()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open()))
                writer.Write("""
                    <geogebra><construction>
                      <element type="point" label="A"><coords x="1" y="2" z="1"/></element>
                      <element type="numeric" label="n"><value val="2"/></element>
                      <expression label="caption" exp="(&quot;Value &amp; = &quot; + n)"/>
                      <element type="text" label="caption"><startPoint exp="A"/></element>
                    </construction></geogebra>
                    """);
            var imported = GeoGebraImport.Load(path);
            Assert.Empty(imported.Warnings);
            var document = new ConstructionDocument();
            document.Load(imported.Snapshot);
            var kernel = new ConstructionKernel();
            var initial = kernel.Evaluate(document.State);
            Assert.Equal("Value & = 2", initial.Values["caption"].Display);
            Assert.Equal(new GeoVector(1, 2), initial.Values["caption"].TextAnchor);
            Assert.Contains("Value &amp; = 2", ConstructionExport.Svg(document.State, initial));

            document.Execute("A=(3,4); n=5");
            var edited = kernel.Evaluate(document.State);
            Assert.Equal("Value & = 5", edited.Values["caption"].Display);
            Assert.Equal(new GeoVector(3, 4), edited.Values["caption"].TextAnchor);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void GeoGebraListOperationsComposeWithCellRangesAndWeightedStatistics()
    {
        var result = Evaluate("A1=1;A2=2;A3=3;M=Flatten({A1:A3,{3,1}});"
            + "order=Sort({4,5,6},{2,3,1});unique=Unique(M);middle=Take(Reverse(M),2,3);"
            + "spread=SD(A1:A3,{1,2,1});med=Median(A1:A3,{1,2,1});prod=Product(k,k,1,5);"
            + "decreasing=Sequence(A3,A1);selected=First(\"甲乙丙\",2)");
        static double[] Numbers(GeometryValue value) => value.Items.Select(item => item.Number).ToArray();
        Assert.Equal(new double[] { 1, 2, 3, 3, 1 }, Numbers(result.Values["M"]));
        Assert.Equal(new double[] { 6, 4, 5 }, Numbers(result.Values["order"]));
        Assert.Equal(new double[] { 1, 2, 3 }, Numbers(result.Values["unique"]));
        Assert.Equal(new double[] { 3, 3 }, Numbers(result.Values["middle"]));
        Assert.Equal(Math.Sqrt(.5), result.Values["spread"].Number, 10);
        Assert.Equal(2, result.Values["med"].Number);
        Assert.Equal(120, result.Values["prod"].Number);
        Assert.Equal(new double[] { 3, 2, 1 }, Numbers(result.Values["decreasing"]));
        Assert.Equal("甲乙", result.Values["selected"].Display);
    }

    [Fact]
    public void SpreadsheetRangesTrackInteriorCellsAndSkipMissingCells()
    {
        var document = new ConstructionDocument();
        document.Execute("A1=1; A3=3; B1=4; B3=6; L=CellRange($B$3,$A$1,\"numeric\"); n=Sum(A1:B3); copy=$A$3");
        var kernel = new ConstructionKernel();
        var initial = kernel.Evaluate(document.State).Values;
        Assert.All(initial, pair => Assert.True(pair.Value.Defined, pair.Value.Error));
        Assert.Equal(new[] { 1d, 3d, 4d, 6d }, initial["L"].Items.Select(value => value.Number));
        Assert.Equal(14, initial["n"].Number);
        Assert.Equal(3, initial["copy"].Number);
        Assert.False(ConstructionKernel.DependsOn(document.State, "n", "B2"));

        document.Execute("B2=5");
        Assert.True(ConstructionKernel.DependsOn(document.State, "n", "B2"));
        Assert.Equal(19, kernel.Evaluate(document.State).Values["n"].Number);
        document.Execute("A3=30");
        Assert.Equal(46, kernel.Evaluate(document.State).Values["n"].Number);
        document.Execute("Delete(B2)");
        Assert.Equal(41, kernel.Evaluate(document.State).Values["n"].Number);
    }

    [Fact]
    public void SpreadsheetEditsShareAnUndoTransactionAndKeepAbsoluteReferences()
    {
        var document = new ConstructionDocument();
        document.Execute("total=Sum(A1:B2)");
        var kernel = new ConstructionKernel();
        Assert.Equal("$A3+D$2+$A$1+\"B3\"", SpreadsheetCell.ShiftReferences("$A1+B$2+$A$1+\"B3\"", 2, 2));
        document.SetSpreadsheetCells(new Dictionary<SpreadsheetCell, string>
        {
            [new(1, 1)] = "2",
            [new(1, 2)] = "=$A$1+1",
            [new(2, 2)] = "A2*2",
        });
        Assert.Equal(11, kernel.Evaluate(document.State).Values["total"].Number);
        document.Undo();
        Assert.Single(document.State.Objects);
        document.Redo();
        document.SetSpreadsheetCells(new Dictionary<SpreadsheetCell, string> { [new(2, 2)] = "" });
        Assert.Equal(5, kernel.Evaluate(document.State).Values["total"].Number);
    }

    [Fact]
    public void ProbabilityAndInferenceCommandsMatchDocumentedOverloads()
    {
        var values = Evaluate("""
            normalP=Normal(0,1,0,true); density=Normal(0,1,0,false); q=InverseNormal(0,1,0.975)
            bin=BinomialDist(10,0.5,5,false); zip=Zipf(10,1,5,false); pas=Pascal(1,1/6,2,false); b=Bernoulli(0.2,false)
            lower=Uniform(0,10,2); gammaP=Gamma(2,1,1,true); gammaValue=Gamma(5)
            t=TTest({1,2,3,4,5},3,"<"); paired=TTestPaired({1,2,3,4,5},{1,1,3,5,5},"<")
            chi=ChiSquaredTest({{1,2,1},{3,2,3}}); ci=ZMeanEstimate(4,2,100,0.95); pooled=TTest2(4,1,12,4,2,14,"≠",true)
            """).Values;
        Assert.All(values.Values, value => Assert.True(value.Defined, value.Error));
        Assert.Equal(.5, values["normalP"].Number, 12);
        Assert.Equal(1 / Math.Sqrt(Math.Tau), values["density"].Number, 12);
        Assert.Equal(1.95996398454005, values["q"].Number, 10);
        Assert.Equal(252d / 1024, values["bin"].Number, 12);
        Assert.Equal(504d / 7381, values["zip"].Number, 12);
        Assert.Equal(25d / 216, values["pas"].Number, 12);
        Assert.Equal(2, values["b"].Paths.Count);
        Assert.Equal(.2, values["lower"].Number, 12);
        Assert.Equal(1 - 2 / Math.E, values["gammaP"].Number, 12);
        Assert.Equal(24, values["gammaValue"].Number, 10);
        Assert.Equal(.5, values["t"].Items[0].Number, 12);
        Assert.Equal(.5, values["paired"].Items[0].Number, 12);
        Assert.Equal(.75, values["chi"].Items[1].Number, 12);
        Assert.Equal(3.608007203091989, values["ci"].Items[0].Number, 10);
        Assert.Equal(1, values["pooled"].Items[0].Number, 12);
    }

    [Fact]
    public void MeasurementsAndQuadricEndsEvaluateWithDynamicInputs()
    {
        var values = Evaluate("""
            A=(0,0); B=(6,0); C=(0,8); p=Polygon(A,B,C); angles=InteriorAngles(p); c=Incircle(A,B,C)
            ratio=AffineRatio((-1,1),(1,1),(4,1)); cr=CrossRatio((-1,1),(1,1),(3,1),(4,1))
            w=Barycenter({A,B},{2,1}); line=-2x+3y+1=0; dir=Direction(line); d=Dimension((1,2,0))
            s=Segment(A,B); P=ClosestPoint(s,(12,5)); Q=ClosestPointRegion(p,(1,2)); f(x)=x^2; R=ClosestPoint(f,(0,-1))
            cone=Cone((0,0,0),(0,0,3),2); caps=Ends(cone)
            """).Values;
        Assert.All(values.Values, value => Assert.True(value.Defined, value.Error));
        Assert.Equal(new GeoVector(2, 2), values["c"].Origin);
        Assert.Equal(2, values["c"].Radius, 12);
        Assert.Equal(Math.PI, values["angles"].Items.Sum(item => item.Number), 12);
        Assert.Equal(2.5, values["ratio"].Number, 12);
        Assert.Equal(1.2, values["cr"].Number, 12);
        Assert.Equal(new GeoVector(2, 0), values["w"].Origin);
        Assert.Equal(new GeoVector(3, 2), values["dir"].Direction);
        Assert.Equal(3, values["d"].Number);
        Assert.Equal(new GeoVector(6, 0), values["P"].Origin);
        Assert.Equal(new GeoVector(1, 2), values["Q"].Origin);
        Assert.Equal(0, values["R"].Origin.X, 7);
        Assert.Equal(new GeoVector(0, 0, 3), values["caps"].Items[1].Origin);
        Assert.Equal(GeometryKind.Circle, values["caps"].Items[0].Kind);
    }

    [Fact]
    public void SpreadsheetChartsAndFunctionTablesFollowTheirDefinitions()
    {
        var document = new ConstructionDocument();
        document.Execute("""
            A1=0;A2=1;A3=2;h=Histogram({0,1,2},A1:A3,false);hr=HistogramRight({0,1,2},A1:A3,false)
            dots=DotPlot({2,5,3,4,3,5,3}); bars=BarChart(2,6,{1,3}); box=BoxPlot(0,1,{1,2,3,4,5})
            f=FitPoly({(-1,2),(0,1),(1,2),(2,5)},2); g=Function(x^2,x,0,2); samples=FunctionPoints(g,-1,3,1)
            """);
        var kernel = new ConstructionKernel();
        var result = kernel.Evaluate(document.State);
        Assert.All(result.Values, pair => Assert.True(pair.Value.Defined, pair.Key + " · " + pair.Value.Error));
        Assert.Equal(new[] { 1d, 2d }, result.Values["h"].Paths.Select(path => path.Max(point => point.Y)));
        Assert.Equal(new[] { 2d, 1d }, result.Values["hr"].Paths.Select(path => path.Max(point => point.Y)));
        Assert.Equal(7, result.Values["dots"].Points.Count);
        Assert.Equal(8, result.Values["bars"].Number);
        Assert.Equal(3, result.Values["box"].Number);
        Assert.Equal(10, Assert.Single(ConstructionKernel.FunctionValues(document.State, result, "f", [3])), 10);
        var values = ConstructionKernel.FunctionValues(document.State, result, "g", [-1, 0, 2, 3]);
        Assert.Equal(new[] { double.NaN, 0d, 4d, double.NaN }, values);
        Assert.Equal(new[] { new GeoVector(0, 0), new GeoVector(1, 1), new GeoVector(2, 4) }, result.Values["samples"].Points);

        document.Execute("A2=.5");
        Assert.Equal(new[] { 2d, 1d }, kernel.Evaluate(document.State).Values["h"].Paths.Select(path => path.Max(point => point.Y)));
    }

    [Fact]
    public void RelationResultsExposeProofDetailsAsAList()
    {
        var result = Evaluate("""
            A=(0,0); B=(4,1); l=Line(A,B); m=Parallel((2,0),l); p=Barycenter({A,B},{2,3})
            r=Relation(l,m); q=ProveDetails(l∥m); b=Element(q,1); w=Prove(IsOnPath(p,l)); u=ProveDetails(FakePredicate(A,B))
            """).Values;
        Assert.Equal(1, result["r"].Items[0].Number);
        Assert.Equal(0, result["r"].Items[1].Number);
        Assert.Equal(GeometryKind.Boolean, result["b"].Kind);
        Assert.Equal(1, result["b"].Number);
        Assert.Equal(1, result["w"].Number);
        Assert.Equal(GeometryKind.List, result["u"].Kind);
        Assert.Empty(result["u"].Items);
    }

    [Fact]
    public void LocusEquationEliminatesTheMovingPointAndUpdatesWithTheFocus()
    {
        var document = new ConstructionDocument();
        document.Execute("""
            A=(-3,0); B=(3,0); F=(0,2); d=Line(A,B); P=Point(d)
            l=Perpendicular(P,d); m=PerpendicularBisector(F,P); Q=Intersect(l,m)
            c=LocusEquation(Q,P); law=LocusEquation(AreCollinear(A,B,F),F)
            """);
        var kernel = new ConstructionKernel();
        var result = kernel.Evaluate(document.State);
        Assert.All(result.Values, pair => Assert.True(pair.Value.Defined, pair.Key + " · " + pair.Value.Error));
        Assert.Equal(GeometryKind.Line, result.Values["law"].Kind);
        var equation = ComputerAlgebra.Parse(MathSyntax.EquationDifference(result.Values["c"].Expression));
        Assert.Equal(0, ComputerAlgebra.Real(equation.Substitute("x", 2).Substitute("y", 2)), 10);
        Assert.True(Math.Abs(ComputerAlgebra.Real(equation.Substitute("x", 2).Substitute("y", 3))) > .01);
        document.Execute("F=(0,4)");
        var updated = kernel.Evaluate(document.State).Values["c"];
        Assert.True(updated.Defined, updated.Error);
        equation = ComputerAlgebra.Parse(MathSyntax.EquationDifference(updated.Expression));
        Assert.Equal(0, ComputerAlgebra.Real(equation.Substitute("x", 4).Substitute("y", 4)), 10);
    }

    [Fact]
    public void CopyPasteRemapsObjectAndToolNamesAndKeepsDynamicDependencies()
    {
        var source = new ConstructionDocument();
        source.Execute("DefineTool(GetMiddle,{U,V},Midpoint(U,V)); A=(0,0); B=(4,0); M=GetMiddle(A,B); S=(99,99)");
        var clipboard = source.CopyConstruction("M");
        Assert.Equal(new[] { "A", "B", "M" }, clipboard.Objects.Select(item => item.Label));
        var target = new ConstructionDocument();
        target.Execute("DefineTool(GetMiddle,{U,V},Segment(U,V)); A=(12,50); M=(99,99)");
        string pasted = target.PasteConstruction(clipboard, secondary: true);
        var origin = new ConstructionKernel();
        Assert.Equal(new GeoVector(2, 0), origin.Evaluate(target.State).Values[pasted].Origin);
        Assert.Equal(new GeoVector(99, 99), origin.Evaluate(target.State).Values["M"].Origin);
        Assert.Equal(2, target.State.Tools.Count);
        var pastedItem = target.State.Objects.Single(item => item.Label == pasted);
        Assert.True(pastedItem.ShowInSecondaryGraphics && pastedItem.HideInPrimaryGraphics && pastedItem.Visible);
        Assert.False(target.State.Objects.Single(item => item.Label == "B").Visible);
        target.Execute("B=(8,0)");
        Assert.Equal(new GeoVector(4, 0), origin.Evaluate(target.State).Values[pasted].Origin);
        target.Undo();
        target.Undo();
        Assert.Equal(2, target.State.Objects.Count);
        Assert.Single(target.State.Tools);

        string duplicate = source.PasteConstruction(clipboard);
        Assert.Equal(5, source.State.Objects.Count);
        source.Execute("A=(2,0)");
        Assert.Equal(new GeoVector(3, 0), origin.Evaluate(source.State).Values[duplicate].Origin);
    }

    [Fact]
    public void DynamicCoordinatesMoveTheDriverAndKeepTheOriginalDefinition()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(0,0); P=DynamicCoordinates(A,round(x(A)),round(y(A))); Q=Translate(P,Vector((2,1)))");
        var kernel = new ConstructionKernel();
        var initial = kernel.Evaluate(document.State);
        Assert.True(document.MovePoint(initial, "P", new(3.4, 2.8)));
        var values = kernel.Evaluate(document.State).Values;
        Assert.Equal(new GeoVector(3.4, 2.8), values["A"].Origin);
        Assert.Equal(new GeoVector(3, 3), values["P"].Origin);
        Assert.Equal(new GeoVector(5, 4), values["Q"].Origin);
        Assert.Equal("DynamicCoordinates(A,round(x(A)),round(y(A)))", document.State.Objects[1].Definition);
        document.Undo();
        Assert.Equal(new GeoVector(0, 0), kernel.Evaluate(document.State).Values["P"].Origin);
        document.Update("A", item => item with { Fixed = true });
        Assert.False(document.MovePoint(kernel.Evaluate(document.State), "P", new(1, 1)));
    }

    [Fact]
    public void StatisticalAndNumberTheoryCommandsUseDocumentedArithmetic()
    {
        var values = Evaluate("""
            P={(1,1),(2,3),(3,7)}; cov=Covariance(P); corr=CorrelationCoefficient(P); ranks=Spearman(P)
            c=CountIf(x<3,{1,2,3,4,5}); k=KeepIf(x(A)<3,A,P); freq=Frequency(true,{0,0,0,1,1,2})
            p=Percentile({1,2,3,4},0.25); weighted=Percentile({1,2,3},{1,2,3},0.5); modes=Mode({1,2,3,4})
            g=ExtendedGCD(240,46); d=DivisorsList(15); n=NextPrime(10000); residue=ModularExponent(5,12,13)
            text=ToBase(255,16); a=FromBase(text,16); division=Division(x^2+3*x+1,x-1)
            b=FitExp({(0,2),(1,4),(2,8)}); fit=RSquare({(0,2),(1,4),(2,8)},b)
            """).Values;
        Assert.Equal(2, values["cov"].Number, 10);
        Assert.True(values["corr"].Number > .9);
        Assert.Equal(1, values["ranks"].Number, 10);
        Assert.Equal(2, values["c"].Number);
        Assert.Equal(2, values["k"].Items.Count);
        Assert.Equal(new[] { 3d, 5d, 6d }, values["freq"].Items.Select(item => item.Number));
        Assert.Equal(1.25, values["p"].Number);
        Assert.Equal(2.5, values["weighted"].Number);
        Assert.Empty(values["modes"].Items);
        Assert.Equal(new[] { -9d, 47d, 2d }, values["g"].Items.Select(item => item.Number));
        Assert.Equal(new[] { 1d, 3d, 5d, 15d }, values["d"].Items.Select(item => item.Number));
        Assert.Equal(10007, values["n"].Number);
        Assert.Equal(1, values["residue"].Number);
        Assert.Equal("FF", values["text"].Display);
        Assert.Equal(255, values["a"].Number);
        Assert.Equal(5, values["division"].Items[1].Number);
        Assert.Equal(1, values["fit"].Number, 10);
    }

    [Fact]
    public void RoundSolidsWithCircleBaseExposeTheirPartsAndRespectSignedHeight()
    {
        var values = Evaluate("""
            base=Circle((0,0,1),2); c=Cylinder(base,-3); cone=Cone(base,4);
            top=Top(c); apex=Top(cone); side=SurfaceArea(Side(c)); unbounded=InfiniteCylinder(xAxis,2); doubleCone=Cone((0,0,0),Vector((0,0,1)),30°)
            """).Values;
        Assert.Equal(new GeoVector(0, 0, -2), values["top"].Origin);
        Assert.Equal(new GeoVector(0, 0, 5), values["apex"].Origin);
        Assert.Equal(12 * Math.PI, values["side"].Number, 10);
        Assert.Equal(GeometryKind.Surface, values["unbounded"].Kind);
        Assert.Equal(GeometryKind.Surface, values["doubleCone"].Kind);
    }

    [Fact]
    public void GeoGebraRoundSolidOutputsFollowTheirOriginalInputs()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        try
        {
            using (var archive = ZipFile.Open(file, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open()))
                writer.Write("""
                    <geogebra><construction>
                    <expression label="A" exp="(0,0,1)"/><expression label="B" exp="(0,0,4)"/>
                    <expression label="h" exp="3"/><expression label="r" exp="2"/>
                    <command name="Cylinder"><input a0="A" a1="B" a2="r"/><output a0="c" a1="bottom" a2="cap" a3="side"/></command>
                    <element type="conic3d" label="bottom"/><element type="conic3d" label="cap"/>
                    <element type="quadricpart" label="side"/>
                    <command name="Cylinder"><input a0="bottom" a1="h"/><output a0="extruded" a1="upper" a2="outside"/></command>
                    <element type="conic3d" label="upper"/><element type="quadricpart" label="outside"/>
                    <command name="Cone"><input a0="A" a1="B" a2="r"/><output a0="cone" a1="coneBase" a2="coneSide"/></command>
                    <element type="conic3d" label="coneBase"/><element type="quadricpart" label="coneSide"/>
                    <command name="Ends"><input a0="cone"/><output a0="coneBottom" a1="apex"/></command>
                    </construction></geogebra>
                    """);
            var document = new ConstructionDocument();
            document.Load(GeoGebraImport.Load(file).Snapshot);
            var kernel = new ConstructionKernel();
            var values = kernel.Evaluate(document.State).Values;
            Assert.Equal(new GeoVector(0, 0, 1), values["bottom"].Origin);
            Assert.Equal(new GeoVector(0, 0, 4), values["cap"].Origin);
            Assert.Equal(GeometryKind.Surface, values["side"].Kind);
            Assert.Equal(new GeoVector(0, 0, 4), values["upper"].Origin);
            Assert.Equal(GeometryKind.Surface, values["outside"].Kind);
            Assert.Equal(new GeoVector(0, 0, 1), values["coneBottom"].Origin);
            Assert.Equal(new GeoVector(0, 0, 4), values["apex"].Origin);
            document.Execute("h=-2; r=4; B=(0,0,5)");
            values = kernel.Evaluate(document.State).Values;
            Assert.Equal(4, values["coneBase"].Radius);
            Assert.Equal(new GeoVector(0, 0, 5), values["apex"].Origin);
            Assert.Equal(new GeoVector(0, 0, -1), values["upper"].Origin);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void SpreadsheetLookupTracksDependenciesAndFillCopiesIndependentValues()
    {
        var document = new ConstructionDocument();
        document.Execute("""
            a=2; c=Circle((0,0),a); FillCells(B1,{{a,3},{5,7}}); FillCells(D1:E2,c);
            FillColumn(6,{a,8}); FillRow(4,{a,9}); j=2; lookup=Cell(j,1)+10; column=ColumnName(B2)
            """);
        var kernel = new ConstructionKernel();
        var values = kernel.Evaluate(document.State).Values;
        Assert.Equal(12, values["lookup"].Number);
        Assert.Equal("B", values["column"].Display);
        Assert.Equal(7, values["C2"].Number);
        Assert.Equal(8, values["F2"].Number);
        Assert.Equal(9, values["B4"].Number);
        Assert.Equal(2, values["E2"].Radius);
        document.Execute("a=8; j=3; C1=6");
        values = kernel.Evaluate(document.State).Values;
        Assert.Equal(16, values["lookup"].Number);
        Assert.Equal(2, values["B1"].Number);
        Assert.Equal(2, values["E2"].Radius);
        Assert.Throws<FormatException>(() => document.Execute("FillCells(B1,{{100},{1,2}})"));
        document.Execute("FillCells(B1:C1,1)");
        Assert.Equal(1, kernel.Evaluate(document.State).Values["C1"].Number);
        document.Undo();
        Assert.Equal(6, kernel.Evaluate(document.State).Values["C1"].Number);
    }

    [Fact]
    public void SpreadsheetDragFillRepeatsFormulasWithRelativeAndAbsoluteAddresses()
    {
        var document = new ConstructionDocument();
        document.Execute("A1=1; A2=2; A3=3; A4=4; B1=A1+$A$1; B2=2*A2+$A$1");
        document.ExtendSpreadsheetFill(new(2, 1), new(2, 2), new(2, 4));
        var values = new ConstructionKernel().Evaluate(document.State).Values;
        Assert.Equal(4, values["B3"].Number);
        Assert.Equal(9, values["B4"].Number);
        Assert.Equal("2*A4+$A$1", document.State.Objects.Single(item => item.Label == "B4").Definition);
        document.Undo();
        Assert.DoesNotContain(document.State.Objects, item => item.Label is "B3" or "B4");
    }

    [Fact]
    public void ClosestPointInEllipseUsesTheEuclideanProjection()
    {
        var values = Evaluate("e=Ellipse((-4,0),(4,0),5); A=(6,4); P=ClosestPointRegion(e,A); Q=ClosestPointRegion(e,(1,1,4))").Values;
        var point = values["P"].Origin;
        var normal = new GeoVector(point.X / 25, point.Y / 9);
        Assert.Equal(1, point.X * point.X / 25 + point.Y * point.Y / 9, 9);
        Assert.True(Math.Abs((values["A"].Origin - point).Cross(normal).Z) < 1e-9);
        Assert.Equal(new GeoVector(1, 1), values["Q"].Origin);
    }

    [Fact]
    public void SpreadsheetOperationTableReevaluatesWhenItsArgumentsChange()
    {
        var document = new ConstructionDocument();
        document.Execute("a=2; A1=Surface(a*x+y); B1=3; A2=4; B2=SpreadsheetEvaluate(A1,B1,A2)");
        var kernel = new ConstructionKernel();
        Assert.Equal(10, kernel.Evaluate(document.State).Values["B2"].Number);
        document.Execute("a=3; A2=5");
        Assert.Equal(14, kernel.Evaluate(document.State).Values["B2"].Number);
    }

    [Fact]
    public void CompassCircleCanProveItsCenterAndEqualRadius()
    {
        var values = Evaluate("""
            A=(0,0); B=(2,0); C=(0,3); s=Segment(A,B); c=Compass(A,B,C); M=Center(c);
            p=Prove(AreEqual(M,C)); q=Prove(AreEqual(Radius(c),Length(s)))
            """).Values;
        Assert.Equal("true · 符号恒等式证明", values["p"].Display);
        Assert.Equal("true · 符号恒等式证明", values["q"].Display);
    }

    [Fact]
    public void FunctionInspectorReportsDerivativesAndBoundedStatistics()
    {
        var document = new ConstructionDocument();
        document.Execute("a=2; f(x)=a*x^2-2; restricted=Function(t^2,t,0,2)");
        var evaluated = new ConstructionKernel().Evaluate(document.State);
        var points = ConstructionKernel.InspectFunction(document.State, evaluated, "f", [0, 1, 2]);
        Assert.Equal(new FunctionSample(1, 0, 4, 4), points[1]);
        var interval = ConstructionKernel.InspectFunctionInterval(document.State, evaluated, "f", -1, 1);
        Assert.Equal(new GeoVector(0, -2), interval.Minimum);
        Assert.Equal(0, interval.Maximum.Y);
        Assert.Equal(new[] { -1d, 1d }, interval.Roots);
        Assert.Equal(-8d / 3, interval.Integral, 10);
        Assert.Equal(8d / 3, interval.Area, 10);
        Assert.Equal(-4d / 3, interval.Mean, 10);
        Assert.True(interval.Length > 2);
        var domain = ConstructionKernel.InspectFunction(document.State, evaluated, "restricted", [-1, 1, 3]);
        Assert.True(double.IsNaN(domain[0].Y) && double.IsNaN(domain[2].Y));
        Assert.Equal(new FunctionSample(1, 1, 2, 2), domain[1]);
    }

    [Fact]
    public void CasWorksheetEditsRecalculateDynamicReferencesAndKeepStaticReferences()
    {
        var document = new ConstructionDocument();
        document.Execute("a=3");
        var context = new ConstructionKernel().Evaluate(document.State);
        document.SetCasRows([new("a*2"), new("$1+1")]);
        var first = CasWorksheet.Evaluate(document.State, context, default);
        var frozen = CasWorksheet.Prepare("#1*3;", 2, first);
        document.SetCasRows([new("a*4"), new("$1+1"), frozen, new("g(t):=t^2"), new("g(3)+$2")]);
        var decoded = ConstructionExport.Decode(ConstructionExport.Encode(document.State));
        var rows = CasWorksheet.Evaluate(decoded, context, default);
        Assert.Equal("13", rows[1].Result?.Exact);
        Assert.Equal("18", rows[2].Result?.Exact);
        Assert.Equal("22", rows[4].Result?.Exact);
        Assert.True(decoded.CasRows[2].HideOutput);
        var removed = CasWorksheet.Remove(decoded.CasRows, 0);
        Assert.DoesNotContain(removed, row => row.Input == decoded.CasRows[0].Input);
        Assert.Equal("$0+1", removed[0].Input);
        document.Undo();
        Assert.Equal(2, document.State.CasRows.Count);
    }

    [Fact]
    public void CasAssignmentsShareObjectsWithGraphicsAndSurviveRowEdits()
    {
        var document = new ConstructionDocument();
        document.Execute("a=3; t=100");
        document.SetCasRows([new("a*2"), new("b:=$+1"), new("f(t):=b*t^2")]);
        document.Execute("P=(2,f(2))");
        var kernel = new ConstructionKernel();
        var value = kernel.Evaluate(document.State);
        Assert.Equal(7, value.Values["b"].Number);
        Assert.Equal(28, value.Values["P"].Origin.Y);
        Assert.Equal("7", CasWorksheet.Evaluate(document.State, value, default)[1].Result?.Exact);

        document.SetCasRows(CasWorksheet.Insert(document.State.CasRows, 1));
        Assert.Equal("b:=$1+1", document.State.CasRows[2].Input);
        Assert.Equal(28, kernel.Evaluate(document.State).Values["P"].Origin.Y);
        document.Execute("a=4; Rename(b,n)");
        value = kernel.Evaluate(document.State);
        Assert.Equal(36, value.Values["P"].Origin.Y);
        Assert.Equal("n:=$1+1", document.State.CasRows[2].Input);

        document.Execute("n=5");
        value = kernel.Evaluate(document.State);
        Assert.Equal("n:=5", document.State.CasRows[2].Input);
        Assert.Equal(20, value.Values["P"].Origin.Y);
        document.Undo();
        Assert.Equal(36, kernel.Evaluate(document.State).Values["P"].Origin.Y);

        document.SetCasRows(CasWorksheet.Remove(document.State.CasRows, 0));
        Assert.False(kernel.Evaluate(document.State).Values["n"].Defined);
        document.Undo();
        Assert.Equal(36, kernel.Evaluate(document.State).Values["P"].Origin.Y);
    }

    [Fact]
    public void CasSolvesNumericSystemsAndComplexEquationsAndEliminatesVariables()
    {
        var numerical = Assert.IsType<Entity.Set.FiniteSet>(ComputerAlgebra.Evaluate("NSolutions(x^2-4=0,x)"));
        var roots = numerical.Elements.Select(ComputerAlgebra.Real).Order().ToArray();
        Assert.Equal(-2, roots[0], 10);
        Assert.Equal(2, roots[1], 10);
        var system = Assert.IsType<Entity.Set.FiniteSet>(ComputerAlgebra.Evaluate(
            "NSolutions({a^2+b=5,a-b=1},{a=2.1,b=.9})"));
        var solution = Assert.IsType<Entity.Set.FiniteSet>(Assert.Single(system.Elements));
        Assert.Contains(solution.Elements, entry => Math.Abs(ComputerAlgebra.Real(entry) - 2) < 1e-10);
        Assert.Contains(solution.Elements, entry => Math.Abs(ComputerAlgebra.Real(entry) - 1) < 1e-10);
        var complex = Assert.IsType<Entity.Set.FiniteSet>(ComputerAlgebra.Evaluate("CSolve(a^2=-1,a)"));
        Assert.Equal(2, complex.Elements.Count());
        Assert.Contains("i", complex.ToString());
        var elimination = Assert.IsType<Entity.Set.FiniteSet>(ComputerAlgebra.Evaluate("Eliminate({x^2+x,y^2-x},{x})"));
        var reduced = Assert.Single(elimination.Elements);
        Assert.Equal(20, ComputerAlgebra.Real(reduced.Substitute("y", 2)));
        Assert.Single(reduced.Vars);
    }

    [Fact]
    public void GeoGebraPublicCasXmlRestoresSharedDefinitionsAndComments()
    {
        var document = new ConstructionDocument();
        document.Execute("a=3");
        document.SetCasRows([new("b:=2*a"), new("f(t):=b*t^2"), new("步骤 $1;", IsText: true)]);
        document.Execute("A=(1,f(1))");
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        try
        {
            var kernel = new ConstructionKernel();
            var warnings = GeoGebraExport.Save(file, document.State, kernel.Evaluate(document.State));
            Assert.Empty(warnings);
            using (var archive = ZipFile.Open(file, ZipArchiveMode.Update))
                archive.GetEntry("inkcanvas/construction.json")!.Delete();
            var result = GeoGebraImport.Load(file);
            Assert.Empty(result.Warnings);
            Assert.False(result.RestoredNative);
            document.Load(result.Snapshot);
            Assert.True(document.State.CasRows[2].IsText);
            Assert.Equal("步骤 $1;", document.State.CasRows[2].Input);
            Assert.Equal(6, kernel.Evaluate(document.State).Values["A"].Origin.Y);
            document.Execute("a=5");
            Assert.Equal(10, kernel.Evaluate(document.State).Values["A"].Origin.Y);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void CasSupportsDirectionalLimitsAndReducedRowEchelonForm()
    {
        Assert.Equal(1, ComputerAlgebra.Real(ComputerAlgebra.Evaluate("Limit(sin(x)/x,0)")), 10);
        Assert.Equal(-1, ComputerAlgebra.Real(ComputerAlgebra.Evaluate("LimitBelow(abs(x)/x,x,0)")), 10);
        Assert.Equal(ComputerAlgebra.Calculate("x+2").Exact, ComputerAlgebra.Calculate("LeftSide(x+2=3*x+1)").Exact);
        Assert.Equal(ComputerAlgebra.Calculate("[[1,2,0],[0,0,1]]").Exact,
            ComputerAlgebra.Calculate("ReducedRowEchelonForm([[1,2,3],[2,4,8]])").Exact);
    }

    [Fact]
    public void GeoGebraMatrixPolynomialAndListCommandsCompose()
    {
        var document = new ConstructionDocument();
        document.Execute("""
            A1=2; m={{A1,3},{1,2}}; r=Transpose(m); rnk=MatrixRank(r); identity=Identity(3);
            f(x)=x^2-4*x+7; completed=CompleteSquare(f); coefficients=Coefficients(f); degree=Degree(f);
            t=TaylorPolynomial(f,2,1); curve=Polynomial({(1,1),(2,3),(3,6)});
            values=Insert({2,5},{1,3},2); idx=IndexOf(5,values); u=Union(values,{1,7}); pts=PointList({{1,2},{4,5}})
            """);
        var state = document.State;
        var evaluated = new ConstructionKernel().Evaluate(state);
        var values = evaluated.Values;
        Assert.All(values.Values, value => Assert.True(value.Defined, value.Error));
        Assert.Equal(3, values["r"].Items[1].Items[0].Number);
        Assert.Equal(2, values["rnk"].Number);
        Assert.Equal(1, values["identity"].Items[2].Items[2].Number);
        Assert.Equal(new[] { 1d, -4d, 7d }, values["coefficients"].Items.Select(item => item.Number));
        Assert.Equal(2, values["degree"].Number);
        Assert.Equal(3, ConstructionKernel.FunctionValues(state, evaluated, "completed", [2])[0], 10);
        Assert.Equal(3, ConstructionKernel.FunctionValues(state, evaluated, "t", [3])[0], 10);
        Assert.Equal(new[] { 1d, 3d, 6d }, ConstructionKernel.FunctionValues(state, evaluated, "curve", [1, 2, 3]));
        Assert.Equal(3, values["idx"].Number);
        Assert.Equal(new[] { 1d, 2d, 5d, 3d, 7d }, values["u"].Items.Select(item => item.Number));
        Assert.Equal(new GeoVector(4, 5), values["pts"].Items[1].Origin);
    }

    [Fact]
    public void GeoGebraArcAndRootsOverloadsPreserveTheOriginalObjects()
    {
        var values = Evaluate("""
            c=Circle((1,1),2); arc=Arc(c,0,pi/2); s=Sector(c,(3,1),(1,3)); ca=CircularArc((1,1),(3,1),(1,3))
            f(x)=x^2-1; roots=Roots(f,-2,2)
            """).Values;
        Assert.All(values.Values, value => Assert.True(value.Defined, value.Error));
        Assert.Equal(new GeoVector(3, 1), values["arc"].Paths[0][0]);
        Assert.Equal(Math.PI, values["arc"].Number, 10);
        Assert.Equal(Math.PI, values["ca"].Number, 10);
        Assert.Equal(Math.PI, values["s"].Number, 10);
        Assert.Equal(new[] { -1d, 1d }, values["roots"].Points.Select(point => point.X));
    }

    [Fact]
    public void ProtocolReorderingRespectsDependenciesAndUndoes()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(0,0);B=(2,0);M=Midpoint(A,B);n=3");
        Assert.Throws<InvalidOperationException>(() => document.MoveConstructionStep("M", 1));
        Assert.Throws<InvalidOperationException>(() => document.MoveConstructionStep("A", 2));
        document.MoveConstructionStep("n", 0);
        Assert.Equal(new[] { "n", "A", "B", "M" }, document.State.Objects.Select(item => item.Label));
        document.Undo();
        Assert.Equal(new[] { "A", "B", "M", "n" }, document.State.Objects.Select(item => item.Label));
    }

    [Fact]
    public void GeoGebraImportsSecondaryGraphicsAndBreakpoints()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        try
        {
            using (var archive = ZipFile.Open(file, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open()))
            {
                writer.Write("""
                    <geogebra><euclidianView><coordSystem xZero="400" yZero="300" scale="40"/></euclidianView>
                    <euclidianView><viewNumber viewNo="2"/><size width="600" height="400"/>
                    <coordSystem xZero="200" yZero="100" scale="20"/><evSettings axes="false" grid="true"/></euclidianView>
                    <construction><element type="point" label="A"><show object="true" label="true" ev="3"/>
                    <coords x="2" y="3" z="1"/><breakpoint val="true"/></element></construction></geogebra>
                    """);
            }
            var state = GeoGebraImport.Load(file).Snapshot;
            Assert.Equal(-10, state.XMin);
            Assert.Equal(new GraphicsViewport(-10, 20, -15, 5, Axes: false), state.SecondaryGraphics);
            var point = Assert.Single(state.Objects);
            Assert.True(point.ProtocolBreakpoint && point.ShowInSecondaryGraphics && point.HideInPrimaryGraphics);
            var decoded = ConstructionExport.Decode(ConstructionExport.Encode(state));
            Assert.Equal(point, Assert.Single(decoded.Objects));
            Assert.Equal(state.SecondaryGraphics, decoded.SecondaryGraphics);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void GeoGebraRetainsIndependentPlanarAndSpatialCameras()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        try
        {
            using (var archive = ZipFile.Open(file, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open()))
                writer.Write("""
                    <geogebra><euclidianView><size width="800" height="600"/>
                    <coordSystem xZero="400" yZero="300" scale="40"/></euclidianView>
                    <euclidianView3D><coordSystem scale="25" xAngle="30" zAngle="60"/>
                    <axis id="0" show="true"/><grid show="true"/></euclidianView3D>
                    <construction><element label="A" type="point"><coords x="2" y="1" z="1"/><show object="true" ev="8"/></element>
                    <cascell><cellPair><inputCell><expression value="2+3"/></inputCell></cellPair></cascell>
                    <cascell><cellPair><inputCell><expression value="$1^2;"/></inputCell></cellPair></cascell>
                    </construction></geogebra>
                    """);
            var imported = GeoGebraImport.Load(file).Snapshot;
            Assert.False(imported.ThreeDimensional);
            Assert.Equal(-10, imported.XMin);
            var spatial = Assert.IsType<SpatialGraphicsViewport>(imported.SpatialGraphics);
            Assert.True(spatial.Bounds.Open);
            Assert.Equal(-20, spatial.Bounds.XMin);
            Assert.Equal(Math.PI / 3, spatial.Yaw, 10);
            Assert.Equal(Math.PI / 6, spatial.Pitch, 10);
            Assert.True(spatial.ApplyTo(imported).ThreeDimensional);
            Assert.True(Assert.Single(imported.Objects).HideInSpatialGraphics);
            Assert.Equal("25", CasWorksheet.Evaluate(imported, null, default)[1].Result?.Exact);
            var decoded = ConstructionExport.Decode(ConstructionExport.Encode(imported));
            Assert.Equal(spatial, decoded.SpatialGraphics);
            Assert.Equal(imported.XMin, decoded.XMin);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void GeoGebraEmbeddedImageRetainsItsAnchorAndExportsWithTheConstruction()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2fkAAAAASUVORK5CYII=";
        try
        {
            using (var archive = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open()))
                    writer.Write("""
                        <geogebra><construction><expression label="A" exp="(1,2)"/><expression label="B" exp="(4,2)"/>
                        <element type="image" label="pic"><file name="image/picture.png"/><inBackground val="true"/>
                        <startPoint number="0" exp="A"/><startPoint number="1" exp="B"/></element></construction></geogebra>
                        """);
                using var image = archive.CreateEntry("image/picture.png").Open();
                image.Write(Convert.FromBase64String(png));
            }
            var document = new ConstructionDocument();
            document.Load(ConstructionExport.Decode(ConstructionExport.Encode(GeoGebraImport.Load(file).Snapshot)));
            var kernel = new ConstructionKernel();
            var asset = document.State.Objects.Single(item => item.Label == "pic").Image;
            Assert.Equal((1, 1, true), (asset.Width, asset.Height, asset.Background));
            Assert.Equal(new GeoVector(1, 5), kernel.Evaluate(document.State).Values["pic"].ImageCorners?.TopLeft);
            document.Execute("B=(5,2)");
            var evaluated = kernel.Evaluate(document.State);
            Assert.Equal(new GeoVector(1, 6), evaluated.Values["pic"].ImageCorners?.TopLeft);
            Assert.Contains("data:image/png;base64," + png, ConstructionExport.Svg(document.State, evaluated));
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeoGebraEmbeddedToolOutputsRemainLinkedAfterTheInputChanges(bool nested)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ggb");
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("geogebra.xml").Open()))
                    writer.Write("""
                        <geogebra><construction>
                          <element type="point" label="A"><coords x="0" y="0" z="1"/></element>
                          <element type="point" label="B"><coords x="2" y="0" z="1"/></element>
                          <command name="DiameterTool"><input a0="A" a1="B"/><output a0="c" a1="M"/></command>
                          <element type="conic" label="c"/><element type="point" label="M"/>
                          <command name="Circumference"><input a0="c"/><output a0="p"/></command>
                          <element type="numeric" label="p"/>
                        </construction></geogebra>
                        """);
                using var tools = new StreamWriter(archive.CreateEntry("geogebra_macro.xml").Open());
                string center = nested ? "CenterTool" : "Midpoint";
                tools.Write($"""
                    <geogebra><macro cmdName="DiameterTool">
                        <macroInput a0="U" a1="V"/><macroOutput a0="q" a1="W"/>
                        <construction>
                          <command name="{center}"><input a0="U" a1="V"/><output a0="W"/></command>
                          <element type="point" label="W"/>
                          <command name="Circle"><input a0="W" a1="U"/><output a0="q"/></command>
                          <element type="conic" label="q"/>
                        </construction>
                      </macro>
                    """);
                if (nested) tools.Write("""
                    <macro cmdName="CenterTool">
                      <macroInput a0="X" a1="Y"/><macroOutput a0="CenterPoint"/>
                      <construction>
                        <command name="Midpoint"><input a0="X" a1="Y"/><output a0="CenterPoint"/></command>
                      </construction>
                    </macro>
                    """);
                tools.Write("</geogebra>");
            }
            var imported = GeoGebraImport.Load(path);
            Assert.Empty(imported.Warnings);
            Assert.Equal(nested ? 2 : 1, imported.Snapshot.Tools.Count);
            Assert.Contains(imported.Snapshot.Tools, tool => tool.Name == "DiameterTool");
            var document = new ConstructionDocument();
            document.Load(imported.Snapshot);
            var kernel = new ConstructionKernel();
            var initial = kernel.Evaluate(document.State).Values;
            Assert.All(initial, pair => Assert.True(pair.Value.Defined, pair.Value.Error));
            Assert.Equal(1, initial["c"].Radius, 10);
            Assert.Equal(new GeoVector(1, 0), initial["M"].Origin);

            document.Update("B", item => item with { Definition = "(0,6)" });
            var edited = kernel.Evaluate(document.State).Values;
            Assert.All(edited, pair => Assert.True(pair.Value.Defined, pair.Value.Error));
            Assert.Equal(3, edited["c"].Radius, 10);
            Assert.Equal(6 * Math.PI, edited["p"].Number, 10);
            Assert.Equal(new GeoVector(0, 3), edited["M"].Origin);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppletMethodsCanInspectAndStyleAConstructionFromAnObjectListener()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(1,2); B=(3,4); s=Segment(A,B); L={7,8}; n=0");
        document.Load(document.State with
        {
            AppletScript = """
                function ggbOnInit() { ggbApplet.registerObjectClickListener("A", update); }
                function update(label) {
                    if (!ggbApplet.exists(label) || !ggbApplet.isDefined("s") || ggbApplet.isIndependent("s")) return;
                    if (ggbApplet.getAllObjectNames("point").join(",") !== "A,B" || ggbApplet.getObjectName(0) !== "A") return;
                    if (!Number.isNaN(ggbApplet.getValue("missing")) || ggbApplet.getObjectType("n") !== "numeric") return;
                    ggbApplet.setValue("n", ggbApplet.getListValue("L", 2));
                    ggbApplet.renameObject("B", "C");
                    ggbApplet.setColor("s", 24, 44, 64);
                    ggbApplet.setLabelVisible("s", false);
                    ggbApplet.setLineThickness("s", 4);
                    ggbApplet.setGridVisible(2, false);
                    ggbApplet.setCoordSystem(-2, 4, -3, 5);
                    const created = ggbApplet.evalCommandGetLabels("temporary=2");
                    ggbApplet.deleteObject(created);
                }
                """,
        });
        document.InitializeApplet();
        document.RunAppletEvent("OnClick", "A", "");
        var state = document.State;
        Assert.Equal("8", state.Objects.Single(item => item.Label == "n").Definition);
        var segment = state.Objects.Single(item => item.Label == "s");
        Assert.Equal("Segment(A,C)", segment.Definition);
        Assert.Equal(0xFF182C40u, segment.Color);
        Assert.False(segment.ShowLabel);
        Assert.Equal(4, segment.LineWidth);
        Assert.False(state.SecondaryGraphics.Open || state.SecondaryGraphics.Grid);
        Assert.Equal((-2d, 4d, -3d, 5d), (state.XMin, state.XMax, state.YMin, state.YMax));
        Assert.DoesNotContain(state.Objects, item => item.Label == "temporary");
    }

    [Theory]
    [InlineData("ggbApplet.setValue('n', 9); while (true) {}")]
    [InlineData("function ggbOnInit() { ggbApplet.setValue('n', 9); while (true) {} }")]
    public void InterruptedAppletInitializationNeverCommitsPartialChanges(string script)
    {
        var document = new ConstructionDocument();
        document.Execute("n=1");
        document.Load(document.State with { AppletScript = script });
        var original = document.State;

        Assert.ThrowsAny<Exception>(document.InitializeApplet);

        Assert.Same(original, document.State);
        Assert.Empty(document.State.AppletListeners);
        Assert.Contains(document.State.Objects, item => item.Label == "n" && item.Definition == "1");
    }

    [Fact]
    public void GeoGebraClientReceivesHistoryAndExportWithoutConsumingRedo()
    {
        var document = new ConstructionDocument();
        document.Execute("n=0");
        document.Load(document.State with
        {
            AppletScript = """
                function ggbOnInit() {
                    ggbApplet.registerClientListener(function(event) {
                        if (event.type === 'undo') ggbApplet.setValue('n', 1);
                        if (event.type === 'redo') ggbApplet.setValue('n', 2);
                        if (event.type === 'export' && JSON.parse(event.argument)[0] === 'gif') ggbApplet.setValue('n', 3);
                        if (event.type === 'viewChanged2D' && event.viewNo === 1) ggbApplet.setValue('n', event.xscale);
                    });
                }
                """
        });
        document.InitializeApplet();
        document.HistoryRestored += name =>
        {
            var transaction = new ConstructionDocument();
            transaction.Load(document.State);
            transaction.RunAppletEvent(name, "", "");
            document.ApplyEventResult(transaction.State);
        };
        document.Execute("P=(1,2)");
        document.Undo();
        Assert.True(document.CanRedo);
        Assert.Contains(document.State.Objects, item => item.Label == "n" && item.Definition == "1");
        document.Redo();
        Assert.Contains(document.State.Objects, item => item.Label == "P");
        Assert.Contains(document.State.Objects, item => item.Label == "n" && item.Definition == "2");
        document.RunAppletEvent("OnExport", "", "", """["gif"]""");
        Assert.Contains(document.State.Objects, item => item.Label == "n" && item.Definition == "3");
        document.RunAppletEvent("OnViewChanged", "", "", fields: new Dictionary<string, double> { ["viewNo"] = 1, ["xscale"] = 40 });
        Assert.Contains(document.State.Objects, item => item.Label == "n" && item.Definition == "40");
    }

    [Fact]
    public void GeoGebraAppletRegistersAndRemovesListenersAndKeepsObjectIdentity()
    {
        var document = new ConstructionDocument();
        document.Execute("n=0;a=0;b=0;A=(0,0,0)");
        document.Load(document.State with
        {
            AppletScript = """
                ggbApplet.setValue('n', ggbApplet.getValue('n') + 1);
                function markAdd(label) {
                    if (label === 'P') ggbApplet.setValue('a', 2);
                }
                function markClick(label) {
                    if (label === 'P') ggbApplet.setCoords(label, 1, 2, 3);
                }
                function ggbOnInit(name, api) {
                    if (name !== 'ggbApplet') throw new Error('Unexpected applet name');
                    api.registerAddListener(markAdd);
                    api.registerObjectClickListener('A', 'markClick');
                    api.registerClientListener(event => {
                        if (event.type === 'rename' && event.target === 'P')
                            ggbApplet.setValue('b', 4);
                    });
                }
                """,
        });
        document.InitializeApplet();
        Assert.Equal(3, document.State.AppletListeners.Count);
        document.Execute("Rename(A,P)");
        document.RunAppletEvent("OnRename", "P", "A");
        document.RunAppletEvent("OnAdd", "P", "");
        document.RunAppletEvent("OnClick", "P", "");
        document.RunScript("js: ggbApplet.unregisterAddListener(markAdd); ggbApplet.setValue('a', 0);");
        document.RunAppletEvent("OnAdd", "P", "");
        var result = new ConstructionKernel().Evaluate(document.State);
        Assert.Equal(1, result.Values["n"].Number);
        Assert.Equal(0, result.Values["a"].Number);
        Assert.Equal(4, result.Values["b"].Number);
        Assert.Equal(new GeoVector(1, 2, 3), result.Values["P"].Origin);
        document.Execute("Delete(P)");
        Assert.Single(document.State.AppletListeners);
    }

    [Fact]
    public void AttachedPointsFollowTheirPathParameterAndCanBecomeFreePoints()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(0,0);B=(4,0);s=Segment(A,B);P=(1,2)");
        var kernel = new ConstructionKernel();
        document.AttachPoint(kernel.Evaluate(document.State), "P", "s", inside: false);
        var attached = kernel.Evaluate(document.State).Values["P"];
        Assert.Equal(new GeoVector(1, 0), attached.Origin);
        Assert.Equal("s", ConstructionDocument.AttachedPath(document.State.Objects.Single(item => item.Label == "P"), attached));
        document.Update("P", item => item with { Definition = "PointOnObject(s,.75)" });
        var moved = kernel.Evaluate(document.State);
        Assert.Equal(3, moved.Values["P"].Origin.X);
        document.DetachPoint(moved, "P");
        Assert.True(ConstructionDocument.IsFreePoint(document.State.Objects.Single(item => item.Label == "P")));
        document.Execute("B=(8,0)");
        Assert.Equal(3, kernel.Evaluate(document.State).Values["P"].Origin.X);
        Assert.Throws<FormatException>(() => document.AttachPoint(kernel.Evaluate(document.State), "A", "s", inside: false));
    }

    [Fact]
    public void GeoGebraPointOverloadsDistinguishPathsFromCoordinatesAndVectorOffsets()
    {
        var document = new ConstructionDocument();
        document.Execute("a=2;b=3;A=Point(a,b);B=Point(A,Vector((3,4)));C=Point({2,3,4});s=Segment(A,B);P=Point(s);Q=Point(Line(A,B))");
        var result = new ConstructionKernel().Evaluate(document.State);
        Assert.Equal(new GeoVector(5, 7), result.Values["B"].Origin);
        Assert.Equal(new GeoVector(2, 3, 4), result.Values["C"].Origin);
        foreach (var item in document.State.Objects.Where(item => item.Label is "A" or "B" or "C" or "P"))
            Assert.Equal(item.Label == "P" ? "s" : null, ConstructionDocument.AttachedPath(item, result.Values[item.Label]));
        var inlinePoint = document.State.Objects.Single(item => item.Label == "Q");
        Assert.Equal("Line(A,B)", ConstructionDocument.AttachedPath(inlinePoint, result.Values["Q"]));
        Assert.Equal(GeometryKind.Line, result.Values["Q"].AttachmentTarget.Kind);
        document.DetachPoint(result, "Q");
        Assert.True(ConstructionDocument.IsFreePoint(document.State.Objects.Single(item => item.Label == "Q")));
    }

    [Fact]
    public void GeoGebraClientModeCanPositionAControlWithoutReplacingItsDefinition()
    {
        var document = new ConstructionDocument();
        document.Execute("widget=Button(\"Next\")");
        document.Load(document.State with
        {
            AppletScript = """
                function ggbOnInit() {
                    ggbApplet.registerClientListener(event => {
                        if (event.type === 'setMode' && event.argument === '67')
                            ggbApplet.setCoords('widget', 120, 75);
                    });
                }
                """,
        });
        document.InitializeApplet();
        document.RunAppletEvent("OnSetMode", "", "", "67");
        var widget = Assert.Single(document.State.Objects);
        Assert.Equal("Button(\"Next\")", widget.Definition);
        Assert.True(widget.ControlPositionSet);
        Assert.Equal(120, widget.ControlX);
        Assert.Equal(75, widget.ControlY);
    }

    [Fact]
    public void PointInPolygonClampsOutsideDragAndFollowsThePolygon()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(0,0);B=(4,0);C=(0,4);g=Polygon(A,B,C);P=(1,1)");
        var kernel = new ConstructionKernel();
        var initial = kernel.Evaluate(document.State);
        Assert.True(GeometryPath.TryGetRegionDefinition("g", initial.Values["g"], new GeoVector(3, 3), out string definition));
        document.Update("P", item => item with { Definition = definition });
        var attached = kernel.Evaluate(document.State).Values["P"];
        Assert.Equal("g", ConstructionDocument.AttachedPath(document.State.Objects.Single(item => item.Label == "P"), attached));
        Assert.Equal(new GeoVector(2, 2), attached.Origin);
        document.Execute("B=(6,0);C=(0,6)");
        Assert.Equal(new GeoVector(3, 3), kernel.Evaluate(document.State).Values["P"].Origin);
    }

    [Fact]
    public void CommonTangentsForSeparatedCirclesAreDistinctAndTouchBothCircles()
    {
        var result = Evaluate("c=Circle((0,0),1);d=Circle((5,0),2);t=CommonTangents(c,d)");
        var tangents = result.Values["t"].Items;

        Assert.Equal(4, tangents.Count);
        foreach (var tangent in tangents)
        {
            double firstDistance = Math.Abs(tangent.Direction.X * tangent.Origin.Y - tangent.Direction.Y * tangent.Origin.X) / tangent.Direction.Length;
            var secondCenter = new GeoVector(5, 0);
            double secondDistance = Math.Abs(tangent.Direction.X * (tangent.Origin.Y - secondCenter.Y)
                - tangent.Direction.Y * (tangent.Origin.X - secondCenter.X)) / tangent.Direction.Length;
            Assert.Equal(1, firstDistance, 7);
            Assert.Equal(2, secondDistance, 7);
        }
    }

    [Theory]
    [InlineData("c=Circle((0,0),1);d=Ellipse((5,0),(7,0),2);t=CommonTangents(c,d)", 4)]
    [InlineData("g=Line((-1,-1),(1,-1));p=Parabola((0,1),g);q=Parabola((4,1),g);t=CommonTangents(p,q)", 1)]
    [InlineData("c=Conic((1,0),(0,1),(-1,0),(0,-1),(.6,.8));d=Circle((5,0),1);t=CommonTangents(c,d)", 4)]
    public void CommonTangentsEnumerateFiniteSolutionsForDifferentConicRepresentations(string definitions, int count)
    {
        var result = Evaluate(definitions);
        Assert.Equal(count, result.Values["t"].Items.Count);
    }

    [Fact]
    public void GeneralConicSupportsLineIntersectionsAndTangentsFromExteriorPoint()
    {
        var result = Evaluate("c=Conic((1,0),(0,1),(-1,0),(0,-1),(.6,.8));g=Line((-2,0),(2,0));"
            + "i=Intersect(g,c);t=Tangent((2,0),c)");
        Assert.Equal(2, result.Values["i"].Items.Count);
        Assert.Equal(-1, result.Values["i"].Items[0].Origin.X, 7);
        Assert.Equal(1, result.Values["i"].Items[1].Origin.X, 7);
        Assert.Equal(2, result.Values["t"].Items.Count);
    }

    [Theory]
    [InlineData("a=b+1;b=a+1")]
    [InlineData("a=a+1")]
    public void CyclesAreReportedOnObjects(string input)
    {
        var document = new ConstructionDocument();
        document.Execute(input);
        Assert.All(new ConstructionKernel().Evaluate(document.State).Values.Values, value => Assert.False(value.Defined));
    }

    [Theory]
    [InlineData("A=(0,0);B=(4,0);C=(0,3);g=Polygon(A,B,C);v=Area(g)", 6)]
    [InlineData("g=Cube((0,0,0),3);v=Volume(g)", 27)]
    [InlineData("g=Sphere((0,0,0),2);v=Volume(g)", 33.5103216382911)]
    [InlineData("f(x)=x^3;g=Derivative(f,x);v=g(2)", 12)]
    [InlineData("a=2;f(x)=a*x^2;v=f(3)", 18)]
    public void GeometryAndAlgebraCommandsShareDependencies(string input, double expected)
        => Assert.Equal(expected, Evaluate(input).Values["v"].Number, 7);

    [Theory]
    [InlineData("g=Surface(sin(x)*cos(y),-3,3,-3,3)")]
    [InlineData("g=Surface(cos(u)*sin(v),sin(u)*sin(v),cos(v),u,0,2*pi,v,0,pi)")]
    [InlineData("g=x^2+y^2+z^2=9")]
    [InlineData("g=x^2+y^2<=9 && y>=0")]
    [InlineData("g=Icosahedron((0,0,0),2)")]
    [InlineData("g=Dodecahedron((0,0,0),2)")]
    public void MeshedObjectsHaveFiniteFaces(string input)
    {
        var value = Evaluate(input).Values["g"];
        Assert.NotEmpty(value.Faces);
        Assert.All(value.Faces, face => Assert.True(face.A.Finite && face.B.Finite && face.C.Finite));
    }

    [Fact]
    public void ConicFeaturesAndSpatialSectionsAreConsistent()
    {
        var result = Evaluate("p=Line((-2,-2),(2,-2));c=Parabola((0,2),p);v=Vertex(c);d=Directrix(c);s=Cube((-1,-1,-1),2);q=Plane((0,0,0),Vector((0,0,1)));cut=Intersect(q,s)");
        Assert.Equal(default, result.Values["v"].Origin);
        Assert.Equal(-2, result.Values["d"].Origin.Y);
        Assert.NotEmpty(result.Values["cut"].Paths);
        Assert.All(result.Values["cut"].Paths.SelectMany(path => path), point => Assert.InRange(Math.Abs(point.Z), 0, 1e-8));
    }

    [Fact]
    public async Task SaveAndShapeMetadataRetainDependenciesAndView()
    {
        var document = new ConstructionDocument();
        document.Execute("a=2;A=(a,1);B=(5,4);s=Segment(A,B)");
        document.SetView(document.State with { ThreeDimensional = true, Yaw = 1.4 });
        var encoded = ConstructionExport.Encode(document.State);
        var restored = ConstructionExport.Decode(encoded);
        Assert.Equal(document.State.Objects, restored.Objects);
        Assert.True(restored.ThreeDimensional);
        Assert.Equal(1.4, restored.Yaw);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".icgeo");
        try
        {
            await ConstructionDocument.SaveAsync(path, restored);
            var opened = await ConstructionDocument.OpenAsync(path);
            Assert.Equal(2, new ConstructionKernel().Evaluate(opened).Values["A"].Origin.X);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void VectorExportsAreBoundedAndCancellationWorks()
    {
        var document = new ConstructionDocument();
        document.Execute("g=Line((-1,0),(1,0));s=Cube((0,0,0),2)");
        var result = new ConstructionKernel().Evaluate(document.State);
        Assert.Contains("<svg", ConstructionExport.Svg(document.State, result));
        Assert.Contains("facet normal", ConstructionExport.Stl(document.State, result));
        Assert.Contains("\\begin{tikzpicture}", ConstructionExport.Tikz(document.State, result));
        Assert.Contains("\\begin{pspicture}", ConstructionExport.Pstricks(document.State, result));
        Assert.Contains("\\psline", ConstructionExport.Pstricks(document.State, result));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => new ConstructionKernel().Evaluate(document.State, cancellation.Token));
    }

    [Fact]
    public async Task AnimatedGifEncoderWritesLoopingGif89aFrames()
    {
        var frames = new List<byte[]>();
        for (int frame = 0; frame < 3; frame++)
        {
            var pixels = new byte[64 * 64 * 4];
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                int pixelOffset = (y * 64 + x) * 4;
                pixels[pixelOffset] = (byte)((x * 3 + y * 7 + frame * 41) % 256);
                pixels[pixelOffset + 1] = (byte)((x * 11 + y * 5 + frame * 23) % 256);
                pixels[pixelOffset + 2] = (byte)((x * 13 + y * 17 + frame * 61) % 256);
                pixels[pixelOffset + 3] = 255;
            }
            frames.Add(pixels);
        }

        byte[] gif = AnimatedGifEncoder.Encode(64, 64, frames, TimeSpan.FromMilliseconds(100));

        Assert.True(gif.AsSpan().StartsWith("GIF89a"u8));
        Assert.Contains("NETSCAPE2.0", System.Text.Encoding.ASCII.GetString(gif));
        Assert.Equal(0x3B, gif[^1]);

        int gifOffset = 13 + 3 * 256;
        int frameCount = 0;
        while (gif[gifOffset] != 0x3B)
        {
            byte marker = gif[gifOffset++];
            if (marker == 0x21)
            {
                gifOffset++;
                int blockLength;
                while ((blockLength = gif[gifOffset++]) > 0) gifOffset += blockLength;
            }
            else
            {
                Assert.Equal(0x2C, marker);
                gifOffset += 9;
                gifOffset++;
                int blockLength;
                while ((blockLength = gif[gifOffset++]) > 0) gifOffset += blockLength;
                frameCount++;
            }
        }
        Assert.Equal(3, frameCount);

        using var stream = new InMemoryRandomAccessStream();
        var writer = new DataWriter(stream);
        writer.WriteBytes(gif);
        await writer.StoreAsync();
        writer.DetachStream();
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        Assert.Equal(3u, decoder.FrameCount);
        var bitmap = await (await decoder.GetFrameAsync(0)).GetSoftwareBitmapAsync();
        Assert.Equal(64, bitmap.PixelWidth);
        Assert.Equal(64, bitmap.PixelHeight);
    }

    [Theory]
    [InlineData("c=Circle((0,0),3);A=(5,0);g=Tangent(A,c)")]
    [InlineData("a=1;f(x)=a*sin(x);d=Derivative(f,x);R=Root(f);E=Extremum(f)")]
    [InlineData("g=PolarCurve(3*cos(5*t),0,2*pi)")]
    [InlineData("p=RegularPolygon((-2,-1),(2,-1),5);g=Prism(p,4);h=Pyramid(p,6)")]
    [InlineData("g=Sequence((k,sin(k)),k,-8,8,0.5)")]
    [InlineData("g=Zip(k^2,k,{1,2,3,4})")]
    [InlineData("f(x)=x^2/4;g=OsculatingCircle(f,2)")]
    [InlineData("g=SlopeField(x-y);h=SolveODE(x-y,0,1,6)")]
    [InlineData("g=Curve(2+t,0,t,0,4);a=Line((0,0,0),(0,0,1));h=Revolve(g,a)")]
    public void ConstructionExamplesHaveDefinedOutputs(string input) => Evaluate(input);

    [Theory]
    [InlineData("Cube")][InlineData("Tetrahedron")][InlineData("Octahedron")][InlineData("Dodecahedron")][InlineData("Icosahedron")]
    public void UnfoldingProducesCoplanarFaces(string solid)
    {
        var result = Evaluate($"g={solid}((0,0,0),2);n=Net(g,1)");
        var faces = result.Values["n"].Faces;
        Assert.NotEmpty(faces);
        var first = faces[0];
        var normal = (first.B - first.A).Cross(first.C - first.A).Unit();
        Assert.All(faces.SelectMany(face => new[] { face.A, face.B, face.C }),
            point => Assert.InRange(Math.Abs((point - first.A).Dot(normal)), 0, 1e-7));
    }

    [Fact]
    public void ConcavePolygonAreaUsesInteriorTriangulation()
    {
        var value = Evaluate("g=Polygon((0,0),(4,0),(4,4),(2,1),(0,4));v=Area(g)").Values["v"];
        Assert.Equal(10, value.Number, 8);
    }

    [Theory]
    [InlineData("AreParallel(l,m)")]
    [InlineData("AreCollinear(A,M,B)")]
    public void ExactProofsUseSymbolicConstructionIdentities(string predicate)
    {
        var result = Evaluate($"A=(-2,1);B=(3,4);M=Midpoint(A,B);l=Line(A,B);m=Parallel((0,1),l);proof=ProveDetails({predicate})");
        Assert.Equal(1, result.Values["proof"].Number);
        Assert.Contains("符号恒等式", result.Values["proof"].Display);
    }

    [Fact]
    public void ProofUsesExactCounterexampleForCoincidentallyCollinearFreePoints()
    {
        var result = Evaluate("A=(1,2); B=(3,4); C=(5,6); relation=AreCollinear(A,B,C); claim=Prove(relation)");
        Assert.Equal(1, result.Values["relation"].Number);
        Assert.Equal(GeometryKind.Boolean, result.Values["claim"].Kind);
        Assert.Equal(0, result.Values["claim"].Number);
        Assert.Contains("精确反例", result.Values["claim"].Display);
    }

    [Fact]
    public void FixingPointsRerunsSymbolicProofWithTheirCoordinates()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(1,2); B=(3,4); C=(5,6); claim=Prove(AreCollinear(A,B,C))");
        var kernel = new ConstructionKernel();
        Assert.Equal(0, kernel.Evaluate(document.State).Values["claim"].Number);
        foreach (string label in new[] { "A", "B", "C" }) document.Update(label, item => item with { Fixed = true });
        Assert.Equal(1, kernel.Evaluate(document.State).Values["claim"].Number);
    }

    [Fact]
    public void ProofAcceptsSymbolicScalarEquality()
    {
        var result = Evaluate("a=3; b=a^2+2*a+1; claim=Prove(b==(a+1)^2)");
        Assert.Equal(GeometryKind.Boolean, result.Values["claim"].Kind);
        Assert.Equal(1, result.Values["claim"].Number);
    }

    [Fact]
    public void ProofUsesDefinitionsOfRotationsReflectionsAndGeometricMeasurements()
    {
        var result = Evaluate("A=(1,1);B=(2,3);C=(4,0);D=Rotate(B,90°,A);R=Reflect(B,C);M=Midpoint(B,R); " +
            "length=Distance(A,B); rotation=Prove(Distance(A,D)==length); reflection=Prove(AreEqual(M,C))");
        Assert.True(result.Values["rotation"].Number == 1, result.Values["rotation"].Display);
        Assert.True(result.Values["reflection"].Number == 1, result.Values["reflection"].Display);
    }

    [Fact]
    public void GeoGebraSpatialOverloadsPreserveEdgesAndDirections()
    {
        var result = Evaluate("A=(0,0,0); B=(2,0,0); C=(2,2,0); P=(1,2,3); base=Polygon(A,B,C,(0,2,0)); edge=Line(A,B); " +
            "cube1=Cube(base); cube2=Cube(A,B,C); cube3=Cube(A,B,xOyPlane); n=PerpendicularLine(P,xOyPlane); m=PerpendicularLine(P,edge,space)");
        var expected = result.Values["cube1"];
        Assert.Equal(8, expected.Number);
        Assert.Equal(expected.Points, result.Values["cube2"].Points);
        Assert.Equal(expected.Points, result.Values["cube3"].Points);
        Assert.Equal(new GeoVector(0, 0, 1), result.Values["n"].Direction);
        Assert.Equal(new GeoVector(0, -2, -3), result.Values["m"].Direction);
    }

    [Fact]
    public void LocusReevaluatesDependenciesWithoutChangingTheDocument()
    {
        var result = Evaluate("a=0;P=(a,a^2);g=Locus(P,a,-3,3)");
        Assert.Equal(0, result.Values["a"].Number);
        var points = result.Values["g"].Paths.SelectMany(path => path).ToArray();
        Assert.True(points.Length > 90);
        Assert.All(points, point => Assert.Equal(point.X * point.X, point.Y, 8));
    }

    [Theory]
    [InlineData("Solve(x^2=2,x)")]
    [InlineData("Solve({x+y=5,x-y=1},{x,y})")]
    [InlineData("Inverse([[1,2],[3,4]])")]
    [InlineData("Expand((2+3*i)^3)")]
    [InlineData("Limit(sin(x)/x,x,0)")]
    public void CasSupportsEquationsMatricesComplexNumbersAndLimits(string input)
        => Assert.False(string.IsNullOrWhiteSpace(ComputerAlgebra.Calculate(input).Exact));

    [Theory]
    [InlineData("g=If(x<0,-x,x^2)")]
    [InlineData("f(x)=x^2;g(x)=f(sin(x))")]
    [InlineData("f(x,y)=sin(x)*cos(y)")]
    [InlineData("A=(0,0);B=(4,0);r=Distance(A,B)/2;c=Circle(A,r)")]
    [InlineData("DefineTool(DiameterCircle,{U,V},Circle(Midpoint(U,V),Distance(U,V)/2));A=(-3,0);B=(3,2);c=DiameterCircle(A,B)")]
    [InlineData("a=0;L=Line((a,0),(0,4-a));g=Envelope(L,a,1,3)")]
    public void ComposedFunctionsToolsAndMeasurementsAreDefined(string input) => Evaluate(input);

    [Fact]
    public void EventScriptsAreAtomicAndUseCurrentValues()
    {
        var document = new ConstructionDocument();
        document.Execute("a=2;P=(a,1);g=Circle(P,2)");
        document.RunScript("SetValue(a,a+1);SetVisible(g,false);SetCoords(P,4,5)");
        var result = new ConstructionKernel().Evaluate(document.State);
        Assert.Equal(3, result.Values["a"].Number);
        Assert.Equal(new GeoVector(4,5), result.Values["P"].Origin);
        Assert.False(document.State.Objects.Single(item => item.Label == "g").Visible);
        var before = document.State;
        Assert.Throws<FormatException>(() => document.RunScript("SetValue(a,9);SetValue(missing,1)"));
        Assert.Same(before, document.State);
        document.Undo();
        Assert.Equal(2, new ConstructionKernel().Evaluate(document.State).Values["a"].Number);
    }

    [Fact]
    public void ProjectionPreservesCirclesAndSpatialDraggingAtDifferentAspectRatios()
    {
        var projection = new GeometryProjection(new(),1600,600);
        var center = projection.Project(default);
        Assert.Equal(VectorDistance(center, projection.Project(new(1,0))), VectorDistance(center, projection.Project(new(0,1))), 5);
        foreach (bool perspective in new[] { true,false })
        {
            var spatial = new GeometryProjection(new() { ThreeDimensional = true, Perspective = perspective },1600,600);
            var original = new GeoVector(2,3,1);
            var restored = spatial.Unproject(spatial.Project(original),original.Z);
            Assert.Equal(original.X, restored.X,5); Assert.Equal(original.Y, restored.Y,5);
        }
        static double VectorDistance(System.Numerics.Vector2 a, System.Numerics.Vector2 b) => System.Numerics.Vector2.Distance(a,b);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SpatialProjectionPicksPathsAndTheFrontmostFace(bool perspective, bool oblique)
    {
        var projection = new GeometryProjection(new() { ThreeDimensional = true, Perspective = perspective, Oblique = oblique, Yaw = 0, Pitch = .5 }, 1100, 700);
        var point = new GeoVector(1, 2, 3);
        var pixel = projection.Project(point);
        foreach (var normal in new[] { new GeoVector(0, 1), new GeoVector(0, 0, 1) })
        {
            Assert.True(projection.TryUnprojectOnPlane(pixel, point, normal, out var hit));
            Assert.InRange((hit - point).Length, 0, 1e-4);
        }
        var line = new GeometryValue { Kind = GeometryKind.Segment, Paths = [[new(1, -4, 3), new(1, 5, 3)]] };
        Assert.True(projection.TryPickPath(pixel, line, out var pathHit));
        Assert.InRange((pathHit - point).Length, 0, 1e-4);
        var near = new GeoTriangle(new(-4, 1, -4), new(4, 1, -4), new(0, 1, 4));
        var far = new GeoTriangle(new(-4, -1, -4), new(4, -1, -4), new(0, -1, 4));
        Assert.True(projection.TryPickFace(projection.Project(default), [near, far], out var faceHit));
        Assert.Equal(oblique ? -1 : 1, faceHit.Y, 6);
    }

    [Fact]
    public void SpaceConstructionsKeepPreciseMeasurementsAndWorkPlaneInTheDocument()
    {
        var document = new ConstructionDocument();
        document.Execute("A=(1,1,1);l=Line((1,0,0),(1,0,3));B=Rotate(A,pi/2,l);"
            + "s=Sphere((1,2,3),4);p=Plane((0,0,5),Vector((0,0,1)));c=Intersect(p,s);"
            + "k=Cylinder((0,0,0),(0,0,3),2);a=SurfaceArea(k);h=Cone((0,0,0),(0,0,3),2);b=SurfaceArea(h);"
            + "u=SurfaceArea(Dilate(s,2,(0,0,0)));q=Polygon((0,0),(2,0),(2,2),(0,2));"
            + "d=Prism(q,-3);bad=Prism(q,(2,2,0))");
        document.SetView(document.State with { ThreeDimensional = true, WorkPlane = GeometryWorkPlane.XZ, WorkPlaneOffset = 2.75 });
        var snapshot = ConstructionExport.Decode(ConstructionExport.Encode(document.State));
        Assert.Equal(GeometryWorkPlane.XZ, snapshot.WorkPlane);
        Assert.Equal(2.75, snapshot.WorkPlaneOffset);
        var values = new ConstructionKernel().Evaluate(snapshot).Values;
        Assert.InRange((values["B"].Origin - new GeoVector(0, 0, 1)).Length, 0, 1e-8);
        Assert.Equal(GeometryKind.Circle, values["c"].Kind);
        Assert.Equal(new GeoVector(1, 2, 5), values["c"].Origin);
        Assert.Equal(Math.Sqrt(12), values["c"].Radius, 10);
        Assert.Equal(20 * Math.PI, values["a"].Number, 10);
        Assert.Equal(2 * Math.PI * (2 + Math.Sqrt(13)), values["b"].Number, 10);
        Assert.Equal(256 * Math.PI, values["u"].Number, 10);
        Assert.False(values["bad"].Defined);
        var baseFace = values["d"].Faces[0];
        Assert.True((baseFace.B - baseFace.A).Cross(baseFace.C - baseFace.A).Z > 0);
        Assert.All(values["s"].Faces, face =>
            Assert.True((face.B - face.A).Cross(face.C - face.A).Dot(face.A - values["s"].Origin) > 0));
    }

    [Theory]
    [InlineData("g=Conic((3,0),(0,2),(-3,0),(0,-2),(1.8,1.6))")]
    [InlineData("A=(1,2);B=(4,3);g=RigidPolygon({(0,0),(3,0),(1,2)},A,B)")]
    [InlineData("A=(1,1);u=Vector((3,0));v=Vector((-1,2));g=VectorPolygon(A,{u,v})")]
    [InlineData("s=Sphere((0,0,0),3);c=Cylinder((0,0,-4),(0,0,4),2);g=Intersect(s,c)")]
    [InlineData("g=x+y+z=0")]
    [InlineData("g=ComplexPoint((2+3*i)^2);z1=Complex(g)")]
    public void ExtendedConstructionsAreDefined(string input)
    {
        var value = Evaluate(input).Values["g"];
        Assert.True(value.Paths.Count + value.Faces.Count + value.Points.Count > 0);
    }

    [Fact]
    public void CasResolvesExactValuesFromTheConstruction()
    {
        var document = new ConstructionDocument(); document.Execute("a=1/3;f(x)=a*x^2");
        var evaluation = new ConstructionKernel().Evaluate(document.State);
        string resolved = ConstructionKernel.ResolveExpression(document.State, evaluation, "Integral(f,x,0,3)");
        Assert.Equal("3",ComputerAlgebra.Calculate(resolved).Exact);
    }

    [Fact]
    public void DoubleRootsAndStationaryInflectionsAreClassifiedCorrectly()
    {
        var result = Evaluate("f(x)=(x-0.123)^2;r=Root(f);g(x)=x^3;e=Extremum(g);i=InflectionPoint(g)");
        Assert.Single(result.Values["r"].Items);
        Assert.Equal(.123,result.Values["r"].Items[0].Origin.X,5);
        Assert.Empty(result.Values["e"].Items);
        Assert.Single(result.Values["i"].Items);
    }

    [Fact]
    public void JavaScriptUpdatesAreTransactionalAndBounded()
    {
        var document = new ConstructionDocument(); document.Execute("a=2;P=(1,2)");
        document.RunScript("js: ggbApplet.setValue('a',ggbApplet.getValue('a')+3); for(let k=0;k<4;k++) ggbApplet.evalCommand('Q'+k+'=('+k+','+(k*k)+')');");
        Assert.Equal(5,new ConstructionKernel().Evaluate(document.State).Values["a"].Number);
        Assert.Equal(6,document.State.Objects.Count);
        var before = document.State;
        Assert.ThrowsAny<Exception>(() => document.RunScript("js: ggbApplet.setValue('a',99); while(true){}"));
        Assert.Same(before,document.State);
        document.Undo();
        Assert.Equal(2,document.State.Objects.Count);
    }

    [Fact]
    public void NativeControlDefinitionsExposeValuesAndDependencies()
    {
        var result = Evaluate("a=2;show=Checkbox(true);input=InputBox(a);choice=Dropdown({1,2,3},2);next=Button(\"下一步\");g=If(show,Circle((0,0),a))");
        Assert.Equal(2,result.Values["choice"].Number);
        Assert.Equal("2",result.Values["input"].Display);
        Assert.Equal("button",result.Values["next"].ControlKind);
        Assert.NotEmpty(result.Values["g"].Paths);
    }

    [Fact]
    public void ObjectPointCoordinatesAndCurveMeasurementsRemainConsistent()
    {
        var result = Evaluate("a=2;P=Point(a,3);Q=Point(Circle((0,0),2),0);g=Sector((0,0),(2,0),(0,2));area=Area(g);c=CircumArc((1,0),(0,-1),(-1,0));f(x)=x^2;l=Length(f,0,1)");
        Assert.Equal(new GeoVector(2,3),result.Values["P"].Origin);
        Assert.Equal(new GeoVector(2,0),result.Values["Q"].Origin);
        Assert.Equal(Math.PI,result.Values["area"].Number,7);
        Assert.All(result.Values["c"].Paths.SelectMany(path => path), point => Assert.True(point.Y < 1e-8));
        Assert.InRange(result.Values["l"].Number,1.478,1.480);
    }

    [Fact]
    public void CircleInversionPreservesAnalyticCirclesAndLines()
    {
        var result = Evaluate("c=Circle((0,0),3);l=Line((2,0),(2,1));g=Reflect(l,c);h=Reflect(g,c);p=Reflect((4,2),c)");
        Assert.Equal(GeometryKind.Circle,result.Values["g"].Kind);
        Assert.Equal(2.25,result.Values["g"].Radius,8);
        Assert.Equal(GeometryKind.Line,result.Values["h"].Kind);
        Assert.Equal(2,result.Values["h"].Origin.X,8);
        Assert.Equal(new GeoVector(1.8,.9),result.Values["p"].Origin);
    }

    [Fact]
    public void LocalParametersAndQuotedTextHaveIndependentScopes()
    {
        var result = Evaluate("t=99;u=4;v=7;a=Button(\"a\");g=Curve(cos(t),sin(t),t,0,2*pi);h=Surface(u,v,u*v,u,-1,1,v,-1,1);f(t)=t^2;d=Derivative(f,t)");
        var curve = result.Values["g"].Paths.SelectMany(path => path).ToArray();
        Assert.All(curve,point => Assert.Equal(1,point.Length,7));
        Assert.Contains(result.Values["h"].Faces,face => face.A.X < 0);
        Assert.Contains(result.Values["f"].Paths.SelectMany(path => path),point => point.X < 0 && point.Y < 10);
        Assert.Equal("a",result.Values["a"].Display);
        Assert.Equal(GeometryKind.Function,result.Values["d"].Kind);
        Assert.Equal("t",result.Values["d"].Variable);
    }
}
