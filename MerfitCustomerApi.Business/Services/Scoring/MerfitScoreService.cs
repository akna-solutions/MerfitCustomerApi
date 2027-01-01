using System.Globalization;
using MerfitCustomerApi.Business.Common;
using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Entities.Enums;
using MerfitCustomerApi.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MerfitCustomerApi.Business.Services.Scoring;

/// <summary>
/// IMerfitScoreService'in varsayilan implementasyonu.
///
/// Puanlar ayri bir defterde (ledger) tutulmaz; kaynak tablolardan turetilir:
/// - workouts: tamamlanan WorkoutSession (gunde en fazla MaxScoredWorkoutsPerDay oturum puan alir)
/// - personal_records: PersonalRecord kayitlari
/// - nutrition: ogun kalemi (MealItem) girilen her gun, kaydin girildigi gune gore (geriye donuk tarihli
///   kayitla puan kasilmasin diye Meal.Date degil MealItem.CreatedAt kullanilir)
/// - water: su kaydi (WaterLog) girilen her gun, yine CreatedAt'e gore
/// - achievements: kazanilan basarinin Achievement.Points degeri, UserAchievement.EarnedAt anina yazilir
/// - mini_game: dogrulanip odullendirilen mini oyun oturumunun (MiniGameSession) AwardedPoints degeri,
///   CompletedAt anina yazilir (limitler odul aninda uygulanip satira kaydedilir; bkz. MiniGameService)
/// Boylece sema degisikligi gerekmez, mevcut kullanicilarin gecmis aktiviteleri de puana yansir ve
/// silinen bir kayit puani da geri alir.
/// </summary>
public class MerfitScoreService : IMerfitScoreService
{
    public const string AllTimePeriodTag = "AllTime";

    public const string WorkoutsCategory = "workouts";
    public const string PersonalRecordsCategory = "personal_records";
    public const string NutritionCategory = "nutrition";
    public const string WaterCategory = "water";
    public const string AchievementsCategory = "achievements";
    public const string MiniGameCategory = "mini_game";

    /// <summary>Admin panelinde Achievement.ConditionType icin desteklenen degerler.</summary>
    public const string WorkoutsCompletedCondition = "workouts_completed";
    public const string StreakDaysCondition = "streak_days";
    public const string PersonalRecordsCondition = "personal_records";
    public const string MealLogDaysCondition = "meal_log_days";
    public const string WaterLogDaysCondition = "water_log_days";
    public const string TotalPointsCondition = "total_points";

    /// <summary>
    /// Adim sayar kosullari. Yalnizca makullik kontrollerinden gecmis (IsSuspicious = false) DailyActivity
    /// gunleri sayilir; istemcinin gonderdigi abartili veri basari kazandirmaz.
    /// steps_total: toplam adim; steps_daily_max: tek gunde en cok adim; steps_weekly_max: bir takvim
    /// haftasinda (Pzt-Paz) en cok adim; step_goal_streak_days: hedefin ust uste tamamlandigi en uzun gun serisi.
    /// </summary>
    public const string StepsTotalCondition = "steps_total";
    public const string StepsDailyMaxCondition = "steps_daily_max";
    public const string StepsWeeklyMaxCondition = "steps_weekly_max";
    public const string StepGoalStreakDaysCondition = "step_goal_streak_days";

    /// <summary>
    /// Admin panelinin eski surumlerinde (ve ornek verilerde) kullanilan kosul adlari. Bu adlarla kaydedilmis
    /// basarilar daha once hic kazanilamiyordu (desteklenmeyen kosul diye atlaniyordu); artik ayni metrige eslenir.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> ConditionAliases = new Dictionary<string, string>
    {
        ["workout_count"] = WorkoutsCompletedCondition,
        ["workouts"] = WorkoutsCompletedCondition,
        ["completed_workouts"] = WorkoutsCompletedCondition,
        ["streak"] = StreakDaysCondition,
        ["streak_count"] = StreakDaysCondition,
        ["pr_count"] = PersonalRecordsCondition,
        ["personal_record_count"] = PersonalRecordsCondition,
        ["meal_log_count"] = MealLogDaysCondition,
        ["water_log_count"] = WaterLogDaysCondition,
        ["points"] = TotalPointsCondition,
        ["total_steps"] = StepsTotalCondition,
        ["daily_steps"] = StepsDailyMaxCondition,
        ["weekly_steps"] = StepsWeeklyMaxCondition,
        ["step_goal_streak"] = StepGoalStreakDaysCondition,
    };

