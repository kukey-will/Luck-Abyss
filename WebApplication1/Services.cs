using Microsoft.EntityFrameworkCore;

namespace WebApplication1;

public interface IAppService
{
    Task<IReadOnlyList<Client>> GetClientsAsync(int userId, bool isAdmin, CancellationToken ct);
    Task<IReadOnlyList<Project>> GetProjectsAsync(int userId, bool isAdmin, CancellationToken ct);
    Task<IReadOnlyList<PortfolioItem>> GetPortfolioAsync(int? userId, bool isAdmin, CancellationToken ct);
    Task<IReadOnlyList<Invoice>> GetInvoicesAsync(int userId, bool isAdmin, CancellationToken ct);
    Task<Client> CreateClientAsync(ClientRequest request, int ownerUserId, CancellationToken ct);
    Task<bool> DeleteClientAsync(int id, CancellationToken ct);
    Task<Project> CreateProjectAsync(ProjectRequest request, int ownerUserId, bool isAdmin, CancellationToken ct);
    Task<Project?> UpdateProjectAsync(int id, ProjectRequest request, int userId, bool isAdmin, CancellationToken ct);
    Task<Project?> AdvanceProjectAsync(int id, int userId, bool isAdmin, CancellationToken ct);
    Task<bool> DeleteProjectAsync(int id, int userId, bool isAdmin, CancellationToken ct);
    Task<PortfolioItem> CreatePortfolioAsync(CreatePortfolioRequest request, int ownerUserId, CancellationToken ct);
    Task<bool> DeletePortfolioAsync(int id, int userId, bool isAdmin, CancellationToken ct);
    Task<bool> DeleteInvoiceAsync(int id, CancellationToken ct);
    Task<ProjectTask?> CreateTaskAsync(int projectId, TaskRequest request, int userId, bool isAdmin, CancellationToken ct);
    Task<bool> ToggleTaskAsync(int id, int userId, bool isAdmin, CancellationToken ct);
    Task<bool> CanAccessClientAsync(int clientId, int userId, bool isAdmin, CancellationToken ct);
}

