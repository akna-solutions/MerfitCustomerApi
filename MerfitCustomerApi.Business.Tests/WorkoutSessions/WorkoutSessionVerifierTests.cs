using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Services.WorkoutSessions;
using Xunit;

namespace MerfitCustomerApi.Business.Tests.WorkoutSessions;

/// <summary>Antrenmanin gercekten yapildigini kontrol eden saf kurallar.</summary>
public class WorkoutSessionVerifierTests
{
    private static readonly DateTime Start = new(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly WorkoutVerificationOptions Options = new();

    private static List<VerificationSet> Sets(int count, int gapSeconds, int reps = 10, decimal? weight = 40m, int firstAfterSeconds = 60) =>
        Enumerable.Range(0, count)
            .Select(i => new VerificationSet(Start.AddSeconds(firstAfterSeconds + i * gapSeconds), reps, weight, null, false, true))
            .ToList();

    private static WorkoutVerificationResult Run(
        List<VerificationSet> sets, int elapsedSeconds = 2400, int targetSets = 9,
        params (DateTime, DateTime)[] others) =>
        WorkoutSessionVerifier.Evaluate(
            new WorkoutVerificationInput(Start, Start.AddSeconds(elapsedSeconds), elapsedSeconds, targetSets, sets, others),
            Options);

    [Fact]
    public void RealisticWorkout_IsVerified()
    {
        var result = Run(Sets(9, 150));

        Assert.True(result.IsVerified);
        Assert.Empty(result.Issues);
        Assert.Null(result.IssuesCode);
    }

    [Fact]
    public void StartThenCompleteWithinSeconds_IsTooShort()
    {
        var result = Run(Sets(3, 20, firstAfterSeconds: 5), elapsedSeconds: 90);

        Assert.False(result.IsVerified);
        Assert.Contains(WorkoutVerificationIssue.TooShort, result.Issues);
    }

    [Fact]
    public void SingleSet_IsTooFewSets()
    {
        var result = Run(Sets(1, 0));

        Assert.Contains(WorkoutVerificationIssue.TooFewSets, result.Issues);
    }

    [Fact]
    public void WarmupAndSkippedSets_DoNotCountAsWorkingSets()
    {
        var sets = new List<VerificationSet>
        {
            new(Start.AddMinutes(2), 10, 20m, null, IsWarmup: true, IsCompleted: true),
            new(Start.AddMinutes(5), 10, 40m, null, IsWarmup: false, IsCompleted: false),
            new(Start.AddMinutes(8), 10, 40m, null, IsWarmup: false, IsCompleted: true),
        };

        Assert.Contains(WorkoutVerificationIssue.TooFewSets, Run(sets).Issues);
    }

    [Fact]
    public void ShortPlan_RequiresOnlyItsTargetSets()
    {
        var result = Run(Sets(2, 120), targetSets: 2);

        Assert.DoesNotContain(WorkoutVerificationIssue.TooFewSets, result.Issues);
    }

    [Fact]
    public void AllSetsTappedWithinSeconds_IsSetsTooFast()
    {
        var result = Run(Sets(9, 2, firstAfterSeconds: 2300));

        Assert.False(result.IsVerified);
        Assert.Contains(WorkoutVerificationIssue.SetsTooFast, result.Issues);
    }

    [Fact]
    public void AFewRetriedSetsAtTheEnd_StillVerified()
    {
        // Ag hatasi: son iki set tamamla oncesinde tekrar gonderildi; ortalama aralik yine gercekci.
        var sets = Sets(7, 180);
        sets.Add(new VerificationSet(Start.AddSeconds(2390), 10, 40m, null, false, true));
        sets.Add(new VerificationSet(Start.AddSeconds(2391), 10, 40m, null, false, true));

        Assert.True(Run(sets).IsVerified);
    }

    [Theory]
    [InlineData(500, 40)]
    [InlineData(10, 900)]
    public void ImplausibleRepsOrWeight_IsFlagged(int reps, int weight)
    {
        var sets = Sets(3, 300);
        sets.Add(new VerificationSet(Start.AddSeconds(1200), reps, weight, null, false, true));

        Assert.Contains(WorkoutVerificationIssue.ImplausibleSet, Run(sets).Issues);
    }

    [Fact]
    public void TimedSetsLongerThanSession_IsDurationMismatch()
    {
        var sets = Enumerable.Range(0, 3)
            .Select(i => new VerificationSet(Start.AddSeconds(120 + i * 120), null, null, 3600, false, true))
            .ToList();

        Assert.Contains(WorkoutVerificationIssue.DurationMismatch, Run(sets, elapsedSeconds: 600).Issues);
    }

    [Fact]
    public void OverlappingVerifiedSession_IsFlagged()
    {
        var result = Run(Sets(9, 150), others: (Start.AddMinutes(-10), Start.AddMinutes(30)));

        Assert.Contains(WorkoutVerificationIssue.OverlapsOtherSession, result.Issues);
    }

    [Fact]
    public void BackToBackSession_IsNotOverlap()
    {
        var result = Run(Sets(9, 150), others: (Start.AddMinutes(-50), Start.AddMinutes(1)));

        Assert.True(result.IsVerified);
    }

    [Fact]
    public void Disabled_VerifiesEverything()
    {
        var result = WorkoutSessionVerifier.Evaluate(
            new WorkoutVerificationInput(Start, Start.AddSeconds(5), 5, 9, Sets(1, 0), Array.Empty<(DateTime, DateTime)>()),
            new WorkoutVerificationOptions { Enabled = false });

        Assert.True(result.IsVerified);
    }

    [Theory]
    [InlineData(3600, 600, 720)]   // istemci 1 saat diyor, sunucuda 10 dk gecti -> 10 dk + 2 dk pay
    [InlineData(500, 600, 500)]    // istemci daha kisa (duraklatma) -> istemci
    [InlineData(null, 600, 600)]   // istemci sure yok -> sunucu
    public void ClampDuration_NeverExceedsServerElapsed(int? client, int elapsed, int expected)
    {
        Assert.Equal(expected, WorkoutSessionVerifier.ClampDuration(client, elapsed, Options));
    }

    [Fact]
    public void IssueCodes_RoundTrip()
    {
        var codes = string.Join(',', WorkoutVerificationIssue.TooShort, WorkoutVerificationIssue.SetsTooFast);

        Assert.Equal(new[] { WorkoutVerificationIssue.TooShort, WorkoutVerificationIssue.SetsTooFast }, WorkoutSessionVerifier.Parse(codes + ",Unknown"));
    }
}
