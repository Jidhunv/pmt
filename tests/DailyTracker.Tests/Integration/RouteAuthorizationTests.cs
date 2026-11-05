using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DailyTracker.Tests.Integration;

// Reads every API route the application registers, so a route added later without authorisation is caught
// by the build rather than found in production. Only the login and the health check may be anonymous.
public class RouteAuthorizationTests(AppFixture app) : IClassFixture<AppFixture>
{
    private static readonly string[] PublicRoutes = ["/api/auth/login", "/api/health"];

    private IEnumerable<RouteEndpoint> ApiRoutes()
    {
        using var warmup = app.Factory.CreateClient(); // makes sure the routes are built
        var source = app.Factory.Services.GetRequiredService<EndpointDataSource>();
        return source.Endpoints.OfType<RouteEndpoint>()
            .Where(e => (e.RoutePattern.RawText ?? "").StartsWith("/api", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OnlyTheLoginAndHealthRoutesAreAnonymous()
    {
        var anonymous = ApiRoutes()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText!)
            .ToList();
        Assert.True(anonymous.Count > 0, "The public routes were not found; the test needs updating.");
        Assert.All(anonymous, route => Assert.Contains(route, PublicRoutes));
    }

    [Fact]
    public void EveryOtherApiRouteRequiresLogin()
    {
        var unprotected = ApiRoutes()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null
                && e.Metadata.GetMetadata<IAuthorizeData>() is null)
            .Select(e => $"{string.Join(",", e.Metadata.OfType<HttpMethodMetadata>().SelectMany(m => m.HttpMethods))} {e.RoutePattern.RawText}")
            .ToList();
        Assert.Empty(unprotected);
    }
}
