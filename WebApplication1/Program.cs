using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using WebApplication1;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=abyss.db"));

builder.Services.AddScoped<IAppService, AppService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddHttpClient<IApprovalEmailSender, ResendApprovalEmailSender>();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/api/auth/login";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
    });
builder.Services.AddAuthorization();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DatabaseInitializer.InitializeAsync(
        db,
        scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>(),
        builder.Configuration,
        builder.Environment);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();
var portfolioUploadDirectory = builder.Configuration["Portfolio:UploadDirectory"];
if (!string.IsNullOrWhiteSpace(portfolioUploadDirectory))
{
    var uploadPath = Path.GetFullPath(portfolioUploadDirectory);
    Directory.CreateDirectory(uploadPath);
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(uploadPath),
        RequestPath = "/uploads"
    });
}
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapPost("/api/auth/register", async Task<Results<Accepted<RegistrationResponse>, Conflict<ProblemDetails>, BadRequest<ProblemDetails>>> (
    RegisterRequest request, IAccountService accounts, CancellationToken ct) =>
{
    var status = await accounts.RegisterAsync(request, ct);
    if (status == AccountRegistrationStatus.InvalidUsername)
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "登録できません",
            Detail = "ユーザー名は3〜32文字の半角英数字、.、_、-で入力してください。"
        });
    if (status == AccountRegistrationStatus.Duplicate)
        return TypedResults.Conflict(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "登録できません",
            Detail = "そのユーザー名またはメールアドレスは既に使われています。"
        });

    if (status == AccountRegistrationStatus.InvalidConsent)
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "登録できません",
            Detail = "利用規約とプライバシーポリシーへの同意が必要です。"
        });

    if (status == AccountRegistrationStatus.InvalidPassword)
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "登録できません",
            Detail = "パスワードは6文字以上で、*、?、[、]は使用できません。"
        });

    return TypedResults.Accepted(uri: (string?)null, value: new RegistrationResponse(
        "登録申請を受け付けました。管理者の承認後にログインできます。"));
})
    .WithName("RegisterAccount")
    .WithSummary("Request a new account")
    .WithDescription("Creates an individual account in pending state until an administrator approves it.");

app.MapPost("/api/auth/login", async Task<Results<Ok<LoginResponse>, UnauthorizedHttpResult, ProblemHttpResult>> (
    LoginRequest request, HttpContext context, IAccountService accounts, CancellationToken ct) =>
{
    var result = await accounts.AuthenticateAsync(request, ct);
    if (result.Status == AccountAuthenticationStatus.InvalidCredentials || result.User is null)
        return TypedResults.Unauthorized();
    if (result.Status == AccountAuthenticationStatus.PendingApproval)
        return TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "承認待ち",
            detail: "管理者の承認後にログインできます。");

    var user = result.User;
    var claims = new[]
    {
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
        new Claim(ClaimTypes.Name, user.Username),
        new Claim(ClaimTypes.Role, user.Role.ToString())
    };
    var principal = new ClaimsPrincipal(
        new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
    return TypedResults.Ok(new LoginResponse(user.Username, user.Role.ToString()));
});

app.MapPost("/api/auth/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.NoContent();
}).RequireAuthorization();

app.MapGet("/api/auth/me", async (ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
{
    if (user.Identity?.IsAuthenticated != true)
        return Results.Unauthorized();
    var userId = GetUserId(user);
    var found = await accounts.GetProfileAsync(userId, ct);
    return found is null
        ? Results.Unauthorized()
        : Results.Ok(found);
});

app.MapPut("/api/auth/me", async Task<Results<Ok<ProfileResponse>, Conflict<ProblemDetails>, BadRequest<ProblemDetails>, UnauthorizedHttpResult, NotFound>> (
    UpdateProfileRequest request, HttpContext context, ClaimsPrincipal user, IAccountService accounts, CancellationToken ct) =>
{
    if (user.Identity?.IsAuthenticated != true)
        return TypedResults.Unauthorized();
    var userId = GetUserId(user);
    var status = await accounts.UpdateProfileAsync(userId, request, ct);
    if (status == AccountProfileUpdateStatus.NotFound)
        return TypedResults.NotFound();
    if (status == AccountProfileUpdateStatus.InvalidUsername)
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "プロフィールを更新できません",
            Detail = "ユーザー名は3〜32文字の半角英数字、.、_、-で入力してください。"
        });
    if (status == AccountProfileUpdateStatus.InvalidPassword)
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "パスワードを変更できません",
            Detail = "新しいパスワードは6文字以上で、*、?、[、]は使用できません。"
        });
    if (status == AccountProfileUpdateStatus.InvalidAvatar)
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "アイコンを保存できません",
            Detail = "JPEG、PNG、WebP形式の2MB以下の画像を選択してください。"
        });
    if (status == AccountProfileUpdateStatus.Duplicate)
        return TypedResults.Conflict(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "プロフィールを更新できません",
            Detail = "そのユーザー名またはメールアドレスは既に使われています。"
        });

    var profile = await accounts.GetProfileAsync(userId, ct);
    if (profile is null)
        return TypedResults.NotFound();

    var claims = new[]
    {
        new Claim(ClaimTypes.NameIdentifier, profile.Id.ToString()),
        new Claim(ClaimTypes.Name, profile.Username),
        new Claim(ClaimTypes.Role, profile.Role)
    };
    var principal = new ClaimsPrincipal(
        new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
    return TypedResults.Ok(profile);
}).RequireAuthorization();

