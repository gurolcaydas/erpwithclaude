using System.Security.Claims;
using Erp.Api.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Erp.Api.Endpoints;

public record LoginRequest(string Email, string Password);
public record NewUser(string Email, string Name, Role Role, string Password);
public record UserChange(Role Role, bool Active);

public static class AuthEndpoints
{
    // Compared against when the e-mail is unknown, so that both cases take the same time.
    private static readonly string UnknownUserHash = new PasswordHasher<AppUser>().HashPassword(null!, Guid.NewGuid().ToString());

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        app.MapPost("/login", async (LoginRequest r, ErpDb db, HttpContext http, IPasswordHasher<AppUser> hasher) =>
        {
            var email = r.Email.Trim().ToLowerInvariant();
            var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email && u.Active);
            var ok = hasher.VerifyHashedPassword(user!, user?.PasswordHash ?? UnknownUserHash, r.Password) != PasswordVerificationResult.Failed;
            if (user is null || !ok) return Results.Problem("bad_login", statusCode: 401);
            var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.Name), new(ClaimTypes.Role, user.Role.ToString())], "cookie");
            await http.SignInAsync(new ClaimsPrincipal(identity));
            return Results.Ok(Me(new ClaimsPrincipal(identity)));
        }).AllowAnonymous().RequireRateLimiting("login");

        app.MapPost("/logout", (HttpContext http) => http.SignOutAsync());
        app.MapGet("/me", (ClaimsPrincipal user) => Me(user));

        var users = app.MapGroup("/users").Requires(Permission.ManageUsers);
        users.MapGet("", async (ErpDb db) => new
        {
            Users = await db.Users.OrderBy(u => u.Name).Select(u => new { u.Id, u.Email, u.Name, u.Role, u.Active }).ToListAsync(),
            Roles = Permissions.ByRole.ToDictionary(r => r.Key.ToString(), r => r.Value),
            Permissions = Enum.GetValues<Permission>(),
        });
        users.MapPost("", async (NewUser r, ErpDb db, IPasswordHasher<AppUser> hasher) =>
        {
            var email = r.Email.Trim().ToLowerInvariant();
            if (!email.Contains('@') || string.IsNullOrWhiteSpace(r.Name)) throw new RuleException("user_invalid");
            if (r.Password.Length < 10) throw new RuleException("password_short");
            if (await db.Users.AnyAsync(u => u.Email == email)) throw new RuleException("email_taken");
            var user = new AppUser { Email = email, Name = r.Name.Trim(), Role = r.Role };
            user.PasswordHash = hasher.HashPassword(user, r.Password);
            db.Add(user);
            await db.SaveChangesAsync();
        });
        users.MapPut("/{id:int}", async (int id, UserChange r, ErpDb db, ClaimsPrincipal me) =>
        {
            if (me.FindFirstValue(ClaimTypes.NameIdentifier) == id.ToString()) throw new RuleException("own_account");
            var user = await db.Users.FindAsync(id) ?? throw new NotFoundException();
            (user.Role, user.Active) = (r.Role, r.Active);
            await db.SaveChangesAsync();
        });
    }

    private static object Me(ClaimsPrincipal user) => new
    {
        Name = user.DisplayName(),
        Role = user.FindFirstValue(ClaimTypes.Role),
        Permissions = Enum.GetValues<Permission>().Where(user.Can),
    };
}
