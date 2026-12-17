using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace WebApplication1;

public static class DatabaseInitializer
{
    private static readonly string[] OwnedTables = ["Clients", "Projects", "PortfolioItems", "Invoices"];

    public static async Task InitializeAsync(
        AppDbContext db,
        IPasswordHasher<AppUser> passwordHasher,
        IConfiguration configuration,
        IHostEnvironment environment,
        CancellationToken ct = default)
    {
        await db.Database.EnsureCreatedAsync(ct);
        await EnsureUserTableAsync(db, ct);

        foreach (var table in OwnedTables)
            await EnsureOwnerColumnAsync(db, table, ct);

        await db.Database.ExecuteSqlRawAsync(
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_NormalizedUsername" ON "Users" ("NormalizedUsername");""",
            ct);
        await db.Database.ExecuteSqlRawAsync(
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_NormalizedEmail" ON "Users" ("NormalizedEmail");""",
            ct);

        var username = configuration["BootstrapAdmin:Username"]?.Trim() ?? "admin";
        var normalizedUsername = username.ToUpperInvariant();
        var admin = await db.Users.SingleOrDefaultAsync(
            user => user.NormalizedUsername == normalizedUsername, ct);

        if (admin is null)
        {
            var configuredPassword = configuration["BootstrapAdmin:Password"];
            if (string.IsNullOrWhiteSpace(configuredPassword) && !environment.IsDevelopment())
                throw new InvalidOperationException("Configure BootstrapAdmin:Password before running outside Development.");

            var password = configuredPassword ?? "admin";
            if (password.Length < 6 || password.IndexOfAny(['*', '?', '[', ']']) >= 0)
                throw new InvalidOperationException("BootstrapAdmin:Password must be at least 6 characters and cannot contain wildcard characters.");
            if (password.Length < 6 || password.IndexOfAny(['*', '?', '[', ']']) >= 0)
                throw new InvalidOperationException("BootstrapAdmin:Password must be at least 6 characters and cannot contain wildcard characters.");
            admin = new AppUser
            {
                Username = username,
                NormalizedUsername = normalizedUsername,
                Email = configuration["BootstrapAdmin:Email"]?.Trim().ToLowerInvariant() ?? "admin@localhost",
                NormalizedEmail = configuration["BootstrapAdmin:Email"]?.Trim().ToUpperInvariant() ?? "ADMIN@LOCALHOST",
                Role = AppUserRole.Admin,
                IsApproved = true,
                CreatedAt = DateTimeOffset.UtcNow,
                PasswordHash = ""
            };
            admin.PasswordHash = passwordHasher.HashPassword(admin, password);
            db.Users.Add(admin);
            await db.SaveChangesAsync(ct);
        }
        else if (admin.Role != AppUserRole.Admin)
        {
            throw new InvalidOperationException("The configured bootstrap account already exists as a non-admin user.");
        }
        else
        {
            var configuredPassword = configuration["BootstrapAdmin:Password"];
            if (!environment.IsDevelopment() && string.IsNullOrWhiteSpace(configuredPassword))
                throw new InvalidOperationException("Configure BootstrapAdmin:Password before running outside Development.");

            var password = configuredPassword ?? "admin";
            if (passwordHasher.VerifyHashedPassword(admin, admin.PasswordHash, password)
                == PasswordVerificationResult.Failed)
            {
                admin.PasswordHash = passwordHasher.HashPassword(admin, password);
                await db.SaveChangesAsync(ct);
            }
        }

        foreach (var table in OwnedTables)
        {
            await db.Database.ExecuteSqlRawAsync(
                GetOwnerBackfillSql(table),
                [admin.Id],
                ct);
        }

        if (!await db.Clients.AnyAsync(ct))
            await SeedSampleDataAsync(db, admin.Id, ct);
    }

