using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace WebApplication1;

public enum AccountRegistrationStatus { Created, Duplicate }
public enum AccountAuthenticationStatus { Authenticated, InvalidCredentials, PendingApproval }

public sealed record AccountAuthenticationResult(
    AccountAuthenticationStatus Status,
    AppUser? User);

public interface IAccountService
{
    Task<AccountRegistrationStatus> RegisterAsync(RegisterRequest request, CancellationToken ct);
    Task<AccountAuthenticationResult> AuthenticateAsync(LoginRequest request, CancellationToken ct);
    Task<IReadOnlyList<PendingUserResponse>> GetPendingAsync(CancellationToken ct);
    Task<bool> ApproveAsync(int id, CancellationToken ct);
    Task<bool> DeletePendingAsync(int id, CancellationToken ct);
}

public sealed class AccountService(
    AppDbContext db,
    IPasswordHasher<AppUser> passwordHasher) : IAccountService
{
    public async Task<AccountRegistrationStatus> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var username = request.Username.Trim();
        var email = request.Email.Trim();
        var normalizedUsername = username.ToUpperInvariant();
        var normalizedEmail = email.ToUpperInvariant();

        if (await db.Users.AnyAsync(
                user => user.NormalizedUsername == normalizedUsername ||
                        user.NormalizedEmail == normalizedEmail,
                ct))
            return AccountRegistrationStatus.Duplicate;

        var user = new AppUser
        {
            Username = username,
            NormalizedUsername = normalizedUsername,
            Email = email,
            NormalizedEmail = normalizedEmail,
            Role = AppUserRole.Member,
            IsApproved = false,
            CreatedAt = DateTimeOffset.UtcNow,
            PasswordHash = ""
        };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return AccountRegistrationStatus.Created;
    }

    public async Task<AccountAuthenticationResult> AuthenticateAsync(LoginRequest request, CancellationToken ct)
    {
        var username = request.Username.Trim().ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(
            item => item.NormalizedUsername == username,
            ct);
        if (user is null ||
            passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password)
                == PasswordVerificationResult.Failed)
            return new(AccountAuthenticationStatus.InvalidCredentials, null);

        if (!user.IsApproved)
            return new(AccountAuthenticationStatus.PendingApproval, null);

        return new(AccountAuthenticationStatus.Authenticated, user);
    }

    public async Task<IReadOnlyList<PendingUserResponse>> GetPendingAsync(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking()
            .Where(user => !user.IsApproved && user.Role == AppUserRole.Member)
            .Select(user => new PendingUserResponse(
                user.Id,
                user.Username,
                user.Email,
                user.CreatedAt))
            .ToListAsync(ct);
        return users.OrderBy(user => user.CreatedAt).ToList();
    }

    public async Task<bool> ApproveAsync(int id, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(
            item => item.Id == id && item.Role == AppUserRole.Member && !item.IsApproved,
            ct);
        if (user is null)
            return false;

        user.IsApproved = true;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeletePendingAsync(int id, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(
            item => item.Id == id && item.Role == AppUserRole.Member && !item.IsApproved,
            ct);
        if (user is null)
            return false;

        db.Users.Remove(user);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
