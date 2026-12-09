using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using TecNM.Api.Core.Entities;
using TecNM.Api.Core.Exceptions;
using TecNM.Api.Data;

namespace TecNM.Api.Modules.Students;

public sealed class StudentAccountsService(TecNMDbContext db)
{
    public static string NormalizeEmail(string? value)
    {
        var email = value?.Trim().ToLowerInvariant() ?? "";
        if (email.Length > 254 || !MailAddress.TryCreate(email, out var address) || address.Address != email)
            throw new ValidationException(new Dictionary<string, string[]> { ["institutionalEmail"] = ["Indica un correo institucional válido (máximo 254 caracteres)."] });
        return email;
    }

    public static string Status(Student student)
    {
        if (student.UserId is null) return "missing";
        var user = student.User;
        if (user is null || user.DeletedAt is not null || !HasStudentRoleOnly(user)) return "inconsistent";
        return user.IsActive ? "active" : "inactive";
    }

    private static bool HasStudentRoleOnly(User user)
    {
        var roles = user.UserRoles.Where(r => r.DeletedAt is null && r.Role is { DeletedAt: null }).Select(r => r.Role!.Name).Distinct().ToArray();
        return roles.Length == 1 && roles[0] == "student";
    }

    // The caller owns the transaction: academic data, user, role and link commit together.
    public async Task<bool> EnsureAsync(Student student, CancellationToken ct)
    {
        var email = NormalizeEmail(student.InstitutionalEmail);
        if (await db.Students.AnyAsync(s => s.Id != student.Id && s.InstitutionalEmail != null && s.InstitutionalEmail.Trim().ToLower() == email, ct))
            throw new ConflictException("students.account_email_conflict", "El correo institucional ya pertenece a otro alumno o cuenta.", new Dictionary<string, string[]> { ["institutionalEmail"] = ["Este correo ya está registrado. Usa el correo institucional del alumno."] });

        var conflictingUser = await db.Users
            .Include(u => u.UserRoles)
            .ThenInclude(ur => ur.Role)
            .SingleOrDefaultAsync(u => u.Id != student.UserId && (u.Username.ToLower() == email || u.Email.ToLower() == email), ct);

        if (conflictingUser is not null)
        {
            var isLinkedToAnotherStudent = await db.Students.AnyAsync(s => s.Id != student.Id && s.UserId == conflictingUser.Id, ct);
            var activeRoles = conflictingUser.UserRoles
                .Where(r => r.DeletedAt is null && r.Role is { DeletedAt: null })
                .Select(r => r.Role!.Name)
                .Distinct()
                .ToArray();

            var canPromoteDefaultUser = !student.UserId.HasValue
                && !isLinkedToAnotherStudent
                && activeRoles.Length <= 1
                && (activeRoles.Length == 0 || activeRoles[0] == "default");

            if (!canPromoteDefaultUser)
            {
                throw new ConflictException("students.account_email_conflict", "El correo institucional ya pertenece a otro alumno o cuenta.", new Dictionary<string, string[]> { ["institutionalEmail"] = ["Este correo ya está registrado. Usa el correo institucional del alumno."] });
            }

            var studentRoleForPromotion = await db.Roles.SingleOrDefaultAsync(r => r.Name == "student", ct)
                ?? throw new NotFoundException("roles.not_found", "No existe el rol student.");

            foreach (var existingRole in conflictingUser.UserRoles.Where(r => r.DeletedAt is null).ToArray())
            {
                db.UserRoles.Remove(existingRole);
            }
            db.UserRoles.Add(new UserRole { UserId = conflictingUser.Id, RoleId = studentRoleForPromotion.Id, Role = studentRoleForPromotion });

            conflictingUser.Username = email;
            conflictingUser.Email = email;
            conflictingUser.FirstName = student.FirstName;
            conflictingUser.FirstSurname = student.FirstSurname;
            conflictingUser.SecondSurname = student.SecondSurname;
            conflictingUser.IsActive = true;

            student.InstitutionalEmail = email;
            student.UserId = conflictingUser.Id;
            student.User = conflictingUser;
            return false;
        }

        student.InstitutionalEmail = email;
        if (student.UserId.HasValue)
        {
            var user = await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role).SingleOrDefaultAsync(u => u.Id == student.UserId, ct);
            if (user is null || !HasStudentRoleOnly(user))
                throw new ConflictException("students.account_inconsistent", "La cuenta vinculada requiere revisión administrativa; no se modificó su acceso.");
            if (user.Username != email || user.Email != email) user.SessionVersion++;
            user.Username = email;
            user.Email = email;
            user.FirstName = student.FirstName;
            user.FirstSurname = student.FirstSurname;
            user.SecondSurname = student.SecondSurname;
            student.User = user;
            return false;
        }

        var role = await db.Roles.SingleOrDefaultAsync(r => r.Name == "student", ct)
            ?? throw new NotFoundException("roles.not_found", "No existe el rol student.");
        var account = new User
        {
            Username = email,
            Email = email,
            PasswordHash = null,
            FirstName = student.FirstName,
            FirstSurname = student.FirstSurname,
            SecondSurname = student.SecondSurname,
            IsActive = true
        };
        db.Users.Add(account);
        db.UserRoles.Add(new UserRole { User = account, RoleId = role.Id, Role = role });
        student.User = account;
        return true;
    }
}