app.MapGet("/api/portfolio", async (ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
{
    var userId = user.Identity?.IsAuthenticated == true ? GetUserId(user) : (int?)null;
    var isAdmin = user.IsInRole(nameof(AppUserRole.Admin));
    return TypedResults.Ok(await service.GetPortfolioAsync(userId, isAdmin, ct));
});

app.MapPost("/api/portfolio", async Task<Results<Created<PortfolioItem>, BadRequest<ProblemDetails>>> (
    CreatePortfolioRequest request, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
{
    PortfolioItem item;
    try
    {
        item = await service.CreatePortfolioAsync(request, GetUserId(user), ct);
    }
    catch (InvalidDataException exception)
    {
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "画像を登録できません",
            Detail = exception.Message
        });
    }

    return TypedResults.Created($"/api/portfolio/{item.Id}", item);
})
    .WithName("CreatePortfolioItem")
    .WithSummary("Create a portfolio item")
    .WithDescription("Creates a portfolio item with a JPEG, PNG, or WebP image up to 5 MB.")
    .WithMetadata(new RequestSizeLimitAttribute(8 * 1024 * 1024))
    .RequireAuthorization();

app.MapDelete("/api/portfolio/{id:int}", async Task<Results<NoContent, NotFound>> (
    int id, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
    await service.DeletePortfolioAsync(id, GetUserId(user), IsAdmin(user), ct)
        ? TypedResults.NoContent()
        : TypedResults.NotFound())
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapGet("/api/clients", async (ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
    TypedResults.Ok(await service.GetClientsAsync(GetUserId(user), IsAdmin(user), ct))).RequireAuthorization();

app.MapPost("/api/clients", async (ClientRequest request, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
{
    var client = await service.CreateClientAsync(request, GetUserId(user), ct);
    return TypedResults.Created($"/api/clients/{client.Id}", client);
}).RequireAuthorization();

app.MapDelete("/api/clients/{id:int}", async Task<Results<NoContent, NotFound>> (
    int id, IAppService service, CancellationToken ct) =>
    await service.DeleteClientAsync(id, ct)
        ? TypedResults.NoContent()
        : TypedResults.NotFound())
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapGet("/api/projects", async (ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
    TypedResults.Ok(await service.GetProjectsAsync(GetUserId(user), IsAdmin(user), ct))).RequireAuthorization();

app.MapPost("/api/projects", async Task<Results<Created<Project>, BadRequest<ProblemDetails>>> (
    ProjectRequest request, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    var isAdmin = IsAdmin(user);
    if (request.ClientId is int clientId &&
        !await service.CanAccessClientAsync(clientId, userId, isAdmin, ct))
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "クライアントを選択できません",
            Detail = "このアカウントで利用できるクライアントを選択してください。"
        });

    var project = await service.CreateProjectAsync(request, userId, isAdmin, ct);
    return TypedResults.Created($"/api/projects/{project.Id}", project);
}).RequireAuthorization();

app.MapPut("/api/projects/{id:int}", async Task<Results<Ok<Project>, NotFound, BadRequest<ProblemDetails>>> (
    int id, ProjectRequest request, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
{
    var userId = GetUserId(user);
    var isAdmin = IsAdmin(user);
    if (request.ClientId is int clientId &&
        !await service.CanAccessClientAsync(clientId, userId, isAdmin, ct))
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "クライアントを選択できません",
            Detail = "このアカウントで利用できるクライアントを選択してください。"
        });

    var project = await service.UpdateProjectAsync(id, request, userId, isAdmin, ct);
    return project is null
        ? TypedResults.NotFound()
        : TypedResults.Ok(project);
}).RequireAuthorization();

app.MapPatch("/api/projects/{id:int}/advance", async Task<Results<Ok<Project>, NotFound>> (
    int id, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
{
    var project = await service.AdvanceProjectAsync(id, GetUserId(user), IsAdmin(user), ct);
    return project is null
        ? TypedResults.NotFound()
        : TypedResults.Ok(project);
}).RequireAuthorization();

app.MapDelete("/api/projects/{id:int}", async Task<Results<NoContent, NotFound>> (
    int id, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
    await service.DeleteProjectAsync(id, GetUserId(user), IsAdmin(user), ct)
        ? TypedResults.NoContent()
        : TypedResults.NotFound())
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapPost("/api/projects/{projectId:int}/tasks", async Task<Results<Created<ProjectTask>, NotFound>> (
    int projectId, TaskRequest request, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
{
    var task = await service.CreateTaskAsync(projectId, request, GetUserId(user), IsAdmin(user), ct);
    if (task is null)
        return TypedResults.NotFound();
    return TypedResults.Created($"/api/tasks/{task.Id}", task);
}).RequireAuthorization();

app.MapPatch("/api/tasks/{id:int}/toggle", async Task<Results<Ok, NotFound>> (
    int id, ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
    await service.ToggleTaskAsync(id, GetUserId(user), IsAdmin(user), ct)
        ? TypedResults.Ok()
        : TypedResults.NotFound()).RequireAuthorization();

app.MapGet("/api/invoices", async (ClaimsPrincipal user, IAppService service, CancellationToken ct) =>
    TypedResults.Ok(await service.GetInvoicesAsync(GetUserId(user), IsAdmin(user), ct))).RequireAuthorization();

app.MapDelete("/api/invoices/{id:int}", async Task<Results<NoContent, NotFound>> (
    int id, IAppService service, CancellationToken ct) =>
    await service.DeleteInvoiceAsync(id, ct)
        ? TypedResults.NoContent()
        : TypedResults.NotFound())
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapGet("/privacy", () => Results.Redirect("/privacy.html"));
app.MapGet("/terms", () => Results.Redirect("/terms.html"));

app.MapGet("/api/admin/users/pending", async (IAccountService accounts, CancellationToken ct) =>
    TypedResults.Ok(await accounts.GetPendingAsync(ct)))
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapGet("/api/admin/users/approved", async (IAccountService accounts, CancellationToken ct) =>
    TypedResults.Ok(await accounts.GetApprovedAsync(ct)))
    .WithName("GetApprovedUsers")
    .WithSummary("List approved member accounts")
    .WithDescription("Returns approved member usernames and email addresses to administrators. Passwords are never returned.")
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapPost("/api/admin/users/{id:int}/approve", async Task<Results<Ok<AccountApprovalResponse>, NotFound>> (
    int id, IAccountService accounts, CancellationToken ct) =>
{
    var status = await accounts.ApproveAsync(id, ct);
    if (status == AccountApprovalStatus.NotFound)
        return TypedResults.NotFound();
    var emailSent = status == AccountApprovalStatus.EmailSent;
    var message = status switch
    {
        AccountApprovalStatus.EmailSent =>
            "アカウントを承認し、ログイン案内をメールで送信しました。",
        AccountApprovalStatus.ApprovedEmailNotConfigured =>
            "アカウントを承認しましたが、メール送信設定が未完了のため通知は送信されていません。ユーザーへ直接ログイン案内をお伝えください。",
        AccountApprovalStatus.ApprovedEmailFailed =>
            "アカウントを承認しましたが、通知メールを送信できませんでした。ユーザーへ直接ログイン案内をお伝えください。",
        _ => throw new InvalidOperationException("Unexpected account approval status.")
    };
    return TypedResults.Ok(new AccountApprovalResponse(emailSent, message));
})
    .WithName("ApproveAccount")
    .WithSummary("Approve a pending account and send login instructions")
    .WithDescription("Approves the member account and sends login instructions. Email delivery status is returned separately.")
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapPost("/api/admin/users/{id:int}/password", async Task<Results<Ok, NotFound, BadRequest<ProblemDetails>>> (
    int id, AdminResetPasswordRequest request, IAccountService accounts, CancellationToken ct) =>
{
    var status = await accounts.ResetApprovedUserPasswordAsync(id, request, ct);
    if (status == AdminPasswordResetStatus.NotFound)
        return TypedResults.NotFound();
    if (status == AdminPasswordResetStatus.InvalidPassword)
        return TypedResults.BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "パスワードを変更できません",
            Detail = "パスワードは6文字以上で、*、?、[、]は使用できません。"
        });
    return TypedResults.Ok();
})
    .WithName("ResetApprovedUserPassword")
    .WithSummary("Set a new password for an approved member")
    .WithDescription("Replaces the password hash for the specified approved member account. The existing password cannot be retrieved.")
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapDelete("/api/admin/users/{id:int}", async Task<Results<NoContent, NotFound>> (
    int id, IAccountService accounts, CancellationToken ct) =>
    await accounts.DeletePendingAsync(id, ct)
        ? TypedResults.NoContent()
        : TypedResults.NotFound())
    .RequireAuthorization(policy => policy.RequireRole(nameof(AppUserRole.Admin)));

app.MapFallbackToFile("index.html");

app.Run();

static int GetUserId(ClaimsPrincipal user)
{
    if (int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        return userId;
    throw new InvalidOperationException("The authenticated account does not contain a user identifier.");
}

static bool IsAdmin(ClaimsPrincipal user) => user.IsInRole(nameof(AppUserRole.Admin));