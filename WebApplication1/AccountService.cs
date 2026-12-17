using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace WebApplication1;

public enum AccountRegistrationStatus { Created, Duplicate, InvalidConsent, InvalidPassword, InvalidUsername }
public enum AccountAuthenticationStatus { Authenticated, InvalidCredentials, PendingApproval }
public enum AccountApprovalStatus { NotFound, EmailSent, ApprovedEmailNotConfigured, ApprovedEmailFailed }

public sealed record AccountAuthenticationResult(
    AccountAuthenticationStatus Status,
    AppUser? User);

public interface IAccountService
{
    Task<AccountRegistrationStatus> RegisterAsync(RegisterRequest request, CancellationToken ct);
    Task<AccountAuthenticationResult> AuthenticateAsync(LoginRequest request, CancellationToken ct);
    Task<IReadOnlyList<PendingUserResponse>> GetPendingAsync(CancellationToken ct);
    Task<IReadOnlyList<ApprovedUserResponse>> GetApprovedAsync(CancellationToken ct);
    Task<AccountApprovalStatus> ApproveAsync(int id, CancellationToken ct);
    Task<bool> DeletePendingAsync(int id, CancellationToken ct);
    Task<AdminPasswordResetStatus> ResetApprovedUserPasswordAsync(
        int id, AdminResetPasswordRequest request, CancellationToken ct);
    Task<ProfileResponse?> GetProfileAsync(int userId, CancellationToken ct);
    Task<AccountProfileUpdateStatus> UpdateProfileAsync(int userId, UpdateProfileRequest request, CancellationToken ct);
}

public enum AccountProfileUpdateStatus { Updated, Duplicate, NotFound, InvalidPassword, InvalidAvatar, InvalidUsername }
public enum AdminPasswordResetStatus { Updated, NotFound, InvalidPassword }

