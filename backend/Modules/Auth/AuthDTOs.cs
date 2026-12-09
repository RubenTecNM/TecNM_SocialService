namespace TecNM.Api.Modules.Auth;

public sealed record UserResponse(
    long Id,
    string Username,
    string Email,
    string Name,
    string[] Roles);

public sealed record AuthSession(
    UserResponse User,
    string Token,
    DateTimeOffset ExpiresAt);

public sealed record SsoSignInResult(
    AuthSession? Session,
    string? ErrorCode);

public sealed record OnboardingStatusResponse(
    string Status,
    string? EnrollmentNumber,
    string? Career,
    int? Semester,
    int MinInternshipSemester,
    string? LoginControlPortalUrl);

public sealed record SyncStudentAccessResponse(
    bool Activated,
    OnboardingStatusResponse Onboarding,
    UserResponse? User);