    /// <summary>Kosul turunu kucuk harfe cevirir ve eski adlari desteklenen adlara esler.</summary>
    public static string NormalizeConditionType(string? conditionType)
    {
        var normalized = (conditionType ?? string.Empty).Trim().ToLowerInvariant();
        return ConditionAliases.TryGetValue(normalized, out var canonical) ? canonical : normalized;
    }

    private readonly IUnitOfWork _unitOfWork;
    private readonly MerfitScoringOptions _options;
    private readonly ILogger<MerfitScoreService> _logger;
    private readonly IMemoryCache? _cache;

    /// <summary>Tum kullanicilarin siralamasinin onbellekte tutulma suresi (kullanicinin kendi satiri her zaman canlidir).</summary>
    public static readonly TimeSpan RankingCacheDuration = TimeSpan.FromSeconds(60);

    public MerfitScoreService(IUnitOfWork unitOfWork, IOptions<MerfitScoringOptions> options, ILogger<MerfitScoreService> logger, IMemoryCache? cache = null)
    {
        _unitOfWork = unitOfWork;
        _options = options.Value;
        _logger = logger;
        _cache = cache;
    }

    private TimeSpan Offset => TimeSpan.FromHours(_options.TimeZoneOffsetHours);

    public DateTime GetLocalDayStartUtc(DateTime utc) => DateTime.SpecifyKind((utc + Offset).Date - Offset, DateTimeKind.Utc);

