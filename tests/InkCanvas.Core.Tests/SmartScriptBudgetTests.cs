using InkCanvas.Core.Ink;
using Xunit;

namespace InkCanvas.Core.Tests;

public class SmartScriptBudgetTests
{
    [Theory]
    [InlineData(632, true)]
    [InlineData(633, false)]
    public void ContactCandidateBudgetRejectsWholeSpacingProposal(int count, bool fitsBudget)
    {
        // All pairs overlap horizontally, but vertical separation avoids segment checks.
        // 632 strokes produce 199,396 candidates and 633 produce 200,028.
        var strokes = Enumerable.Range(0, count).Select(i => Stroke(0, i * 64)).ToArray();
        AssertAtomicRefinement(strokes, fitsBudget, spacingOnly: true);
    }

    [Theory]
    [InlineData(44, true)]
    [InlineData(45, false)]
    public void ContactSegmentBudgetRejectsWholeSpacingProposal(int count, bool fitsBudget)
    {
        // Every pair reaches the segment scan. A 57-point trace supplies 56 segments.
        // This gives 2,966,656 checks with 44 strokes and 3,104,640 with 45.
        var strokes = Enumerable.Range(0, count).Select(_ => Stroke(0, 0, pointCount: 57)).ToArray();
        AssertAtomicRefinement(strokes, fitsBudget, spacingOnly: true);
    }

    [Theory]
    [InlineData(633, true)]
    [InlineData(634, false)]
    public void LayoutClearanceBudgetRejectsWholeDefaultRefinement(int count, bool fitsBudget)
    {
        // The columns fall outside the contact scan but within the clearance scan.
        // Two coincident strokes form a group so clearance is evaluated after contacts.
        int split = count / 2;
        var strokes = Enumerable.Range(0, count).Select(i => i < split
            ? Stroke(0, Math.Max(0, i - 1) * 64)
            : Stroke(58, (i - split) * 64)).ToArray();
        Assert.InRange(strokes[split].Bounds.Left - strokes[0].Bounds.Right, 25f, 35f);
        AssertAtomicRefinement(strokes, fitsBudget, spacingOnly: false);
    }

    private static InkStroke Stroke(float x, float y, int pointCount = 5)
    {
        var stroke = new InkStroke(new() { BaseWidth = 3, TaperKind = TaperKind.None });
        stroke.RestorePoints(Enumerable.Range(0, pointCount).Select(i => new InkPoint(
            x + 20f * i / (pointCount - 1), y + i % 2, (i % 5) / 4f, 2 + (i % 3), i * 12,
            hasPressure: true, tiltX: 6, tiltY: -4)));
        stroke.Complete();
        return stroke;
    }

    private static void AssertAtomicRefinement(InkStroke[] originals, bool fitsBudget, bool spacingOnly)
    {
        Assert.All(originals, stroke => Assert.True(SmartScriptEngine.IsHandwritingStroke(stroke, out _)));
        var proposals = originals.Select(stroke =>
        {
            var proposal = stroke.Clone();
            proposal.RestorePoints(stroke.Points.Select(Shifted));
            proposal.Complete();
            return proposal;
        }).ToList();
        var inputs = originals.Concat(proposals).Select(stroke =>
            (Stroke: stroke, Version: stroke.GeometryVersion, Points: stroke.Points.ToArray())).ToArray();

        var outcome = SmartScriptSession.PreserveContacts(originals, proposals, spacingOnly);

        if (fitsBudget)
        {
            Assert.NotNull(outcome);
            Assert.Equal(originals.Length, outcome.Count);
            for (int i = 0; i < outcome.Count; i++)
                Assert.Equal<InkPoint>(originals[i].Points.Select(Shifted), outcome[i].Points);
        }
        else Assert.Null(outcome);

        foreach (var input in inputs)
        {
            Assert.Equal(input.Version, input.Stroke.GeometryVersion);
            Assert.Equal<InkPoint>(input.Points, input.Stroke.Points);
        }
    }

    private static InkPoint Shifted(InkPoint point)
    {
        point.X += 2f;
        return point;
    }
}
