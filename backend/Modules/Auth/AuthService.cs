using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using TecNM.Api.Core.Entities;
using TecNM.Api.Core.Exceptions;
using TecNM.Api.Data;

namespace TecNM.Api.Modules.Auth;

public sealed record JwtSettings(
    string Issuer,
    string Audience,
    int LifetimeHours,
    SymmetricSecurityKey SigningKey);

public sealed class AuthService(
    TecNMDbContext dbContext,
    JwtSettings jwtSettings,
    ILoginControlClient? loginControlClient = null,
    LoginControlOptions? loginControlOptions = null)
{
    public const long DefaultRoleId = 1;
    public const int MinInternshipSemester = 4;

    public async Task<SsoSignInResult> SignInFromLoginControlAsync(
        LoginControlUser identity,
        LoginControlSession centralSession,
        CancellationToken cancellationToken)
    {
        var microsoftEmail = NormalizeEmail(identity.MicrosoftEmail);
        var googleEmail = NormalizeEmail(identity.GoogleEmail);
        var primaryEmail = microsoftEmail ?? googleEmail;

        if (identity.Id == Guid.Empty || primaryEmail is null)
        {
            return new(null, "invalid_identity");
        }

        if (centralSession.Id == Guid.Empty || centralSession.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return new(null, "expired_central_session");
        }

        var firstName = string.IsNullOrWhiteSpace(identity.FirstNames) ? "Usuario" : identity.FirstNames.Trim();
        var firstSurname = string.IsNullOrWhiteSpace(identity.PaternalLastName) ? "TecNM" : identity.PaternalLastName.Trim();
        var secondSurname = string.IsNullOrWhiteSpace(identity.MaternalLastName) ? null : identity.MaternalLastName.Trim();
        if (firstName.Length > 100) firstName = firstName[..100];
        if (firstSurname.Length > 70) firstSurname = firstSurname[..70];
        if (secondSurname?.Length > 70) secondSurname = secondSurname[..70];

        var user = await dbContext.Users
            .Include(item => item.UserRoles)
            .ThenInclude(item => item.Role)
            .SingleOrDefaultAsync(item => item.ExternalId == identity.Id, cancellationToken);

        if (user is null)
        {
            var candidateEmails = new[] { microsoftEmail, googleEmail }
                .Where(e => e is not null)
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var matches = await dbContext.Users
                .Include(item => item.UserRoles)
                .ThenInclude(item => item.Role)
                .Where(item => item.ExternalId == null
                    && (candidateEmails.Contains(item.Email.ToLower())
                        || candidateEmails.Contains(item.Username.ToLower())
                        || (item.MicrosoftEmail != null && candidateEmails.Contains(item.MicrosoftEmail.ToLower()))
                        || (item.GoogleEmail != null && candidateEmails.Contains(item.GoogleEmail.ToLower()))))
                .ToListAsync(cancellationToken);

            if (matches.Count > 1)
            {
                return new(null, "ambiguous_account");
            }

            user = matches.SingleOrDefault();
            if (user is not null)
            {
                user.ExternalId = identity.Id;
                user.GoogleEmail = googleEmail ?? user.GoogleEmail;
                user.MicrosoftEmail = microsoftEmail ?? user.MicrosoftEmail;
                user.FirstName = firstName;
                user.FirstSurname = firstSurname;
                user.SecondSurname = secondSurname;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            else
            {
                var defaultRole = await dbContext.Roles
                    .SingleOrDefaultAsync(r => r.Id == DefaultRoleId && r.DeletedAt == null, cancellationToken);
                if (defaultRole is null)
                {
                    return new(null, "default_role_missing");
                }

                user = new User
                {
                    ExternalId = identity.Id,
                    Username = primaryEmail,
                    Email = primaryEmail,
                    GoogleEmail = googleEmail,
                    MicrosoftEmail = microsoftEmail,
                    PasswordHash = null,
                    FirstName = firstName,
                    FirstSurname = firstSurname,
                    SecondSurname = secondSurname,
                    IsActive = true
                };

                var assignment = new UserRole { User = user, RoleId = defaultRole.Id, Role = defaultRole };
                user.UserRoles.Add(assignment);
                dbContext.Users.Add(user);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }
        else
        {
            var changed = false;
            if (googleEmail is not null && user.GoogleEmail != googleEmail) { user.GoogleEmail = googleEmail; changed = true; }
            if (microsoftEmail is not null && user.MicrosoftEmail != microsoftEmail) { user.MicrosoftEmail = microsoftEmail; changed = true; }
            if (user.FirstName != firstName) { user.FirstName = firstName; changed = true; }
            if (user.FirstSurname != firstSurname) { user.FirstSurname = firstSurname; changed = true; }
            if (user.SecondSurname != secondSurname) { user.SecondSurname = secondSurname; changed = true; }
            if (changed)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        if (!user.IsActive)
        {
            return new(null, "inactive_account");
        }

        var roles = user.UserRoles
            .Where(ur => ur.DeletedAt == null && ur.Role != null && ur.Role.DeletedAt == null)
            .Select(ur => ur.Role!.Name)
            .Distinct()
            .ToArray();

        if (roles.Length == 0)
        {
            var defaultRole = await dbContext.Roles
                .SingleOrDefaultAsync(r => r.Id == DefaultRoleId && r.DeletedAt == null, cancellationToken);
            if (defaultRole is not null)
            {
                dbContext.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = defaultRole.Id });
                await dbContext.SaveChangesAsync(cancellationToken);
                roles = [defaultRole.Name];
            }
        }

        if (roles.Length == 1 && roles[0] == "default" && user.ExternalId.HasValue && loginControlClient is not null)
        {
            var sync = await TryProvisionStudentFromLoginControlAsync(user, cancellationToken);
            if (sync.Activated)
            {
                roles = ["student"];
            }
        }
        else if (roles.Contains("student") && user.ExternalId.HasValue && loginControlClient is not null)
        {
            await TrySyncLoginControlStudentSemesterAsync(user, cancellationToken);
        }

        return new(CreateSession(user, roles, identity.Id, centralSession), null);
    }

    public async Task<OnboardingStatusResponse> GetOnboardingStatusAsync(long userId, CancellationToken cancellationToken)
    {
        var portalUrl = loginControlOptions?.IsConfigured == true ? loginControlOptions.PortalUrl : null;
        var user = await dbContext.Users
            .Include(u => u.UserRoles)
            .ThenInclude(ur => ur.Role)
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null)
        {
            return new("staff_pending_role", null, null, null, MinInternshipSemester, portalUrl);
        }

        var activeRoles = user.UserRoles
            .Where(ur => ur.DeletedAt == null && ur.Role != null && ur.Role.DeletedAt == null)
            .Select(ur => ur.Role!.Name)
            .Distinct()
            .ToArray();

        if (activeRoles.Any(r => r != "default") || !user.ExternalId.HasValue || loginControlClient is null)
        {
            return new("staff_pending_role", null, null, null, MinInternshipSemester, portalUrl);
        }

        var evaluation = await EvaluateLoginControlStudentAsync(user, cancellationToken);
        return evaluation.Status;
    }

    public async Task<SyncStudentAccessResponse> SyncStudentAccessAsync(long userId, CancellationToken cancellationToken)
    {
        var portalUrl = loginControlOptions?.IsConfigured == true ? loginControlOptions.PortalUrl : null;
        var user = await dbContext.Users
            .Include(u => u.UserRoles)
            .ThenInclude(ur => ur.Role)
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null || !user.IsActive)
        {
            return new(false, new("staff_pending_role", null, null, null, MinInternshipSemester, portalUrl), null);
        }

        var activeRoles = user.UserRoles
            .Where(ur => ur.DeletedAt == null && ur.Role != null && ur.Role.DeletedAt == null)
            .Select(ur => ur.Role!.Name)
            .Distinct()
            .ToArray();

        if (activeRoles.Any(r => r != "default"))
        {
            return new(
                activeRoles.Contains("student"),
                new("ready_to_activate", null, null, null, MinInternshipSemester, portalUrl),
                new UserResponse(user.Id, user.Username, user.Email, user.FullName, activeRoles));
        }

        var result = await TryProvisionStudentFromLoginControlAsync(user, cancellationToken);
        if (!result.Activated)
        {
            return new(false, result.Status, null);
        }

        return new(
            true,
            result.Status,
            new UserResponse(user.Id, user.Username, user.Email, user.FullName, ["student"]));
    }

    public async Task<SyncStudentAccessResponse> RegisterFallbackStudentAccessAsync(
        long userId,
        FallbackStudentAccessRequest request,
        CancellationToken cancellationToken)
    {
        var portalUrl = loginControlOptions?.IsConfigured == true ? loginControlOptions.PortalUrl : null;
        var user = await dbContext.Users
            .Include(u => u.UserRoles)
            .ThenInclude(ur => ur.Role)
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null || !user.IsActive)
        {
            throw new AppException(401, "auth.unauthorized", "Sesión inválida.");
        }

        var activeRoles = user.UserRoles
            .Where(ur => ur.DeletedAt == null && ur.Role != null && ur.Role.DeletedAt == null)
            .Select(ur => ur.Role!.Name)
            .Distinct()
            .ToArray();

        if (activeRoles.Any(r => r != "default"))
        {
            throw new AppException(403, "auth.forbidden", "Esta cuenta ya tiene un perfil operativo asignado.");
        }

        var evaluation = await EvaluateLoginControlStudentAsync(user, cancellationToken);

        // Si LoginControl ya respondió y el alumno cumple todo, aprovisionar desde LoginControl
        if (evaluation.Status.Status == "ready_to_activate")
        {
            var provisioned = await TryProvisionStudentFromLoginControlAsync(user, cancellationToken);
            if (provisioned.Activated)
            {
                return new(
                    true,
                    provisioned.Status,
                    new UserResponse(user.Id, user.Username, user.Email, user.FullName, ["student"]));
            }
        }

        if (!evaluation.Status.CanUseLocalFallback || string.IsNullOrWhiteSpace(evaluation.Status.EnrollmentNumber))
        {
            throw new BusinessRuleException(
                "auth.fallback_not_allowed",
                "El registro de respaldo local no está habilitado para el estado actual de tu cuenta.");
        }

        var errors = new Dictionary<string, string[]>();
        if (request.CurrentSemester < 1 || request.CurrentSemester > 15)
        {
            errors["currentSemester"] = ["El semestre debe estar entre 1 y 15."];
        }

        var career = await dbContext.Careers
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == request.CareerId && c.IsActive, cancellationToken);
        if (career is null)
        {
            errors["careerId"] = ["Selecciona una carrera activa del catálogo institucional."];
        }

        if (errors.Count > 0)
        {
            throw new ValidationException(errors);
        }

        if (request.CurrentSemester < MinInternshipSemester)
        {
            throw new BusinessRuleException(
                "auth.semester_below_minimum",
                $"Las Prácticas Profesionales están disponibles a partir de {MinInternshipSemester}° semestre.",
                new Dictionary<string, string[]>
                {
                    ["currentSemester"] = [$"Debes cursar al menos {MinInternshipSemester}° semestre para activar tu acceso a Prácticas Profesionales."]
                });
        }

        var enrollment = evaluation.Status.EnrollmentNumber.Trim().ToUpperInvariant();
        var existingByControl = await dbContext.Students
            .SingleOrDefaultAsync(s => s.ControlNumber.ToUpper() == enrollment, cancellationToken);

        if (existingByControl is not null && existingByControl.UserId.HasValue && existingByControl.UserId.Value != user.Id)
        {
            throw new ConflictException(
                "students.enrollment_conflict",
                "Esta matrícula ya se encuentra vinculada a otra cuenta. Acude a Vinculación para conciliar tu expediente.");
        }

        var studentRole = await dbContext.Roles
            .SingleOrDefaultAsync(r => r.Name == "student" && r.DeletedAt == null, cancellationToken)
            ?? throw new NotFoundException("roles.not_found", "No existe el rol student.");

        var email = (user.MicrosoftEmail ?? user.GoogleEmail ?? user.Email).Trim().ToLowerInvariant();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        if (existingByControl is not null)
        {
            existingByControl.UserId = user.Id;
            if (string.IsNullOrWhiteSpace(existingByControl.InstitutionalEmail))
            {
                existingByControl.InstitutionalEmail = email;
            }
            if (!existingByControl.IsSocialServiceEligible)
            {
                existingByControl.CareerId = career!.Id;
                existingByControl.CurrentSemester = request.CurrentSemester;
            }
        }
        else
        {
            dbContext.Students.Add(new Student
            {
                UserId = user.Id,
                CareerId = career!.Id,
                ControlNumber = enrollment,
                FirstName = user.FirstName,
                FirstSurname = user.FirstSurname,
                SecondSurname = user.SecondSurname,
                Shift = "morning",
                HasDisability = false,
                InstitutionalEmail = email,
                CurrentSemester = request.CurrentSemester,
                CompletedCredits = 0,
                CurriculumProgressPercentage = 0.00m,
                IsEnrolled = true,
                IsSocialServiceEligible = false,
                SocialServiceEligiblePeriodId = null,
                RegistrationSource = "self_registered"
            });
        }

        var existingRoles = await dbContext.UserRoles
            .Where(ur => ur.UserId == user.Id && ur.DeletedAt == null)
            .ToListAsync(cancellationToken);

        var hasStudentRole = false;
        foreach (var ur in existingRoles)
        {
            if (ur.RoleId == studentRole.Id)
            {
                hasStudentRole = true;
            }
            else if (ur.RoleId == DefaultRoleId)
            {
                dbContext.UserRoles.Remove(ur);
            }
        }

        if (!hasStudentRole)
        {
            dbContext.UserRoles.Add(new UserRole
            {
                UserId = user.Id,
                RoleId = studentRole.Id
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var activatedStatus = new OnboardingStatusResponse(
            "ready_to_activate",
            enrollment,
            career!.Name,
            request.CurrentSemester,
            MinInternshipSemester,
            portalUrl,
            CanUseLocalFallback: false);

        return new(
            true,
            activatedStatus,
            new UserResponse(user.Id, user.Username, user.Email, user.FullName, ["student"]));
    }

    private sealed record StudentProvisionEvaluation(
        OnboardingStatusResponse Status,
        LoginControlStudentInfo? StudentInfo,
        Career? MatchedCareer,
        Student? ExistingUnlinkedStudent);

    private async Task<StudentProvisionEvaluation> EvaluateLoginControlStudentAsync(User user, CancellationToken cancellationToken)
    {
        var portalUrl = loginControlOptions?.IsConfigured == true ? loginControlOptions.PortalUrl : null;
        if (!user.ExternalId.HasValue || loginControlClient is null || loginControlOptions?.IsConfigured != true)
        {
            var canFallback = TryExtractStudentEnrollment(user, out var inferredEnrollment);
            return new(
                new("login_control_unavailable", canFallback ? inferredEnrollment : null, null, null, MinInternshipSemester, portalUrl, CanUseLocalFallback: canFallback),
                null,
                null,
                null);
        }

        var query = await loginControlClient.GetUserByIdAsync(user.ExternalId.Value, cancellationToken);
        if (!query.Success || query.User is null)
        {
            var canFallback = TryExtractStudentEnrollment(user, out var inferredEnrollment);
            return new(
                new("login_control_unavailable", canFallback ? inferredEnrollment : null, null, null, MinInternshipSemester, portalUrl, CanUseLocalFallback: canFallback),
                null,
                null,
                null);
        }

        var lcStudent = query.User.Student;
        if (lcStudent is null || string.IsNullOrWhiteSpace(lcStudent.EnrollmentNumber))
        {
            return new(new("staff_pending_role", null, null, null, MinInternshipSemester, portalUrl, CanUseLocalFallback: false), null, null, null);
        }

        var enrollment = lcStudent.EnrollmentNumber.Trim().ToUpperInvariant();
        var careerName = lcStudent.EffectiveCareerName;
        if (string.IsNullOrWhiteSpace(careerName) || !lcStudent.Semester.HasValue)
        {
            return new(
                new("student_profile_incomplete", enrollment, careerName, lcStudent.Semester, MinInternshipSemester, portalUrl, CanUseLocalFallback: false),
                lcStudent,
                null,
                null);
        }

        if (lcStudent.Semester.Value < MinInternshipSemester)
        {
            return new(
                new("student_semester_below_minimum", enrollment, careerName, lcStudent.Semester, MinInternshipSemester, portalUrl, CanUseLocalFallback: false),
                lcStudent,
                null,
                null);
        }

        var careers = await dbContext.Careers
            .AsNoTracking()
            .Where(c => c.IsActive)
            .ToListAsync(cancellationToken);

        var matchedCareer = MatchCareerFromLoginControl(careers, careerName);
        if (matchedCareer is null)
        {
            return new(
                new("student_career_unmapped", enrollment, careerName, lcStudent.Semester, MinInternshipSemester, portalUrl, CanUseLocalFallback: true),
                lcStudent,
                null,
                null);
        }

        var existingByControl = await dbContext.Students
            .SingleOrDefaultAsync(s => s.ControlNumber.ToUpper() == enrollment, cancellationToken);

        if (existingByControl is not null)
        {
            if (existingByControl.UserId.HasValue && existingByControl.UserId.Value != user.Id)
            {
                return new(
                    new("student_enrollment_conflict", enrollment, careerName, lcStudent.Semester, MinInternshipSemester, portalUrl, CanUseLocalFallback: false),
                    lcStudent,
                    matchedCareer,
                    null);
            }

            return new(
                new("ready_to_activate", enrollment, careerName, lcStudent.Semester, MinInternshipSemester, portalUrl, CanUseLocalFallback: false),
                lcStudent,
                matchedCareer,
                existingByControl);
        }

        return new(
            new("ready_to_activate", enrollment, careerName, lcStudent.Semester, MinInternshipSemester, portalUrl, CanUseLocalFallback: false),
            lcStudent,
            matchedCareer,
            null);
    }

    private async Task<(bool Activated, OnboardingStatusResponse Status)> TryProvisionStudentFromLoginControlAsync(
        User user,
        CancellationToken cancellationToken)
    {
        var evaluation = await EvaluateLoginControlStudentAsync(user, cancellationToken);
        if (evaluation.Status.Status != "ready_to_activate"
            || evaluation.StudentInfo is null
            || evaluation.MatchedCareer is null)
        {
            return (false, evaluation.Status);
        }

        var studentRole = await dbContext.Roles
            .SingleOrDefaultAsync(r => r.Name == "student" && r.DeletedAt == null, cancellationToken);
        if (studentRole is null)
        {
            return (false, evaluation.Status);
        }

        var enrollment = evaluation.StudentInfo.EnrollmentNumber.Trim().ToUpperInvariant();
        var semester = Math.Clamp(evaluation.StudentInfo.Semester!.Value, 1, 15);
        var email = (user.MicrosoftEmail ?? user.GoogleEmail ?? user.Email).Trim().ToLowerInvariant();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        if (evaluation.ExistingUnlinkedStudent is not null)
        {
            var existing = evaluation.ExistingUnlinkedStudent;
            existing.UserId = user.Id;
            if (string.IsNullOrWhiteSpace(existing.InstitutionalEmail))
            {
                existing.InstitutionalEmail = email;
            }
            if (!existing.IsSocialServiceEligible)
            {
                existing.CurrentSemester = semester;
            }
        }
        else
        {
            var student = new Student
            {
                UserId = user.Id,
                CareerId = evaluation.MatchedCareer.Id,
                ControlNumber = enrollment,
                FirstName = user.FirstName,
                FirstSurname = user.FirstSurname,
                SecondSurname = user.SecondSurname,
                Shift = "morning",
                HasDisability = false,
                InstitutionalEmail = email,
                CurrentSemester = semester,
                CompletedCredits = 0,
                CurriculumProgressPercentage = 0.00m,
                IsEnrolled = true,
                IsSocialServiceEligible = false,
                SocialServiceEligiblePeriodId = null,
                RegistrationSource = "login_control"
            };
            dbContext.Students.Add(student);
        }

        var existingRoles = await dbContext.UserRoles
            .Where(ur => ur.UserId == user.Id && ur.DeletedAt == null)
            .ToListAsync(cancellationToken);

        var hasStudentRole = false;
        foreach (var ur in existingRoles)
        {
            if (ur.RoleId == studentRole.Id)
            {
                hasStudentRole = true;
            }
            else if (ur.RoleId == DefaultRoleId)
            {
                dbContext.UserRoles.Remove(ur);
            }
        }

        if (!hasStudentRole)
        {
            dbContext.UserRoles.Add(new UserRole
            {
                UserId = user.Id,
                RoleId = studentRole.Id
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return (true, evaluation.Status);
    }

    private async Task TrySyncLoginControlStudentSemesterAsync(User user, CancellationToken cancellationToken)
    {
        if (!user.ExternalId.HasValue || loginControlClient is null || loginControlOptions?.IsConfigured != true)
        {
            return;
        }

        var student = await dbContext.Students
            .SingleOrDefaultAsync(s => s.UserId == user.Id, cancellationToken);
        if (student is null || student.IsSocialServiceEligible || student.RegistrationSource != "login_control")
        {
            return;
        }

        var query = await loginControlClient.GetUserByIdAsync(user.ExternalId.Value, cancellationToken);
        var lcSemester = query.Success ? query.User?.Student?.Semester : null;
        if (lcSemester is >= 1 and <= 15 && lcSemester.Value != student.CurrentSemester)
        {
            student.CurrentSemester = lcSemester.Value;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private static bool TryExtractStudentEnrollment(User user, out string enrollment)
    {
        foreach (var email in new[] { user.MicrosoftEmail, user.GoogleEmail, user.Email })
        {
            if (TryExtractStudentEnrollmentFromEmail(email, out enrollment))
            {
                return true;
            }
        }

        enrollment = string.Empty;
        return false;
    }

    private static bool TryExtractStudentEnrollmentFromEmail(string? email, out string enrollment)
    {
        enrollment = string.Empty;
        if (string.IsNullOrWhiteSpace(email)) return false;

        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex == trimmed.Length - 1 || trimmed.LastIndexOf('@') != atIndex)
        {
            return false;
        }

        var localPart = trimmed[..atIndex].Trim().ToLowerInvariant();
        if (!Regex.IsMatch(localPart, "^[a-z]+[0-9]{8}$", RegexOptions.CultureInvariant))
        {
            return false;
        }

        enrollment = localPart.ToUpperInvariant();
        return true;
    }

    private static Career? MatchCareerFromLoginControl(IReadOnlyList<Career> careers, string rawCareer)
    {
        var clean = NormalizeCareerText(rawCareer);
        var exactName = careers.FirstOrDefault(c => NormalizeCareerText(c.Name) == clean);
        if (exactName is not null) return exactName;

        if (clean.Contains("INFORMATICA")) return careers.FirstOrDefault(c => c.Code == "INF");
        if (clean.Contains("INDUSTRIAL")) return careers.FirstOrDefault(c => c.Code == "IND");
        if (clean.Contains("ELECTRONICA")) return careers.FirstOrDefault(c => c.Code == "ELE");
        if (clean.Contains("GESTION")) return careers.FirstOrDefault(c => c.Code == "GE");
        if (clean.Contains("ENERGIA") || clean.Contains("SUSTENTABLE") || clean.Contains("RENOVABLE"))
            return careers.FirstOrDefault(c => c.Code == "ER");
        if (clean.Contains("MECATRONICA"))
            return careers.FirstOrDefault(c => c.Code == "MCT");
        if (clean.Contains("MECANICA") || clean.Contains("ELECTROMECANICA"))
            return careers.FirstOrDefault(c => c.Code == "MEC");

        return careers.FirstOrDefault(c => NormalizeCareerText(c.Name).Contains(clean));
    }

    private static string NormalizeCareerText(string value) =>
        value.Trim().ToUpperInvariant()
            .Replace("Á", "A").Replace("É", "E").Replace("Í", "I").Replace("Ó", "O").Replace("Ú", "U")
            .Replace("Ü", "U").Replace("Ñ", "N");

    public UserResponse? GetCurrentUser(ClaimsPrincipal principal)
    {
        var idValue = principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        var username = principal.FindFirst("username")?.Value;
        var email = principal.FindFirst(JwtRegisteredClaimNames.Email)?.Value;
        var name = principal.FindFirst(JwtRegisteredClaimNames.Name)?.Value;
        var roles = principal.FindAll("roles").Select(c => c.Value).Distinct().ToArray();
        if (roles.Length == 0)
        {
            roles = principal.FindAll("role").Select(c => c.Value).Distinct().ToArray();
        }

        if (!long.TryParse(idValue, CultureInfo.InvariantCulture, out var id)
            || string.IsNullOrWhiteSpace(username)
            || string.IsNullOrWhiteSpace(email)
            || string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return new UserResponse(id, username, email, name, roles);
    }

    private AuthSession CreateSession(User user, string[] roles, Guid externalUserId, LoginControlSession centralSession)
    {
        var localExpiry = DateTimeOffset.UtcNow.AddHours(jwtSettings.LifetimeHours);
        var expiresAt = localExpiry <= centralSession.ExpiresAt ? localExpiry : centralSession.ExpiresAt;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString(CultureInfo.InvariantCulture)),
            new("username", user.Username),
            new("sv", user.SessionVersion.ToString(CultureInfo.InvariantCulture)),
            new("lc_uid", externalUserId.ToString("D")),
            new("lc_sid", centralSession.Id.ToString("D")),
            new("lc_exp", centralSession.ExpiresAt.ToString("O", CultureInfo.InvariantCulture)),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Name, user.FullName)
        };

        foreach (var role in roles)
        {
            claims.Add(new Claim("roles", role));
            claims.Add(new Claim("role", role));
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var token = new JwtSecurityToken(
            issuer: jwtSettings.Issuer,
            audience: jwtSettings.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(
                jwtSettings.SigningKey,
                SecurityAlgorithms.HmacSha256));

        return new AuthSession(
            new UserResponse(user.Id, user.Username, user.Email, user.FullName, roles),
            new JwtSecurityTokenHandler().WriteToken(token),
            expiresAt);
    }

    private static string? NormalizeEmail(string? value)
    {
        var trimmed = value?.Trim().ToLowerInvariant();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }
}