    public async Task<IReadOnlyList<MerfitPointEvent>> GetPointEventsAsync(DateTime? fromUtc, DateTime? toUtc, long? userId = null, CancellationToken cancellationToken = default)
    {
        var events = new List<MerfitPointEvent>();

        // Antrenmanlar: gunluk ust sinir yerel gune gore uygulanir.
        var sessionQuery = _unitOfWork.Repository<WorkoutSession>().GetQueryable()
            .Where(s => s.Status == WorkoutSessionStatus.Completed && s.IsVerified && s.CompletedAt != null);
        if (userId.HasValue) sessionQuery = sessionQuery.Where(s => s.UserId == userId.Value);
        if (fromUtc.HasValue) sessionQuery = sessionQuery.Where(s => s.CompletedAt >= fromUtc.Value);
        if (toUtc.HasValue) sessionQuery = sessionQuery.Where(s => s.CompletedAt < toUtc.Value);
        var sessions = await sessionQuery
            .Select(s => new { s.UserId, CompletedAt = s.CompletedAt!.Value })
            .ToListAsync(cancellationToken);

        events.AddRange(sessions
            .GroupBy(s => new { s.UserId, Day = LocalDate(s.CompletedAt) })
            .SelectMany(g => g.OrderBy(s => s.CompletedAt).Take(Math.Max(0, _options.MaxScoredWorkoutsPerDay)))
            .Select(s => new MerfitPointEvent(s.UserId, s.CompletedAt, WorkoutsCategory, _options.WorkoutCompletedPoints)));

        // Kisisel rekorlar.
        var recordQuery = _unitOfWork.Repository<PersonalRecord>().GetQueryable();
        if (userId.HasValue) recordQuery = recordQuery.Where(r => r.UserId == userId.Value);
        if (fromUtc.HasValue) recordQuery = recordQuery.Where(r => r.AchievedAt >= fromUtc.Value);
        if (toUtc.HasValue) recordQuery = recordQuery.Where(r => r.AchievedAt < toUtc.Value);
        var records = await recordQuery.Select(r => new { r.UserId, r.AchievedAt }).ToListAsync(cancellationToken);
        events.AddRange(records.Select(r => new MerfitPointEvent(r.UserId, r.AchievedAt, PersonalRecordsCategory, _options.PersonalRecordPoints)));

        // Ogun kaydi: gunde bir kez.
        var mealQuery =
            from item in _unitOfWork.Repository<MealItem>().GetQueryable()
            join meal in _unitOfWork.Repository<Meal>().GetQueryable() on item.MealId equals meal.Id
            select new { meal.UserId, item.CreatedAt };
        if (userId.HasValue) mealQuery = mealQuery.Where(m => m.UserId == userId.Value);
        if (fromUtc.HasValue) mealQuery = mealQuery.Where(m => m.CreatedAt >= fromUtc.Value);
        if (toUtc.HasValue) mealQuery = mealQuery.Where(m => m.CreatedAt < toUtc.Value);
        var mealLogs = await mealQuery.ToListAsync(cancellationToken);
        events.AddRange(FirstPerDay(mealLogs.Select(m => (m.UserId, m.CreatedAt)), NutritionCategory, _options.MealLogDayPoints));

        // Su kaydi: gunde bir kez.
        var waterQuery = _unitOfWork.Repository<WaterLog>().GetQueryable();
        if (userId.HasValue) waterQuery = waterQuery.Where(w => w.UserId == userId.Value);
        if (fromUtc.HasValue) waterQuery = waterQuery.Where(w => w.CreatedAt >= fromUtc.Value);
        if (toUtc.HasValue) waterQuery = waterQuery.Where(w => w.CreatedAt < toUtc.Value);
        var waterLogs = await waterQuery.Select(w => new { w.UserId, w.CreatedAt }).ToListAsync(cancellationToken);
        events.AddRange(FirstPerDay(waterLogs.Select(w => (w.UserId, w.CreatedAt)), WaterCategory, _options.WaterLogDayPoints));

        // Basarilar.
        var achievementQuery =
            from ua in _unitOfWork.Repository<UserAchievement>().GetQueryable()
            join a in _unitOfWork.Repository<Achievement>().GetQueryable() on ua.AchievementId equals a.Id
            where a.Points > 0
            select new { ua.UserId, ua.EarnedAt, a.Points };
        if (userId.HasValue) achievementQuery = achievementQuery.Where(x => x.UserId == userId.Value);
        if (fromUtc.HasValue) achievementQuery = achievementQuery.Where(x => x.EarnedAt >= fromUtc.Value);
        if (toUtc.HasValue) achievementQuery = achievementQuery.Where(x => x.EarnedAt < toUtc.Value);
        var achievements = await achievementQuery.ToListAsync(cancellationToken);
        events.AddRange(achievements.Select(x => new MerfitPointEvent(x.UserId, x.EarnedAt, AchievementsCategory, x.Points)));

        // Mini oyun odulleri.
        var miniGameQuery = _unitOfWork.Repository<MiniGameSession>().GetQueryable()
            .Where(s => s.Status == MiniGameSessionStatus.Completed && s.AwardedPoints > 0 && s.CompletedAt != null);
        if (userId.HasValue) miniGameQuery = miniGameQuery.Where(s => s.UserId == userId.Value);
        if (fromUtc.HasValue) miniGameQuery = miniGameQuery.Where(s => s.CompletedAt >= fromUtc.Value);
        if (toUtc.HasValue) miniGameQuery = miniGameQuery.Where(s => s.CompletedAt < toUtc.Value);
        var miniGames = await miniGameQuery
            .Select(s => new { s.UserId, CompletedAt = s.CompletedAt!.Value, s.AwardedPoints })
            .ToListAsync(cancellationToken);
        events.AddRange(miniGames.Select(x => new MerfitPointEvent(x.UserId, x.CompletedAt, MiniGameCategory, x.AwardedPoints)));

        return events.Where(e => e.Points > 0).ToList();
    }

