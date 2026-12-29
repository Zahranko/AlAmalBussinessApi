using System.Security.Cryptography;
using System.Text;

namespace AlAmalBusiness.Api.PostTemplates
{
    // The MCP endpoint's door (2026-12-29): "Authorization: Bearer <Mcp:Token>",
    // compared in fixed time. A blank or short token turns the endpoint off
    // (404), so a missing secret never leaves it open. In production it is
    // only reached over HTTPS through nginx.
    public static class McpTokenGuard
    {
        public const string Path = "/mcp";
        public const int MinTokenLength = 32;

        public static IApplicationBuilder UseMcpTokenGuard(this IApplicationBuilder app, IConfiguration config)
        {
            var token = (config["Mcp:Token"] ?? "").Trim();
            var expected = token.Length >= MinTokenLength ? Encoding.UTF8.GetBytes(token) : null;
            return app.Use(async (context, next) =>
            {
                if (!context.Request.Path.StartsWithSegments(Path)) { await next(); return; }
                if (expected == null) { context.Response.StatusCode = StatusCodes.Status404NotFound; return; }
                var header = context.Request.Headers.Authorization.ToString();
                var given = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8.GetBytes(header[7..].Trim()) : [];
                if (!CryptographicOperations.FixedTimeEquals(given, expected))
                {
                    context.Response.Headers.WWWAuthenticate = "Bearer";
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
                await next();
            });
        }

        public static bool IsEnabled(IConfiguration config) => (config["Mcp:Token"] ?? "").Trim().Length >= MinTokenLength;
    }
}
