using MerfitCustomerApi.Business.Common;

namespace MerfitCustomerApi.Business.Services.WorkoutSessions;

/// <summary>Bir oturumun dogrulanamama nedeni. Kodlar WorkoutSession.VerificationIssues kolonunda saklanir.</summary>
public enum WorkoutVerificationIssue
{
    /// <summary>Baslat ile tamamla arasi sunucu suresi cok kisa.</summary>
    TooShort,

    /// <summary>Yeterli calisma seti kaydedilmemis.</summary>
    TooFewSets,

    /// <summary>Setler gercekci olmayacak kadar kisa aralikla girilmis.</summary>
    SetsTooFast,

    /// <summary>Inandirici olmayan tekrar veya agirlik.</summary>
    ImplausibleSet,

    /// <summary>Sureli setlerin toplami gecen sureden uzun.</summary>
    DurationMismatch,

    /// <summary>Ayni zaman araliginda baska bir dogrulanmis antrenman var.</summary>
    OverlapsOtherSession,
}

/// <summary>Dogrulamaya giren tek bir set.</summary>
public readonly record struct VerificationSet(DateTime? LoggedAtUtc, int? Reps, decimal? WeightKg, int? DurationSeconds, bool IsWarmup, bool IsCompleted)
{
    public bool IsWorking => !IsWarmup && IsCompleted && (Reps is > 0 || DurationSeconds is > 0);
}

/// <summary>Dogrulama girdisi: sunucu zamanlari, setler, hedef set sayisi ve cakisabilecek diger oturumlar.</summary>
public sealed record WorkoutVerificationInput(
    DateTime StartedAtUtc,
    DateTime CompletedAtUtc,
    int? ClientDurationSeconds,
    int TargetTotalSets,
    IReadOnlyList<VerificationSet> Sets,
    IReadOnlyList<(DateTime StartedAtUtc, DateTime CompletedAtUtc)> OtherVerifiedSessions);

public sealed record WorkoutVerificationResult(bool IsVerified, IReadOnlyList<WorkoutVerificationIssue> Issues, int ServerElapsedSeconds)
{
    public string? IssuesCode => Issues.Count == 0 ? null : string.Join(',', Issues);
}

/// <summary>
/// Antrenmanin gercekten yapildigini sunucu tarafinda kontrol eden saf (yan etkisiz) kural seti. Girdi yalnizca
/// sunucunun kendi kaydettigi zamanlar ve setlerdir; istemci suresi yalnizca ust sinirla karsilastirilir.
/// </summary>
public static class WorkoutSessionVerifier
{
    public static WorkoutVerificationResult Evaluate(WorkoutVerificationInput input, WorkoutVerificationOptions options)
    {
        var elapsed = (int)Math.Max(0, Math.Min(int.MaxValue, (input.CompletedAtUtc - input.StartedAtUtc).TotalSeconds));
        if (!options.Enabled)
        {
            return new WorkoutVerificationResult(true, Array.Empty<WorkoutVerificationIssue>(), elapsed);
        }

        var issues = new List<WorkoutVerificationIssue>();
        var working = input.Sets.Where(s => s.IsWorking).ToList();

        if (elapsed < options.MinElapsedSeconds)
        {
            issues.Add(WorkoutVerificationIssue.TooShort);
        }

        var requiredSets = input.TargetTotalSets > 0
            ? Math.Min(options.MinWorkingSets, input.TargetTotalSets)
            : options.MinWorkingSets;
        if (working.Count < Math.Max(1, requiredSets))
        {
            issues.Add(WorkoutVerificationIssue.TooFewSets);
        }

        // Setlerin sunucuya ulastigi anlar: ilk ile son arasi, set basina ortalama en az N saniye olmali.
        var times = working.Where(s => s.LoggedAtUtc.HasValue).Select(s => s.LoggedAtUtc!.Value).OrderBy(t => t).ToList();
        if (times.Count >= 3)
        {
            var spanSeconds = (times[^1] - times[0]).TotalSeconds;
            if (spanSeconds < (times.Count - 1) * (double)options.MinAverageSecondsBetweenSets)
            {
                issues.Add(WorkoutVerificationIssue.SetsTooFast);
            }
        }

        if (working.Any(s => s.Reps > options.MaxRepsPerSet || s.WeightKg > options.MaxWeightKg))
        {
            issues.Add(WorkoutVerificationIssue.ImplausibleSet);
        }

        var timedSeconds = working.Sum(s => (long)(s.DurationSeconds ?? 0));
        if (timedSeconds > elapsed + options.DurationToleranceSeconds)
        {
            issues.Add(WorkoutVerificationIssue.DurationMismatch);
        }

        foreach (var other in input.OtherVerifiedSessions)
        {
            var overlapStart = other.StartedAtUtc > input.StartedAtUtc ? other.StartedAtUtc : input.StartedAtUtc;
            var overlapEnd = other.CompletedAtUtc < input.CompletedAtUtc ? other.CompletedAtUtc : input.CompletedAtUtc;
            if ((overlapEnd - overlapStart).TotalSeconds > options.MaxOverlapSeconds)
            {
                issues.Add(WorkoutVerificationIssue.OverlapsOtherSession);
                break;
            }
        }

        return new WorkoutVerificationResult(issues.Count == 0, issues, elapsed);
    }

    /// <summary>
    /// Saklanacak sure: istemcinin bildirdigi sure, sunucuda gecen sureyi (pay dahil) asamaz. Istemci sure
    /// gondermediyse sunucu suresi kullanilir.
    /// </summary>
    public static int ClampDuration(int? clientDurationSeconds, int serverElapsedSeconds, WorkoutVerificationOptions options)
    {
        var max = serverElapsedSeconds + Math.Max(0, options.DurationToleranceSeconds);
        return clientDurationSeconds is > 0 ? Math.Min(clientDurationSeconds.Value, Math.Max(1, max)) : Math.Max(1, serverElapsedSeconds);
    }

    /// <summary>Kullaniciya gosterilecek kisa aciklama.</summary>
    public static string Describe(WorkoutVerificationIssue issue, WorkoutVerificationOptions options) => issue switch
    {
        WorkoutVerificationIssue.TooShort => $"Antrenman {Math.Max(1, options.MinElapsedSeconds / 60)} dakikadan kısa sürdü.",
        WorkoutVerificationIssue.TooFewSets => $"En az {options.MinWorkingSets} set tamamlanmalı.",
        WorkoutVerificationIssue.SetsTooFast => "Setler birkaç saniye arayla girildi.",
        WorkoutVerificationIssue.ImplausibleSet => "Bazı setlerde gerçekçi olmayan tekrar veya ağırlık var.",
        WorkoutVerificationIssue.DurationMismatch => "Süreli setlerin toplamı antrenman süresinden uzun.",
        WorkoutVerificationIssue.OverlapsOtherSession => "Aynı saatlerde başka bir antrenman zaten kayıtlı.",
        _ => issue.ToString(),
    };

    /// <summary>Saklanan kod listesini (virgulle ayrilmis) enum listesine cevirir; taninmayan kodlar atlanir.</summary>
    public static IReadOnlyList<WorkoutVerificationIssue> Parse(string? codes) =>
        string.IsNullOrWhiteSpace(codes)
            ? Array.Empty<WorkoutVerificationIssue>()
            : codes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(c => Enum.TryParse<WorkoutVerificationIssue>(c, out var v) ? (WorkoutVerificationIssue?)v : null)
                .Where(v => v.HasValue).Select(v => v!.Value).ToList();
}