    public async Task<List<MerfitRankedUser>> RankUsersAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken cancellationToken = default)
    {
        var events = await GetPointEventsAsync(fromUtc, toUtc, null, cancellationToken);

        var workoutQuery = _unitOfWork.Repository<WorkoutSession>().GetQueryable()
            .Where(s => s.Status == WorkoutSessionStatus.Completed && s.IsVerified && s.CompletedAt != null);
        if (fromUtc.HasValue) workoutQuery = workoutQuery.Where(s => s.CompletedAt >= fromUtc.Value);
        if (toUtc.HasValue) workoutQuery = workoutQuery.Where(s => s.CompletedAt < toUtc.Value);
        var workoutCounts = await workoutQuery
            .GroupBy(s => s.UserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, cancellationToken);

        return events
            .GroupBy(e => e.UserId)
            .Select(g => new { UserId = g.Key, Points = g.Sum(e => e.Points), Workouts = workoutCounts.GetValueOrDefault(g.Key, 0) })
            .Where(x => x.Points > 0)
            .OrderByDescending(x => x.Points)
            .ThenByDescending(x => x.Workouts)
            .ThenBy(x => x.UserId)
            .Select((x, index) => new MerfitRankedUser(x.UserId, index + 1, x.Points, x.Workouts))
            .ToList();
    }

    public async Task<List<MerfitRankedUser>> RankUsersForUserAsync(DateTime? fromUtc, DateTime? toUtc, long userId, CancellationToken cancellationToken = default)
    {
        if (_cache is null)
        {
            return await RankUsersAsync(fromUtc, toUtc, cancellationToken);
        }

        var key = $"merfit:ranking:{fromUtc?.Ticks}:{toUtc?.Ticks}";
        if (!_cache.TryGetValue(key, out List<MerfitRankedUser>? cached) || cached is null)
        {
            var fresh = await RankUsersAsync(fromUtc, toUtc, cancellationToken);
            _cache.Set(key, fresh, RankingCacheDuration);
            return fresh;
        }

        // Onbellekteki siralama en fazla RankingCacheDuration kadar eskidir; istegi yapan kullanicinin
        // puani ve antrenman sayisi (yalnizca kendi satirlari, indeksli) canli okunup siralamaya yerlestirilir.
        var userEvents = await GetPointEventsAsync(fromUtc, toUtc, userId, cancellationToken);
        var workoutQuery = _unitOfWork.Repository<WorkoutSession>().GetQueryable()
            .Where(s => s.UserId == userId && s.Status == WorkoutSessionStatus.Completed && s.IsVerified && s.CompletedAt != null);
        if (fromUtc.HasValue) workoutQuery = workoutQuery.Where(s => s.CompletedAt >= fromUtc.Value);
        if (toUtc.HasValue) workoutQuery = workoutQuery.Where(s => s.CompletedAt < toUtc.Value);
        var workouts = await workoutQuery.CountAsync(cancellationToken);

        return MergeUser(cached, userId, userEvents.Sum(e => e.Points), workouts);
    }

    /// <summary>
    /// Siralamadaki kullanicinin satirini verilen guncel degerlerle degistirir ve <see cref="RankUsersAsync"/> ile
    /// ayni kurala gore (puan, antrenman sayisi, UserId) yeniden numaralandirir. Kaynak liste degistirilmez.
    /// </summary>
    public static List<MerfitRankedUser> MergeUser(IReadOnlyList<MerfitRankedUser> ranked, long userId, int points, int workouts)
    {
        var rows = ranked.Where(r => r.UserId != userId).Select(r => (r.UserId, r.Points, r.Workouts)).ToList();
        if (points > 0)
        {
            rows.Add((userId, points, workouts));
        }

        return rows
            .OrderByDescending(x => x.Points)
            .ThenByDescending(x => x.Workouts)
            .ThenBy(x => x.UserId)
            .Select((x, index) => new MerfitRankedUser(x.UserId, index + 1, x.Points, x.Workouts))
            .ToList();
    }

    public async Task<MerfitScoreWindow> ResolveWindowAsync(LeaderboardPeriodType periodType, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var period = await _unitOfWork.Repository<LeaderboardPeriod>().GetQueryable()
            .Where(p => p.Type == periodType && p.IsActive && p.StartDate <= now && p.EndDate >= now)
            .OrderByDescending(p => p.StartDate)
            .FirstOrDefaultAsync(cancellationToken);

        if (periodType == LeaderboardPeriodType.AllTime)
        {
            return new MerfitScoreWindow(null, null, period);
        }

        if (period is not null)
        {
            return new MerfitScoreWindow(period.StartDate, period.EndDate, period);
        }

        var localToday = (now + Offset).Date;
        var localStart = periodType == LeaderboardPeriodType.Weekly
            ? localToday.AddDays(-(((int)localToday.DayOfWeek + 6) % 7))
            : new DateTime(localToday.Year, localToday.Month, 1);
        var localEnd = periodType == LeaderboardPeriodType.Weekly ? localStart.AddDays(7) : localStart.AddMonths(1);

        return new MerfitScoreWindow(
            DateTime.SpecifyKind(localStart - Offset, DateTimeKind.Utc),
            DateTime.SpecifyKind(localEnd - Offset, DateTimeKind.Utc),
            null);
    }

    public async Task TryRefreshUserAsync(long userId, CancellationToken cancellationToken = default)
    {
        try
        {
            await AwardAchievementsAsync(userId, cancellationToken);
            await UpdateScoreSnapshotAsync(userId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Puan ozeti bir sonraki aksiyonda yeniden hesaplanir; kullanicinin asil islemi bozulmamali.
            _unitOfWork.ClearTracking();
            _logger.LogWarning(ex, "MB FIT puan ozeti guncellenemedi. UserId={UserId}", userId);
        }
    }

    private async Task AwardAchievementsAsync(long userId, CancellationToken cancellationToken)
    {
        var earnedIds = await _unitOfWork.Repository<UserAchievement>().GetQueryable()
            .Where(ua => ua.UserId == userId)
            .Select(ua => ua.AchievementId)
            .ToListAsync(cancellationToken);

        var candidates = await _unitOfWork.Repository<Achievement>().GetQueryable()
            .Where(a => a.IsActive && !earnedIds.Contains(a.Id))
            .ToListAsync(cancellationToken);
        if (candidates.Count == 0)
        {
            return;
        }

        var metrics = new Dictionary<string, int>();
        var now = DateTime.UtcNow;
        var awarded = 0;

        foreach (var achievement in candidates)
        {
            var conditionType = NormalizeConditionType(achievement.ConditionType);
            if (!int.TryParse(achievement.ConditionValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var threshold))
            {
                continue;
            }

            if (!metrics.TryGetValue(conditionType, out var value))
            {
                var metric = await GetMetricAsync(userId, conditionType, cancellationToken);
                if (metric is null)
                {
                    continue;
                }

                value = metric.Value;
                metrics[conditionType] = value;
            }

            if (value < threshold)
            {
                continue;
            }

            await _unitOfWork.Repository<UserAchievement>().AddAsync(new UserAchievement
            {
                UserId = userId,
                AchievementId = achievement.Id,
                EarnedAt = now,
                CreatedAt = now,
            }, cancellationToken);
            awarded++;
        }

        if (awarded == 0)
        {
            return;
        }

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (DbExceptionClassifier.IsUniqueViolation(ex, out _))
        {
            // Ayni anda calisan baska bir istek (orn. antrenman bitirme + liderlik ekrani) ayni basariyi zaten
            // yazdi; tekil indeks mukerrer kazanimi engelledi. Kazanim kaybolmaz, yalnizca bu kopya atilir.
            _unitOfWork.ClearTracking();
        }
    }

    /// <summary>Desteklenmeyen kosul turu icin null doner (basari atlanir).</summary>
    private async Task<int?> GetMetricAsync(long userId, string conditionType, CancellationToken cancellationToken)
    {
        switch (conditionType)
        {
            case WorkoutsCompletedCondition:
                return await _unitOfWork.Repository<WorkoutSession>().GetQueryable()
                    .CountAsync(s => s.UserId == userId && s.Status == WorkoutSessionStatus.Completed && s.IsVerified, cancellationToken);
            case StreakDaysCondition:
                var streak = await _unitOfWork.Repository<UserStreak>().FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
                return streak is null ? 0 : Math.Max(streak.CurrentStreak, streak.LongestStreak);
            case PersonalRecordsCondition:
                return await _unitOfWork.Repository<PersonalRecord>().GetQueryable()
                    .CountAsync(r => r.UserId == userId, cancellationToken);
            case MealLogDaysCondition:
            case WaterLogDaysCondition:
            case TotalPointsCondition:
                var events = await GetPointEventsAsync(null, null, userId, cancellationToken);
                return conditionType switch
                {
                    MealLogDaysCondition => events.Count(e => e.Category == NutritionCategory),
                    WaterLogDaysCondition => events.Count(e => e.Category == WaterCategory),
                    // Basari puanlari haric tutulur; aksi halde bir basari baska bir basariyi tetikleyebilir.
                    _ => events.Where(e => e.Category != AchievementsCategory).Sum(e => e.Points),
                };
            case StepsTotalCondition:
            case StepsDailyMaxCondition:
            case StepsWeeklyMaxCondition:
            case StepGoalStreakDaysCondition:
                var days = await _unitOfWork.Repository<DailyActivity>().GetQueryable()
                    .Where(a => a.UserId == userId && !a.IsSuspicious && a.TotalSteps > 0)
                    .Select(a => new StepDay(a.Date, a.TotalSteps, a.DailyGoal))
                    .ToListAsync(cancellationToken);
                return ComputeStepMetric(conditionType, days, _options.StepGoalStreakMinimumSteps);
            default:
                return null;
        }
    }

    public sealed record StepDay(DateOnly Date, int TotalSteps, int DailyGoal);

    /// <summary>Dogrulanmis adim gunlerinden adim basari metrigini hesaplar (saf fonksiyon; test edilebilir).</summary>
    public static int ComputeStepMetric(string conditionType, IReadOnlyCollection<StepDay> days, int streakMinimumSteps)
    {
        if (days.Count == 0)
        {
            return 0;
        }

        switch (conditionType)
        {
            case StepsTotalCondition:
                return (int)Math.Min(int.MaxValue, days.Sum(d => (long)d.TotalSteps));
            case StepsDailyMaxCondition:
                return days.Max(d => d.TotalSteps);
            case StepsWeeklyMaxCondition:
                // Takvim haftasi Pazartesi baslar (liderlik tablosundaki haftalik donemle ayni).
                return days
                    .GroupBy(d => d.Date.AddDays(-(((int)d.Date.DayOfWeek + 6) % 7)))
                    .Max(g => g.Sum(d => d.TotalSteps));
            case StepGoalStreakDaysCondition:
                var completed = days
                    .Where(d => d.TotalSteps >= Math.Max(d.DailyGoal, streakMinimumSteps))
                    .Select(d => d.Date.DayNumber)
                    .Distinct()
                    .OrderBy(n => n)
                    .ToList();
                var longest = 0;
                var current = 0;
                for (var i = 0; i < completed.Count; i++)
                {
                    current = i > 0 && completed[i] == completed[i - 1] + 1 ? current + 1 : 1;
                    longest = Math.Max(longest, current);
                }

                return longest;
            default:
                return 0;
        }
    }

    private async Task UpdateScoreSnapshotAsync(long userId, CancellationToken cancellationToken)
    {
        var events = await GetPointEventsAsync(null, null, userId, cancellationToken);
        var total = events.Sum(e => e.Points);
        var now = DateTime.UtcNow;

        var scoreRepo = _unitOfWork.Repository<MerfitScore>();
        var score = await scoreRepo.GetQueryable(asNoTracking: false)
            .Where(s => s.UserId == userId && s.Period == AllTimePeriodTag)
            .OrderByDescending(s => s.CalculatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (score is null)
        {
            score = new MerfitScore { UserId = userId, Period = AllTimePeriodTag, CreatedAt = now };
            await scoreRepo.AddAsync(score, cancellationToken);
        }
        else
        {
            score.UpdatedAt = now;
            scoreRepo.Update(score);
        }

        score.Score = total;
        score.CalculatedAt = now;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var breakdownRepo = _unitOfWork.Repository<MerfitScoreBreakdown>();
        var oldBreakdown = await breakdownRepo.FindAsync(b => b.MerfitScoreId == score.Id, cancellationToken);
        breakdownRepo.RemoveRange(oldBreakdown);
        await breakdownRepo.AddRangeAsync(events
            .GroupBy(e => e.Category)
            .Select(g => new MerfitScoreBreakdown
            {
                MerfitScoreId = score.Id,
                Category = g.Key,
                Points = g.Sum(e => e.Points),
                CreatedAt = now,
            }), cancellationToken);

        // Gun basina tek gecmis kaydi tutulur (grafik ve haftalik degisim icin).
        var todayStart = GetLocalDayStartUtc(now);
        var historyRepo = _unitOfWork.Repository<MerfitScoreHistory>();
        var todayHistory = await historyRepo.GetQueryable(asNoTracking: false)
            .Where(h => h.UserId == userId && h.RecordedAt >= todayStart)
            .OrderByDescending(h => h.RecordedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (todayHistory is null)
        {
            await historyRepo.AddAsync(new MerfitScoreHistory { UserId = userId, Score = total, RecordedAt = now, CreatedAt = now }, cancellationToken);
        }
        else
        {
            todayHistory.Score = total;
            todayHistory.RecordedAt = now;
            todayHistory.UpdatedAt = now;
            historyRepo.Update(todayHistory);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private DateTime LocalDate(DateTime utc) => (utc + Offset).Date;

    private IEnumerable<MerfitPointEvent> FirstPerDay(IEnumerable<(long UserId, DateTime At)> logs, string category, int points) =>
        logs
            .GroupBy(l => new { l.UserId, Day = LocalDate(l.At) })
            .Select(g => new MerfitPointEvent(g.Key.UserId, g.Min(l => l.At), category, points));
}
