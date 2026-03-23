using System.Security.Cryptography;
using System.Text;
using GpuIdleShutdownHost.Config;

namespace GpuIdleShutdownHost.Web;

internal static class AuthHelpers
{
    public static bool IsPublicPath(PathString path, AppConfig config)
    {
        return path.Equals("/healthz", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsAuthorized(HttpRequest request, AuthConfig auth)
    {
        if (request.Headers.TryGetValue(auth.HeaderName, out var headerValue) &&
            FixedTimeEquals(headerValue.ToString(), auth.Secret))
        {
            return true;
        }

        if (request.Query.TryGetValue(auth.QueryParameterName, out var queryValue) &&
            FixedTimeEquals(queryValue.ToString(), auth.Secret))
        {
            return true;
        }

        return false;
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}