public sealed class AppService(
    AppDbContext db,
    IWebHostEnvironment environment,
    IConfiguration configuration) : IAppService
{
    private const int MaxImageBytes = 5 * 1024 * 1024;

    public async Task<IReadOnlyList<Client>> GetClientsAsync(int userId, bool isAdmin, CancellationToken ct)
    {
        var clients = db.Clients.AsNoTracking();
        if (!isAdmin)
            clients = clients.Where(client => client.OwnerUserId == userId);
        return await clients.OrderBy(client => client.Name).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Project>> GetProjectsAsync(int userId, bool isAdmin, CancellationToken ct)
    {
        var projects = db.Projects.AsNoTracking();
        if (!isAdmin)
            projects = projects.Where(project => project.OwnerUserId == userId);
        return await projects.Include(project => project.Client).Include(project => project.Tasks)
            .OrderByDescending(project => project.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PortfolioItem>> GetPortfolioAsync(int? userId, bool isAdmin, CancellationToken ct)
    {
        var items = db.PortfolioItems.AsNoTracking();
        if (!isAdmin)
            items = items.Where(item => item.Published || (userId.HasValue && item.OwnerUserId == userId.Value));
        return await items.OrderByDescending(item => item.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Invoice>> GetInvoicesAsync(int userId, bool isAdmin, CancellationToken ct)
    {
        var query = db.Invoices.AsNoTracking();
        if (!isAdmin)
            query = query.Where(invoice => invoice.OwnerUserId == userId);
        var invoices = await query.ToListAsync(ct);
        return invoices.OrderByDescending(x => x.DueDate).ToList();
    }

    public async Task<Client> CreateClientAsync(ClientRequest request, int ownerUserId, CancellationToken ct)
    {
        var client = new Client { OwnerUserId = ownerUserId, Name = request.Name, Email = request.Email,
            Company = request.Company, Phone = request.Phone };
        db.Clients.Add(client);
        await db.SaveChangesAsync(ct);
        return client;
    }

    public async Task<bool> DeleteClientAsync(int id, CancellationToken ct)
    {
        var client = await db.Clients.FindAsync([id], ct);
        if (client is null) return false;
        db.Clients.Remove(client);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<Project> CreateProjectAsync(
        ProjectRequest request, int ownerUserId, bool isAdmin, CancellationToken ct)
    {
        var project = new Project { OwnerUserId = ownerUserId, Title = request.Title, Description = request.Description,
            Status = request.Status, Budget = request.Budget, DueDate = request.DueDate,
            ClientId = request.ClientId };
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);
        return project;
    }

    public async Task<Project?> UpdateProjectAsync(
        int id, ProjectRequest request, int userId, bool isAdmin, CancellationToken ct)
    {
        var query = db.Projects.AsQueryable();
        if (!isAdmin)
            query = query.Where(item => item.OwnerUserId == userId);
        var project = await query.SingleOrDefaultAsync(item => item.Id == id, ct);
        if (project is null) return null;
        project.Title = request.Title;
        project.Description = request.Description;
        project.Status = request.Status;
        project.Budget = request.Budget;
        project.DueDate = request.DueDate;
        project.ClientId = request.ClientId;
        await db.SaveChangesAsync(ct);
        return project;
    }

    public async Task<Project?> AdvanceProjectAsync(int id, int userId, bool isAdmin, CancellationToken ct)
    {
        var query = db.Projects.AsQueryable();
        if (!isAdmin)
            query = query.Where(item => item.OwnerUserId == userId);
        var project = await query.SingleOrDefaultAsync(item => item.Id == id, ct);
        if (project is null || project.Status == ProjectStatus.Complete)
            return null;

        project.Status = project.Status switch
        {
            ProjectStatus.Lead => ProjectStatus.Proposal,
            ProjectStatus.Proposal => ProjectStatus.Active,
            ProjectStatus.Active => ProjectStatus.Review,
            ProjectStatus.Review => ProjectStatus.Complete,
            _ => project.Status
        };
        await db.SaveChangesAsync(ct);
        return project;
    }

    public async Task<bool> DeleteProjectAsync(int id, int userId, bool isAdmin, CancellationToken ct)
    {
        var query = db.Projects.AsQueryable();
        if (!isAdmin)
            query = query.Where(item => item.OwnerUserId == userId);
        var project = await query.SingleOrDefaultAsync(item => item.Id == id, ct);
        if (project is null) return false;
        db.Projects.Remove(project);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PortfolioItem> CreatePortfolioAsync(
        CreatePortfolioRequest request, int ownerUserId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.ImageData) ||
            request.ImageData.Length > ((MaxImageBytes + 2) / 3) * 4)
            throw new InvalidDataException("画像は5MB以下のファイルを選択してください。");

        byte[] imageBytes;
        try
        {
            imageBytes = Convert.FromBase64String(request.ImageData);
        }
        catch (FormatException)
        {
            throw new InvalidDataException("画像データを読み取れません。別の画像を選択してください。");
        }

        if (imageBytes.Length == 0 || imageBytes.Length > MaxImageBytes)
            throw new InvalidDataException("画像は5MB以下のファイルを選択してください。");

        var extension = request.ImageContentType switch
        {
            "image/jpeg" when IsJpeg(imageBytes) => ".jpg",
            "image/png" when IsPng(imageBytes) => ".png",
            "image/webp" when IsWebp(imageBytes) => ".webp",
            _ => throw new InvalidDataException("JPEG、PNG、WebP形式の画像を選択してください。")
        };

        var fileName = $"{Guid.NewGuid():N}{extension}";
        var configuredUploadDirectory = configuration["Portfolio:UploadDirectory"];
        var uploadDirectory = string.IsNullOrWhiteSpace(configuredUploadDirectory)
            ? Path.Combine(environment.WebRootPath, "uploads")
            : Path.GetFullPath(configuredUploadDirectory);
        Directory.CreateDirectory(uploadDirectory);
        var imagePath = Path.Combine(uploadDirectory, fileName);
        await File.WriteAllBytesAsync(imagePath, imageBytes, ct);

        var item = new PortfolioItem { OwnerUserId = ownerUserId, Title = request.Title, Summary = request.Summary,
            ImageUrl = $"/uploads/{fileName}", Url = request.Url, Tags = request.Tags,
            Published = request.Published };
        db.PortfolioItems.Add(item);
        await db.SaveChangesAsync(ct);
        return item;
    }

    public async Task<bool> DeletePortfolioAsync(int id, int userId, bool isAdmin, CancellationToken ct)
    {
        var query = db.PortfolioItems.AsQueryable();
        if (!isAdmin)
            query = query.Where(item => item.OwnerUserId == userId);

        var item = await query.SingleOrDefaultAsync(item => item.Id == id, ct);
        if (item is null) return false;

        if (item.ImageUrl.StartsWith("/uploads/", StringComparison.Ordinal))
        {
            var fileName = item.ImageUrl["/uploads/".Length..];
            var configuredUploadDirectory = configuration["Portfolio:UploadDirectory"];
            var uploadDirectory = string.IsNullOrWhiteSpace(configuredUploadDirectory)
                ? Path.Combine(environment.WebRootPath, "uploads")
                : Path.GetFullPath(configuredUploadDirectory);
            var imagePath = Path.GetFullPath(Path.Combine(uploadDirectory, fileName));
            if (imagePath.StartsWith(Path.GetFullPath(uploadDirectory) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && File.Exists(imagePath))
                File.Delete(imagePath);
        }

        db.PortfolioItems.Remove(item);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteInvoiceAsync(int id, CancellationToken ct)
    {
        var invoice = await db.Invoices.FindAsync([id], ct);
        if (invoice is null) return false;
        db.Invoices.Remove(invoice);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static bool IsJpeg(byte[] image) =>
        image.Length >= 3 && image[0] == 0xFF && image[1] == 0xD8 && image[2] == 0xFF;

    private static bool IsPng(byte[] image) =>
        image.Length >= 8 && image.AsSpan(0, 8).SequenceEqual(
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

    private static bool IsWebp(byte[] image) =>
        image.Length >= 12 &&
        image.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
        image.AsSpan(8, 4).SequenceEqual("WEBP"u8);

    public async Task<ProjectTask?> CreateTaskAsync(
        int projectId, TaskRequest request, int userId, bool isAdmin, CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(
                project => project.Id == projectId && (isAdmin || project.OwnerUserId == userId),
                ct))
            return null;
        var task = new ProjectTask { Title = request.Title, ProjectId = projectId };
        db.Tasks.Add(task);
        await db.SaveChangesAsync(ct);
        return task;
    }

    public async Task<bool> ToggleTaskAsync(int id, int userId, bool isAdmin, CancellationToken ct)
    {
        var task = await db.Tasks.SingleOrDefaultAsync(
            item => item.Id == id &&
                    (isAdmin || db.Projects.Any(project =>
                        project.Id == item.ProjectId && project.OwnerUserId == userId)),
            ct);
        if (task is null) return false;
        task.Done = !task.Done;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public Task<bool> CanAccessClientAsync(int clientId, int userId, bool isAdmin, CancellationToken ct) =>
        isAdmin
            ? db.Clients.AnyAsync(client => client.Id == clientId, ct)
            : db.Clients.AnyAsync(client => client.Id == clientId && client.OwnerUserId == userId, ct);
}