    private static async Task EnsureUserTableAsync(AppDbContext db, CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "Users" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY AUTOINCREMENT,
                "Username" TEXT NOT NULL,
                "NormalizedUsername" TEXT NOT NULL,
                "Email" TEXT NOT NULL,
                "NormalizedEmail" TEXT NOT NULL,
                "PasswordHash" TEXT NOT NULL,
                "Role" INTEGER NOT NULL,
                "IsApproved" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "IconUrl" TEXT NOT NULL DEFAULT ''
            );
            """,
            ct);

        var connection = db.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection)
            await connection.OpenAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """PRAGMA table_info("Users");""";
            await using var reader = await command.ExecuteReaderAsync(ct);
            var hasIconUrl = false;
            while (await reader.ReadAsync(ct))
            {
                if (reader.GetString(1) == "IconUrl")
                {
                    hasIconUrl = true;
                    break;
                }
            }
            if (!hasIconUrl)
            {
                await reader.CloseAsync();
                await using var alter = connection.CreateCommand();
                alter.CommandText = """ALTER TABLE "Users" ADD COLUMN "IconUrl" TEXT NOT NULL DEFAULT '';""";
                await alter.ExecuteNonQueryAsync(ct);
            }
        }
        finally
        {
            if (closeConnection)
                await connection.CloseAsync();
        }
    }

    private static async Task EnsureOwnerColumnAsync(AppDbContext db, string table, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var closeConnection = connection.State != ConnectionState.Open;
        if (closeConnection)
            await connection.OpenAsync(ct);

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = GetTableInfoSql(table);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (reader.GetString(1) == "OwnerUserId")
                    return;
            }
        }
        finally
        {
            if (closeConnection)
                await connection.CloseAsync();
        }

        await db.Database.ExecuteSqlRawAsync(GetOwnerColumnAlterSql(table), ct);
    }

    private static string GetTableInfoSql(string table) => table switch
    {
        "Clients" => """PRAGMA table_info("Clients");""",
        "Projects" => """PRAGMA table_info("Projects");""",
        "PortfolioItems" => """PRAGMA table_info("PortfolioItems");""",
        "Invoices" => """PRAGMA table_info("Invoices");""",
        _ => throw new ArgumentOutOfRangeException(nameof(table))
    };

    private static string GetOwnerColumnAlterSql(string table) => table switch
    {
        "Clients" => """ALTER TABLE "Clients" ADD COLUMN "OwnerUserId" INTEGER NULL REFERENCES "Users"("Id");""",
        "Projects" => """ALTER TABLE "Projects" ADD COLUMN "OwnerUserId" INTEGER NULL REFERENCES "Users"("Id");""",
        "PortfolioItems" => """ALTER TABLE "PortfolioItems" ADD COLUMN "OwnerUserId" INTEGER NULL REFERENCES "Users"("Id");""",
        "Invoices" => """ALTER TABLE "Invoices" ADD COLUMN "OwnerUserId" INTEGER NULL REFERENCES "Users"("Id");""",
        _ => throw new ArgumentOutOfRangeException(nameof(table))
    };

    private static string GetOwnerBackfillSql(string table) => table switch
    {
        "Clients" => """UPDATE "Clients" SET "OwnerUserId" = {0} WHERE "OwnerUserId" IS NULL;""",
        "Projects" => """UPDATE "Projects" SET "OwnerUserId" = {0} WHERE "OwnerUserId" IS NULL;""",
        "PortfolioItems" => """UPDATE "PortfolioItems" SET "OwnerUserId" = {0} WHERE "OwnerUserId" IS NULL;""",
        "Invoices" => """UPDATE "Invoices" SET "OwnerUserId" = {0} WHERE "OwnerUserId" IS NULL;""",
        _ => throw new ArgumentOutOfRangeException(nameof(table))
    };

    private static async Task SeedSampleDataAsync(AppDbContext db, int adminId, CancellationToken ct)
    {
        var studio = new Client
        {
            OwnerUserId = adminId,
            Name = "Studio Nami",
            Company = "Nami Design",
            Email = "hello@nami.example"
        };
        var coffee = new Client
        {
            OwnerUserId = adminId,
            Name = "Hiro Tanaka",
            Company = "Tanaka Coffee",
            Email = "hiro@tanaka.example"
        };
        db.Clients.AddRange(studio, coffee);
        db.PortfolioItems.AddRange(
            new PortfolioItem
            {
                OwnerUserId = adminId,
                Title = "Nami Brand System",
                Summary = "Identity and digital experience for a creative studio.",
                Tags = "Branding,Web",
                ImageUrl = "https://images.unsplash.com/photo-1558655146-d09347e92766?w=900"
            },
            new PortfolioItem
            {
                OwnerUserId = adminId,
                Title = "Kissa Journal",
                Summary = "Editorial e-commerce concept for a Tokyo coffee brand.",
                Tags = "E-commerce,Editorial",
                ImageUrl = "https://images.unsplash.com/photo-1495474472287-4d71bcdd2085?w=900"
            });
        await db.SaveChangesAsync(ct);

        db.Projects.AddRange(
            new Project
            {
                OwnerUserId = adminId,
                Title = "Nami コーポレートサイト",
                Description = "ブランド刷新に伴うWebサイト制作",
                Status = ProjectStatus.Active,
                Budget = 850000,
                DueDate = DateTimeOffset.UtcNow.AddDays(18),
                ClientId = studio.Id
            },
            new Project
            {
                OwnerUserId = adminId,
                Title = "Tanaka Coffee EC",
                Description = "商品導線の再設計とEC実装",
                Status = ProjectStatus.Proposal,
                Budget = 620000,
                DueDate = DateTimeOffset.UtcNow.AddDays(35),
                ClientId = coffee.Id
            },
            new Project
            {
                OwnerUserId = adminId,
                Title = "季刊誌デザイン",
                Description = "創刊号のアートディレクション",
                Status = ProjectStatus.Review,
                Budget = 480000,
                DueDate = DateTimeOffset.UtcNow.AddDays(8)
            });
        await db.SaveChangesAsync(ct);

        var project = await db.Projects.OrderBy(item => item.Id).FirstAsync(ct);
        db.Invoices.AddRange(
            new Invoice
            {
                OwnerUserId = adminId,
                Number = "INV-2026-001",
                ProjectId = project.Id,
                Amount = 425000,
                Paid = true,
                DueDate = DateTimeOffset.UtcNow.AddDays(-4)
            },
            new Invoice
            {
                OwnerUserId = adminId,
                Number = "INV-2026-002",
                ProjectId = project.Id,
                Amount = 425000,
                Paid = false,
                DueDate = DateTimeOffset.UtcNow.AddDays(12)
            });
        await db.SaveChangesAsync(ct);
    }
}
