using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace WebApplication1;

public enum ApprovalEmailStatus { Sent, NotConfigured, Failed }

public interface IApprovalEmailSender
{
    Task<ApprovalEmailStatus> SendAsync(
        int userId, string emailAddress, string username, CancellationToken cancellationToken);
}

public sealed class ResendApprovalEmailSender(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<ResendApprovalEmailSender> logger) : IApprovalEmailSender
{
    public async Task<ApprovalEmailStatus> SendAsync(
        int userId, string emailAddress, string username, CancellationToken cancellationToken)
    {
        var apiKey = configuration["Email:ResendApiKey"];
        var fromAddress = configuration["Email:FromAddress"];
        var publicBaseUrl = configuration["Application:BaseUrl"];

        if (string.IsNullOrWhiteSpace(apiKey) ||
            string.IsNullOrWhiteSpace(fromAddress) ||
            !Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var baseUri) ||
            baseUri.Scheme is not ("http" or "https"))
        {
            logger.LogWarning("Approval email was not sent because email settings are incomplete or invalid.");
            return ApprovalEmailStatus.NotConfigured;
        }

        var loginUrl = new Uri(baseUri, "/login");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            request.Headers.Add("Idempotency-Key", $"account-approval-{userId}");
            request.Content = JsonContent.Create(new
            {
                from = fromAddress,
                to = new[] { emailAddress },
                subject = "LUCK Abyss アカウント承認のお知らせ",
                text = $"""
                    {username} 様

                    アカウント登録が承認されました。
                    以下のページからログインできます。

                    ログインページ: {loginUrl}
                    ユーザー名: {username}
                    パスワード: 登録時に設定したパスワードをご利用ください。

                    パスワードは安全のためメールに記載していません。
                    """
            });

            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogError(
                    "Email provider rejected an account approval message with status code {StatusCode}.",
                    (int)response.StatusCode);
                return ApprovalEmailStatus.Failed;
            }

            return ApprovalEmailStatus.Sent;
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Email provider request failed for an account approval message.");
            return ApprovalEmailStatus.Failed;
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Email provider request timed out for an account approval message.");
            return ApprovalEmailStatus.Failed;
        }
        catch (FormatException exception)
        {
            logger.LogError(exception, "Approval email sender configuration is invalid.");
            return ApprovalEmailStatus.Failed;
        }
    }
}
