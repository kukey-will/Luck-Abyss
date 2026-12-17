using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace WebApplication1;

public enum ProjectStatus { Lead, Proposal, Active, Review, Complete }
public enum AppUserRole { Member, Admin }

public sealed class AppUser
{
    public int Id { get; set; }
    public required string Username { get; set; }
    public required string NormalizedUsername { get; set; }
    public required string Email { get; set; }
    public required string NormalizedEmail { get; set; }
    public required string PasswordHash { get; set; }
    public AppUserRole Role { get; set; } = AppUserRole.Member;
    public bool IsApproved { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string IconUrl { get; set; } = "";
}

public sealed class Client
{
    public int Id { get; set; }
    [JsonIgnore]
    public int OwnerUserId { get; set; }
    public required string Name { get; set; }
    public string Email { get; set; } = "";
    public string Company { get; set; } = "";
    public string Phone { get; set; } = "";
}

public sealed class Project
{
    public int Id { get; set; }
    [JsonIgnore]
    public int OwnerUserId { get; set; }
    public required string Title { get; set; }
    public string Description { get; set; } = "";
    public ProjectStatus Status { get; set; }
    public decimal Budget { get; set; }
    public DateTimeOffset? DueDate { get; set; }
    public int? ClientId { get; set; }
    public Client? Client { get; set; }
    public List<ProjectTask> Tasks { get; set; } = [];
}

public sealed class ProjectTask
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public bool Done { get; set; }
    public int ProjectId { get; set; }
}

public sealed class PortfolioItem
{
    public int Id { get; set; }
    [JsonIgnore]
    public int OwnerUserId { get; set; }
    public required string Title { get; set; }
    public required string Summary { get; set; }
    public string ImageUrl { get; set; } = "";
    public string Url { get; set; } = "";
    public string Tags { get; set; } = "";
    public bool Published { get; set; } = true;
}

public sealed class Invoice
{
    public int Id { get; set; }
    [JsonIgnore]
    public int OwnerUserId { get; set; }
    public required string Number { get; set; }
    public int ProjectId { get; set; }
    public decimal Amount { get; set; }
    public bool Paid { get; set; }
    public DateTimeOffset DueDate { get; set; }
}

/// <summary>Payload for creating or updating a client.</summary>
public sealed record ClientRequest
{
    public required string Name { get; init; }
    public string Email { get; init; } = "";
    public string Company { get; init; } = "";
    public string Phone { get; init; } = "";
}

/// <summary>Payload for creating or updating a project.</summary>
public sealed record ProjectRequest
{
    public required string Title { get; init; }
    public string Description { get; init; } = "";
    public ProjectStatus Status { get; init; } = ProjectStatus.Lead;
    public decimal Budget { get; init; }
    public DateTimeOffset? DueDate { get; init; }
    public int? ClientId { get; init; }
}

/// <summary>Payload for creating a portfolio item with an uploaded image.</summary>
public sealed record CreatePortfolioRequest
{
    [Required, MaxLength(120)]
    public required string Title { get; init; }

    [Required, MaxLength(2000)]
    public required string Summary { get; init; }

    [Required]
    public required string ImageData { get; init; }

    [Required]
    public required string ImageContentType { get; init; }

    [MaxLength(2048)]
    public string Url { get; init; } = "";

    [MaxLength(500)]
    public string Tags { get; init; } = "";
    public bool Published { get; init; } = true;
}

/// <summary>Payload for creating a project task.</summary>
public sealed record TaskRequest
{
    public required string Title { get; init; }
}

/// <summary>Credentials used to sign in to an account.</summary>
public sealed record LoginRequest
{
    [Required, MaxLength(32)]
    public required string Username { get; init; }

    [Required, MaxLength(256)]
    public required string Password { get; init; }
}

/// <summary>Information required to request an individual account.</summary>
public sealed record RegisterRequest
{
    [Required, MinLength(3), MaxLength(32)]
    public required string Username { get; init; }

    [Required, EmailAddress, MaxLength(254)]
    public required string Email { get; init; }

    [Required, MinLength(6), MaxLength(256)]
    public required string Password { get; init; }

    [Required]
    public bool AcceptedTerms { get; init; }

    [Required]
    public bool AcceptedPrivacy { get; init; }
}

/// <summary>Public information about an account awaiting approval.</summary>
public sealed record PendingUserResponse(
    int Id,
    string Username,
    string Email,
    DateTimeOffset CreatedAt);

/// <summary>Account identity shown in the administrator's approved-user list.</summary>
public sealed record ApprovedUserResponse(
    int Id,
    string Username,
    string Email);

/// <summary>Result of approving a member account and attempting its login notification.</summary>
public sealed record AccountApprovalResponse(
    bool EmailSent,
    string Message);

/// <summary>Payload for setting a new password for an approved member account.</summary>
public sealed record AdminResetPasswordRequest
{
    [Required, MinLength(6), MaxLength(256)]
    public required string Password { get; init; }
}

/// <summary>Confirmation that account registration awaits administrator approval.</summary>
public sealed record RegistrationResponse(string Message);

/// <summary>Identity information returned after a successful login.</summary>
public sealed record LoginResponse(string Username, string Role);

/// <summary>Profile information for the signed-in account.</summary>
public sealed record ProfileResponse(
    int Id,
    string Username,
    string Email,
    string Role,
    string IconUrl);

/// <summary>Payload for updating the signed-in account profile.</summary>
public sealed record UpdateProfileRequest
{
    [Required, MinLength(3), MaxLength(32)]
    public required string Username { get; init; }

    [Required, EmailAddress, MaxLength(254)]
    public required string Email { get; init; }

    [MaxLength(256)]
    public string? Password { get; init; }

    public string? IconData { get; init; }
    public string? IconContentType { get; init; }
}
