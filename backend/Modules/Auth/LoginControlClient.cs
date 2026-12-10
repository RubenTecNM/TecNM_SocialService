using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace TecNM.Api.Modules.Auth;

public sealed record LoginControlOptions(
    bool IsConfigured,
    string AuthorizeUrl,
    string ExchangeUrl,
    string ValidateSessionUrl,
    string PortalUrl,
    Guid ModuleId,
    string ApiKey,
    bool AllowInvalidServerCertificate,
    string? TrustedCaCertPath = null,
    string[]? PinnedCertificateSha256 = null,
    string? UserQueryBaseUrl = null)
{
    public const string SectionName = "LoginControl";

    public string ResolveUserQueryUrl(Guid userId)
    {
        if (!string.IsNullOrWhiteSpace(UserQueryBaseUrl))
        {
            return $"{UserQueryBaseUrl.TrimEnd('/')}/{userId:D}";
        }

        var exchangeUri = new Uri(ExchangeUrl, UriKind.Absolute);
        return new Uri(exchangeUri, $"/api/modules/users/{userId:D}").ToString();
    }

    public static LoginControlOptions Unconfigured { get; } = new(
        IsConfigured: false,
        AuthorizeUrl: "",
        ExchangeUrl: "",
        ValidateSessionUrl: "",
        PortalUrl: "",
        ModuleId: Guid.Empty,
        ApiKey: "",
        AllowInvalidServerCertificate: false,
        TrustedCaCertPath: null,
        PinnedCertificateSha256: null);
}

public sealed record LoginControlUser(
    Guid Id,
    string FirstNames,
    string PaternalLastName,
    string? MaternalLastName,
    string? GoogleEmail,
    string? MicrosoftEmail);

public sealed record LoginControlSession(
    Guid Id,
    DateTimeOffset ExpiresAt);

public sealed record LoginControlExchangeResult(
    bool Success,
    int StatusCode,
    LoginControlUser? User,
    LoginControlSession? Session,
    string? ErrorCode);

public sealed record LoginControlStudentInfo(
    string EnrollmentNumber,
    Guid? CareerId,
    string? CareerName,
    int? Semester,
    string? Career = null)
{
    public string? EffectiveCareerName =>
        !string.IsNullOrWhiteSpace(CareerName) ? CareerName : Career;
}

public sealed record LoginControlUserProfile(
    Guid Id,
    string FirstNames,
    string PaternalLastName,
    string? MaternalLastName,
    string? GoogleEmail,
    string? MicrosoftEmail,
    LoginControlStudentInfo? Student);

public sealed record LoginControlUserQueryResult(
    bool Success,
    int StatusCode,
    LoginControlUserProfile? User,
    string? ErrorCode);

public interface ILoginControlClient
{
    Task<LoginControlExchangeResult> ExchangeAsync(string code, CancellationToken cancellationToken);
    Task<bool> ValidateSessionAsync(Guid userId, Guid sessionId, DateTimeOffset expiresAt, CancellationToken cancellationToken);
    Task<LoginControlUserQueryResult> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(new LoginControlUserQueryResult(false, StatusCodes.Status503ServiceUnavailable, null, "service_unavailable"));
}

public sealed class LoginControlClient(
    HttpClient httpClient,
    LoginControlOptions options,
    ILogger<LoginControlClient> logger) : ILoginControlClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record ExchangeEnvelope(LoginControlUser? User, LoginControlSession? Session);

    public async Task<LoginControlExchangeResult> ExchangeAsync(string code, CancellationToken cancellationToken)
    {
        if (!options.IsConfigured)
        {
            return new(false, StatusCodes.Status503ServiceUnavailable, null, null, "service_unavailable");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, options.ExchangeUrl)
            {
                Content = JsonContent.Create(new { moduleId = options.ModuleId, code })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await httpClient.SendAsync(request, cancellationToken);
            var status = (int)response.StatusCode;

            if (!response.IsSuccessStatusCode)
            {
                var errorCode = status switch
                {
                    401 => "invalid_module_credentials",
                    403 => "module_forbidden",
                    409 => "conflict",
                    _ => "invalid_code"
                };
                return new(false, status, null, null, errorCode);
            }

            var envelope = await response.Content.ReadFromJsonAsync<ExchangeEnvelope>(JsonOptions, cancellationToken);
            if (envelope?.User is null
                || envelope.User.Id == Guid.Empty
                || envelope.Session is null
                || envelope.Session.Id == Guid.Empty
                || envelope.Session.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                return new(false, StatusCodes.Status502BadGateway, null, null, "exchange_failed");
            }

            return new(true, status, envelope.User, envelope.Session, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Tiempo de espera agotado al canjear código con TecNM_LoginControl.");
            return new(false, StatusCodes.Status504GatewayTimeout, null, null, "exchange_timeout");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Error de red al conectar con TecNM_LoginControl.");
            return new(false, StatusCodes.Status502BadGateway, null, null, "exchange_failed");
        }
    }

    public async Task<bool> ValidateSessionAsync(
        Guid userId,
        Guid sessionId,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        if (!options.IsConfigured
            || userId == Guid.Empty
            || sessionId == Guid.Empty
            || expiresAt <= DateTimeOffset.UtcNow)
        {
            return false;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, options.ValidateSessionUrl)
            {
                Content = JsonContent.Create(new
                {
                    moduleId = options.ModuleId,
                    userId,
                    sessionId,
                    expiresAt
                })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);

            using var response = await httpClient.SendAsync(request, cancellationToken);
            return response.StatusCode == HttpStatusCode.NoContent;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Tiempo de espera agotado al validar sesión central con TecNM_LoginControl.");
            return false;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Error de red al validar sesión central con TecNM_LoginControl.");
            return false;
        }
    }

    public async Task<LoginControlUserQueryResult> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!options.IsConfigured || userId == Guid.Empty)
        {
            return new(false, StatusCodes.Status503ServiceUnavailable, null, "service_unavailable");
        }

        try
        {
            var url = options.ResolveUserQueryUrl(userId);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
            request.Headers.Add("X-Module-Id", options.ModuleId.ToString("D"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await httpClient.SendAsync(request, cancellationToken);
            var status = (int)response.StatusCode;

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new(false, status, null, "not_found");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new(false, status, null, "query_failed");
            }

            var profile = await response.Content.ReadFromJsonAsync<LoginControlUserProfile>(JsonOptions, cancellationToken);
            if (profile is null || profile.Id == Guid.Empty)
            {
                return new(false, StatusCodes.Status502BadGateway, null, "invalid_payload");
            }

            return new(true, status, profile, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Tiempo de espera agotado al consultar usuario en TecNM_LoginControl.");
            return new(false, StatusCodes.Status504GatewayTimeout, null, "query_timeout");
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Error de red al consultar usuario en TecNM_LoginControl.");
            return new(false, StatusCodes.Status502BadGateway, null, "query_failed");
        }
    }
}
