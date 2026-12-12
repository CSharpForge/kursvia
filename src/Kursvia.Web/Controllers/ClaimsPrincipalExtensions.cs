using System.Security.Claims;

namespace Kursvia.Web.Controllers;

internal static class ClaimsPrincipalExtensions
{
    /// <summary>The signed-in user's id; only called behind [Authorize].</summary>
    public static Guid OwnerId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
