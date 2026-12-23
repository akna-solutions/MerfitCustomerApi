using MerfitCustomerApi.Business.Interfaces.Services;
using MerfitCustomerApi.Domain.Entities;
using MerfitCustomerApi.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace MerfitCustomerApi.Business.Services.Profile;

/// <summary>
/// Hesap silme. Kullanici satiri bircok tablodan (antrenman, beslenme, siparis, yorum ...) Restrict ile referans
/// aldigi icin fiziksel olarak silinmez; bunun yerine kisiyi tanimlayan tum alanlar geri donulemez sekilde
/// anonimlestirilir ve hesap kapatilir (IsActive=false, DeletedAt). Ayni e-posta adresiyle yeniden kayit olunabilir.
/// </summary>
public class AccountDeletionService : IAccountDeletionService
{
    public const string DeletedEmailDomain = "deleted.mbfit.online";
    public const string DeletedFirstName = "Silinmiş";
    public const string DeletedLastName = "Kullanıcı";

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public AccountDeletionService(IUnitOfWork unitOfWork, TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public static string DeletedEmail(long userId) => $"deleted-{userId}@{DeletedEmailDomain}";

    public static string DeletedUsername(long userId) => $"deleted_{userId}";

    public async Task DeleteAccountAsync(long userId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var userRepo = _unitOfWork.Repository<ApplicationUser>();
        var user = await userRepo.GetByIdAsync(userId, cancellationToken);
        if (user is null || user.DeletedAt is not null)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await _unitOfWork.BeginTransactionAsync(cancellationToken);

        var email = DeletedEmail(userId);
        user.Email = email;
        user.NormalizedEmail = email.ToUpperInvariant();
        user.UserName = email;
        user.NormalizedUserName = email.ToUpperInvariant();
        // Kimsenin bilmedigi rastgele bir parolanin ozeti: parola ile giris artik mumkun degil.
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        user.PhoneNumber = null;
        user.PhoneNumberConfirmed = false;
        user.EmailConfirmed = false;
        user.IsActive = false;
        user.DeletedAt = now;
        user.UpdatedAt = now;
        userRepo.Update(user);

        var profileRepo = _unitOfWork.Repository<UserProfile>();
        var profile = await profileRepo.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is not null)
        {
            profile.FirstName = DeletedFirstName;
            profile.LastName = DeletedLastName;
            profile.Username = DeletedUsername(userId);
            profile.ProfileImageUrl = null;
            profile.DateOfBirth = null;
            profile.UpdatedAt = now;
            profileRepo.Update(profile);
        }

        await RemoveAllAsync<ExternalLogin>(x => x.UserId == userId, cancellationToken);
        await RemoveAllAsync<UserDevice>(x => x.UserId == userId, cancellationToken);
        await RemoveAllAsync<UserAccountToken>(x => x.UserId == userId, cancellationToken);
        await RemoveAllAsync<UserAddress>(x => x.UserId == userId, cancellationToken);
        await RemoveAllAsync<FavoriteProduct>(x => x.UserId == userId, cancellationToken);
        // Sepet kalemleri veritabaninda Cart ile birlikte (cascade) silinir.
        await RemoveAllAsync<Cart>(x => x.UserId == userId, cancellationToken);

        var refreshRepo = _unitOfWork.Repository<UserRefreshToken>();
        var refreshTokens = await refreshRepo.GetQueryable(asNoTracking: false)
            .Where(t => t.UserId == userId && !t.IsRevoked)
            .ToListAsync(cancellationToken);
        foreach (var token in refreshTokens)
        {
            token.IsRevoked = true;
            token.RevokedAt = now;
            token.RevokedByIp = ipAddress;
            token.UpdatedAt = now;
            refreshRepo.Update(token);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _unitOfWork.CommitTransactionAsync(cancellationToken);
    }

    private async Task RemoveAllAsync<TEntity>(System.Linq.Expressions.Expression<Func<TEntity, bool>> predicate, CancellationToken cancellationToken)
        where TEntity : class
    {
        var repo = _unitOfWork.Repository<TEntity>();
        var items = await repo.GetQueryable(asNoTracking: false).Where(predicate).ToListAsync(cancellationToken);
        if (items.Count > 0)
        {
            repo.RemoveRange(items);
        }
    }
}