public sealed class AccountService(
    AppDbContext db,
    IPasswordHasher<AppUser> passwordHasher,
    IApprovalEmailSender approvalEmailSender,
    IWebHostEnvironment environment,
    IConfiguration configuration) : IAccountService
{
    public async Task<AccountRegistrationStatus> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        if (!IsValidUsername(request.Username))
            return AccountRegistrationStatus.InvalidUsername;
        if (!IsPasswordAllowed(request.Password))
            return AccountRegistrationStatus.InvalidPassword;
        if (!request.AcceptedTerms || !request.AcceptedPrivacy)
            return AccountRegistrationStatus.InvalidConsent;

        var username = request.Username.Trim();
        var email = request.Email.Trim();
        if (!IsValidUsername(username))
            return AccountRegistrationStatus.InvalidUsername;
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

    public async Task<IReadOnlyList<ApprovedUserResponse>> GetApprovedAsync(CancellationToken ct)
    {
        return await db.Users.AsNoTracking()
            .Where(user => user.IsApproved && user.Role == AppUserRole.Member)
            .OrderBy(user => user.Username)
            .Select(user => new ApprovedUserResponse(user.Id, user.Username, user.Email))
            .ToListAsync(ct);
    }

    public async Task<AccountApprovalStatus> ApproveAsync(int id, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(
            item => item.Id == id && item.Role == AppUserRole.Member && !item.IsApproved,
            ct);
        if (user is null)
            return AccountApprovalStatus.NotFound;

        user.IsApproved = true;
        await db.SaveChangesAsync(ct);

        var emailStatus = await approvalEmailSender.SendAsync(user.Id, user.Email, user.Username, ct);
        if (emailStatus == ApprovalEmailStatus.NotConfigured)
            return AccountApprovalStatus.ApprovedEmailNotConfigured;
        if (emailStatus == ApprovalEmailStatus.Failed)
            return AccountApprovalStatus.ApprovedEmailFailed;

        return AccountApprovalStatus.EmailSent;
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

    public async Task<AdminPasswordResetStatus> ResetApprovedUserPasswordAsync(
        int id, AdminResetPasswordRequest request, CancellationToken ct)
    {
        if (!IsPasswordAllowed(request.Password))
            return AdminPasswordResetStatus.InvalidPassword;

        var user = await db.Users.SingleOrDefaultAsync(
            item => item.Id == id && item.Role == AppUserRole.Member && item.IsApproved,
            ct);
        if (user is null)
            return AdminPasswordResetStatus.NotFound;

        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        await db.SaveChangesAsync(ct);
        return AdminPasswordResetStatus.Updated;
    }

    public async Task<ProfileResponse?> GetProfileAsync(int userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == userId, ct);
        return user is null
            ? null
            : new ProfileResponse(user.Id, user.Username, user.Email, user.Role.ToString(), user.IconUrl);
    }

    public async Task<AccountProfileUpdateStatus> UpdateProfileAsync(
        int userId, UpdateProfileRequest request, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(item => item.Id == userId, ct);
        if (user is null)
            return AccountProfileUpdateStatus.NotFound;

        var username = request.Username.Trim();
        var email = request.Email.Trim();
        var normalizedUsername = username.ToUpperInvariant();
        var normalizedEmail = email.ToUpperInvariant();

        if (await db.Users.AnyAsync(
                item => item.Id != userId &&
                        (item.NormalizedUsername == normalizedUsername ||
                         item.NormalizedEmail == normalizedEmail),
                ct))
            return AccountProfileUpdateStatus.Duplicate;

        user.Username = username;
        user.NormalizedUsername = normalizedUsername;
        user.Email = email;
        user.NormalizedEmail = normalizedEmail;
        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            if (request.Password.Length < 6 || !IsPasswordAllowed(request.Password))
                return AccountProfileUpdateStatus.InvalidPassword;
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
        }
        if (!string.IsNullOrWhiteSpace(request.IconData) &&
            !string.IsNullOrWhiteSpace(request.IconContentType))
        {
            try
            {
                var iconBytes = Convert.FromBase64String(request.IconData);
                if (iconBytes.Length is < 1 or > (2 * 1024 * 1024))
                    return AccountProfileUpdateStatus.InvalidAvatar;
                var extension = request.IconContentType switch
                {
                    "image/jpeg" when IsJpeg(iconBytes) => ".jpg",
                    "image/png" when IsPng(iconBytes) => ".png",
                    "image/webp" when IsWebp(iconBytes) => ".webp",
                    _ => null
                };
                if (extension is null)
                    return AccountProfileUpdateStatus.InvalidAvatar;

                var uploadRoot = configuration["Portfolio:UploadDirectory"];
                var uploadDirectory = string.IsNullOrWhiteSpace(uploadRoot)
                    ? Path.Combine(environment.WebRootPath, "uploads")
                    : Path.GetFullPath(uploadRoot);
                var avatarDirectory = Path.Combine(uploadDirectory, "avatars");
                Directory.CreateDirectory(avatarDirectory);
                var fileName = $"{Guid.NewGuid():N}{extension}";
                await File.WriteAllBytesAsync(Path.Combine(avatarDirectory, fileName), iconBytes, ct);

                if (!string.IsNullOrWhiteSpace(user.IconUrl) && user.IconUrl.StartsWith("/uploads/avatars/", StringComparison.Ordinal))
                {
                    var oldName = user.IconUrl["/uploads/avatars/".Length..];
                    var oldPath = Path.Combine(avatarDirectory, oldName);
                    if (File.Exists(oldPath))
                        File.Delete(oldPath);
                }
                user.IconUrl = $"/uploads/avatars/{fileName}";
            }
            catch (FormatException)
            {
                return AccountProfileUpdateStatus.InvalidAvatar;
            }
        }
        await db.SaveChangesAsync(ct);
        return AccountProfileUpdateStatus.Updated;
    }

    private static bool IsJpeg(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool IsPng(byte[] bytes) =>
        bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

    private static bool IsWebp(byte[] bytes) =>
        bytes.Length >= 12 &&
        bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
        bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8);

    private static bool IsPasswordAllowed(string password) =>
        password.Length >= 6 &&
        password.IndexOfAny(['*', '?', '[', ']']) < 0;

    private static bool IsValidUsername(string username) =>
        username.Length >= 3 &&
        username.Length <= 32 &&
        username.All(character =>
            char.IsAsciiLetter(character) ||
            char.IsAsciiDigit(character) ||
            character is '.' or '_' or '-');
}
